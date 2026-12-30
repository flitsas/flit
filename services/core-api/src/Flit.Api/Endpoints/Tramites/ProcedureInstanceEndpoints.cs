using System.Security.Claims;
using Flit.Admin.Application.Companies.Settings.GetTenantSettings;
using Flit.Admin.Application.Companies.TransitOffices.GetTransitGrants;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Api.Authorization;
using Flit.Api.Middleware;
using Flit.Queries.Domain;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Tramites.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;

namespace Flit.Api.Endpoints.Tramites;

internal static class ProcedureInstanceEndpoints
{
    internal static IEndpointRouteBuilder MapTramitesInstanceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/tramites");

        group.MapPost("/instances", async (
            CreateProcedureInstanceRequest request,
            HttpContext http,
            CreateProcedureInstanceHandler handler,
            GetTenantSettingsHandler settingsHandler,
            CancellationToken ct) =>
        {
            // #1 — El tenant y el usuario creador SALEN del JWT, no del body (no se confía en el
            // cliente). Un usuario de compañía siempre crea en SU compañía; el superadmin debe
            // indicar la compañía destino (header X-Tenant-Id o body).
            var (resolvedTenant, isSuperAdmin) = ResolveTenantContext(http);
            Guid effectiveTenant;
            if (isSuperAdmin)
            {
                effectiveTenant = resolvedTenant ?? request.TenantId;
                if (effectiveTenant == Guid.Empty)
                    return Results.Problem(statusCode: 400, title: "Bad Request",
                        detail: "Indique la compañía destino (X-Tenant-Id) para crear el trámite.");
            }
            else if (resolvedTenant is { } companyTenant)
            {
                effectiveTenant = companyTenant;
            }
            else
            {
                return Results.Problem(statusCode: 403, title: "Forbidden",
                    detail: "El usuario autenticado no tiene una compañía asignada.");
            }

            var effectiveRequest = request with
            {
                TenantId = effectiveTenant,
                CreatedByUserId = ResolveUserId(http.User) ?? request.CreatedByUserId,
                // HU #14318 (AC6) — el canal lo fija el servidor: el gestor nunca lo impone. El alta por esta
                // ruta es del producto Trámites (canal tramites, sin OT del canal), diga lo que diga el body.
                Channel = TramiteCanal.Tramites,
                ChannelTransitOfficeId = null,
            };

            // Bloqueo por familia (config compañía → Trámites). Activo = no permitir crear.
            // También se evalúa en CreateProcedureInstanceHandler por procedureType.Family.
            if (EsMatriculaInicial(effectiveRequest.Modalidad))
            {
                var settings = await settingsHandler.HandleAsync(
                    new GetTenantSettingsQuery { TenantId = effectiveRequest.TenantId }, ct);
                var blocked = settings?.SwitchesMatricula.BlockProcedureFamily?.Matriculas
                    ?? settings is not { SwitchesMatricula.AllowInitialRegistration: true };
                if (blocked)
                    return Results.Problem(
                        statusCode: 422,
                        title: "Unprocessable Entity",
                        detail: "La compañía tiene bloqueada la creación de trámites de matrículas. Contacta al administrador.");
            }
            else if (EsTraspaso(effectiveRequest.Modalidad))
            {
                var settings = await settingsHandler.HandleAsync(
                    new GetTenantSettingsQuery { TenantId = effectiveRequest.TenantId }, ct);
                if (settings?.SwitchesMatricula.BlockProcedureFamily?.Traspaso == true)
                    return Results.Problem(
                        statusCode: 422,
                        title: "Unprocessable Entity",
                        detail: "La compañía tiene bloqueada la creación de trámites de traspaso. Contacta al administrador.");
            }

            var (result, error) = await handler.HandleAsync(effectiveRequest, ct);
            if (TramiteActivoDuplicado.TryParse(error, out var enProceso))
                return TramiteDuplicado(enProceso);

            return error switch
            {
                CreateProcedureInstanceHandler.IdentificadorInvalidoError => Results.Problem(statusCode: 400, title: "Bad Request", detail: "El VIN o la placa tiene más caracteres de los permitidos."),
                "invalid_request" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "Debe indicar exactamente uno de procedureTypeId o modalidad."),
                "modalidad_not_available" => Results.Problem(statusCode: 409, title: "Conflict", detail: "No hay un tipo de trámite publicado para la modalidad indicada."),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure type not found."),
                "not_published" => Results.Problem(statusCode: 409, title: "Conflict", detail: "El tipo de trámite no está publicado."),
                "invalid_reference" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "El tenant, el usuario o el tipo de trámite indicado no existe."),
                "reference_conflict" => Results.Problem(statusCode: 409, title: "Conflict", detail: "No se pudo generar un número de referencia único. Reintente."),
                "family_permission_denied" => FamilyForbidden(), // HU #13664
                "procedure_family_blocked" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "La compañía tiene bloqueada la creación de trámites de esta familia. Contacta al administrador."),
                // ADR-0050 — el tipo existe y está publicado, pero su recorrido todavía no está
                // habilitado para operarse. Se distingue de `not_published` a propósito: uno es un
                // problema del catálogo y el otro, de la parametrización.
                "procedure_type_not_enabled" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "El tipo de trámite todavía no está habilitado para crearse. Contacta al administrador."),
                // FEATURE-08 / HU-BE-02 (CFD-03): validaciones iniciales configurables por gate_profile.
                "COMPANY_RULE_VIOLATION" => Results.Problem(statusCode: 422, title: "COMPANY_RULE_VIOLATION", detail: "El OT del operador no cumple la regla de compañía del tipo."),
                "OT_NOT_AUTHORIZED_FOR_TYPE" => Results.Problem(statusCode: 422, title: "OT_NOT_AUTHORIZED_FOR_TYPE", detail: "El OT del operador no está habilitado/operable para este tipo."),
                "DUPLICATE_ACTIVE_PROCEDURE" => Results.Problem(statusCode: 409, title: "DUPLICATE_ACTIVE_PROCEDURE", detail: "Ya existe un trámite activo del mismo tipo para la placa/VIN."),
                // Gate de creación (HU #12348 / #12409): ot_not_permitted, tenant_inactive, network_inactive.
                _ => MapRadicationGateError(error)
                    ?? (result is null
                        ? Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "No se pudo crear el trámite.")
                        : Results.Created($"/api/v1/tramites/instances/{result.Id}", result))
            };
        }).RequireModulePermission("tramites.create") // HU #13662 (Feature #13105 F-E)
            .WithName("CreateProcedureInstance");

        // Listado para la tabla de operación (Slice M6). Ruta literal /instances → NO colisiona con
        // /instances/{id:guid} (la constraint :guid solo casa GUIDs; el listado no lleva segmento).
        // #1 — El tenant lo resuelve el middleware desde el JWT: company-user ve solo su compañía;
        // superadmin ve TODO (tenant null) o acota a una empresa (X-Tenant-Id).
        group.MapGet("/instances", async (
            HttpContext http,
            ListProcedureInstancesHandler handler,
            IProcedureFamilyPermissionGate familyGate, // HU #13664
            ListProcedureInstancesFilteredHandler filteredHandler,
            [FromQuery] string? vin,
            [FromQuery] string? placa,
            [FromQuery] string? vendedor,
            [FromQuery] string? comprador,
            [FromQuery] string? gestor,
            [FromQuery] bool? firmado,
            [FromQuery] string? estado,
            [FromQuery] string? modalidad,
            [FromQuery] string? organismoTransito,
            [FromQuery] string? tipoCodigo,
            [FromQuery] string? busqueda,
            [FromQuery] bool? prioritario,
            [FromQuery] DateTimeOffset? createdFrom,
            [FromQuery] DateTimeOffset? createdTo,
            [FromQuery] DateTimeOffset? updatedFrom,
            [FromQuery] DateTimeOffset? updatedTo,
            [FromQuery] string? sortBy,
            [FromQuery] string? sortDir,
            [FromQuery] int? skip,
            [FromQuery] int? take,
            CancellationToken ct) =>
        {
            var (tenantId, _) = ResolveTenantContext(http);
            var familiasPermitidas = familyGate.ReadableFamilyCodes(); // HU #13664

            // Filtrado/ordenamiento server-side (WHERE/ORDER BY en SQL): solo se activa el camino nuevo
            // cuando el caller pide EXPLÍCITAMENTE algún filtro, orden o paginación. Sin ningún parámetro
            // el comportamiento histórico (TOP-N más reciente, sin filtros) queda intacto — no rompe
            // consumidores existentes que llaman este mismo endpoint sin query string.
            var pideFiltradoOrdenado =
                !string.IsNullOrWhiteSpace(vin) || !string.IsNullOrWhiteSpace(placa)
                || !string.IsNullOrWhiteSpace(vendedor) || !string.IsNullOrWhiteSpace(comprador)
                || !string.IsNullOrWhiteSpace(gestor) || firmado is not null
                || !string.IsNullOrWhiteSpace(estado) || !string.IsNullOrWhiteSpace(modalidad)
                || !string.IsNullOrWhiteSpace(organismoTransito) || !string.IsNullOrWhiteSpace(tipoCodigo)
                || !string.IsNullOrWhiteSpace(busqueda) || prioritario is not null
                || createdFrom is not null || createdTo is not null
                || updatedFrom is not null || updatedTo is not null
                || !string.IsNullOrWhiteSpace(sortBy) || !string.IsNullOrWhiteSpace(sortDir)
                || skip is not null || take is not null
                || familiasPermitidas is not null; // HU #13664: restringir por familia exige el camino filtrado

            if (!pideFiltradoOrdenado)
            {
                var items = await handler.HandleAsync(tenantId, ct);
                return Results.Ok(new { items });
            }

            var request = new ProcedureInstanceListRequest
            {
                TenantId = tenantId,
                Skip = skip ?? 0,
                Take = take ?? ListProcedureInstancesHandler.MaxItems,
                Vin = vin,
                Placa = placa,
                Vendedor = vendedor,
                Comprador = comprador,
                Gestor = gestor,
                Firmado = firmado,
                Estados = ParseEstados(estado),
                Modalidad = modalidad,
                OrganismoTransito = organismoTransito,
                TipoCodigo = tipoCodigo,
                AllowedFamilies = familiasPermitidas, // HU #13664
                Busqueda = busqueda,
                Prioritario = prioritario,
                CreatedFrom = createdFrom,
                CreatedTo = createdTo,
                UpdatedFrom = updatedFrom,
                UpdatedTo = updatedTo,
                SortBy = sortBy,
                // Default DESC (igual que el orden histórico); "asc" (case-insensitive) es el único
                // valor que invierte a ascendente — cualquier otro texto se trata como "no asc" (DESC).
                SortDescending = !string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase),
            };

            var (filteredItems, total) = await filteredHandler.HandleAsync(request, ct);
            return Results.Ok(new { items = filteredItems, total });
        }).WithName("ListProcedureInstances");

        // ── GET /instances/plate-history — Historial operativo por placa (Feature #12189, HU #12192) ──
        //
        // Endpoint propio y no un parámetro más del listado, aunque por dentro reutilice el MISMO
        // handler filtrado: lo que cambia no es el filtro sino el ALCANCE y las garantías. El listado
        // sirve a la operación diaria de una empresa; esto responde "todo lo que le ha pasado a esta
        // placa", con permiso propio (historial-placa.read), orden cronológico fijado por contrato y
        // —para SuperAdmin— visión de todas las compañías. Meterlo en /instances habría cambiado el
        // contrato que ya consumen el listado y DR. FLIT.
        //
        // Tres decisiones que NO son del cliente y por eso no viajan como parámetros:
        //   1) Alcance por rol (D1) — lo resuelve PlateHistoryScope, no un tenant que llegue en la URL.
        //   2) Orden — SIEMPRE createdAt DESC. Dejarlo en un `sortBy` opcional significaba que sin él
        //      el orden lo decidía el handler y no el criterio "más reciente primero".
        //   3) Normalización de la placa — Trim + upper EN EL SERVIDOR. Si dependiera del cliente,
        //      "abc123 " devolvería vacío desde curl y resultados desde la SPA.
        //
        // Los trámites con borrado lógico quedan fuera (D2): el repositorio aplica DeletedAt == null
        // siempre, aquí solo se comprueba que nadie lo rompa.
        group.MapGet("/instances/plate-history", async (
            HttpContext http,
            ListProcedureInstancesFilteredHandler filteredHandler,
            IProcedureFamilyPermissionGate familyGate, // HU #13664
            [FromQuery] string? placa,
            [FromQuery] int? skip,
            [FromQuery] int? take,
            CancellationToken ct) =>
        {
            var (contextTenantId, isSuperAdmin) = ResolveTenantContext(http);
            var alcance = PlateHistoryScope.Resolve(contextTenantId, isSuperAdmin);
            if (!alcance.Allowed)
                return Results.Problem(
                    statusCode: alcance.StatusCode, title: "Forbidden", detail: alcance.Detail);

            // Sin placa no hay historial que pedir: 400 explícito en vez de devolver el listado
            // completo de la compañía, que es lo que haría un filtro nulo.
            var placaNormalizada = PlacaNormalizer.NormalizeOrNull(placa);
            if (placaNormalizada is null)
                return Results.Problem(
                    statusCode: 400, title: "Bad Request",
                    detail: "Indique la placa cuyo historial quiere consultar (parámetro 'placa').");

            // La consulta se arma a partir del ALCANCE, no de variables sueltas: el tenant (incluido
            // el null global) sale de PlateHistoryScope y el orden/tope los fija el contrato.
            var request = PlateHistoryScope.BuildRequest(alcance, placaNormalizada, skip, take);
            request = request with { AllowedFamilies = familyGate.ReadableFamilyCodes() }; // HU #13664 — Ver por familia

            // Placa sin trámites → 200 con lista vacía y total 0. NUNCA 404: la placa no es un
            // recurso de esta API, y un 404 haría que el cliente pintara un error donde solo hay
            // ausencia de historial.
            var (items, total) = await filteredHandler.HandleAsync(request, ct);
            return Results.Ok(new { items, total });
        })
            .RequirePermission("historial-placa.read")
            .WithName("ListProcedureInstancesPlateHistory")
            .WithSummary("Historial de trámites de una placa, del más reciente al más antiguo")
            .WithDescription("Devuelve los trámites asociados a una placa ordenados por fecha de "
                + "creación descendente, con el total del universo para paginar. El alcance lo "
                + "decide el rol de quien consulta: SuperAdmin ve la placa en todas las compañías "
                + "(cada fila trae su tenantId y companiaNombre) y cualquier otro rol solo en la "
                + "suya. Excluye los trámites con borrado lógico. La placa se normaliza en el "
                + "servidor (sin espacios de borde y en mayúsculas). Una placa sin trámites "
                + "responde 200 con items vacío y total 0, nunca 404. Requiere el permiso "
                + "historial-placa.read (SuperAdmin bypassa).")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        // ── Filtros con la gramática de Consultas (HU #12106) ────────────────────────────────────
        //
        // GET /instances/fields — por qué se puede filtrar. El constructor de filtros del listado se
        // pinta a partir de esta respuesta, así que un campo nuevo aparece en pantalla sin desplegar
        // frontend. Las opciones de 'organismo' y 'tipo_tramite' vienen resueltas con lo que esta
        // empresa tiene de verdad: ofrecer un organismo con el que nunca ha tramitado sería ofrecer un
        // filtro que solo puede devolver cero.
        group.MapGet("/instances/fields", async (
            HttpContext http,
            GetTramitesQueryFieldsHandler handler,
            CancellationToken ct) =>
        {
            var (tenantId, _) = ResolveTenantContext(http);
            return Results.Ok(await handler.HandleAsync(tenantId, ct));
        })
            .WithName("TramitesFilterFields")
            .WithSummary("Campos por los que se puede filtrar el listado de trámites")
            .Produces<IReadOnlyList<QueryFieldDto>>(StatusCodes.Status200OK);

        // POST /instances/search — el MISMO listado que el GET, pero aceptando condiciones.
        //
        // Es POST y no más parámetros del GET por una razón concreta: placa, VIN y radicado admiten
        // pegar una lista completa desde Excel (`AdmiteLista` en el catálogo), y unos cientos de
        // valores no caben en una query string. El GET se deja INTACTO —lo siguen usando el listado
        // actual y el recorrido del export— en vez de romper su contrato.
        group.MapPost("/instances/search", async (
            HttpContext http,
            ListProcedureInstancesFilteredHandler handler,
            IProcedureFamilyPermissionGate familyGate, // HU #13664
            [FromBody] TramitesSearchRequest body,
            CancellationToken ct) =>
        {
            var (tenantId, _) = ResolveTenantContext(http);

            // Un campo o un operador fuera del catálogo se RECHAZA. Ignorarlo devolvería un listado más
            // amplio del pedido con apariencia de estar filtrado, y nadie revisa un resultado que
            // parece correcto.
            if (TramitesQueryConditions.Validate(body.Condiciones) is { } problema)
                return Results.BadRequest(new { error = problema });
            if (BusquedaRapida.Validate(body.BusquedaRapida) is { } atajoInvalido)
                return Results.BadRequest(new { error = atajoInvalido });

            try
            {
                var (items, total) = await handler.HandleAsync(body.ToRequest(tenantId) with { UsuarioActualId = ResolveUserId(http.User), AllowedFamilies = familyGate.ReadableFamilyCodes() }, ct);
                return Results.Ok(new { items, total });
            }
            catch (BusquedaRapidaDemasiadoAmpliaException ex)
            {
                // Epic #12686 — mejor pedir que acote que devolver un resultado truncado que parece completo.
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        })
            .WithName("SearchProcedureInstances")
            .WithSummary("Listado de trámites filtrado con la gramática de consultas")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);

        // POST /instances/estado-counts — la tira de KPIs bajo esas mismas condiciones. Endpoint
        // aparte por lo mismo que su gemelo GET: los conteos se piden con un juego de filtros DISTINTO
        // (sin `estado`), y mezclarlos obligaría a decidir a qué aplica el filtro de estado.
        group.MapPost("/instances/estado-counts", async (
            HttpContext http,
            CountProcedureInstancesByStatusHandler handler,
            IProcedureFamilyPermissionGate familyGate, // HU #13664
            [FromBody] TramitesSearchRequest body,
            CancellationToken ct) =>
        {
            var (tenantId, _) = ResolveTenantContext(http);

            if (TramitesQueryConditions.Validate(body.Condiciones) is { } problema)
                return Results.BadRequest(new { error = problema });
            if (BusquedaRapida.Validate(body.BusquedaRapida) is { } atajoInvalido)
                return Results.BadRequest(new { error = atajoInvalido });

            try
            {
                return Results.Ok(await handler.HandleAsync(body.ToRequest(tenantId) with { UsuarioActualId = ResolveUserId(http.User), AllowedFamilies = familyGate.ReadableFamilyCodes() }, ct));
            }
            catch (BusquedaRapidaDemasiadoAmpliaException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        })
            .WithName("SearchProcedureInstanceEstadoCounts")
            .WithSummary("Conteo por estado del universo que cumple las condiciones")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);

        // POST /instances/familia-counts — total por familia para las pestañas del listado (Todos · Matrículas ·
        // Traspaso · Otros). Mismo cuerpo y predicado que estado-counts; IGNORA la familia del cuerpo porque
        // cuenta todas, y respeta Ver por familia (una familia sin permiso no aparece).
        group.MapPost("/instances/familia-counts", async (
            HttpContext http,
            CountProcedureInstancesByFamilyHandler handler,
            IProcedureFamilyPermissionGate familyGate, // HU #13664
            [FromBody] TramitesSearchRequest body,
            CancellationToken ct) =>
        {
            var (tenantId, _) = ResolveTenantContext(http);

            if (TramitesQueryConditions.Validate(body.Condiciones) is { } problema)
                return Results.BadRequest(new { error = problema });
            if (BusquedaRapida.Validate(body.BusquedaRapida) is { } atajoInvalido)
                return Results.BadRequest(new { error = atajoInvalido });

            try
            {
                var result = await handler.HandleAsync(body.ToRequest(tenantId) with { UsuarioActualId = ResolveUserId(http.User), AllowedFamilies = familyGate.ReadableFamilyCodes() }, ct);
                return Results.Ok(new { total = result.Total, porFamilia = result.PorFamilia });
            }
            catch (BusquedaRapidaDemasiadoAmpliaException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        })
            .WithName("SearchProcedureInstanceFamiliaCounts")
            .WithSummary("Conteo por familia del universo que cumple las condiciones")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);

        // GET /api/v1/tramites/instances/estado-counts — conteo por estado del UNIVERSO que matchea los
        // filtros, para la tira de KPIs del listado.
        //
        // Endpoint aparte y no un campo más en la respuesta de /instances: esa respuesta es un objeto
        // con `items` que ya consumen otros clientes, y los conteos se piden con un juego de filtros
        // DISTINTO (sin `estado`) — meterlos en la misma llamada obligaría a decidir si el filtro de
        // estado aplica a los items, a los conteos o a los dos.
        group.MapGet("/instances/estado-counts", async (
            HttpContext http,
            CountProcedureInstancesByStatusHandler handler,
            IProcedureFamilyPermissionGate familyGate, // HU #13664
            [FromQuery] string? vin,
            [FromQuery] string? placa,
            [FromQuery] string? vendedor,
            [FromQuery] string? comprador,
            [FromQuery] string? gestor,
            [FromQuery] bool? firmado,
            [FromQuery] string? modalidad,
            [FromQuery] string? organismoTransito,
            [FromQuery] string? tipoCodigo,
            [FromQuery] string? busqueda,
            [FromQuery] bool? prioritario,
            [FromQuery] DateTimeOffset? createdFrom,
            [FromQuery] DateTimeOffset? createdTo,
            [FromQuery] DateTimeOffset? updatedFrom,
            [FromQuery] DateTimeOffset? updatedTo,
            CancellationToken ct) =>
        {
            var (tenantId, _) = ResolveTenantContext(http);

            // `estado` NO se acepta aquí: las tarjetas dicen cuántos hay de cada estado bajo el resto de
            // criterios. Filtrarlas por el estado ya elegido dejaría las otras seis en cero.
            var request = new ProcedureInstanceListRequest
            {
                TenantId = tenantId,
                Vin = vin,
                Placa = placa,
                Vendedor = vendedor,
                Comprador = comprador,
                Gestor = gestor,
                Firmado = firmado,
                Modalidad = modalidad,
                OrganismoTransito = organismoTransito,
                TipoCodigo = tipoCodigo,
                AllowedFamilies = familyGate.ReadableFamilyCodes(), // HU #13664
                Busqueda = busqueda,
                Prioritario = prioritario,
                CreatedFrom = createdFrom,
                CreatedTo = createdTo,
                UpdatedFrom = updatedFrom,
                UpdatedTo = updatedTo,
            };

            var counts = await handler.HandleAsync(request, ct);
            return Results.Ok(new { counts });
        }).WithName("CountProcedureInstancesByEstado");

        // GET /api/v1/tramites/transit-offices — Organismos de tránsito HABILITADOS para la
        // empresa (tenant del header). #2: el operador solo puede elegir/enviar a los OT que la
        // empresa tiene habilitados (admin.tenant_transit_office_grants), resueltos contra el
        // catálogo. Lista vacía si la empresa no tiene ninguno habilitado.
        group.MapGet("/transit-offices", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetTransitGrantsHandler grantsHandler,
            ITransitOfficeCatalog catalog,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var grants = await grantsHandler.HandleAsync(
                new GetTransitGrantsQuery { TenantId = tenantId.Value }, ct);

            var items = grants.TransitOfficeIds
                .Select(catalog.GetById)
                .Where(o => o is not null)
                .Select(o => new TransitOfficeOptionDto(o!.Id, o.Code, o.Name, o.CityCode))
                .ToList();

            return Results.Ok(new { items });
        }).WithName("ListEnabledTransitOffices");

        // HU #13145 (ADR-0066) — el firmante PREVISTO, de solo lectura: estado (valido, sin_mandatario,
        // firma_invalida, no_aplica, pendiente_organismo, pendiente_eleccion_ot), nombre y forma de firma
        // (solo con valido) y el modo vigente de la validación. Reutiliza el evaluador del gate de radicación.
        // El trámite se busca en el tenant de la petición (otro tenant = 404) y la respuesta nunca trae el
        // documento ni la ruta de firma del mandatario (Ley 1581).
        group.MapGet("/instances/{id:guid}/mandate-signer", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetMandateSignerPrevistoHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ct);
            return error is "not_found"
                ? Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found.")
                : Results.Ok(result);
        }).WithName("GetProcedureInstanceMandateSigner");

        group.MapGet("/instances/{id:guid}", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetProcedureInstanceHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ct);
            if (error is "family_forbidden") // HU #13664
                return Results.Problem(statusCode: 403, title: "Forbidden", detail: "No tienes permiso para ver trámites de esta familia.");
            return error is "not_found"
                ? Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found.")
                : Results.Ok(result);
        }).WithName("GetProcedureInstance");

        group.MapPatch("/instances/{id:guid}/field-values", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            PatchFieldValuesRequest request,
            PatchFieldValuesHandler handler,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            // HU #14172 — el usuario autenticado queda como CreatedBy del evento de bitácora.
            var (result, error) = await handler.HandleEdicionAsync(id, tenantId.Value, request, ResolveUserId(http.User), ct);
            if (TramiteActivoDuplicado.TryParse(error, out var enProceso))
                return TramiteDuplicado(enProceso);

            // Matrícula ICT con placa de rango (tipo 4): la secretaría queda fija. 409 con código estable.
            if (PatchFieldValuesHandler.TryParseOtFijado(error, out var placaFija))
            {
                return Results.Problem(
                    statusCode: 409,
                    title: PatchFieldValuesHandler.OtFijadoPorPlacaError,
                    detail: $"La placa {placaFija} pertenece al rango de este organismo de tránsito; no se puede cambiar la secretaría.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = PatchFieldValuesHandler.OtFijadoPorPlacaError,
                        ["plate"] = placaFija,
                    });
            }

            // Y la propia placa del rango (o su tipo de asignación) tampoco se modifica.
            if (PatchFieldValuesHandler.TryParsePlacaFijada(error, out var placaReservada))
            {
                return Results.Problem(
                    statusCode: 409,
                    title: PatchFieldValuesHandler.PlacaFijadaPorRangoError,
                    detail: $"La placa {placaReservada} está reservada en el rango de este organismo de tránsito; no se puede modificar.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = PatchFieldValuesHandler.PlacaFijadaPorRangoError,
                        ["plate"] = placaReservada,
                    });
            }

            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                // Cambio de carrocería simultáneo sobre un vehículo sin carrocería (modo block).
                VehicleBodyTypePolicy.ErrorCode => Results.Problem(
                    statusCode: 422,
                    title: VehicleBodyTypePolicy.ErrorCode,
                    detail: "El vehículo no tiene carrocería registrada en el RUNT: el cambio de carrocería no aplica.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["procedureType"] = VehicleBodyTypePolicy.ProcedureTypeCambioCarroceria,
                    }),
                "not_draft" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Solo se pueden modificar field_values en borrador o con subsanación activa."),
                // B11 (HU #10659) — en traspaso el OT proviene del RUNT y no puede modificarse.
                "ot_traspaso_no_modificable" => Results.Problem(statusCode: 409, title: "Conflict", detail: "En un traspaso el organismo de tránsito proviene del RUNT y no puede modificarse."),
                // ADR-0050 — la familia OTROS no acumula trámites simultáneos: el cambio ES el trámite.
                PatchFieldValuesHandler.ComplementoNoAdmitidoError => Results.Problem(statusCode: 409, title: PatchFieldValuesHandler.ComplementoNoAdmitidoError, detail: "Este tipo de trámite no admite declarar otra transformación del vehículo: radica un trámite aparte para ese cambio."),
                "unknown_field" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "field_key no corresponde a ningún campo del tipo de trámite."),
                // Bug #13194 — soat_estado/soat_vencimiento los escribe el sistema (RUNT u OCR del PDF).
                PatchFieldValuesHandler.ClaveDeSistemaError => Results.Problem(statusCode: 400, title: PatchFieldValuesHandler.ClaveDeSistemaError, detail: "Ese dato lo registra el sistema (estado y vencimiento del SOAT: valida el SOAT ante el RUNT o carga el PDF; matrícula forzada: solo el Admin FLIT con la acción de forzar)."),
                _ => Results.Ok(result)
            };
        }).WithName("PatchProcedureInstanceFieldValues");

        // HU #14949 (Feature #14942) — observación del FUR con el trámite en «entregado». Endpoint propio (no el PATCH
        // de field-values, que rechaza fuera de borrador/subsanación): guarda fur_observations, regenera el FUR e
        // invalida el consolidado; deja el evento observacion_fur_actualizada y NO escribe historial de estados.
        group.MapPut("/instances/{id:guid}/fur-observaciones", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GuardarFurObservacionesRequest request,
            GuardarFurObservacionesHandler handler,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, request, ResolveUserId(http.User), ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                GuardarFurObservacionesHandler.EstadoInvalido => Results.Problem(statusCode: 409, title: GuardarFurObservacionesHandler.EstadoInvalido, detail: "La observación del FUR solo se puede registrar con el trámite en estado Entregado."),
                GuardarFurObservacionesHandler.ObservacionDemasiadoLarga => Results.Problem(
                    statusCode: 422,
                    title: GuardarFurObservacionesHandler.ObservacionDemasiadoLarga,
                    detail: $"La observación no puede superar {GuardarFurObservacionesHandler.MaxObservacion} caracteres."),
                _ => Results.Ok(result)
            };
        }).WithName("PutProcedureInstanceFurObservaciones");

        // HU #10975 (Feature #10972) — persiste en field_values los campos que el OCR semántico ya
        // extrae del documento cargado (p. ej. el número de póliza y las fechas del SOAT), que hasta
        // ahora se pintaban en el panel de validación y se descartaban. El endpoint /ocr/{tipo} sigue
        // siendo stateless (no conoce la instancia): es el wizard quien, tras un OCR verificado,
        // manda aquí los campos ya extraídos.
        group.MapPost("/instances/{id:guid}/ocr-fields", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            PersistOcrFieldsRequest request,
            PersistOcrFieldsHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, request, ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "not_draft" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Solo se pueden escribir field_values en borrador o subsanación (en 'asignado', solo el OCR del SOAT)."),
                // Bug #13194 — en 'asignado' la lectura del SOAT exige el PDF cargado en el trámite.
                PersistOcrFieldsHandler.SoporteSoatRequeridoError => Results.Problem(statusCode: 409, title: PersistOcrFieldsHandler.SoporteSoatRequeridoError, detail: "Carga primero el PDF del SOAT en el trámite para registrar su lectura."),
                "tipo_no_soportado" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "El tipo de documento no tiene campos persistibles por OCR."),
                "invalid_request" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta el tipo de documento."),
                _ => Results.Ok(result)
            };
        }).WithName("PersistProcedureInstanceOcrFields");

        // R4 (HU #10595) — decisión de prenda (gravamen) del trámite. En matrícula es DECLARATIVA
        // (informativa: no se añade a SubmitGate, por lo que no bloquea la radicación). En traspaso es
        // gate (HU #10597) y admite modificación post-registro versionada (HU #10599). El versionado
        // (nueva vigente reemplaza a la anterior) lo maneja el handler; la prenda vive en su propia
        // tabla, así que escribir fuera de borrador no viola la inmutabilidad de field_values.
        group.MapPut("/instances/{id:guid}/prenda", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            RegistrarPrendaInput request,
            HttpContext http,
            RegistrarPrendaHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, request, ResolveUserId(http.User), ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "prenda_decision_invalida" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "La decisión de prenda no es válida (solicitar|registrar|levantar|omitir|sin_prenda)."),
                // ADR-0050 — el tipo no tiene dimensión de gravamen (familia OTROS que no es de prenda).
                RegistrarPrendaHandler.PrendaNoAdmitidaError => Results.Problem(statusCode: 409, title: RegistrarPrendaHandler.PrendaNoAdmitidaError, detail: "Este tipo de trámite no gestiona prenda: para inscribirla o levantarla radica el trámite de prenda correspondiente."),
                // R17 (HU #10599) — un trámite en estado final no admite modificar la prenda.
                TramiteEstadoErrores.EstadoFinal => Results.Problem(statusCode: 409, title: TramiteEstadoErrores.EstadoFinal, detail: "El trámite está en estado final y no admite modificar la prenda."),
                // ADR-0055 (HU #12129, AC3) — Matrícula/Traspaso no admiten una segunda decisión vigente.
                RegistrarPrendaHandler.SegundaDecisionVigenteNoAdmitidaError => Results.Problem(statusCode: 409, title: RegistrarPrendaHandler.SegundaDecisionVigenteNoAdmitidaError, detail: "Este tipo de trámite no admite dos hechos de prenda vigentes: registra o levanta uno solo."),
                _ => Results.Ok(result)
            };
        }).WithName("PutProcedureInstancePrenda");

        // Lectura de las decisiones de prenda VIGENTES del trámite: 0, 1 o hasta 2 (ADR-0055, HU
        // #12129, AC4) — array, no objeto nullable. PRENDA_INSCRIPCION/LEVANTAMIENTO_PRENDA pueden
        // traer constitución + levantamiento simultáneas; Matrícula/Traspaso siguen devolviendo, en
        // la práctica, 0 o 1 elemento.
        group.MapGet("/instances/{id:guid}/prenda", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetPrendaVigenteHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var result = await handler.HandleAsync(id, tenantId.Value, ct);
            return Results.Ok(result);
        }).WithName("GetProcedureInstancePrenda");

        // HU #10349 (AC1) — finalizar borrador: datos completos (actores, docs, organismo) sin exigir
        // identidad ni FUR. Deja la instancia en draft con draft_finalized_at sellado.
        group.MapPost("/instances/{id:guid}/finalize-draft", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            FinalizeDraftProcedureInstanceHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "not_draft" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Solo se puede finalizar un borrador en estado borrador."),
                "actores_incompletos" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Faltan datos de los actores del trámite."),
                "documentos_incompletos" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Faltan documentos obligatorios para finalizar el borrador."),
                "organismo_requerido" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Debe seleccionar el organismo de tránsito antes de finalizar el borrador."),
                _ => Results.Ok(result)
            };
        }).WithName("FinalizeDraftProcedureInstance");

        // HU #10536 — marcar/desmarcar el trámite como prioritario para que el OT lo revise con
        // primacía. No cambia el estado del ciclo de vida; solo el flag de ordenamiento de los
        // listados. Disponible en cualquier estado (el trámite ya radicado también puede priorizarse
        // para la bandeja del OT).
        group.MapPatch("/instances/{id:guid}/priority", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            SetPriorityRequest request,
            SetPriorityProcedureInstanceHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, request.Prioritario, ct);
            return error is "not_found"
                ? Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found.")
                : Results.Ok(result);
        }).WithName("SetProcedureInstancePriority");

        // HU #10879 — persiste el avance del borrador por pasos (autosave del paso actual del wizard):
        // guarda la Key del paso donde quedó el operador para retomar ahí al reabrir (AC2). Solo en
        // borrador y una vez que la consulta del vehículo está completa (AC1).
        group.MapPatch("/instances/{id:guid}/current-step", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            SetCurrentStepRequest request,
            SetCurrentStepProcedureInstanceHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, request.Step, ct);
            return error switch
            {
                SetCurrentStepProcedureInstanceHandler.NotFound => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                SetCurrentStepProcedureInstanceHandler.NotDraft => Results.Problem(statusCode: 409, title: "Conflict", detail: "Solo se puede persistir el avance en borrador o con subsanación activa."),
                SetCurrentStepProcedureInstanceHandler.VehiculoNoConsultado => Results.Problem(statusCode: 409, title: "Conflict", detail: "Debe completar la consulta del vehículo antes de avanzar de paso."),
                SetCurrentStepProcedureInstanceHandler.StepInvalid => Results.Problem(statusCode: 400, title: "Bad Request", detail: "El paso indicado no corresponde a un paso del wizard de este trámite."),
                _ => Results.Ok(result)
            };
        }).WithName("SetProcedureInstanceCurrentStep");

        group.MapPost("/instances/{id:guid}/submit", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            SubmitProcedureInstanceHandler handler,
            UltimoBloqueoFirma bloqueoFirma,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            // HU #10431 — la radicación se atribuye al usuario autenticado (claim sub) para alimentar
            // la productividad de la analítica; el handler aplica la guarda FK contra identity.users.
            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ResolveUserId(http.User), ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                // N 03 — el submit radica vía TramiteLifecycleService; códigos del contrato ADR-0022.
                TramiteEstadoErrores.EstadoFinal => Results.Problem(statusCode: 422, title: TramiteEstadoErrores.EstadoFinal, detail: "El trámite está en estado final y no admite radicación."),
                TramiteEstadoErrores.TransicionNoPermitida => Results.Problem(statusCode: 409, title: TramiteEstadoErrores.TransicionNoPermitida, detail: "La instancia ya fue entregada o su estado no permite radicar."),
                // ICT (servicio v1 pauseDraftProcess) — el trámite está pausado y no avanza hasta reanudarlo.
                TramiteEstadoErrores.TramitePausado => Results.Problem(statusCode: 409, title: TramiteEstadoErrores.TramitePausado, detail: "El trámite está pausado: reanúdelo antes de radicar."),
                TramiteEstadoErrores.ConflictoConcurrencia => Results.Problem(statusCode: 409, title: TramiteEstadoErrores.ConflictoConcurrencia, detail: "El trámite fue modificado por otro proceso. Recargue e intente de nuevo."),
                "not_published" => Results.Problem(statusCode: 409, title: "Conflict", detail: "El tipo de trámite no está publicado."),
                "procedure_type_not_enabled" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "El tipo de trámite todavía no está habilitado para crearse. Contacta al administrador."),
                TramiteEstadoErrores.DocumentosIncompletos => Results.Problem(statusCode: 409, title: TramiteEstadoErrores.DocumentosIncompletos, detail: "Faltan documentos obligatorios para radicar."),
                // Bug #13194 (MAYOR-1) — preparar desde borrador también notifica: lleva `partesSinFirma`.
                TramiteEstadoErrores.IdentidadNoAprobada => FirmaPendienteProblem.Crear(TramiteEstadoErrores.IdentidadNoAprobada, "La validación de identidad no está aprobada o no está vigente.", bloqueoFirma.PartesSinFirma),
                // Bug #13194 (P4, D2) — gate de firma: no se envía al OT un trámite sin firmar (siempre).
                TramiteEstadoErrores.FirmaPendiente => FirmaPendienteProblem.Crear(TramiteEstadoErrores.FirmaPendiente, null, bloqueoFirma.PartesSinFirma),
                // HU #10459 — gate completo de traspaso: la firma de compraventa bloquea la radicación.
                SubmitGate.FirmaCompraventaRequerida => Results.Problem(statusCode: 409, title: SubmitGate.FirmaCompraventaRequerida, detail: "Falta la firma del contrato de compraventa de comprador y vendedor."),
                InitialProcedureValidationGate.DuplicateActiveProcedure => Results.Problem(statusCode: 409, title: InitialProcedureValidationGate.DuplicateActiveProcedure, detail: "Ya existe otro trámite en proceso para este VIN/placa. Anule uno de los dos para continuar."),
                "fur_requerido" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Debe generar el FUR antes de radicar."),
                "organismo_requerido" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Debe seleccionar el organismo de tránsito antes de radicar."),
                SubmitGate.ImprontaRequerida => Results.Problem(statusCode: 409, title: SubmitGate.ImprontaRequerida, detail: "Debe generar o cargar la impronta antes de radicar."),
                SubmitGate.TipoServicioRequerido => Results.Problem(statusCode: 409, title: SubmitGate.TipoServicioRequerido, detail: "Debe seleccionar el tipo de servicio del vehículo (Particular, Público, Diplomático, Oficial, Especial u Otros) antes de radicar."),
                "organismo_no_habilitado" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "El organismo de tránsito seleccionado no está habilitado para la compañía."),
                // HU #10806 — compañía con preasignación activa pero OT mal configurado (grant/allow): se
                // bloquea la radicación para que se corrija la configuración, en vez de degradar a estándar.
                "plate_route_misconfigured" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "La preasignación de placa está activa para tu compañía pero el organismo de tránsito no está habilitado (grant o allow_plate_preassign). Corrige la configuración antes de radicar."),
                // HU #10518 — OT con grant pero desactivado/sin tenant a nivel plataforma.
                "organismo_no_operable" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "El organismo de tránsito no está operativo en FLIT."),
                "ot_rule_blocked" => Results.Problem(statusCode: 409, title: "Conflict", detail: "El trámite está bloqueado por una regla OT activa."),
                // HU #13144 (ADR-0066) — gate de mandatario al radicar en modo block. Sin este mapeo el default
                // los devolvería como 422; son 409 igual que documentos_incompletos.
                TramiteEstadoErrores.MandatarioNoConfigurado or TramiteEstadoErrores.MandatarioFirmaInvalida => MandatarioGateProblem.For(error, null),
                "biometria_requerida_ot" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Se requiere validación biométrica según reglas OT."),
                // R10 (HU #10597) — gate de prenda del traspaso.
                TramiteEstadoErrores.PrendaDecisionRequerida => Results.Problem(statusCode: 409, title: TramiteEstadoErrores.PrendaDecisionRequerida, detail: "El vehículo tiene gravámenes: registra una decisión de prenda antes de radicar."),
                TramiteEstadoErrores.PrendaDocumentoRequerido => Results.Problem(statusCode: 409, title: TramiteEstadoErrores.PrendaDocumentoRequerido, detail: "La decisión de prenda seleccionada requiere adjuntar su documento de soporte."),
                // CF-06 (HU #10881) — el override compañía+OT, que NO nace de la decisión del gestor.
                TramiteEstadoErrores.PrendaDocumentoRequeridoOt => Results.Problem(statusCode: 409, title: TramiteEstadoErrores.PrendaDocumentoRequeridoOt, detail: "El organismo de tránsito exige adjuntar el documento de prenda para este trámite."),
                // CF-03 (HU #10877) — precondición registral "vehículo ya matriculado" (doble fuente
                // RUNT/FLIT), SEGUNDO momento (el estado pudo cambiar desde el preflight). Bloqueo DURO
                // no subsanable.
                VehicleStatePolicy.ErrorCode => VehicleStateProblem.Crear(
                    VehicleStateProblem.RadicacionAprobadoFlit, CompanyTenantAccess.IsSuperAdmin(http.User)),
                // Precondición del cambio de carrocería, SEGUNDO momento: cierra la puerta de atrás de
                // un borrador abierto antes de que la guarda del paso 1 existiera.
                VehicleBodyTypePolicy.ErrorCode => Results.Problem(statusCode: 422, title: VehicleBodyTypePolicy.ErrorCode, detail: "El vehículo no tiene carrocería registrada en el RUNT: no es posible radicar un cambio de carrocería."),
                _ => Results.Ok(result)
            };
        }).WithName("SubmitProcedureInstance");

        // ICT (paridad v1 handleChangePausedState) — pausar/reanudar un trámite ICT desde la UI de FLIT.
        // Solo borradores originados por ICT (origin='ict'); un trámite pausado no radica (guard 409 en submit).
        group.MapPut("/instances/{id:guid}/pause", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            PauseProcedureInstanceRequest body,
            HttpContext http,
            PauseProcedureInstanceHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (ok, error, pausedObservation) = await handler.HandleAsync(
                id, tenantId.Value, body.Paused, body.Observation, ResolveUserId(http.User), ct);
            return error switch
            {
                // HU #14668: devolver la observación efectiva (keep / clear / set), también al reanudar.
                null => Results.Ok(new { id, isPaused = body.Paused, pausedObservation }),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "not_ict" => Results.Problem(statusCode: 409, title: "not_ict", detail: "Solo se pueden pausar/reanudar trámites originados por ICT."),
                "not_borrador" => Results.Problem(statusCode: 409, title: "not_borrador", detail: "Solo se puede pausar/reanudar un trámite en borrador."),
                _ => Results.Problem(statusCode: 409, title: "Conflict", detail: "No se pudo cambiar el estado de pausa."),
            };
        }).WithName("PauseProcedureInstance");

        // ICT (paridad v1 pause-unpause-massive) — pausar/reanudar en lote. Detalle por trámite.
        group.MapPost("/instances/pause-massive", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            PauseProcedureInstancesBulkRequest body,
            HttpContext http,
            PauseProcedureInstanceHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");
            if (body.Ids is null || body.Ids.Count == 0)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Indique al menos un trámite.");

            // HU #12358 (AC4) — los ids viajan en el body, fuera del alcance del TenantWriteGuardMiddleware:
            // una cabeza de grupo no puede pausar/reanudar trámites de sus hijos (CanWrite, nunca CanRead).
            if (await TenantWriteGuard.RejectIfAnyCannotWriteAsync(http, body.Ids, ct) is { } forbidden)
                return forbidden;

            // HU #13664 — Ver por familia: los ids viajan en el body, fuera del alcance de FamilyReadEnforcementMiddleware.
            if (await Flit.Api.Middleware.FamilyReadEnforcementMiddleware.RejectIfAnyUnreadableAsync(http, body.Ids, ct) is { } familyDenied)
                return familyDenied;

            // HU #14668 — mapear el body al nuevo comando con soporte per-item.
            var command = new PauseProcedureInstancesBulkCommand(
                Ids: body.Ids,
                Paused: body.Paused,
                ObservationMode: body.ObservationMode,
                Observation: body.Observation,
                Items: body.Items?.Select(i => new BulkPauseItemCommand(i.Id, i.Observation)).ToList());

            var results = await handler.HandleBulkAsync(command, tenantId.Value, ResolveUserId(http.User), ct);
            return Results.Ok(new
            {
                total = results.Count,
                processed = results.Count(r => r.Ok),
                detail = results.Select(r => new { id = r.Id, ok = r.Ok, error = r.Error }),
            });
        }).WithName("PauseProcedureInstancesMassive");

        // ADR-0059 (HU #12597) — «Enviar al OT»: el gestor, en 'asignado', marca los checks SOAT/impuesto y
        // pasa el trámite a 'entregado' para la decisión del organismo. La ruta anterior
        // (/plate-flow/complete, «Procesar» del sub-estado) se conserva como alias hasta que el frontend
        // migre (HU #12601); misma lógica, mismo contrato.
        static async Task<IResult> EnviarAlOtAsync(
            Guid id,
            Guid? tenantId,
            HttpContext http,
            EnviarAlOtRequest? body,
            EnviarAlOtHandler handler,
            UltimoBloqueoFirma bloqueoFirma,
            CancellationToken ct)
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error, warning) = await handler.HandleAsync(
                id, tenantId.Value, ResolveUserId(http.User), body ?? new EnviarAlOtRequest(), ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                TramiteEstadoErrores.TransicionNoPermitida => Results.Problem(
                    statusCode: 422, title: TramiteEstadoErrores.TransicionNoPermitida,
                    detail: "Solo se puede enviar al organismo de tránsito un trámite con placa asignada (estado Asignado)."),
                // Bug #13194 (P4, D2) — gate de firma: no se envía al OT un trámite sin firmar.
                TramiteEstadoErrores.FirmaPendiente => FirmaPendienteProblem.Crear(
                    TramiteEstadoErrores.FirmaPendiente, null, bloqueoFirma.PartesSinFirma),
                TramiteEstadoErrores.IdentidadVencida => FirmaPendienteProblem.Crear(
                    TramiteEstadoErrores.IdentidadVencida, null, bloqueoFirma.PartesSinFirma),
                EnviarAlOtHandler.SoatNoVigente => Results.Problem(
                    statusCode: 409, title: EnviarAlOtHandler.SoatNoVigente,
                    detail: "El RUNT no reporta un SOAT vigente para el vehículo. La compañía tiene "
                        + "desactivada la opción de continuar sin SOAT vigente: registra un SOAT vigente y vuelve a intentarlo."),
                TramiteEstadoErrores.ConflictoConcurrencia => Results.Problem(
                    statusCode: 409, title: TramiteEstadoErrores.ConflictoConcurrencia,
                    detail: "El trámite cambió mientras se procesaba. Recarga e inténtalo de nuevo."),
                null => Results.Ok(new EnviarAlOtResponse(
                    result,
                    warning,
                    // 200 con advertencia: el trámite avanzó, pero el gestor tiene que saber con qué salvedad.
                    warning == EnviarAlOtHandler.SoatNoVigenteAdvertencia
                        ? "El trámite se envió al OT SIN SOAT vigente: el RUNT no lo reporta vigente. "
                            + "La compañía permite continuar, pero el OT puede rechazarlo por este motivo."
                        : null)),
                // Cualquier otro código lo emite el ciclo de vida (política de transición, gates): se
                // expone tal cual, como hace /transition.
                _ => Results.Problem(statusCode: 422, title: error, detail: "No se pudo enviar el trámite al organismo de tránsito."),
            };
        }

        group.MapPost("/instances/{id:guid}/enviar-al-ot", (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            EnviarAlOtRequest? body,
            EnviarAlOtHandler handler,
            UltimoBloqueoFirma bloqueoFirma,
            CancellationToken ct) => EnviarAlOtAsync(id, tenantId, http, body, handler, bloqueoFirma, ct))
            .WithName("EnviarAlOt");

        group.MapPost("/instances/{id:guid}/plate-flow/complete", (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            EnviarAlOtRequest? body,
            EnviarAlOtHandler handler,
            UltimoBloqueoFirma bloqueoFirma,
            CancellationToken ct) => EnviarAlOtAsync(id, tenantId, http, body, handler, bloqueoFirma, ct))
            .WithName("CompletePlateFlow");

        // Activa subsanación sobre rechazado (flag, sin cambiar status). Solo permitido en rechazado.
        group.MapPost("/instances/{id:guid}/subsanar", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            StartSubsanacionHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ResolveUserId(http.User), ct: ct);
            if (TramiteActivoDuplicado.TryParse(error, out var enProceso))
                return TramiteDuplicado(enProceso);

            return error switch
            {
                null => Results.Ok(result),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "not_rechazado" => Results.Problem(
                    statusCode: 409, title: "Conflict",
                    detail: "Solo un trámite en estado rechazado puede iniciar subsanación."),
                TramiteEstadoErrores.ConflictoConcurrencia => Results.Problem(
                    statusCode: 409, title: TramiteEstadoErrores.ConflictoConcurrencia,
                    detail: "El trámite fue modificado por otro proceso. Recargue e intente de nuevo."),
                _ => Results.Problem(statusCode: 422, title: error, detail: "No se pudo iniciar la subsanación."),
            };
        }).WithName("StartSubsanacionProcedureInstance");

        // Cancela la subsanación (apaga el flag) sobre rechazado. El status sigue en rechazado.
        group.MapPost("/instances/{id:guid}/cancelar-subsanacion", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            CancelSubsanacionHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ResolveUserId(http.User), ct);
            return error switch
            {
                null => Results.Ok(result),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "not_rechazado" => Results.Problem(
                    statusCode: 409, title: "Conflict",
                    detail: "Solo un trámite en estado rechazado puede cancelar la subsanación."),
                TramiteEstadoErrores.ConflictoConcurrencia => Results.Problem(
                    statusCode: 409, title: TramiteEstadoErrores.ConflictoConcurrencia,
                    detail: "El trámite fue modificado por otro proceso. Recargue e intente de nuevo."),
                _ => Results.Problem(statusCode: 422, title: error, detail: "No se pudo cancelar la subsanación."),
            };
        }).WithName("CancelSubsanacionProcedureInstance");

        // N 03 (RF01–RF05) — transición explícita de estado del ciclo de vida. Body: toStatus
        // (borrador|anulado|preparado|entregado|aprobado|rechazado)
        // + reason (obligatorio para anulado/rechazado). La subsanación ya no es un estado: se activa
        // con POST /subsanar sobre rechazado; el re-radicado es rechazado→entregado vía submit.
        // Errores: ProblemDetails con title = código de error (ADR-0022).
        group.MapPost("/instances/{id:guid}/transition", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            TransitionProcedureInstanceRequest request,
            HttpContext http,
            TransitionProcedureInstanceHandler handler,
            UltimoBloqueoFirma bloqueoFirma,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, errorCode, errorDetail) = await handler.HandleAsync(
                id, tenantId.Value, request.ToStatus, request.Reason, ResolveUserId(http.User),
                request.MandateSignerId, ct);

            if (errorCode is null)
                return Results.Ok(result);

            return errorCode switch
            {
                TramiteEstadoErrores.NoEncontrado => Results.Problem(
                    statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                TramiteEstadoErrores.ConflictoConcurrencia => Results.Problem(
                    statusCode: 409, title: TramiteEstadoErrores.ConflictoConcurrencia,
                    detail: errorDetail ?? "El trámite fue modificado por otro proceso. Recargue e intente de nuevo."),
                // R10 (HU #10597) — gate de prenda del traspaso (409, subsanable con la decisión/documento).
                // CF-06 (HU #10881) — y el override compañía+OT, con código propio desde 2026-08-12 para que
                // el mensaje pueda decir que el origen es una regla del organismo, no la decisión del gestor.
                TramiteEstadoErrores.PrendaDecisionRequerida
                    or TramiteEstadoErrores.PrendaDocumentoRequerido
                    or TramiteEstadoErrores.PrendaDocumentoRequeridoOt =>
                    Results.Problem(statusCode: 409, title: errorCode, detail: errorDetail),
                InitialProcedureValidationGate.DuplicateActiveProcedure =>
                    Results.Problem(statusCode: 409, title: errorCode, detail: errorDetail),
                // ADR-0036 §D9 (HU #10916) — al aprobar hay varios mandatarios y ninguno cotejó: elegir uno
                // (409, subsanable reintentando con mandateSignerId).
                TramiteEstadoErrores.MandatarioRequerido =>
                    Results.Problem(statusCode: 409, title: errorCode, detail: errorDetail),
                // HU #13144 (ADR-0066) — gate de mandatario al radicar (modo block): 409 subsanable, el
                // organismo o la compañía registran un mandatario.
                TramiteEstadoErrores.MandatarioNoConfigurado or TramiteEstadoErrores.MandatarioFirmaInvalida =>
                    MandatarioGateProblem.For(errorCode, errorDetail),
                // Bug #13194 (P4, D2) — gate de firma (409): el detalle nombra las partes sin firmar.
                TramiteEstadoErrores.FirmaPendiente =>
                    FirmaPendienteProblem.Crear(errorCode, errorDetail, bloqueoFirma.PartesSinFirma),
                _ => Results.Problem(
                    statusCode: 422, title: errorCode,
                    detail: errorDetail ?? "La transición solicitada no es válida."),
            };
        }).WithName("TransitionProcedureInstance");

        // HU #12853 (Feature #12846, Épica #12751) — la ruta de placa preasignada de la compañía se
        // apaga: el wizard ya no ofrece un selector de placas de rango (Feature #10587 P-10, HU #10806
        // AC3 retiradas). Responde 410 Gone, nunca 200: el módulo de Preasignación de rango dejó de
        // decidir la asignación de placa de cualquier trámite.
        group.MapGet("/plate-preassign/available", DeprecatedPlatePreassignEndpoints.Gone)
            .WithName("ListAvailablePreassignPlates")
            .WithSummary("Retirado (410) — la ruta de placa preasignada se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);

        group.MapGet("/plate-preassign/status", DeprecatedPlatePreassignEndpoints.Gone)
            .WithName("PlatePreassignStatus")
            .WithSummary("Retirado (410) — la ruta de placa preasignada se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);

        // CF-02 (HU #10879 AC3 / #10883 AC3) — consulta del vehículo del PASO 1 SIN crear el trámite.
        // Devuelve el mismo semáforo y los mismos bloqueos (409 duplicidad / 422 estado registral) que
        // el preflight de una instancia, pero no persiste nada: si el operador abandona aquí, no queda
        // ningún registro. El token devuelto se entrega luego a /instances/from-consulta.
        group.MapPost("/preflight-preview", async (
            PreflightPreviewBody body,
            HttpContext http,
            RunPreflightPreviewHandler handler,
            GetTenantSettingsHandler settingsHandler,
            CancellationToken ct) =>
        {
            var (tenant, error) = await ResolveEffectiveTenantAsync(http, body.TenantId, body.Modalidad, settingsHandler, ct);
            if (error is not null)
                return error;

            var (result, err, existingId, vehicleState) = await handler.HandleAsync(
                new PreflightPreviewRequest(
                    tenant,
                    body.Modalidad,
                    body.Vin,
                    body.Plate,
                    body.OwnerDocumentType,
                    body.OwnerDocumentNumber,
                    body.TransitOfficeId,
                    body.ProcedureTypeCode,
                    // Forzar matrícula: solo el SuperAdmin; para cualquier otro rol el flag se ignora.
                    ForzarMatricula: VehicleStateProblem.PuedeForzar(body.ForzarMatricula, http.User),
                    PreviewToken: body.PreviewToken,
                    PuedeForzar: CompanyTenantAccess.IsSuperAdmin(http.User)),
                ct);

            return err switch
            {
                "modalidad_not_available" => Results.Problem(statusCode: 409, title: "Conflict", detail: "No hay un tipo de trámite publicado para la modalidad indicada."),
                "procedure_type_not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "El tipo de trámite indicado no existe o no está publicado."),
                "identificador_requerido" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "Indique el identificador del vehículo (VIN o placa, según el tipo de trámite) para consultar."),
                // HU #11199 (AC2) — en matrícula inicial la consulta por VIN no corre sin secretaría.
                TransitOfficeSelectionPolicy.RequiredErrorCode => Results.Problem(
                    statusCode: 400,
                    title: TransitOfficeSelectionPolicy.RequiredErrorCode,
                    detail: "Seleccione la secretaría de tránsito antes de consultar el vehículo."),
                // HU #11199 (AC3) / HU #11200 (AC2/AC3) — el organismo no está activo en FLIT o no está
                // habilitado para la compañía gestora.
                TransitOfficeSelectionPolicy.UnavailableErrorCode => Results.Problem(
                    statusCode: 422,
                    title: TransitOfficeSelectionPolicy.UnavailableErrorCode,
                    detail: "El organismo de tránsito no está activo en FLIT o no está habilitado para la compañía."),
                InitialProcedureValidationGate.DuplicateActiveProcedure => Results.Problem(
                    statusCode: 409,
                    title: InitialProcedureValidationGate.DuplicateActiveProcedure,
                    detail: "Ya existe un trámite en proceso para este VIN/placa.",
                    extensions: new Dictionary<string, object?> { ["procedureInstanceId"] = existingId }),
                // Epic #12550 — Ruta Corta ante un organismo que la compañía no tiene habilitado: el
                // trámite se radica ante el organismo que el RUNT reporta o no se crea.
                VehicleStatePolicy.OrganismoRuntNoHabilitadoErrorCode => Results.Problem(
                    statusCode: 422,
                    title: VehicleStatePolicy.OrganismoRuntNoHabilitadoErrorCode,
                    detail: $"El vehículo tiene la placa preasignada ante «{vehicleState?.Detalle}» y la compañía no tiene habilitado ese organismo de tránsito. No es posible crear la matrícula.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["transitOfficeName"] = vehicleState?.Detalle,
                        ["vehicleStatus"] = vehicleState?.VehicleStatus,
                    }),
                // Forzar matrícula: el 422 agrega canForce/transitOfficeName/registrationDate.
                VehicleStatePolicy.ErrorCode => VehicleStateProblem.Crear(
                    vehicleState, CompanyTenantAccess.IsSuperAdmin(http.User)),
                // El vehículo no tiene carrocería que cambiar. Se avisa aquí —con el trámite todavía
                // sin crear— para que el gestor pueda escoger otro tipo sin arrastrar un expediente.
                VehicleBodyTypePolicy.ErrorCode => Results.Problem(
                    statusCode: 422,
                    title: VehicleBodyTypePolicy.ErrorCode,
                    detail: "El vehículo no tiene carrocería registrada en el RUNT: no es posible radicar un cambio de carrocería.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["procedureType"] = VehicleBodyTypePolicy.ProcedureTypeCambioCarroceria,
                    }),
                _ => Results.Ok(result),
            };
        }).WithName("RunProcedureInstancePreflightPreview");

        // HU sin ADO 2026-08-11 — consulta RUES por NIT SIN trámite creado (paso 1, casilla 19 del FUR:
        // "EMPRESA VINCULADORA"). Hermano de /preflight-preview: no lleva instancia en la ruta y NO
        // persiste nada (ver XML doc de RuesPreviewHandler / ADR-0041 — procedure_instance_id NOT NULL
        // es imposible de cumplir aquí). "El proveedor no encontró el NIT" (200, found:false) y "el
        // proveedor no respondió" (503) son casos DISTINTOS a propósito: el frontend los trata distinto
        // (found:false → cae al ingreso manual; 503 → reintentar o avisar que el servicio no está
        // disponible).
        group.MapPost("/rues-preview", async (
            RuesPreviewBody body,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            RuesPreviewHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(body.DocumentNumber, tenantId.Value, ct);

            return error switch
            {
                "invalid_request" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "Se requiere documentNumber (NIT)."),
                "provider_not_found" => Results.Problem(statusCode: 503, title: "Service Unavailable", detail: "El proveedor RUES no está disponible."),
                // El proveedor está registrado pero la consulta falló (no-200, timeout, red, respuesta
                // ilegible). Se responde 503 igual que si no estuviera configurado: para el operador
                // ambos son "reintenta en unos minutos", y lo que NO puede pasar es que se le diga que
                // su NIT no existe cuando el problema está del lado del servicio.
                "provider_unavailable" => Results.Problem(statusCode: 503, title: "Service Unavailable", detail: "No fue posible consultar el RUES en este momento. Reintenta en unos minutos."),
                _ => Results.Ok(result),
            };
        }).WithName("RuesPreview");

        // CF-02 (HU #10879 AC5 / #10883 AC4) — creación del trámite AL AVANZAR al segundo paso, con el
        // vehículo ya consultado. Reemplaza al POST /instances "vacío" en el flujo del wizard: crea,
        // persiste los identificadores capturados y deja el preflight persistido en una sola operación,
        // reusando la consulta del paso 1 (sin segunda llamada al proveedor externo).
        group.MapPost("/instances/from-consulta", async (
            CreateFromConsultaBody body,
            HttpContext http,
            CreateProcedureInstanceFromConsultaHandler handler,
            GetTenantSettingsHandler settingsHandler,
            CancellationToken ct) =>
        {
            var (tenant, error) = await ResolveEffectiveTenantAsync(http, body.TenantId, body.Modalidad, settingsHandler, ct);
            if (error is not null)
                return error;

            var (result, err, existingId, vehicleState) = await handler.HandleAsync(
                new CreateFromConsultaRequest(
                    tenant,
                    ResolveUserId(http.User) ?? body.CreatedByUserId,
                    body.Modalidad,
                    body.Vin,
                    body.Plate,
                    body.OwnerDocumentType,
                    body.OwnerDocumentNumber,
                    body.PreviewToken,
                    body.TransitOfficeId,
                    body.TipoServicioCode,
                    body.EmpresaVinculadoraNit,
                    body.EmpresaVinculadoraRazonSocial,
                    body.ProcedureTypeCode,
                    // Forzar matrícula: solo el SuperAdmin; para cualquier otro rol el flag se ignora.
                    ForzarMatricula: VehicleStateProblem.PuedeForzar(body.ForzarMatricula, http.User)),
                ct);

            return err switch
            {
                "family_permission_denied" => FamilyForbidden(), // HU #13664
                "identificador_requerido" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "Indique el identificador del vehículo (VIN o placa, según el tipo de trámite) para crear el trámite."),
                // ADR-0050 — el tipo elegido no existe o no está publicado. Se distingue de
                // `modalidad_not_available`: aquí el catálogo SÍ se consultó y el code no está.
                "procedure_type_not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "El tipo de trámite indicado no existe o no está publicado."),
                // HU sin ADO 2026-08-11 — tipoServicioCode debe ser uno de los 6 códigos cerrados
                // (VehicleServiceTypeCode). Es entrada estructurada del selector, no texto libre del
                // RUNT: un valor fuera del catálogo se rechaza en vez de caer en silencio a "Particular".
                "invalid_tipo_servicio" => Results.Problem(
                    statusCode: 400,
                    title: "Bad Request",
                    detail: "tipoServicioCode inválido: debe ser uno de PARTICULAR, PUBLICO, DIPLOMATICO, OFICIAL, ESPECIAL, OTROS."),
                // HU #11199 (AC1/AC3) — la secretaría del paso 1 se re-confirma al crear el trámite.
                TransitOfficeSelectionPolicy.RequiredErrorCode => Results.Problem(
                    statusCode: 400,
                    title: TransitOfficeSelectionPolicy.RequiredErrorCode,
                    detail: "Seleccione la secretaría de tránsito antes de continuar."),
                TransitOfficeSelectionPolicy.UnavailableErrorCode => Results.Problem(
                    statusCode: 422,
                    title: TransitOfficeSelectionPolicy.UnavailableErrorCode,
                    detail: "El organismo de tránsito no está activo en FLIT o no está habilitado para la compañía."),
                "modalidad_not_available" => Results.Problem(statusCode: 409, title: "Conflict", detail: "No hay un tipo de trámite publicado para la modalidad indicada."),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure type not found."),
                "not_published" => Results.Problem(statusCode: 409, title: "Conflict", detail: "El tipo de trámite no está publicado."),
                "procedure_type_not_enabled" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "El tipo de trámite todavía no está habilitado para crearse. Contacta al administrador."),
                "invalid_reference" => Results.Problem(statusCode: 422, title: "Unprocessable Entity", detail: "El tenant, el usuario o el tipo de trámite indicado no existe."),
                "reference_conflict" => Results.Problem(statusCode: 409, title: "Conflict", detail: "No se pudo generar un número de referencia único. Reintente."),
                "COMPANY_RULE_VIOLATION" => Results.Problem(statusCode: 422, title: "COMPANY_RULE_VIOLATION", detail: "El OT del operador no cumple la regla de compañía del tipo."),
                "OT_NOT_AUTHORIZED_FOR_TYPE" => Results.Problem(statusCode: 422, title: "OT_NOT_AUTHORIZED_FOR_TYPE", detail: "El OT del operador no está habilitado/operable para este tipo."),
                InitialProcedureValidationGate.DuplicateActiveProcedure => Results.Problem(
                    statusCode: 409,
                    title: InitialProcedureValidationGate.DuplicateActiveProcedure,
                    detail: "Ya existe un trámite en proceso para este VIN/placa.",
                    extensions: new Dictionary<string, object?> { ["procedureInstanceId"] = existingId }),
                // Epic #12550 — Ruta Corta ante un organismo que la compañía no tiene habilitado: el
                // trámite se radica ante el organismo que el RUNT reporta o no se crea.
                VehicleStatePolicy.OrganismoRuntNoHabilitadoErrorCode => Results.Problem(
                    statusCode: 422,
                    title: VehicleStatePolicy.OrganismoRuntNoHabilitadoErrorCode,
                    detail: $"El vehículo tiene la placa preasignada ante «{vehicleState?.Detalle}» y la compañía no tiene habilitado ese organismo de tránsito. No es posible crear la matrícula.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["transitOfficeName"] = vehicleState?.Detalle,
                        ["vehicleStatus"] = vehicleState?.VehicleStatus,
                    }),
                // Forzar matrícula: el 422 agrega canForce/transitOfficeName/registrationDate.
                VehicleStatePolicy.ErrorCode => VehicleStateProblem.Crear(
                    vehicleState, CompanyTenantAccess.IsSuperAdmin(http.User)),
                null => Results.Created($"/api/v1/tramites/instances/{result!.Instance.Id}", result),
                _ => Results.Problem(statusCode: 409, title: "Conflict", detail: "No se pudo crear el trámite."),
            };
        }).RequireModulePermission("tramites.create") // HU #13662 (Feature #13105 F-E)
            .WithName("CreateProcedureInstanceFromConsulta");

        return app;
    }

    /// <summary>
    /// Tenant efectivo + gate de matrícula inicial, compartidos por el preview del paso 1 y por la
    /// creación al avanzar al paso 2: ambos deben respetar exactamente las mismas reglas que el POST
    /// /instances original (#1 el tenant sale del JWT; #5 la compañía debe habilitar la modalidad).
    /// Devuelve el error listo para retornar cuando alguna regla falla.
    /// </summary>
    private static async Task<(Guid Tenant, IResult? Error)> ResolveEffectiveTenantAsync(
        HttpContext http,
        Guid bodyTenantId,
        /// <summary>Familia del trámite a crear (o la modalidad heredada, que se traduce).</summary>
        string? familyCode,
        GetTenantSettingsHandler settingsHandler,
        CancellationToken ct)
    {
        var (resolvedTenant, isSuperAdmin) = ResolveTenantContext(http);
        Guid effectiveTenant;
        if (isSuperAdmin)
        {
            effectiveTenant = resolvedTenant ?? bodyTenantId;
            if (effectiveTenant == Guid.Empty)
            {
                return (Guid.Empty, Results.Problem(statusCode: 400, title: "Bad Request",
                    detail: "Indique la compañía destino (X-Tenant-Id) para crear el trámite."));
            }
        }
        else if (resolvedTenant is { } companyTenant)
        {
            effectiveTenant = companyTenant;
        }
        else
        {
            return (Guid.Empty, Results.Problem(statusCode: 403, title: "Forbidden",
                detail: "El usuario autenticado no tiene una compañía asignada."));
        }

        // ADR-0050 — el bloqueo por compañía cubre las TRES familias. Antes solo miraba matrículas y
        // traspaso: un trámite de la familia OTROS pasaba el gate sin que nadie lo evaluara, así que
        // el interruptor `otros` de la configuración de la compañía no bloqueaba nada.
        var familia = ProcedureFamilyCodes.FromCodeOrLegacyModalidad(familyCode);
        if (familia is null)
            return (effectiveTenant, null);

        var settings = await settingsHandler.HandleAsync(
            new GetTenantSettingsQuery { TenantId = effectiveTenant }, ct);
        var bloqueo = settings?.SwitchesMatricula.BlockProcedureFamily;

        var (bloqueada, etiqueta) = familia switch
        {
            ProcedureFamily.Matriculas => (
                // La matrícula conserva su interruptor histórico `AllowInitialRegistration` como
                // respaldo: la compañía sin ajustes cargados no puede crearlas.
                bloqueo?.Matriculas ?? settings is not { SwitchesMatricula.AllowInitialRegistration: true },
                "matrículas"),
            ProcedureFamily.Traspaso => (bloqueo?.Traspaso == true, "traspaso"),
            _ => (bloqueo?.Otros == true, "otros trámites"),
        };

        if (bloqueada)
        {
            return (effectiveTenant, Results.Problem(
                statusCode: 422,
                title: "Unprocessable Entity",
                detail: $"La compañía tiene bloqueada la creación de trámites de {etiqueta}. Contacta al administrador."));
        }

        return (effectiveTenant, null);
    }

    /// <summary>
    /// Tenant + rol resueltos por <see cref="TenantEnforcementMiddleware"/> desde el JWT.
    /// <c>TenantId == null</c> solo ocurre para un SuperAdmin sin acotar (ver todo).
    /// </summary>
    /// <summary>
    /// `estado` acepta UNO o VARIOS separados por coma (<c>?estado=borrador,preparado</c>): la consulta
    /// natural del gestor —"todo lo que no está cerrado"— son varios estados a la vez, y la coma evita
    /// repetir el parámetro N veces.
    /// <para>
    /// Los valores desconocidos se DESCARTAN en silencio en vez de devolver 400: un estado que no existe
    /// no puede casar ninguna fila, así que el resultado correcto es "no filtra por eso", igual que hace
    /// <c>ProcedureInstanceSortFields.Resolve</c> con un <c>sortBy</c> inventado. Si tras descartar no
    /// queda ninguno, se devuelve null y el filtro no se aplica.
    /// </para>
    /// </summary>
    internal static List<string>? ParseEstados(string? estado)
    {
        if (string.IsNullOrWhiteSpace(estado)) return null;

        var validos = estado
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.ToLowerInvariant())
            .Where(e => TramiteEstado.EsValido(e)
                || string.Equals(e, TramiteEstado.Subsanacion, StringComparison.Ordinal)
                // ADR-0059 — pseudo-estado de filtro «rechazado desde preasignación».
                || string.Equals(e, TramiteEstado.FiltroRechazadoPreasignacion, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return validos.Count > 0 ? validos : null;
    }

    /// <summary>409 de duplicidad: misma forma que el preflight, para que la pantalla ofrezca retomar el existente.</summary>
    private static IResult TramiteDuplicado(Guid existente) => Results.Problem(
        statusCode: 409,
        title: InitialProcedureValidationGate.DuplicateActiveProcedure,
        detail: "Ya existe un trámite en proceso para este VIN/placa.",
        extensions: new Dictionary<string, object?> { ["procedureInstanceId"] = existente });

    /// <summary>HU #13664 — falta el «Crear» de la familia del trámite (en AND con tramites.create de la ruta).</summary>
    private static IResult FamilyForbidden() => Results.Problem(
        statusCode: 403, title: "Forbidden", detail: "No tienes permiso para crear trámites de esta familia.");

    private static (Guid? TenantId, bool IsSuperAdmin) ResolveTenantContext(HttpContext http) =>
        RequestTenantResolver.FromItems(http);

    /// <summary>Id del usuario autenticado (claim <c>sub</c>/NameIdentifier), o null si no resuelve.</summary>
    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    /// <summary>La modalidad solicitada es matrícula inicial (tolerante a espacios/caja).</summary>
    /// <summary>
    /// Traduce las denegaciones del gate de creación (<see cref="Flit.Tramites.Domain.Integration.ProcedureRadicationDenialReasons"/>)
    /// a 403 con un mensaje claro. Antes caían al caso por defecto y respondían 500 (NullReferenceException).
    /// Devuelve <c>null</c> si el código no es del gate.
    /// </summary>
    internal static IResult? MapRadicationGateError(string? error) => error switch
    {
        Flit.Tramites.Domain.Integration.ProcedureRadicationDenialReasons.OtNotPermitted => Results.Problem(
            statusCode: 403, title: "Forbidden",
            detail: "La compañía no tiene habilitado este organismo de tránsito. Contacta al administrador."),
        Flit.Tramites.Domain.Integration.ProcedureRadicationDenialReasons.TenantInactive => Results.Problem(
            statusCode: 403, title: "Forbidden",
            detail: "La compañía está inactiva y no puede crear trámites."),
        Flit.Tramites.Domain.Integration.ProcedureRadicationDenialReasons.NetworkInactive => Results.Problem(
            statusCode: 403, title: "Forbidden",
            detail: "La red de la compañía está inactiva y no puede crear trámites."),
        _ => null,
    };

    private static bool EsMatriculaInicial(string? modalidad) =>
        string.Equals(
            modalidad?.Trim(),
            ProcedureFamilyCodes.Matriculas,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>La modalidad solicitada es traspaso (tolerante a espacios/caja).</summary>
    private static bool EsTraspaso(string? modalidad) =>
        string.Equals(
            modalidad?.Trim(),
            ProcedureFamilyCodes.Traspaso,
            StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Organismo de tránsito habilitado para una empresa (proyección catálogo + grant)
/// que el operador puede elegir en el FUR.
/// </summary>
internal sealed record TransitOfficeOptionDto(Guid Id, string Code, string Name, string CityCode);

/// <summary>
/// Body de POST /instances/{id}/transition (N 03). reason es obligatorio para anulado/rechazado.
/// mandateSignerId (ADR-0036 §D9, HU #10916) elige el mandatario al aprobar cuando hay varios sin cotejo
/// (subsana el 409 mandatario_requerido); se ignora en el resto de transiciones.
/// </summary>
internal sealed record TransitionProcedureInstanceRequest(string? ToStatus, string? Reason, Guid? MandateSignerId = null);

/// <summary>Body de PATCH /instances/{id}/priority (HU #10536). Prioritario = nuevo valor del flag.</summary>
internal sealed record SetPriorityRequest(bool Prioritario);

/// <summary>
/// Body de PUT /instances/{id}/pause (paridad v1). <c>Paused</c> = nuevo estado (true=pausar,
/// false=reanudar); <c>Observation</c> = nota informativa (se guarda solo al pausar; se limpia al reanudar).
/// </summary>
internal sealed record PauseProcedureInstanceRequest(bool Paused, string? Observation = null);

/// <summary>
/// Body de POST /instances/pause-massive (paridad v1 pause-unpause-massive, HU #14668).
/// <para><see cref="ObservationMode"/>: <c>keep</c> (default) no toca la observación existente;
/// <c>single</c> aplica <see cref="Observation"/> a todos; <c>perItem</c> usa <see cref="Items"/> por id.</para>
/// Backward-compat: si solo llegan Ids+Paused+Observation (sin modo) se comporta como <c>single</c>;
/// si no hay Observation, como <c>keep</c>.
/// </summary>
internal sealed record PauseProcedureInstancesBulkRequest(
    IReadOnlyList<Guid> Ids,
    bool Paused,
    string? ObservationMode = null,
    string? Observation = null,
    IReadOnlyList<BulkPauseItemDto>? Items = null);

/// <summary>Elemento de <see cref="PauseProcedureInstancesBulkRequest.Items"/> (modo perItem, HU #14668).</summary>
internal sealed record BulkPauseItemDto(Guid Id, string? Observation);

/// <summary>Body de PATCH /instances/{id}/current-step (HU #10879). Step = Key del paso del wizard.</summary>
internal sealed record SetCurrentStepRequest(string? Step);

/// <summary>
/// Respuesta de POST /instances/{id}/plate-flow/complete. El trámite avanzó (<c>Instance</c>), pero
/// puede traer una salvedad que el gestor debe ver: <c>WarningCode</c> para lógica y
/// <c>WarningMessage</c> ya redactado para la UI. Ambos van en null cuando no hay nada que advertir.
/// </summary>
internal sealed record EnviarAlOtResponse(
    ProcedureInstanceSummary? Instance,
    string? WarningCode,
    string? WarningMessage);

/// <summary>
/// Body de POST /preflight-preview (CF-02). <c>TenantId</c> solo lo usa el SuperAdmin sin
/// <c>X-Tenant-Id</c>; para un usuario de compañía el backend lo impone desde el JWT.
/// </summary>
internal sealed record PreflightPreviewBody(
    Guid TenantId,
    string Modalidad,
    string? Vin,
    string? Plate,
    string? OwnerDocumentType,
    string? OwnerDocumentNumber,
    /// <summary>HU #11199 — secretaría del paso 1; obligatoria en matrícula inicial.</summary>
    Guid? TransitOfficeId,
    /// <summary>ADR-0050 — `code` del tipo elegido; decide qué identificador exige la consulta.</summary>
    string? ProcedureTypeCode = null,
    /// <summary>
    /// Forzar matrícula — el SuperAdmin pide seguir pese al bloqueo «ya matriculado» (RUNT ACTIVO /
    /// APROBADO_FLIT). Se ignora para cualquier otro rol.
    /// </summary>
    bool ForzarMatricula = false,
    /// <summary>
    /// Token que devolvió el 422 forzable anterior (extension <c>previewToken</c>). Con
    /// <c>ForzarMatricula</c> evita repetir la consulta al proveedor. Opcional: si falta o venció se consulta de nuevo.
    /// </summary>
    string? PreviewToken = null);

/// <summary>Body de POST /rues-preview (HU sin ADO 2026-08-11). NIT a consultar en RUES.</summary>
internal sealed record RuesPreviewBody(string? DocumentNumber);

/// <summary>
/// Body de POST /instances/from-consulta (CF-02). <c>PreviewToken</c> es el de la consulta del paso 1:
/// si falta o expiró, el preflight vuelve a consultar (degradación, no error).
/// </summary>
internal sealed record CreateFromConsultaBody(
    Guid TenantId,
    Guid CreatedByUserId,
    string Modalidad,
    string? Vin,
    string? Plate,
    string? OwnerDocumentType,
    string? OwnerDocumentNumber,
    string? PreviewToken,
    Guid? TransitOfficeId,
    /// <summary>
    /// HU sin ADO 2026-08-11 — casilla 18 del FUR (tipo de servicio), elegido por el operador en
    /// MATRÍCULA INICIAL. Uno de los 6 códigos cerrados de <see cref="VehicleServiceTypeCode"/>. Se
    /// ignora fuera de matrícula inicial (mismo criterio que <see cref="TransitOfficeId"/>).
    /// </summary>
    string? TipoServicioCode = null,
    /// <summary>
    /// HU sin ADO 2026-08-11 — casilla 19 del FUR (empresa vinculadora). Solo tiene efecto cuando
    /// <see cref="TipoServicioCode"/> es <c>PUBLICO</c>; con cualquier otro valor (o ausente) se
    /// ignora, ver <c>CreateProcedureInstanceFromConsultaHandler</c>.
    /// </summary>
    /// <summary>
    /// ADR-0050 — <c>code</c> del tipo elegido en el catálogo. Cuando viene MANDA sobre
    /// <see cref="Modalidad"/>, que queda solo como familia para el bloqueo por compañía.
    /// </summary>
    string? ProcedureTypeCode = null,
    string? EmpresaVinculadoraNit = null,
    string? EmpresaVinculadoraRazonSocial = null,
    /// <summary>
    /// Forzar matrícula — el SuperAdmin crea el trámite pese al bloqueo «ya matriculado» (RUNT ACTIVO /
    /// APROBADO_FLIT); deja la marca y la bitácora del trámite. Se ignora para cualquier otro rol.
    /// </summary>
    bool ForzarMatricula = false);

/// <summary>
/// Cuerpo de <c>POST /instances/search</c> y <c>POST /instances/estado-counts</c> (HU #12106).
///
/// <para>Conserva los filtros sueltos del GET además de <see cref="Condiciones"/> para que la
/// migración del frontend pueda ser gradual: la barra de filtros nueva manda condiciones, y las
/// pestañas de familia y la tarjeta de estado —que son navegación, no filtros— siguen viajando como
/// hasta ahora sin tener que expresarse como condición.</para>
/// </summary>
// HU #12358 — no sellado: NetworkTramitesSearchRequest lo extiende con childTenantId (mismo contrato + 1 campo).
internal record TramitesSearchRequest
{
    public IReadOnlyList<QueryCondition>? Condiciones { get; init; }

    public string? Vin { get; init; }
    public string? Placa { get; init; }
    public string? Vendedor { get; init; }
    public string? Comprador { get; init; }
    public string? Gestor { get; init; }
    public bool? Firmado { get; init; }
    /// <summary>Estados separados por coma, igual que el query string del GET.</summary>
    public string? Estado { get; init; }
    public string? Modalidad { get; init; }
    public string? OrganismoTransito { get; init; }
    public string? TipoCodigo { get; init; }
    /// <summary>HU #12187 — texto libre transversal (radicado exacto; el resto por subcadena).</summary>
    public string? Busqueda { get; init; }
    /// <summary>HU #12187 — <c>true</c> = solo los marcados como prioritarios.</summary>
    public bool? Prioritario { get; init; }
    public DateTimeOffset? CreatedFrom { get; init; }
    public DateTimeOffset? CreatedTo { get; init; }
    public DateTimeOffset? UpdatedFrom { get; init; }
    public DateTimeOffset? UpdatedTo { get; init; }

    /// <summary>Epic #12686 — atajo de la búsqueda rápida (<see cref="BusquedaRapida"/>).</summary>
    public string? BusquedaRapida { get; init; }

    public string? SortBy { get; init; }
    public string? SortDir { get; init; }
    public int? Skip { get; init; }
    public int? Take { get; init; }

    public ProcedureInstanceListRequest ToRequest(Guid? tenantId) => new()
    {
        BusquedaRapida = BusquedaRapida,
        TenantId = tenantId,
        Skip = Skip ?? 0,
        Take = Take ?? ListProcedureInstancesHandler.MaxItems,
        Condiciones = Condiciones,
        Vin = Vin,
        Placa = Placa,
        Vendedor = Vendedor,
        Comprador = Comprador,
        Gestor = Gestor,
        Firmado = Firmado,
        Estados = ProcedureInstanceEndpoints.ParseEstados(Estado),
        Modalidad = Modalidad,
        OrganismoTransito = OrganismoTransito,
        TipoCodigo = TipoCodigo,
        Busqueda = Busqueda,
        Prioritario = Prioritario,
        CreatedFrom = CreatedFrom,
        CreatedTo = CreatedTo,
        UpdatedFrom = UpdatedFrom,
        UpdatedTo = UpdatedTo,
        SortBy = SortBy,
        // Default DESC, igual que el GET: solo "asc" invierte.
        SortDescending = !string.Equals(SortDir, "asc", StringComparison.OrdinalIgnoreCase),
    };
}

/// <summary>
/// HU #13144 (ADR-0066) — respuesta 409 del gate de mandatario al radicar. Compartida por <c>/submit</c> y
/// <c>/transition</c> (ambos pasan por <c>TramiteLifecycleService</c>): sin este mapeo el <c>default</c> de cada
/// endpoint devolvería 422. El mensaje explica cómo resolverlo y nunca lleva datos del mandatario.
/// </summary>
internal static class MandatarioGateProblem
{
    public static IResult For(string errorCode, string? detail) =>
        Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: errorCode,
            detail: detail ?? (errorCode == TramiteEstadoErrores.MandatarioFirmaInvalida
                ? MandateSignerEstados.MensajeFirmaInvalida
                : MandateSignerEstados.MensajeSinMandatario));
}

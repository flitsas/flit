using Microsoft.AspNetCore.Authorization;
using Flit.Admin.Application.Companies.MandateSigners.IdentityValidation;
using Flit.Api.Authorization;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Rounds;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Repositories;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Tramites;

internal static class BiometricaEndpoints
{
    internal static IEndpointRouteBuilder MapTramitesBiometricaEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/tramites");

        // POST iniciar biométrica de una parte. Según el flag Biometrics:Provider (AC4):
        //  - mock     -> 201 { validation, token, magicLinkPath } (flujo Slice 6, magic-link 3 fotos)
        //  - kyverum  -> 201 { validation, captureUrl } (HU #10233, captura remota + webhook)
        group.MapPost("/instances/{id:guid}/biometric", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromBody] IniciarBiometriaInput? body,
            BiometricsProviderOptions providerOptions,
            IniciarBiometriaHandler mockHandler,
            IniciarKyverumVerifyHandler kyverumHandler,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");
            if (body is null)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta el cuerpo de la solicitud.");

            // Épica #14777 — usuario (y rol del JWT) que pide la validación: queda en el tracking del trámite.
            var raw = http.User.FindFirst("sub")?.Value
                ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var requestedBy = Guid.TryParse(raw, out var requesterId) && requesterId != Guid.Empty
                ? new IdentityRequestedBy(requesterId, http.User.FindFirst("role")?.Value)
                : null;

            if (providerOptions.IsKyverum)
            {
                var (kResult, kError, kConflict) = await kyverumHandler.HandleAsync(id, tenantId.Value, body, requestedBy, ct);
                return kError switch
                {
                    "datos_incompletos" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "Completa nombre, tipo de documento, documento y email."),
                    "parte_invalida" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "parte inválida (use comprador|vendedor o vacío)."),
                    "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                    "not_draft" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Solo se puede iniciar biométrica en borrador o con subsanación activa."),
                    "actor_requerido" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Captura el actor de la parte antes de iniciar la validación de identidad."),
                    "biometria_activa" or "enlace_vencido_reenvio" when kConflict is not null =>
                        Results.Json(IdentitySendConflictDto.From(kConflict), statusCode: StatusCodes.Status409Conflict),
                    "biometria_activa" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Ya existe una biométrica activa o aprobada para esta parte."),
                    "enlace_vencido_reenvio" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Hay una validación en vuelo con enlace vencido; reenvía la existente."),
                    "limite_rondas_alcanzado" => Results.Problem(statusCode: 409, title: "Conflict", detail: "La persona ya usó todas las rondas de validación permitidas."),
                    "proveedor_error" => Results.Problem(statusCode: 502, title: "Bad Gateway", detail: "El proveedor de validación de identidad rechazó la solicitud."),
                    "proveedor_no_disponible" => Results.Problem(statusCode: 503, title: "Service Unavailable", detail: "El proveedor de validación de identidad no está disponible. Reintenta más tarde."),
                    // Encolado (fallo transitorio del proveedor): 202 Accepted — el worker reintentará el envío.
                    _ when kResult!.Queued => Results.Accepted($"/api/v1/tramites/instances/{id}/biometric/{kResult.Validation.Id}", kResult),
                    _ => Results.Created($"/api/v1/tramites/instances/{id}/biometric/{kResult!.Validation.Id}", kResult),
                };
            }

            var (result, error, conflict) = await mockHandler.HandleAsync(id, tenantId.Value, body, requestedBy, ct);
            return error switch
            {
                "datos_incompletos" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "Completa nombre, tipo de documento, documento y email."),
                "parte_invalida" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "parte inválida (use comprador|vendedor o vacío)."),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "not_draft" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Solo se puede iniciar biométrica en borrador o con subsanación activa."),
                "biometria_activa" or "enlace_vencido_reenvio" when conflict is not null =>
                    Results.Json(IdentitySendConflictDto.From(conflict), statusCode: StatusCodes.Status409Conflict),
                "biometria_activa" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Ya existe una biométrica activa o aprobada para esta parte."),
                "enlace_vencido_reenvio" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Hay una validación en vuelo con enlace vencido; reenvía la existente."),
                _ => Results.Created($"/api/v1/tramites/instances/{id}/biometric/{result!.Validation.Id}", result),
            };
        })
        .WithName("IniciarProcedureInstanceBiometric")
        .Produces<IniciarBiometriaResult>(StatusCodes.Status201Created);

        // GET lista/estado de biométricas -> { validations: [...] }
        group.MapGet("/instances/{id:guid}/biometric", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            ListBiometriaHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ct);
            return error is "not_found"
                ? Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found.")
                : Results.Ok(result);
        })
        .WithName("ListProcedureInstanceBiometric")
        .Produces<BiometricValidationsResponse>(StatusCodes.Status200OK);

        // GET vista transversal del tenant: TODAS las validaciones de identidad + KPIs (HU #10234,
        // submódulo "Validaciones de Identidad"). Filtros opcionales por columna (HU #10347).
        group.MapGet("/biometric-validations", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromQuery] string? referenceNumber,
            [FromQuery] string? modalidad,
            [FromQuery] string? name,
            [FromQuery] string? partyRole,
            [FromQuery] string? documentType,
            [FromQuery] string? documentNumber,
            [FromQuery] string? status,
            [FromQuery] string? provider,
            [FromQuery] int? scoreMin,
            [FromQuery] int? scoreMax,
            [FromQuery] DateTimeOffset? createdFrom,
            [FromQuery] DateTimeOffset? createdTo,
            [FromQuery] string? motivoRechazo,
            [FromQuery] string? vigenciaEstado,
            [FromQuery] DateTimeOffset? expiraDesde,
            [FromQuery] DateTimeOffset? expiraHasta,
            [FromQuery] int? venceEnDias,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            // HU #10867 — true = solo standalone; false = solo ligadas a trámite; omitido = todas.
            [FromQuery] bool? standalone,
            HttpContext http,
            ListTenantBiometricValidationsHandler handler,
            CancellationToken ct) =>
        {
            // HU #12706 — sin compañía solo el SuperAdmin obtiene «todas»; el resto, 400 como hoy.
            if (ResolveReadScope(http, tenantId) is not { } scope)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var query = new TenantBiometricValidationListQuery(
                referenceNumber,
                modalidad,
                name,
                partyRole,
                documentType,
                documentNumber,
                status,
                provider,
                scoreMin,
                scoreMax,
                createdFrom,
                createdTo,
                motivoRechazo,
                vigenciaEstado,
                expiraDesde,
                expiraHasta,
                venceEnDias,
                page ?? 1,
                pageSize ?? TenantBiometricValidationListQuery.DefaultPageSize,
                standalone);

            var (result, error) = await handler.HandleAsync(scope, query, ct);
            return error is not null
                ? Results.Problem(statusCode: 400, title: "Bad Request", detail: error)
                : Results.Ok(result);
        })
        .WithName("ListTenantBiometricValidations")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleOrDashboard()
        .Produces<TenantBiometricValidationsResponse>(StatusCodes.Status200OK);

        // GET vista agrupada por persona (HU #11270 / ADR-0040): una fila por documento normalizado.
        // Endpoint PROPIO — no altera el listado plano que consumen Dashboard y Prevalidaciones.
        group.MapGet("/biometric-validations/by-person", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromQuery] string? name,
            [FromQuery] string? documentType,
            [FromQuery] string? documentNumber,
            [FromQuery] string? status,
            [FromQuery] DateTimeOffset? createdFrom,
            [FromQuery] DateTimeOffset? createdTo,
            [FromQuery] string? vigenciaEstado,
            [FromQuery] DateTimeOffset? expiraDesde,
            [FromQuery] DateTimeOffset? expiraHasta,
            [FromQuery] int? venceEnDias,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] bool? standalone,
            [FromQuery] string? referenceNumber,
            HttpContext http,
            ListTenantBiometricPersonsHandler handler,
            CancellationToken ct) =>
        {
            // HU #12706 — sin compañía solo el SuperAdmin obtiene «todas»; el resto, 400 como hoy.
            if (ResolveReadScope(http, tenantId) is not { } scope)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var query = new TenantBiometricPersonListQuery(
                name,
                documentType,
                documentNumber,
                status,
                createdFrom,
                createdTo,
                vigenciaEstado,
                expiraDesde,
                expiraHasta,
                venceEnDias,
                page ?? 1,
                pageSize ?? TenantBiometricValidationListQuery.DefaultPageSize,
                standalone,
                referenceNumber);

            var (result, error) = await handler.HandleAsync(scope, query, ct);
            return error is not null
                ? Results.Problem(statusCode: 400, title: "Bad Request", detail: error)
                : Results.Ok(result);
        })
        .WithName("ListTenantBiometricPersons")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleRead()
        .Produces<TenantBiometricPersonsResponse>(StatusCodes.Status200OK);

        // GET historial multi-validación de UNA persona (HU #11272 / CF-06): tope 50 + paginación.
        group.MapGet("/biometric-validations/by-person/detail", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromQuery] string? documentType,
            [FromQuery] string? documentNumber,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] bool? mandatario,
            ListPersonBiometricValidationsHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            // ?mandatario=true — historial de la fila «Mandatario» (validación propia del mandatario, aparte).
            var (result, error) = await handler.HandleAsync(
                tenantId.Value,
                documentType,
                documentNumber,
                page ?? 1,
                pageSize ?? ListPersonBiometricValidationsHandler.DefaultPageSize,
                mandatario ?? false,
                ct);

            return error switch
            {
                "documento_requerido" => Results.Problem(statusCode: 400, title: "Bad Request",
                    detail: "documentType y documentNumber son obligatorios."),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found",
                    detail: "No hay validaciones de identidad para ese documento."),
                _ => Results.Ok(result),
            };
        })
        .WithName("ListPersonBiometricValidations")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleRead()
        .Produces<PersonBiometricValidationsResponse>(StatusCodes.Status200OK);

        // GET eventos de validación de identidad ATASCADOS (dead-letter): pendientes que agotaron los
        // reintentos del worker de outbox (fase 2). Observabilidad para reencolar manualmente.
        group.MapGet("/identity-validation/stuck", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            ListStuckIdentityValidationsHandler handler,
            CancellationToken ct) =>
        {
            // HU #12706 — sin compañía solo el SuperAdmin obtiene «todas»; el resto, 400 como hoy.
            if (ResolveReadScope(http, tenantId) is not { } scope)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var result = await handler.HandleAsync(scope, ct);
            return Results.Ok(result);
        })
        .WithName("ListStuckIdentityValidations")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleRead()
        .Produces<StuckIdentityValidationsResponse>(StatusCodes.Status200OK);

        // POST reencolar ("desatascar") un evento de identidad atascado: reinicia sus intentos para que el
        // worker lo vuelva a procesar. 404 si no hay un evento atascado con ese id para el tenant.
        group.MapPost("/identity-validation/stuck/{id:guid}/requeue", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            RequeueStuckIdentityValidationHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var error = await handler.HandleAsync(tenantId.Value, id, ct);
            return error is "not_found"
                ? Results.Problem(statusCode: 404, title: "Not Found", detail: "No hay un evento atascado con ese id.")
                : Results.Ok(new { requeued = true });
        }).WithName("RequeueStuckIdentityValidation")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleManage();

        // POST reencolar TODOS los eventos atascados del tenant de una vez → { requeued: N }.
        group.MapPost("/identity-validation/stuck/requeue-all", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            RequeueAllStuckIdentityValidationsHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var count = await handler.HandleAsync(tenantId.Value, ct);
            return Results.Ok(new { requeued = count });
        }).WithName("RequeueAllStuckIdentityValidations")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleManage();

        // GET alertas/recordatorios de validación de identidad del TENANT (HU #10873, AC1/AC2): clasifica
        // cada validación en rechazada|expirada|por_vencer|atascada y marca la que amerita recordatorio de
        // reenvío (pendiente|por_vencer). Entrega POR PULL — consumida por el submódulo de Validaciones
        // (HU #10875); NO hay push/notificación in-app (ver nota de alcance en el handler).
        group.MapGet("/identity-validation/alerts", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            ListIdentityValidationAlertsHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var result = await handler.HandleTenantAsync(tenantId.Value, ct);
            return Results.Ok(result);
        })
        .WithName("ListIdentityValidationAlerts")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleRead()
        .Produces<IdentityValidationAlertsResponse>(StatusCodes.Status200OK);

        // GET alertas/recordatorios de validación de identidad de UN trámite puntual (HU #10873): misma
        // clasificación que el endpoint del tenant, acotada a las partes de esta instancia.
        group.MapGet("/instances/{id:guid}/identity-validation/alerts", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            ListIdentityValidationAlertsHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleInstanceAsync(id, tenantId.Value, ct);
            return error is "not_found"
                ? Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found.")
                : Results.Ok(result);
        })
        .WithName("ListProcedureInstanceIdentityValidationAlerts")
        .Produces<IdentityValidationAlertsResponse>(StatusCodes.Status200OK);

        // POST simular biométrica (mock, sin fotos) -> 200 BiometricValidationDto aprobada.
        group.MapPost("/instances/{id:guid}/biometric/simulate", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromBody] SimularBiometriaRequest? body,
            SimularBiometriaHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, body?.Parte, body?.Documento, ct);
            return error switch
            {
                "parte_invalida" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "parte inválida (use comprador|vendedor o vacío)."),
                "instance_not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "actor_requerido" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Captura el actor de la parte antes de simular la biométrica."),
                "tramite_inactivo" => Results.Problem(statusCode: 409, title: "Conflict", detail: "El trámite está anulado o revocado: no admite validaciones de identidad."),
                SimularBiometriaHandler.ProveedorNoPermiteSimular => Results.Problem(statusCode: 409, title: error, detail: "Solo se puede simular con el proveedor de pruebas."),
                "validacion_manual" => Results.Problem(statusCode: 409, title: "Conflict", detail: "La validación es manual: solo la aprueba un revisor en la revisión manual."),
                _ => Results.Ok(result),
            };
        })
        .WithName("SimularProcedureInstanceBiometric")
        .Produces<BiometricValidationDto>(StatusCodes.Status200OK);

        // GET descargar el certificado (PDF) de una validación de identidad desde la API pública de Kyverum.
        // Keyed por validationId ⇒ sirve para comprador o vendedor. 404 si no existe / sin certificado;
        // 502/503 si el proveedor rechaza / no está disponible.
        group.MapGet("/instances/{id:guid}/biometric/{validationId:guid}/certificado", async (
            Guid id,
            Guid validationId,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            DescargarCertificadoIdentidadHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, validationId, ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada."),
                "sin_certificado" => Results.Problem(statusCode: 404, title: "Not Found", detail: "No hay certificado disponible para esta validación."),
                "limite_rondas_alcanzado" => Results.Problem(statusCode: 409, title: "Conflict", detail: "La persona ya usó todas las rondas de validación permitidas."),
                "proveedor_error" => Results.Problem(statusCode: 502, title: "Bad Gateway", detail: "El proveedor rechazó la descarga del certificado."),
                "proveedor_no_disponible" => Results.Problem(statusCode: 503, title: "Service Unavailable", detail: "El proveedor de validación de identidad no está disponible. Reintenta más tarde."),
                // HU #14302 — carta de una validación manual que aún no se pudo generar/leer: reintentable.
                "carta_no_disponible" => Results.Problem(statusCode: 503, title: "Service Unavailable", detail: "La carta de identidad aún no está disponible. Intenta descargarla de nuevo en unos minutos."),
                _ => Results.File(result!.Content, result.ContentType, result.FileName),
            };
        })
        .WithName("DescargarCertificadoIdentidad")
        .Produces(StatusCodes.Status200OK, contentType: "application/pdf");

        // GET carta de identidad de una validación MANUAL aprobada, SIN trámite (HU #14302, Épica #14271): sirve la prevalidación
        // standalone. Super Admin: cualquier compañía (el tenant sale de la fila, no del header). Resto: mismo permiso del módulo
        // que la bitácora y el detalle del trámite (validaciones.read/manage o tramites.read) y solo su propio tenant; otro tenant
        // responde 404 (no revela que existe). Genera la carta si falta; si no puede, 503 reintentable.
        group.MapGet("/biometric-validations/{id:guid}/certificado", async (
            Guid id,
            HttpContext http,
            DescargarCertificadoIdentidadHandler handler,
            CancellationToken ct) =>
        {
            Guid? scope = null;
            if (!RequestTenantResolver.IsSuperAdmin(http.User))
            {
                if (!RequestTenantResolver.TryResolveNonEmptyTenantId(http.User, out var tenantId))
                    return Results.Problem(statusCode: 403, title: "Forbidden", detail: "El usuario autenticado no tiene una compañía asignada.");
                scope = tenantId;
            }

            var (result, error) = await handler.HandleCartaPorValidacionAsync(id, scope, ct);
            return error switch
            {
                null => Results.File(result!.Content, result.ContentType, result.FileName),
                "carta_no_disponible" => Results.Problem(statusCode: 503, title: "Service Unavailable", detail: "La carta de identidad aún no está disponible. Intenta descargarla de nuevo en unos minutos."),
                _ => Results.Problem(statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada."),
            };
        })
        .RequireIdentityModuleOrTramites()
        .WithName("DescargarCartaIdentidadPorValidacion")
        .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status503ServiceUnavailable);

        // GET bitácora (solo lectura) del ciclo de una validación: envío, llegada del webhook, si descifró el
        // secreto o no, firma, resultado y reconciliaciones. Diagnóstico desde la API sin entrar a la BD/pod.
        group.MapGet("/instances/{id:guid}/biometric/{validationId:guid}/audit", async (
            Guid id,
            Guid validationId,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            GetIdentityAuditHandler handler,
            IReviewerDirectory reviewers,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, validationId, ct);
            if (error is "not_found")
                return Results.Problem(statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada.");

            if (result is not null)
            {
                // Quién aprobó/rechazó la revisión manual (nombre, correo, rol): solo el Super Admin lo ve. La compañía y el
                // cliente reciben la bitácora saneada (sin mensajes con el id del revisor ni eventos internos del flujo manual).
                result = CompanyTenantAccess.IsSuperAdmin(http.User)
                    ? await IdentityAuditRevisor.AplicarAsync(result, reviewers, ct)
                    : result with { Events = IdentityAuditParaCliente.Aplicar(result.Events) };
            }

            return Results.Ok(result);
        })
        .WithName("GetProcedureInstanceIdentityAudit")
        .Produces<IdentityAuditResponse>(StatusCodes.Status200OK);

        // POST reconciliar una validación con Kyverum (fallback si el webhook no llegó): consulta el estado
        // real en Kyverum y lo aplica si ya es terminal. El frontend puede pollear esto en la pantalla de
        // espera. 200 { status, updated }; 404 no existe; 409 no es Kyverum; 502/503 proveedor.
        group.MapPost("/instances/{id:guid}/biometric/{validationId:guid}/reconcile", async (
            Guid id,
            Guid validationId,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            ReconciliarIdentidadHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, validationId, ct);
            return ReconcileResponse(result, error);
        })
        .WithName("ReconciliarProcedureInstanceIdentity")
        .Produces<ReconciliarIdentidadResult>(StatusCodes.Status200OK);

        // POST reconciliar con Kyverum por validationId, sin trámite en la ruta: sirve para la validación ligada a un
        // trámite y para la prevalidación standalone. La usa «Actualizar estado» del detalle de la persona (módulo
        // Validaciones). Escribe el estado y puede disparar la firma automática → exige validaciones.manage (D1).
        // Mismas respuestas que la ruta del wizard.
        group.MapPost("/biometric-validations/{id:guid}/reconcile", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            ReconciliarIdentidadHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleByValidationAsync(tenantId.Value, id, ct);
            return ReconcileResponse(result, error);
        })
        .RequireIdentityModuleManage()
        .WithName("ReconciliarBiometricValidation")
        .Produces<ReconciliarIdentidadResult>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict)
        .Produces(StatusCodes.Status502BadGateway)
        .Produces(StatusCodes.Status503ServiceUnavailable);

        // POST crear prevalidación standalone (HU #10866, CF-01): crea una validación biométrica sin
        // trámite previo. Hace upsert de la entidad Person por (tenant, docType, docNum) y delega
        // la captura al proveedor activo (Kyverum → captureUrl real; mock → magic-link).
        // 201 creada, 202 encolada (fallo transitorio Kyverum), 409 prevalidación activa existente.
        group.MapPost("/biometric-validations", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromBody] IniciarPrevalidacionRequest? body,
            IniciarPrevalidacionHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");
            if (body is null)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta el cuerpo de la solicitud.");

            var (result, error, conflict) = await handler.HandleAsync(tenantId.Value, body, ct);
            return error switch
            {
                "datos_incompletos" => Results.Problem(statusCode: 400, title: "Bad Request",
                    detail: "Completa tipo de documento, número de documento, nombre y correo."),
                // CF-01/D1 (ADR-0036, Feature #11004) — la prevalidación standalone solo admite persona
                // natural; la validación de personas jurídicas queda exclusiva del flujo de trámite.
                "prevalidacion_solo_natural" => Results.Problem(statusCode: 422, title: "Unprocessable Entity",
                    detail: "La prevalidación solo admite persona natural. Para personas jurídicas, valida la identidad dentro de un trámite."),
                // HU #11264 — 409 con cuerpo informativo (CF-03). Código HTTP sin cambiar.
                "prevalidacion_activa" or "enlace_vencido_reenvio" when conflict is not null =>
                    Results.Json(IdentitySendConflictDto.From(conflict), statusCode: StatusCodes.Status409Conflict),
                "prevalidacion_activa" => Results.Problem(statusCode: 409, title: "Conflict",
                    detail: "Ya existe una prevalidación activa para este documento."),
                "enlace_vencido_reenvio" => Results.Problem(statusCode: 409, title: "Conflict",
                    detail: "Hay una validación en vuelo con enlace vencido; reenvía en lugar de crear una nueva."),
                "limite_rondas_alcanzado" => Results.Problem(statusCode: 409, title: "Conflict", detail: "La persona ya usó todas las rondas de validación permitidas."),
                "proveedor_error" => Results.Problem(statusCode: 502, title: "Bad Gateway",
                    detail: "El proveedor de validación de identidad rechazó la solicitud."),
                "proveedor_no_disponible" => Results.Problem(statusCode: 503, title: "Service Unavailable",
                    detail: "El proveedor de validación de identidad no está disponible. Reintenta más tarde."),
                _ when result!.Queued => Results.Accepted(
                    $"/api/v1/tramites/biometric-validations/{result.Validation.Id}", result),
                _ => Results.Created(
                    $"/api/v1/tramites/biometric-validations/{result!.Validation.Id}", result),
            };
        })
        .WithName("IniciarPrevalidacionIdentidad")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleManage()
        .Produces<IniciarPrevalidacionResult>(StatusCodes.Status201Created)
        .Produces<IniciarPrevalidacionResult>(StatusCodes.Status202Accepted);

        // PATCH editar los datos de contacto de una prevalidación standalone (HU #10943, CF-03, D7):
        // solo nombre/correo (titular) y nombre/correo del representante legal (persona jurídica).
        // Un cambio de correo dispara el reenvío automático en la misma transacción (D8); solo el
        // nombre NO reenvía. Editable ⟺ ProcedureInstanceId IS NULL AND PersonId IS NOT NULL (D12).
        group.MapPatch("/biometric-validations/{id:guid}", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromBody] EditarPrevalidacionRequest? body,
            HttpContext http,
            EditarPrevalidacionHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");
            if (body is null)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta el cuerpo de la solicitud.");

            var rawUser = http.User.FindFirst("sub")?.Value
                ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            Guid? userId = Guid.TryParse(rawUser, out var parsedUser) ? parsedUser : null;

            var (result, error, _) = await handler.HandleAsync(tenantId.Value, id, body, userId, ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Prevalidación no encontrada."),
                "no_editable" => Results.Problem(statusCode: 403, title: "Forbidden",
                    detail: "Esta validación está asociada a un trámite: el nombre, el correo y el teléfono se corrigen desde el trámite."),
                "identidad_aprobada" => Results.Problem(statusCode: 409, title: "Conflict",
                    detail: "La identidad ya está aprobada. Para revalidar, crea una prevalidación nueva."),
                // D11 — RESERVADO, hoy inalcanzable: el reuso del CF-02 solo toma validaciones aprobadas
                // y vigentes, que ya quedan bloqueadas por el guard D9 (identidad_aprobada). Se mantiene
                // el mapeo para no cambiar el contrato si el guard llega a implementarse por separado.
                "referenciada_por_tramite" => Results.Problem(statusCode: 409, title: "Conflict",
                    detail: "Esta prevalidación ya está referenciada por un trámite."),
                "documento_no_editable" => Results.Problem(statusCode: 422, title: "Unprocessable Entity",
                    detail: "El tipo/número de documento no es editable. Anula el registro y crea una prevalidación nueva."),
                "validacion_en_curso" => Results.Problem(statusCode: 409, title: "Conflict",
                    detail: "Ya existe otra validación de identidad en curso para este mismo documento. Espera a que finalice antes de reenviar."),
                // HU #13286 — la validación es del flujo manual: no se reenvía a Kyverum.
                // Configurador global de rondas: la fila ya usó todas las rondas permitidas.
                IdentityRoundsErrors.LimiteRondasAlcanzado => Results.Problem(statusCode: 409, title: IdentityRoundsErrors.LimiteRondasAlcanzado,
                    detail: IdentityRoundsErrors.LimiteRondasAlcanzadoMensaje),
                "identidad_manual" => Results.Problem(statusCode: 409, title: "identidad_manual",
                    detail: "Hay una validación manual de esta persona que en su estado actual no admite cambiar el correo ni reenviar."),
                "proveedor_error" => Results.Problem(statusCode: 502, title: "Bad Gateway",
                    detail: "El proveedor de validación de identidad rechazó la solicitud."),
                "proveedor_no_disponible" => Results.Problem(statusCode: 503, title: "Service Unavailable",
                    detail: "El proveedor de validación de identidad no está disponible. Reintenta más tarde."),
                _ => Results.Ok(result),
            };
        })
        .WithName("EditarPrevalidacionIdentidad")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleManage()
        .Produces<EditarPrevalidacionResult>(StatusCodes.Status200OK);

        // POST reenviar manualmente la validación de identidad de una prevalidación standalone (HU #10943,
        // CF-03, D8): mismo registro, token/enlace nuevo, TTL de 30 días, intentos/sondeos reiniciados. 200 si el
        // envío se completó; 202 si quedó encolada (falla transitoria del proveedor).
        group.MapPost("/biometric-validations/{id:guid}/resend", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            ReenviarPrevalidacionHandler handler,
            [FromServices] ResendMandateSignerIdentityHandler mandatarios,
            [FromServices] IAuthorizationService authorization,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            // HU #14937 — el usuario de la sesión queda en la bitácora (Detail usuario=<guid>) como autor del reenvío.
            var rawUser = http.User.FindFirst("sub")?.Value
                ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            Guid? userId = Guid.TryParse(rawUser, out var parsedUser) ? parsedUser : null;

            // Bug #15279 — la validación propia del mandatario se reenvía como en su administración.
            if (await handler.MandatarioDeAsync(tenantId.Value, id, ct) is { } signerId)
            {
                if (!(await authorization.AuthorizeAsync(http.User, AdminAuthorization.AdminCompanyPolicy)).Succeeded)
                    return Results.Problem(statusCode: 403, title: "Forbidden",
                        detail: "No tienes permiso para reenviar la validación de un mandatario.");
                return await ReenviarMandatarioAsync(handler, mandatarios, tenantId.Value, signerId, ct);
            }

            var (result, error, _) = await handler.HandleAsync(tenantId.Value, id, userId, ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Prevalidación no encontrada."),
                "no_editable" => Results.Problem(statusCode: 403, title: "Forbidden",
                    detail: "Esta validación pertenece a un trámite; reenvíala desde el trámite."),
                "identidad_aprobada" => Results.Problem(statusCode: 409, title: "Conflict",
                    detail: "La identidad ya está aprobada. Para revalidar, crea una prevalidación nueva."),
                // D11 — RESERVADO, hoy inalcanzable: el reuso del CF-02 solo toma validaciones aprobadas
                // y vigentes, que ya quedan bloqueadas por el guard D9 (identidad_aprobada). Se mantiene
                // el mapeo para no cambiar el contrato si el guard llega a implementarse por separado.
                "referenciada_por_tramite" => Results.Problem(statusCode: 409, title: "Conflict",
                    detail: "Esta prevalidación ya está referenciada por un trámite."),
                "validacion_en_curso" => Results.Problem(statusCode: 409, title: "Conflict",
                    detail: "Ya existe otra validación de identidad en curso para este mismo documento. Espera a que finalice antes de reenviar."),
                // HU #13286 — la validación es del flujo manual: no se reenvía a Kyverum.
                // Configurador global de rondas: la fila ya usó todas las rondas permitidas.
                IdentityRoundsErrors.LimiteRondasAlcanzado => Results.Problem(statusCode: 409, title: IdentityRoundsErrors.LimiteRondasAlcanzado,
                    detail: IdentityRoundsErrors.LimiteRondasAlcanzadoMensaje),
                "identidad_manual" => Results.Problem(statusCode: 409, title: "identidad_manual",
                    detail: "Hay una validación manual de esta persona que en su estado actual no admite cambiar el correo ni reenviar."),
                "proveedor_error" => Results.Problem(statusCode: 502, title: "Bad Gateway",
                    detail: "El proveedor de validación de identidad rechazó la solicitud."),
                "proveedor_no_disponible" => Results.Problem(statusCode: 503, title: "Service Unavailable",
                    detail: "El proveedor de validación de identidad no está disponible. Reintenta más tarde."),
                _ when result!.Queued => Results.Accepted(
                    $"/api/v1/tramites/biometric-validations/{id}", result),
                _ => Results.Ok(result),
            };
        })
        .WithName("ReenviarPrevalidacionIdentidad")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleManage()
        .Produces<ReenviarPrevalidacionResult>(StatusCodes.Status200OK)
        .Produces<ReenviarPrevalidacionResult>(StatusCodes.Status202Accepted);

        // GET detalle de UNA validación de identidad por id (CF-06, Feature #11004, ADR-0036): tenant-scoped,
        // sirve tanto para prevalidaciones standalone (sin instanceId) como para validaciones de trámite.
        // Mismo DTO que el listado por-instancia (BiometricValidationDto), pensado para poll de detalle.
        group.MapGet("/biometric-validations/{id:guid}", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetPrevalidacionDetailHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(tenantId.Value, id, ct);
            return error is "not_found"
                ? Results.Problem(statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada.")
                : Results.Ok(result);
        })
        .WithName("GetPrevalidacionDetail")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleRead()
        .Produces<BiometricValidationDto>(StatusCodes.Status200OK);

        // GET bitácora de una validación de identidad SIN depender de instancia (CF-07, Feature #11004,
        // ADR-0036): equivalente al endpoint por-instancia, mismo query/saneamiento, pero sirve tanto a
        // prevalidaciones standalone como a validaciones de trámite. Autorización genérica del módulo
        // (D2 — cualquier usuario autenticado del tenant, NO restringido a SuperAdmin).
        group.MapGet("/biometric-validations/{validationId:guid}/audit", async (
            Guid validationId,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            GetIdentityAuditByValidationHandler handler,
            IReviewerDirectory reviewers,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            // Bug #15224 — la vista de soporte (`soporte`) se arma solo para el Super Admin.
            var (result, error) = CompanyTenantAccess.IsSuperAdmin(http.User)
                ? await handler.HandleConSoporteAsync(tenantId.Value, validationId, ct)
                : await handler.HandleAsync(tenantId.Value, validationId, ct);
            if (error is "not_found")
                return Results.Problem(statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada.");

            // El flujo manual es una herramienta interna del Super Admin FLIT: la compañía y el cliente ven la bitácora
            // de una validación biométrica normal (los eventos manuales se traducen a su equivalente normal).
            if (result is not null)
            {
                // Quién aprobó/rechazó la revisión manual (nombre, correo, rol): solo el Super Admin lo ve.
                result = CompanyTenantAccess.IsSuperAdmin(http.User)
                    ? await IdentityAuditRevisor.AplicarAsync(result, reviewers, ct)
                    : result with { Events = IdentityAuditParaCliente.Aplicar(result.Events) };
            }

            return Results.Ok(result);
        })
        .WithName("GetIdentityAuditByValidation")
        // HU #12711 — permiso del módulo en la API y rechazo del perfil de organismo.
        .RequireIdentityModuleOrTramites()
        .Produces<IdentityAuditResponse>(StatusCodes.Status200OK);

        // Épica #14781 — PDF de la trazabilidad de identidad: mismo origen, mismo saneo por rol y mismo permiso
        // que la bitácora de arriba (quien ya la ve, la descarga). Sin permiso nuevo.
        group.MapGet("/biometric-validations/{validationId:guid}/audit/pdf", async (
            Guid validationId,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking.GetIdentityTrackingPdfContentHandler handler,
            GetIdentityAuditByValidationHandler audit,
            IReviewerDirectory reviewers,
            Flit.Infrastructure.Documents.Tracking.ITrackingPdfGenerator generator,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var esSuperAdmin = CompanyTenantAccess.IsSuperAdmin(http.User);
            (Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking.TrackingPdfContent? content, string? error) lectura;
            try
            {
                lectura = esSuperAdmin
                    ? await handler.HandleConSoporteAsync(
                        tenantId.Value, validationId,
                        (r, token) => IdentityAuditRevisor.AplicarAsync(r, reviewers, token),
                        audit, ct)
                    : await handler.HandleAsync(
                        tenantId.Value, validationId,
                        (r, _) => Task.FromResult(r with { Events = IdentityAuditParaCliente.Aplicar(r.Events) }),
                        audit, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return TrackingPdfResults.FalloGeneracion();
            }

            return lectura.error is not null
                ? TrackingPdfResults.FueraDeAlcance()
                : TrackingPdfResults.Archivo(
                    generator, lectura.content!, "trazabilidad-identidad", loggerFactory.CreateLogger("TrackingPdf"));
        })
        .WithName("GetIdentityAuditPdfByValidation")
        .RequireIdentityModuleOrTramites()
        .Produces(StatusCodes.Status200OK, contentType: "application/pdf");

        // POST asegurar identidad de una parte (HU #10350): reutiliza una validación vigente de la
        // persona (clonándola) o responde que requiere validación, para que el front la dispare sin clic.
        group.MapPost("/instances/{id:guid}/identity/ensure", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromBody] EnsureIdentityRequest? body,
            EnsureIdentityHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, body?.Parte, body?.Documento, ct);
            return error switch
            {
                "parte_invalida" => Results.Problem(statusCode: 400, title: "Bad Request", detail: "parte inválida (use comprador|vendedor)."),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                _ => Results.Ok(result),
            };
        })
        .WithName("EnsureProcedureInstanceIdentity")
        .Produces<EnsureIdentityResult>(StatusCodes.Status200OK);

        // POST activar el flujo manual de identidad (HU #13284, Feature #13280, Épica #13202) sobre una validación de
        // trámite o de prevalidación standalone que NO esté aprobada y vigente. SOLO Super Admin (policy real por rol del
        // JWT: 401 sin sesión, 403 al resto, incluido AdminCompany).
        // Cross-tenant: NO lee X-Tenant-Id. El Super Admin opera sobre cualquier compañía, así que el handler resuelve la
        // validación por id y escribe/audita con el tenant de LA FILA (la ruta normal filtra por el tenant del caller y
        // daría 404 al Super Admin que mira otra compañía).
        // El token del enlace NO viaja en esta respuesta: el handler lo entrega al puerto IManualCaptureLinkNotifier
        // (A5 lo manda por correo). Responde el estado resultante.
        group.MapPost("/biometric-validations/{id:guid}/activate-manual", async (
            Guid id,
            HttpContext http,
            ActivarIdentidadManualHandler handler,
            CancellationToken ct) =>
        {
            var raw = http.User.FindFirst("sub")?.Value
                ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(raw, out var userId) || userId == Guid.Empty)
                return Results.Problem(statusCode: 401, title: "Unauthorized",
                    detail: "No se pudo identificar al usuario que activa el flujo manual.");

            var (result, error) = await handler.HandleAsync(new ActivarIdentidadManualCommand(id, userId), ct);
            return error switch
            {
                null => Results.Ok(result),
                ActivarIdentidadManualHandler.NoEncontrada => Results.Problem(
                    statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada."),
                ActivarIdentidadManualHandler.AprobadaVigente => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "La identidad está aprobada y vigente: no se puede activar el flujo manual."),
                ActivarIdentidadManualHandler.KyverumYaAprobada => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "Kyverum ya aprobó esta validación: se aplicó la aprobación y no se activa el flujo manual."),
                ActivarIdentidadManualHandler.KyverumNoDisponible => Results.Problem(
                    statusCode: 502, title: error,
                    detail: "No se pudo anular la validación en Kyverum, así que no se activó el flujo manual. Inténtalo de nuevo."),
                ActivarIdentidadManualHandler.ManualYaActivo => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "Esta persona ya tiene un flujo manual abierto: usa esa validación."),
                ActivarIdentidadManualHandler.TramiteInactivo => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "El trámite está anulado o revocado: la validación de identidad se conserva sin cambios."),
                _ => Results.Problem(statusCode: 422, title: error, detail: "No se pudo activar el flujo manual."),
            };
        })
        .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
        .WithName("ActivarIdentidadManual")
        .WithSummary("Activa el flujo manual de identidad (solo Super Admin); cancela Kyverum y envía el enlace por correo")
        .Produces<ActivarIdentidadManualResult>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // POST «Actualizar desde Kyverum» (Bug #15020, FLIT - SOPORTE). SOLO Super Admin (misma policy que activate-manual).
        // Consulta a Kyverum (GET autoritativo) la verificación que canceló la activación del flujo manual y, si ya está aprobada,
        // devuelve la fila a Kyverum y aplica la aprobación (evento → firma, certificado y encadenamiento del FUR). También repara la
        // fila «mezclada» que dejó el aviso tardío (proveedor manual, aprobada sin revisión).
        // Cross-tenant: el tenant sale de la fila. 200 { resultado: aprobada | sin_cambios, kyverumStatus, status, provider };
        // 404; 409 con title = código (sin_verificacion_kyverum | captura_manual_en_revision | aprobada_manual | tramite_inactivo |
        // no_aplica); 502 kyverum_no_disponible.
        group.MapPost("/biometric-validations/{id:guid}/sync-kyverum", async (
            Guid id,
            HttpContext http,
            RecuperarAprobacionKyverumHandler handler,
            CancellationToken ct) =>
        {
            var raw = http.User.FindFirst("sub")?.Value
                ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(raw, out var userId) || userId == Guid.Empty)
                return Results.Problem(statusCode: 401, title: "Unauthorized",
                    detail: "No se pudo identificar al usuario que actualiza desde Kyverum.");

            var (result, error) = await handler.HandleAsync(new RecuperarAprobacionKyverumCommand(id, userId), ct);
            return error switch
            {
                null => Results.Ok(new
                {
                    resultado = result!.Resultado,
                    kyverumStatus = result.KyverumStatus,
                    status = result.Status,
                    provider = result.Provider,
                }),
                RecuperarAprobacionKyverumHandler.NoEncontrada => Results.Problem(
                    statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada."),
                RecuperarAprobacionKyverumHandler.SinVerificacionKyverum => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "Esta validación no tiene una verificación de Kyverum que consultar."),
                RecuperarAprobacionKyverumHandler.CapturaManualEnRevision => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "La persona ya envió la captura manual: se resuelve en Validaciones manuales."),
                RecuperarAprobacionKyverumHandler.AprobadaManual => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "La validación ya fue aprobada por revisión manual: no se cambia."),
                RecuperarAprobacionKyverumHandler.TramiteInactivo => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "El trámite está anulado o revocado: la validación de identidad se conserva sin cambios."),
                RecuperarAprobacionKyverumHandler.KyverumNoDisponible => Results.Problem(
                    statusCode: 502, title: error,
                    detail: "Kyverum no respondió. Inténtalo de nuevo en unos minutos."),
                _ => Results.Problem(
                    statusCode: 409, title: RecuperarAprobacionKyverumHandler.NoAplica,
                    detail: "Esta validación no admite actualizarse desde Kyverum."),
            };
        })
        .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
        .WithName("SincronizarKyverumValidacion")
        .WithSummary("Recupera la aprobación de Kyverum de una validación que pasó al flujo manual (solo Super Admin)")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict)
        .Produces(StatusCodes.Status502BadGateway);

        // POST regenerar el enlace de captura manual (HU #13287, Feature #13280, Épica #13202). SOLO Super Admin (misma policy
        // que activate-manual). Emite un token nuevo de 30 días (solo su hash en BD) que REEMPLAZA al anterior: el viejo deja de
        // encontrarse por hash (el público recibe 404, igual que ante un enlace inválido). Cross-tenant: el tenant sale de la
        // fila, no de X-Tenant-Id. El token NO viaja en la respuesta: se entrega por correo; `emailEnviado` avisa si no salió.
        group.MapPost("/biometric-validations/{id:guid}/regenerate-manual-link", async (
            Guid id,
            HttpContext http,
            RegenerarEnlaceManualHandler handler,
            CancellationToken ct) =>
        {
            var raw = http.User.FindFirst("sub")?.Value
                ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(raw, out var userId) || userId == Guid.Empty)
                return Results.Problem(statusCode: 401, title: "Unauthorized",
                    detail: "No se pudo identificar al usuario que regenera el enlace.");

            var (result, error) = await handler.HandleAsync(new RegenerarEnlaceManualCommand(id, userId), ct);
            return error switch
            {
                null => Results.Ok(result),
                RegenerarEnlaceManualHandler.NoEncontrada => Results.Problem(
                    statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada."),
                RegenerarEnlaceManualHandler.FlujoManualNoActivo => Results.Problem(
                    statusCode: 409, title: error,
                    detail: "La validación no está en flujo manual activo: no hay enlace que regenerar."),
                _ => Results.Problem(statusCode: 422, title: error, detail: "No se pudo regenerar el enlace."),
            };
        })
        .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
        .WithName("RegenerarEnlaceManual")
        .WithSummary("Regenera el enlace de captura manual (solo Super Admin); invalida el anterior y lo envía por correo")
        .Produces<RegenerarEnlaceManualResult>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // POST copiar el enlace de captura manual vigente (HU #14305, Feature #14304, Épica #14271). SOLO Super Admin (misma
        // policy que regenerate-manual-link). Devuelve el enlace completo SIN regenerarlo: token y hash no cambian y no hay correo.
        // Cross-tenant: el tenant sale de la fila. La respuesta lleva el token en la URL, así que va con Cache-Control: no-store.
        // 409 con `code`: enlace_vencido | enlace_no_disponible | flujo_manual_no_activo (en los dos primeros se regenera).
        group.MapPost("/biometric-validations/{id:guid}/manual-link/copy", async (
            Guid id,
            HttpContext http,
            CopiarEnlaceManualHandler handler,
            CancellationToken ct) =>
        {
            var raw = http.User.FindFirst("sub")?.Value
                ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(raw, out var userId) || userId == Guid.Empty)
                return Results.Problem(statusCode: 401, title: "Unauthorized",
                    detail: "No se pudo identificar al usuario que copia el enlace.");

            http.Response.Headers.CacheControl = "no-store";
            var (result, error) = await handler.HandleAsync(new CopiarEnlaceManualCommand(id, userId), ct);
            return error switch
            {
                null => Results.Ok(new { url = result!.Url, expiresAt = result.ExpiresAt }),
                CopiarEnlaceManualHandler.NoEncontrada => Results.Json(
                    new { code = error, message = "Validación de identidad no encontrada." },
                    statusCode: StatusCodes.Status404NotFound),
                CopiarEnlaceManualHandler.EnlaceVencido => Results.Json(
                    new { code = error, message = "El enlace de captura venció: regenera uno nuevo." },
                    statusCode: StatusCodes.Status409Conflict),
                CopiarEnlaceManualHandler.EnlaceNoDisponible => Results.Json(
                    new { code = error, message = "El enlace ya no está disponible para copiar: regenera uno nuevo si hace falta." },
                    statusCode: StatusCodes.Status409Conflict),
                _ => Results.Json(
                    new { code = CopiarEnlaceManualHandler.FlujoManualNoActivo, message = "La validación no está esperando una captura manual." },
                    statusCode: StatusCodes.Status409Conflict),
            };
        })
        .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
        .WithName("CopiarEnlaceManual")
        .WithSummary("Devuelve el enlace de captura manual vigente (solo Super Admin) sin regenerarlo ni enviar correo")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // POST vencer una identidad aprobada y vigente (HU #13824, Feature #13820, Épica #13817). SOLO Super Admin: policy real
        // por rol del JWT (401 sin sesión, 403 a cualquier otro rol, incluido AdminCompany) + permiso propio
        // `identidad.validaciones.vencer` (concedido solo a SuperAdmin). Sirve a validaciones de trámite y a prevalidaciones
        // standalone. Cross-tenant: NO lee X-Tenant-Id; el tenant sale de la fila. Termina la vigencia ahora, abre una validación
        // nueva en el trámite en borrador más reciente que usaba la identidad y devuelve el enlace para copiar.
        group.MapPost("/biometric-validations/{id:guid}/vencer", async (
            Guid id,
            HttpContext http,
            VencerIdentidadHandler handler,
            CancellationToken ct) =>
        {
            var raw = http.User.FindFirst("sub")?.Value
                ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(raw, out var userId) || userId == Guid.Empty)
                return Results.Problem(statusCode: 401, title: "Unauthorized",
                    detail: "No se pudo identificar al usuario que vence la identidad.");

            var (result, error) = await handler.HandleAsync(new VencerIdentidadCommand(id, userId), ct);
            return error switch
            {
                null => Results.Ok(result),
                VencerIdentidadHandler.NoEncontrada => Results.Problem(
                    statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada."),
                VencerIdentidadHandler.NoAprobadaVigente => Results.Problem(
                    statusCode: 409, title: error, detail: VencerIdentidadHandler.MensajeNoAprobadaVigente),
                VencerIdentidadHandler.FueraDeAlcance => Results.Problem(
                    statusCode: 422, title: error,
                    detail: "La identidad de un mandatario no se vence desde este módulo."),
                _ => Results.Problem(statusCode: 422, title: error, detail: "No se pudo vencer la identidad."),
            };
        })
        .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
        .RequirePermission(IdentidadAdminAuthorization.VencerSlug)
        .WithName("VencerIdentidad")
        .WithSummary("Vence una identidad aprobada y vigente (solo Super Admin); abre una validación nueva en el borrador más reciente")
        .Produces<VencerIdentidadResult>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict)
        .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    /// <summary>Respuesta HTTP común de las dos rutas de reconciliación con Kyverum (wizard y por validationId).</summary>
    private static IResult ReconcileResponse(ReconciliarIdentidadResult? result, string? error) => error switch
    {
        "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Validación de identidad no encontrada."),
        "no_kyverum" => Results.Problem(statusCode: 409, title: "Conflict", detail: "La validación no es del proveedor Kyverum."),
        "limite_rondas_alcanzado" => Results.Problem(statusCode: 409, title: "Conflict", detail: "La persona ya usó todas las rondas de validación permitidas."),
        "proveedor_error" => Results.Problem(statusCode: 502, title: "Bad Gateway", detail: "El proveedor rechazó la consulta de estado."),
        "proveedor_no_disponible" => Results.Problem(statusCode: 503, title: "Service Unavailable", detail: "El proveedor de validación de identidad no está disponible. Reintenta más tarde."),
        "persist_error" => Results.Problem(statusCode: 500, title: "Internal Server Error", detail: "No se pudo guardar el resultado de la validación. Revisa la bitácora (Historial técnico)."),
        _ => Results.Ok(result),
    };

    /// <summary>
    /// HU #12706 — alcance de las LECTURAS transversales de identidad (listado plano, por persona y
    /// atascadas).
    /// <list type="bullet">
    ///   <item>Con compañía (<c>X-Tenant-Id</c>): esa compañía y nada más. Para un usuario de compañía el
    ///   <see cref="Middleware.TenantEnforcementMiddleware"/> ya sobrescribió el header con la del JWT,
    ///   así que la compañía B que mande el Administrador de A nunca llega aquí.</item>
    ///   <item>Sin compañía: <c>TenantScope.All</c> SOLO si el middleware marcó la petición como
    ///   SuperAdmin y dejó ese alcance en <see cref="HttpContext.Items"/>. La ausencia del header por sí
    ///   sola nunca vale «todas»: cualquier otro caso devuelve <c>null</c> ⇒ 400, igual que antes.</item>
    /// </list>
    /// La cabeza de red NO amplía su alcance aquí: su red se consulta por <c>/network</c> (HU #12708).
    /// </summary>
    private static TenantScope? ResolveReadScope(HttpContext http, Guid? headerTenantId)
    {
        if (headerTenantId is { } tenantId && tenantId != Guid.Empty)
            return TenantScope.Single(tenantId);

        var (itemsTenant, isSuperAdmin) = RequestTenantResolver.FromItems(http);
        return isSuperAdmin
            && itemsTenant is null
            && RequestTenantResolver.ScopeFromItems(http) is { IsAll: true } all
                ? all
                : null;
    }

    private static async Task<IResult> ReenviarMandatarioAsync(
        ReenviarPrevalidacionHandler handler,
        ResendMandateSignerIdentityHandler mandatarios,
        Guid tenantId,
        Guid signerId,
        CancellationToken ct)
    {
        var envio = await mandatarios.HandleEnCompaniaAsync(signerId, tenantId, ct);
        var conflicto = envio.Outcome switch
        {
            ResendMandateSignerIdentityOutcome.IdentidadYaAprobada =>
                "La identidad del mandatario ya fue aprobada; su vigencia la define el rango del mandatario.",
            ResendMandateSignerIdentityOutcome.NoRequiereValidacion => "Este mandatario no requiere validación de identidad.",
            ResendMandateSignerIdentityOutcome.CorreoRequerido => "El mandatario no tiene correo o documento registrado.",
            ResendMandateSignerIdentityOutcome.NotFound => "Reenvía esta validación desde la ficha del mandatario.",
            _ => null,
        };
        if (conflicto is not null)
            return Results.Problem(statusCode: 409, title: "Conflict", detail: conflicto);

        var queued = envio.Outcome == ResendMandateSignerIdentityOutcome.Queued;
        var resultado = envio.ValidationId is { } nueva
            ? await handler.ResultadoDeAsync(tenantId, nueva, queued, ct)
            : null;
        return resultado is null
            ? Results.Problem(statusCode: 502, title: "Bad Gateway", detail: "No se pudo reenviar la validación del mandatario.")
            : queued ? Results.Accepted($"/api/v1/tramites/biometric-validations/{envio.ValidationId}", resultado) : Results.Ok(resultado);
    }
}

/// <summary>Cuerpo de la simulación de biométrica. <c>parte</c> opcional (vacío → comprador).</summary>
/// <remarks>
/// ADR-0053 (Múltiple Propietario) — <c>Documento</c> es opcional/aditivo: identifica a CUÁL de los
/// 1..4 actores del rol se refiere la simulación (el documento del sujeto de identidad, ya conocido por
/// el cliente porque lo capturó/consultó en esa pestaña del formulario). Con un solo actor en el rol es
/// irrelevante y se ignora — no está documentado en el contrato OpenAPI (mock-only, endpoint de
/// desarrollo/QA, igual que antes de este ADR).
/// </remarks>
internal sealed record SimularBiometriaRequest(string? Parte, string? Documento = null);

/// <summary>Cuerpo de "asegurar identidad" (HU #10350). <c>parte</c> = comprador|vendedor.</summary>
/// <remarks>
/// ADR-0053 (Múltiple Propietario) — <c>Documento</c> es opcional/aditivo: identifica a CUÁL de los
/// 1..4 actores del rol (<c>parte</c>) se refiere el aseguramiento de identidad. Con un solo actor en
/// el rol (caso mayoritario, contrato anterior) se ignora y el comportamiento es idéntico.
/// </remarks>
internal sealed record EnsureIdentityRequest(string? Parte, string? Documento = null);

using Flit.Api.Authorization;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Expediente consolidado (matrícula inicial y traspaso): fusiona FUR + adjuntos del trámite
/// en un PDF único (en traspaso incluye el contrato de compraventa).
/// </summary>
internal static class ConsolidadoEndpoints
{
    internal static IEndpointRouteBuilder MapTramitesConsolidadoEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/tramites");

        group.MapPost("/instances/{id:guid}/consolidado", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            // Bug #11139 — NULLABLE a propósito. Un `bool` de query sin `?` y sin valor por defecto es
            // OBLIGATORIO para Minimal APIs: omitirlo devuelve 400 antes siquiera de entrar al handler.
            // El asistente lo omite en su camino normal (solo manda ?force=true cuando regenera), así
            // que el expediente consolidado fallaba justo en el último paso del trámite. Se corrige en
            // el servidor y no en el cliente porque el defecto está en el contrato: omitir un flag
            // opcional debe dar el comportamiento normal, no un 400. Misma forma que el resto de la API.
            [FromQuery] bool? force,
            HttpContext http,
            // HU #12798 (AC4) — si la reconstrucción falla y hay consolidado anterior, se entrega ese con
            // el aviso en avisosCascada (y el fallo queda en la bitácora) en vez de un error sin documento.
            GenerarConsolidadoConRespaldoHandler handler,
            GeneracionDocumentalGestorGuard estadoGuard,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            // HU #11051 — con el trámite aprobado o anulado el expediente es definitivo: el gestor no lo
            // regenera. El OT sí sigue regenerándolo tras aprobar, por su propia ruta (AdminOtEndpoints),
            // que NO pasa por este gate.
            var estadoError = await estadoGuard.CheckAsync(id, tenantId.Value, ct);
            if (estadoError is not null)
                return GeneracionEstadoProblem.From(estadoError);

            // HU #11017 - el usuario habilita la generacion en cascada de la impronta (el proveedor la exige).
            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ResolveUserId(http.User), force ?? false, ct);
            // Éxito SOLO cuando no hay error. El comodín anterior (`_ => Created`) trataba cualquier
            // código NO MAPEADO como éxito y devolvía 201 con cuerpo nulo: el gestor veía la
            // operación "correcta", sin consolidado y sin motivo (p. ej. `organismo_requerido`).
            return error is null
                ? Results.Created($"/api/v1/tramites/instances/{id}/attachments", result)
                : ProblemFor(error);
        }).WithName("GenerarProcedureInstanceConsolidado");

        // HU #12785 — ruta ÚNICA de entrega (gestor y SuperAdmin con X-Tenant-Id): devuelve los metadatos
        // del consolidado vigente y lo reconstruye SOLO si la bandera está abajo (fuera de estado final).
        // En estado final: excepciones (migrado, maestro Quipux radicado, Source=user) y, si el PDF está
        // obsoleto frente al último cambio relevante, regeneración JIT vía EntregarConsolidadoHandler (HU #14494);
        // el query `force` no aplica aquí (siempre false). El binario se baja por preview-url con `document.attachmentId`.
        // Sin GeneracionDocumentalGestorGuard a propósito: el gestor no dispara generación documental por esta vía.
        // Épica #12760 (security M1): un GET no puede forzar escrituras ⇒ `force=true` responde 400
        // (queda para el POST de generación). Bug #14912 (antes HU #12787: 403 maestro_solo_ot): el maestro lo
        // piden también Admin Company/Radicador, siempre en soloLectura (sin maestro ⇒ 404); el SuperAdmin conserva
        // la entrega con regeneración. NO reutilizar este handler desde rutas /network (ver
        // ConsolidadoEntregaArchitectureTests): regenera, y la red es de lectura.
        group.MapGet("/instances/{id:guid}/consolidado/entrega", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            // `consolidado` (default) | `consolidado_maestro`.
            [FromQuery] string? tipo,
            // Nullable a propósito (Bug #11139): omitirlo = comportamiento normal.
            [FromQuery] bool? force,
            [FromQuery] bool? soloLectura,
            HttpContext http,
            EntregarConsolidadoHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");
            if (!TryParseTipo(tipo, ConsolidadoEntregaTipo.Wizard, out var tipoEntrega))
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "tipo debe ser 'consolidado' o 'consolidado_maestro'.");
            if (force == true)
                return ForceNoPermitidoEnGet();
            // Bug #14912 — el maestro lo descargan también Admin Company/Radicador, pero NUNCA lo generan:
            // para quien no es SuperAdmin se fuerza soloLectura (sin regeneración JIT ni escrituras).
            var lecturaForzada = tipoEntrega == ConsolidadoEntregaTipo.Maestro
                && !RequestTenantResolver.IsSuperAdmin(http.User);

            var (result, error) = await handler.HandleAsync(
                new EntregarConsolidadoRequest(
                    id, tenantId.Value, tipoEntrega, ResolveUserId(http.User), Force: false, lecturaForzada || (soloLectura ?? false), NoRegenerar: lecturaForzada),
                ct);
            return error switch
            {
                null => Results.Ok(result),
                EntregarConsolidadoHandler.ConsolidadoNoGenerado => Results.Problem(
                    statusCode: 404, title: "Not Found", detail: "El trámite no tiene consolidado generado."),
                _ => ProblemFor(error),
            };
        }).WithName("EntregarProcedureInstanceConsolidado");

        return app;
    }

    /// <summary>Código de error de <c>force=true</c> en las rutas GET de entrega (security M1, Épica #12760).</summary>
    internal const string ForceNoPermitidoEnGetError = "force_no_permitido_en_get";

    /// <summary>Código histórico (HU #12787) del 403 al pedir el maestro; desde el Bug #14912 ya no se emite por esta ruta.</summary>
    internal const string MaestroSoloOt = "maestro_solo_ot";

    /// <summary>
    /// 400 de <c>force=true</c> en un GET de entrega: un GET no fuerza escrituras en storage. La
    /// reconstrucción forzada queda reservada a los POST de generación.
    /// </summary>
    internal static IResult ForceNoPermitidoEnGet() =>
        Results.Problem(
            statusCode: 400,
            title: "Bad Request",
            detail: "force no se admite en GET: para reconstruir el consolidado use el POST de generación.",
            extensions: new Dictionary<string, object?> { ["error"] = ForceNoPermitidoEnGetError });

    /// <summary>Parseo del query <c>tipo</c> de la ruta de entrega (HU #12785); null/vacío ⇒ <paramref name="porDefecto"/>.</summary>
    internal static bool TryParseTipo(string? tipo, ConsolidadoEntregaTipo porDefecto, out ConsolidadoEntregaTipo resultado)
    {
        resultado = porDefecto;
        if (string.IsNullOrWhiteSpace(tipo))
            return true;
        if (string.Equals(tipo, "consolidado", StringComparison.OrdinalIgnoreCase))
        {
            resultado = ConsolidadoEntregaTipo.Wizard;
            return true;
        }

        if (string.Equals(tipo, "consolidado_maestro", StringComparison.OrdinalIgnoreCase))
        {
            resultado = ConsolidadoEntregaTipo.Maestro;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Traducción de los códigos de error de los generadores de consolidado a ProblemDetails. La
    /// comparten el POST de generación y el GET de entrega (HU #12785) para que un mismo fallo se
    /// explique igual por las dos rutas. Los textos viven en <see cref="ConsolidadoErrorTextos"/>
    /// (HU #13375), compartidos con el lote de descarga masiva; el contrato HTTP no cambia.
    /// </summary>
    internal static IResult ProblemFor(string error)
    {
        var problema = ConsolidadoErrorTextos.Problema(error);
        return Results.Problem(statusCode: problema.StatusCode, title: problema.Title, detail: problema.Detail);
    }

    /// <summary>Usuario autenticado (claim <c>sub</c>), para la generación en cascada de la impronta.</summary>
    private static Guid? ResolveUserId(System.Security.Claims.ClaimsPrincipal user)
    {
        var raw = user.FindFirst("sub")?.Value
            ?? user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}

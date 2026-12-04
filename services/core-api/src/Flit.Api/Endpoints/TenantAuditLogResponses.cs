using Flit.Admin.Application.Companies.CreateCompany;
using Flit.Admin.Application.Companies.TransitOffices.GetTenantAuditLog;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Api.Endpoints;

/// <summary>
/// Ejecución común del historial de auditoría de un tenant (HU #14004) para las rutas de
/// compañía y de hijas de cabeza de red: 200 con la página o 422 si los filtros son inválidos.
/// </summary>
internal static class TenantAuditLogResponses
{
    internal sealed record ValidationErrorResponse(IReadOnlyList<CompanyValidationError> Errors);

    internal static async Task<IResult> ExecuteAsync(
        GetTenantAuditLogHandler handler,
        GetTenantAuditLogQuery query,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await handler.HandleAsync(query, cancellationToken).ConfigureAwait(false);
            return Results.Ok(result);
        }
        catch (InvalidAuditLogFilterException ex)
        {
            return Results.Json(
                new ValidationErrorResponse(ex.Errors),
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    }

    /// <summary>
    /// Feature B (Oleada 2) — PDF del historial: MISMO handler y MISMOS filtros de servidor que la pantalla (el alcance ya lo
    /// resolvió la ruta que llama), todas las páginas (tope 5 000 → H-1), del más antiguo al más reciente. Filtros inválidos →
    /// el MISMO 422 de la pantalla.
    /// </summary>
    internal static Task<IResult> PdfAsync(
        GetTenantAuditLogHandler handler,
        GetTenantAuditLogQuery filtros,
        IProcedureInstanceRepository nombres,
        ITrackingDocumentoPdfGenerator generator,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        const int Tamano = GetTenantAuditLogHandler.MaxPageSize;
        return TrackingDocumentoPdfEndpoints.LeerYArmarAsync(generator, async () =>
        {
            List<AuditLogEntryResponse>? todos;
            try
            {
                todos = await TrackingDocumentoPdfEndpoints.LeerTodoAsync<AuditLogEntryResponse>(async n =>
                {
                    var r = await handler.HandleAsync(Pagina(filtros, n, Tamano), cancellationToken).ConfigureAwait(false);
                    return (r.Data, r.TotalCount);
                }, Tamano).ConfigureAwait(false);
            }
            catch (InvalidAuditLogFilterException ex)
            {
                return (null, Results.Json(new ValidationErrorResponse(ex.Errors), statusCode: StatusCodes.Status422UnprocessableEntity));
            }

            if (todos is null)
                return (null, TrackingDocumentoPdfEndpoints.Fallo(TrackingDocumentoPdfEndpoints.Mensajes.CompaniaFallo));
            todos.Reverse(); // la pantalla ordena ChangedAt DESC, Id DESC
            var operadores = await TrackingDocumentoPdfEndpoints.NombresAsync(nombres, todos.Select(t => t.ChangedBy), cancellationToken)
                .ConfigureAwait(false);
            var companias = await nombres.GetTenantNamesAsync([filtros.TenantId], cancellationToken).ConfigureAwait(false);
            return (AuditoriaCompaniaPdfMapper.Mapear(
                companias.TryGetValue(filtros.TenantId, out var compania) ? compania : null, todos, operadores, Filtros(filtros)), null);
        }, AuditoriaCompaniaPdfMapper.NombreArchivo(filtros.TenantId), TrackingDocumentoPdfEndpoints.Mensajes.CompaniaFallo,
            "historial de la compañía", logger, cancellationToken);
    }

    private static GetTenantAuditLogQuery Pagina(GetTenantAuditLogQuery f, int pagina, int tamano) => new()
    {
        TenantId = f.TenantId,
        Page = pagina,
        PageSize = tamano,
        FechaDesde = f.FechaDesde,
        FechaHasta = f.FechaHasta,
        Campo = f.Campo,
        ValorAnterior = f.ValorAnterior,
        Operador = f.Operador,
        CampoClaves = f.CampoClaves,
        ValorAnteriorAlternativas = f.ValorAnteriorAlternativas,
    };

    /// <summary>Filtros activos en la ficha: fechas y lo que escribió quien consulta (saneado y enmascarado); los derivados, no.</summary>
    private static List<CampoFicha> Filtros(GetTenantAuditLogQuery f)
    {
        var ficha = new List<CampoFicha>();
        if (f.FechaDesde is { } d)
            ficha.Add(new CampoFicha("Desde", HistorialesPdfMapper.Dia(d)));
        if (f.FechaHasta is { } h)
            ficha.Add(new CampoFicha("Hasta", HistorialesPdfMapper.Dia(h)));
        TrackingDocumentoTexto.Campo(ficha, "Campo contiene", TrackingDocumentoTexto.LibreDeTercero(f.Campo, "servicio externo"));
        TrackingDocumentoTexto.Campo(ficha, "Valor anterior contiene", TrackingDocumentoTexto.LibreDeTercero(f.ValorAnterior, "servicio externo"));
        TrackingDocumentoTexto.Campo(ficha, "Operador contiene", TrackingDocumentoTexto.LibreDeTercero(f.Operador, "servicio externo"));
        return ficha;
    }
}

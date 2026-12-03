using Flit.Api.Authorization;
using Flit.Api.Endpoints.Tramites;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Modules.Quipux.Application.UseCases.ConsultarTrazabilidad;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.RuntConfirmation;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// Feature B (Oleada 1) — «Descargar PDF» del tracking en LOG QX, Confirmación RUNT e historial por placa. Cada ruta es la de su
/// pantalla + <c>/pdf</c>, hereda EXACTAMENTE su permiso y su alcance (sin slugs nuevos, sin política OT) y lee con el MISMO
/// handler que la pantalla. Nunca se entrega un PDF parcial: si se supera el tope o falla la lectura o el armado → H-1 (500).
/// </summary>
internal static partial class TrackingDocumentoPdfEndpoints
{
    /// <summary>Tope duro de filas/hitos por PDF (contrato de la Feature B).</summary>
    internal const int TopeFilas = 5000;

    /// <summary>Textos exactos del contrato (ProblemDetails <c>detail</c>).</summary>
    internal static class Mensajes
    {
        public const string LogQxFallo = "No se pudo generar el PDF del LOG QX: fallo al armar el archivo.";
        public const string LogQxFuera = "No puedes descargar el LOG QX de esta radicación: está fuera de tu alcance.";
        public const string RuntFallo = "No se pudo generar el PDF del intento de confirmación RUNT: fallo al armar el archivo.";
        public const string RuntFuera = "No puedes descargar este intento de confirmación RUNT: está fuera de tu alcance.";
        public const string PlacaFallo = "No se pudo generar el PDF del historial de la placa: fallo al armar el archivo.";
        public const string PlacaFuera = "No puedes descargar el historial de esta placa: está fuera de tu alcance.";

        /// <summary>El mismo 400 de la pantalla cuando falta la placa.</summary>
        public const string PlacaRequerida = "Indique la placa cuyo historial quiere consultar (parámetro 'placa').";
    }

    internal static IEndpointRouteBuilder MapTrackingDocumentoPdfEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/v1/admin/log-qx/{submissionId:guid}/pdf", LogQxAsync)
            .RequirePermission("logqx.read")
            .WithTags("Admin · LOG QX")
            .WithName("AdminLogQxPdf")
            .WithSummary("PDF de la trazabilidad (hitos) de una radicación Quipux")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status500InternalServerError);

        app.MapGet("/api/v1/admin/runt-confirmation/attempts/{id:guid}/pdf", RuntAsync)
            .RequirePermission(AdminRuntConfirmationEndpoints.HistoryReadPermission)
            .WithTags("Admin · Plataforma · Confirmación RUNT")
            .WithName("AdminRuntConfirmationAttemptPdf")
            .WithSummary("PDF del detalle de un intento de confirmación (sin la respuesta cruda)")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status500InternalServerError);

        app.MapGet("/api/v1/tramites/instances/plate-history/pdf", PlacaAsync)
            .RequirePermission("historial-placa.read")
            .WithName("ListProcedureInstancesPlateHistoryPdf")
            .WithSummary("PDF del historial de trámites de una placa, del más antiguo al más reciente")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status500InternalServerError);

        return app;
    }

    private static async Task<IResult> LogQxAsync(
        Guid submissionId,
        [FromServices] ConsultarHitosQuipuxHandler handler,
        [FromServices] ITrackingDocumentoPdfGenerator generator,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("TrackingDocumentoPdf");
        ConsultarHitosQuipuxResult? hitos;
        try
        {
            hitos = await handler.HandleAsync(submissionId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFallo(logger, "LOG QX", ex.GetType().Name);
            return Fallo(Mensajes.LogQxFallo);
        }

        if (hitos is null)
            return Fuera(Mensajes.LogQxFuera, StatusCodes.Status404NotFound);
        if (hitos.Hitos.Count > TopeFilas)
            return Fallo(Mensajes.LogQxFallo);

        return Archivo(generator, () => LogQxPdfMapper.Mapear(hitos), LogQxPdfMapper.NombreArchivo(hitos.Radicacion), Mensajes.LogQxFallo, "LOG QX", logger);
    }

    private static async Task<IResult> RuntAsync(
        Guid id,
        [FromServices] GetRuntConfirmationAttemptHandler handler,
        [FromServices] ITrackingDocumentoPdfGenerator generator,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("TrackingDocumentoPdf");
        RuntConfirmationAttemptDetail? detalle;
        try
        {
            detalle = await handler.HandleAsync(id, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFallo(logger, "Confirmación RUNT", ex.GetType().Name);
            return Fallo(Mensajes.RuntFallo);
        }

        return detalle is null
            ? Fuera(Mensajes.RuntFuera, StatusCodes.Status404NotFound)
            : Archivo(generator, () => RuntConfirmationPdfMapper.Mapear(detalle), RuntConfirmationPdfMapper.NombreArchivo(detalle), Mensajes.RuntFallo, "Confirmación RUNT", logger);
    }

    /// <summary>
    /// Mismo alcance que <c>GET /instances/plate-history</c>: <see cref="PlateHistoryScope"/> (Super Admin = todas las compañías;
    /// el resto, solo la suya; sin compañía → 403) y las familias legibles del gate. Lee TODAS las páginas del mismo handler en orden
    /// ascendente; si el universo supera <see cref="TopeFilas"/> → H-1.
    /// </summary>
    private static async Task<IResult> PlacaAsync(
        HttpContext http,
        [FromServices] ListProcedureInstancesFilteredHandler handler,
        [FromServices] IProcedureFamilyPermissionGate familyGate,
        [FromServices] ITrackingDocumentoPdfGenerator generator,
        [FromServices] ILoggerFactory loggerFactory,
        [FromQuery] string? placa,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("TrackingDocumentoPdf");
        var (contextTenantId, isSuperAdmin) = RequestTenantResolver.FromItems(http);
        var alcance = PlateHistoryScope.Resolve(contextTenantId, isSuperAdmin);
        if (!alcance.Allowed)
            return Fuera(Mensajes.PlacaFuera, alcance.StatusCode);

        var placaNormalizada = PlacaNormalizer.NormalizeOrNull(placa);
        if (placaNormalizada is null)
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad Request", detail: Mensajes.PlacaRequerida);

        var tramites = new List<InstanceSummaryDto>();
        try
        {
            var request = PlateHistoryScope.BuildRequest(alcance, placaNormalizada, 0, ListProcedureInstancesHandler.MaxItems) with
            {
                AllowedFamilies = familyGate.ReadableFamilyCodes(),
                SortDescending = false,
            };
            while (true)
            {
                var (items, total) = await handler.HandleAsync(request with { Skip = tramites.Count }, ct).ConfigureAwait(false);
                if (total > TopeFilas || tramites.Count + items.Count > TopeFilas)
                    return Fallo(Mensajes.PlacaFallo);
                tramites.AddRange(items);
                // Página corta = última (DRE): no depende de que el total siga igual si alguien borra un trámite mientras se lee.
                if (items.Count < request.Take || tramites.Count >= total)
                    break;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFallo(logger, "historial por placa", ex.GetType().Name);
            return Fallo(Mensajes.PlacaFallo);
        }

        return Archivo(generator, () => PlateHistoryPdfMapper.Mapear(placaNormalizada, tramites, alcance.IsGlobal),
            PlateHistoryPdfMapper.NombreArchivo(placaNormalizada), Mensajes.PlacaFallo, "historial por placa", logger);
    }

    private static IResult Archivo(
        ITrackingDocumentoPdfGenerator generator, Func<TrackingDocumento> armar, string nombre, string fallo, string pdf, ILogger logger)
    {
        byte[] bytes;
        try
        {
            bytes = generator.Generate(armar(), DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            // Sin datos en el log: pueden traer nombres y documentos.
            LogFallo(logger, pdf, ex.GetType().Name);
            return Fallo(fallo);
        }

        return Results.File(bytes, "application/pdf", $"{NombreSeguro(nombre)}.pdf");
    }

    /// <summary>Solo letras ASCII, dígitos, «.», «_» y «-»; lo demás pasa a «-».</summary>
    internal static string NombreSeguro(string nombre)
    {
        var limpio = NoPermitido().Replace(nombre ?? "", "-").Trim('-', '.');
        return limpio.Length == 0 ? "tracking" : limpio;
    }

    private static IResult Fallo(string detalle) =>
        Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Internal Server Error", detail: detalle);

    private static IResult Fuera(string detalle, int status) =>
        Results.Problem(statusCode: status, title: status == StatusCodes.Status403Forbidden ? "Forbidden" : "Not Found", detail: detalle);

    [System.Text.RegularExpressions.GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial System.Text.RegularExpressions.Regex NoPermitido();

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF de {Pdf} ({Tipo}).")]
    private static partial void LogFallo(ILogger logger, string pdf, string tipo);
}

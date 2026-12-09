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

        // Oleada 2 (auditorías y versiones). H-2 = 404 cuando el recurso no existe; los 400/403/422 propios de cada pantalla
        // (organismo requerido, OUT_OF_SCOPE, filtros inválidos) se devuelven con el MISMO cuerpo que la pantalla.
        public const string UsuarioFallo = "No se pudo generar el PDF de la auditoría del usuario: fallo al armar el archivo.";
        public const string CompaniaFallo = "No se pudo generar el PDF del historial de la compañía: fallo al armar el archivo.";
        public const string PermisosFallo = "No se pudo generar el PDF de la auditoría de permisos: fallo al armar el archivo.";
        public const string TarifaFallo = "No se pudo generar el PDF del historial de la tarifa: fallo al armar el archivo.";
        public const string TarifaFuera = "No puedes descargar el historial de esta tarifa: está fuera de tu alcance.";
        public const string ContenidoFallo = "No se pudo generar el PDF de las publicaciones del contenido: fallo al armar el archivo.";
        public const string FormatoFallo = "No se pudo generar el PDF de las versiones del formato de mandato: fallo al armar el archivo.";
        public const string FormatoFuera = "No puedes descargar las versiones de este formato de mandato: está fuera de tu alcance.";
        public const string CajaFallo = "No se pudo generar el PDF del historial del tiempo para anular: fallo al armar el archivo.";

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

        List<InstanceSummaryDto>? tramites;
        try
        {
            var request = PlateHistoryScope.BuildRequest(alcance, placaNormalizada, 0, ListProcedureInstancesHandler.MaxItems) with
            {
                AllowedFamilies = familyGate.ReadableFamilyCodes(),
                SortDescending = false,
            };
            // REX: la MISMA lectura completa de la oleada 2 (exige que lo leído cuadre con el total y, si cambió entre páginas, relee);
            // antes una página corta terminaba la lectura y un borrado entre páginas dejaba un PDF parcial sin aviso.
            tramites = await LeerTodoAsync<InstanceSummaryDto>(async n =>
            {
                var (items, total) = await handler.HandleAsync(request with { Skip = (n - 1) * request.Take }, ct).ConfigureAwait(false);
                return (items, total);
            }, request.Take).ConfigureAwait(false);
            if (tramites is null)
                return Fallo(Mensajes.PlacaFallo);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFallo(logger, "historial por placa", ex.GetType().Name);
            return Fallo(Mensajes.PlacaFallo);
        }

        var leidos = tramites;
        return Archivo(generator, () => PlateHistoryPdfMapper.Mapear(placaNormalizada, leidos, alcance.IsGlobal),
            PlateHistoryPdfMapper.NombreArchivo(DateTimeOffset.UtcNow), Mensajes.PlacaFallo, "historial por placa", logger);
    }

    internal static IResult Archivo(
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

        return new DescargaSegura(Results.File(bytes, "application/pdf", $"{NombreSeguro(nombre)}.pdf"));
    }

    /// <summary>
    /// Cabeceras de descarga segura de los PDF de la Feature B (REX), las mismas que el <c>DescargaSegura</c> de ICT, Impuestos y
    /// Diagnóstico: sin caché y sin adivinar el tipo. El PDF de Trámites de la épica A no pasa por aquí.
    /// </summary>
    internal sealed class DescargaSegura(IResult archivo) : IResult
    {
        public IResult Archivo { get; } = archivo;

        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            var cabeceras = httpContext.Response.Headers;
            cabeceras.CacheControl = "no-store";
            cabeceras.Pragma = "no-cache";
            cabeceras.XContentTypeOptions = "nosniff";
            return Archivo.ExecuteAsync(httpContext);
        }
    }

    /// <summary>La lista cambió mientras se leía página por página (el total no coincide): no se entrega un PDF a medias.</summary>
    internal sealed class ListaCambianteException : Exception
    {
        public ListaCambianteException()
            : base("La lista cambió mientras se leía.")
        {
        }

        public ListaCambianteException(string message)
            : base(message)
        {
        }

        public ListaCambianteException(string message, Exception inner)
            : base(message, inner)
        {
        }
    }

    /// <summary>
    /// Lee TODAS las páginas del MISMO handler de la pantalla (Oleada 2). <c>null</c> si el universo supera <see cref="TopeFilas"/>
    /// (el llamador responde H-1; nunca un PDF parcial). Si el total cambia entre páginas (alguien escribió mientras se leía) se
    /// vuelve a leer desde el principio, hasta 3 veces; después, <see cref="ListaCambianteException"/> (→ H-1).
    /// </summary>
    internal static async Task<List<T>?> LeerTodoAsync<T>(Func<int, Task<(IReadOnlyList<T> Items, long Total)>> pagina, int tamano)
    {
        ArgumentNullException.ThrowIfNull(pagina);
        for (var intento = 0; intento < 3; intento++)
        {
            var (items, total) = await pagina(1).ConfigureAwait(false);
            if (total > TopeFilas)
                return null;
            var todos = new List<T>(items);
            var estable = true;
            for (var n = 2; todos.Count < total && items.Count == tamano; n++)
            {
                (items, var otroTotal) = await pagina(n).ConfigureAwait(false);
                if (otroTotal != total)
                {
                    estable = false;
                    break;
                }

                todos.AddRange(items);
                if (todos.Count > TopeFilas)
                    return null;
            }

            // JULES: una última página corta con el MISMO total (se borró algo entre el conteo y la lectura) también es lista
            // cambiante: sin esto saldría un PDF parcial sin aviso.
            if (estable && todos.Count == total)
                return todos;
        }

        throw new ListaCambianteException();
    }

    /// <summary>Nombres de usuario en lote (una consulta) para los ids YA filtrados por el alcance de la consulta.</summary>
    internal static async Task<IReadOnlyDictionary<Guid, string>> NombresAsync(
        Flit.Tramites.Domain.Repositories.IProcedureInstanceRepository repo, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(repo);
        var unicos = ids.Where(i => i is { } g && g != Guid.Empty).Select(i => i!.Value).Distinct().ToList();
        return unicos.Count == 0
            ? new Dictionary<Guid, string>()
            : await repo.GetUserDisplayNamesAsync(unicos, ct).ConfigureAwait(false);
    }

    /// <summary>Lee, arma y entrega el PDF: cualquier fallo de lectura o de armado → H-1 (500) con <paramref name="fallo"/>.</summary>
    internal static async Task<IResult> LeerYArmarAsync(
        ITrackingDocumentoPdfGenerator generator, Func<Task<(TrackingDocumento? Documento, IResult? Respuesta)>> leer,
        string nombre, string fallo, string pdf, ILogger logger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(leer);
        (TrackingDocumento? Documento, IResult? Respuesta) lectura;
        try
        {
            lectura = await leer().ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFallo(logger, pdf, ex.GetType().Name);
            return Fallo(fallo);
        }

        return lectura.Respuesta ?? Archivo(generator, () => lectura.Documento!, nombre, fallo, pdf, logger);
    }

    /// <summary>Solo letras ASCII, dígitos, «.», «_» y «-»; lo demás pasa a «-».</summary>
    internal static string NombreSeguro(string nombre)
    {
        var limpio = NoPermitido().Replace(nombre ?? "", "-").Trim('-', '.');
        return limpio.Length == 0 ? "tracking" : limpio;
    }

    internal static IResult Fallo(string detalle) =>
        Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Internal Server Error", detail: detalle);

    internal static IResult Fuera(string detalle, int status) =>
        Results.Problem(statusCode: status, title: status == StatusCodes.Status403Forbidden ? "Forbidden" : "Not Found", detail: detalle);

    [System.Text.RegularExpressions.GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial System.Text.RegularExpressions.Regex NoPermitido();

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF de {Pdf} ({Tipo}).")]
    private static partial void LogFallo(ILogger logger, string pdf, string tipo);
}

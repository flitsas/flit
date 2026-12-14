using Flit.Admin.Domain.OtClientProcedures;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Resultado;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Épica #14676 (HU #15003, ADR-0100 §5.5-5.10) — iniciar el análisis, consultar y decidir la revisión del lote y cancelar. Mismo
/// grupo que la recepción: exige <c>tramites.create</c>, el tenant y el usuario salen del token y TODO se filtra por el dueño del
/// lote; un lote ajeno responde 404 (nunca 403) sin confirmar que existe.
/// </summary>
internal static partial class CargaDocumentosLotesEndpoints
{
    private static void MapRevision(RouteGroupBuilder grupo)
    {
        grupo.MapPost("{id:guid}/iniciar", IniciarAsync)
            .WithName("IniciarLoteCargaDocumentos")
            .WithSummary("Pasa el lote a la cola de análisis (idempotente)")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        grupo.MapGet("{id:guid}/revision", RevisionAsync)
            .WithName("GetRevisionLoteCargaDocumentos")
            .WithSummary("Revisión del lote: archivos agrupados por trámite con su marcado, motivo, tipo y opciones")
            .Produces<RevisionLoteCargaDocumentosDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        grupo.MapGet("{id:guid}/archivos/{archivoId:guid}/contenido", AbrirArchivoAsync)
            .WithName("GetContenidoArchivoLoteCargaDocumentos")
            .WithSummary("Abre en línea un archivo del lote mientras se revisa (PDF o imagen, descifrado, sin caché)")
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        grupo.MapPatch("{id:guid}/revision", GuardarDecisionesAsync)
            .WithName("GuardarDecisionesRevisionLoteCargaDocumentos")
            .WithSummary("Guarda decisiones de la revisión: marcar, tipo y trámite (todo o nada)")
            .Produces<DecisionesGuardadasDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        grupo.MapPost("{id:guid}/confirmar", ConfirmarAsync)
            .WithName("ConfirmarLoteCargaDocumentos")
            .WithSummary("Confirma la revisión: el worker adjunta lo marcado por el camino del trámite (idempotente)")
            .Produces<LoteCargaDocumentosDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        grupo.MapPost("{id:guid}/reintentar", ReintentarAsync)
            .WithName("ReintentarLoteCargaDocumentos")
            .WithSummary("Reintenta los archivos que fallaron por una causa técnica en un lote completado_parcial (idempotente)")
            .Produces<LoteCargaDocumentosDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        grupo.MapGet("{id:guid}/resultado", ResultadoAsync)
            .WithName("GetResultadoLoteCargaDocumentos")
            .WithSummary("Resultado del lote terminado: por trámite, por archivo y lo que sigue faltando")
            .Produces<ResultadoLoteCargaDocumentosDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        grupo.MapPost("{id:guid}/cancelar", CancelarAsync)
            .WithName("CancelarLoteCargaDocumentos")
            .WithSummary("Cancela un lote propio no confirmado y programa la limpieza de sus temporales")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> IniciarAsync(
        Guid id,
        HttpContext http,
        IniciarLoteCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();
        if (await GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.Documentos, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;

        var error = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return error is null ? Results.Accepted() : ProblemaDe(error, []);
    }

    private static async Task<IResult> RevisionAsync(
        Guid id,
        HttpContext http,
        ConsultarRevisionLoteCargaDocumentosHandler handler,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();

        var r = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return r.Ok ? Results.Ok(r.Valor) : ProblemaDe(r.Error!, []);
    }

    /// <summary>
    /// Abre un archivo del lote (Épica #14676). El contenido sale descifrado y por streaming (temporal en disco, no memoria) con
    /// encabezados que impiden que un PDF o imagen ejecute nada en el origen de la API: <c>nosniff</c>, <c>no-store</c> y
    /// <c>Content-Security-Policy: sandbox</c>. El nombre viaja saneado y con <c>filename*</c> UTF-8 (RFC 6266). Máximo 2 aperturas
    /// simultáneas por persona y 4 por proceso (429 <c>demasiadas_aperturas</c>); no admite rangos.
    /// </summary>
    private static async Task<IResult> AbrirArchivoAsync(
        Guid id,
        Guid archivoId,
        HttpContext http,
        AbrirArchivoCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();
        if (await GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.Documentos, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;

        return await AbrirArchivoConPrincipalAsync(id, archivoId, http, principal, handler, ct).ConfigureAwait(false);
    }

    /// <summary>«Ver» un archivo del lote con el principal ya resuelto (la comparten la ruta de la compañía y la del OT, HU #15066).</summary>
    internal static async Task<IResult> AbrirArchivoConPrincipalAsync(
        Guid id,
        Guid archivoId,
        HttpContext http,
        CargaDocumentosPrincipal principal,
        AbrirArchivoCargaDocumentosHandler handler,
        CancellationToken ct)
    {
        var r = await handler.HandleAsync(principal, id, archivoId, ct).ConfigureAwait(false);
        if (!r.Ok)
            return ProblemaDe(r.Error!, []);

        var archivo = r.Valor!;
        // Se libera (temporal y cupo) cuando termina la respuesta, pase lo que pase con los encabezados.
        http.Response.RegisterForDisposeAsync(archivo);
        var disposicion = new ContentDispositionHeaderValue("inline");
        disposicion.SetHttpFileName(archivo.NombreArchivo);
        var cabeceras = http.Response.Headers;
        cabeceras.ContentDisposition = disposicion.ToString();
        cabeceras["X-Content-Type-Options"] = "nosniff";
        cabeceras.CacheControl = "no-store, private";
        cabeceras["Content-Security-Policy"] = "sandbox";
        // Sin rangos: cada rango descifraría y auditaría de nuevo; el visor recibe el archivo completo como blob.
        return Results.Stream(archivo.Contenido, archivo.ContentType, enableRangeProcessing: false);
    }

    private static async Task<IResult> GuardarDecisionesAsync(
        Guid id,
        [FromBody] DecisionesRevisionBody? body,
        HttpContext http,
        GuardarDecisionesRevisionCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();
        if (await GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.Documentos, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;

        var decisiones = body?.Decisiones?
            .Select(d => d is null ? null! : new DecisionRevisionEntrada(d.ArchivoId, d.Incluir, d.DocTipo, d.InstanceId, d.Reemplazar))
            .ToList();
        var r = await handler.HandleAsync(principal, id, decisiones, ct).ConfigureAwait(false);
        return r.Ok ? Results.Ok(r.Valor) : ProblemaDe(r.Error!, []);
    }

    private static async Task<IResult> ConfirmarAsync(
        Guid id,
        HttpContext http,
        ConfirmarLoteCargaDocumentosHandler handler,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();

        var r = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        if (r.Ok)
            return Results.Json(r.Valor, statusCode: StatusCodes.Status202Accepted);

        // AC de la HU 3.4: el modo «automática por regla» (previsto, no activado) se rechaza con 400 al confirmar.
        return r.Error!.Codigo == CargaDocumentosErrores.ConfirmacionAutomaticaNoHabilitada
            ? Problema(StatusCodes.Status400BadRequest, r.Error.Codigo, r.Error.Mensaje)
            : ProblemaDe(r.Error, []);
    }

    private static async Task<IResult> ReintentarAsync(
        Guid id,
        [FromBody] ReintentarLoteBody? body,
        HttpContext http,
        ReintentarLoteCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();
        if (await GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.Documentos, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;

        var r = await handler.HandleAsync(principal, id, body?.ArchivoIds, ct).ConfigureAwait(false);
        return r.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status202Accepted) : ProblemaDe(r.Error!, []);
    }

    private static async Task<IResult> ResultadoAsync(
        Guid id,
        HttpContext http,
        ConsultarResultadoLoteCargaDocumentosHandler handler,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();

        var r = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return r.Ok ? Results.Ok(r.Valor) : ProblemaDe(r.Error!, []);
    }

    private static async Task<IResult> CancelarAsync(
        Guid id,
        HttpContext http,
        CancelarLoteCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();
        if (await GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.Documentos, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;

        var r = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return r.Ok ? Results.NoContent() : ProblemaDe(r.Error!, []);
    }
}

/// <summary>Cuerpo OPCIONAL de <c>POST /lotes/{id}/reintentar</c>: sin él (o sin <c>archivoIds</c>) se reintentan todos los reintentables.</summary>
internal sealed record ReintentarLoteBody
{
    public IReadOnlyList<Guid>? ArchivoIds { get; init; }
}

/// <summary>Cuerpo de <c>PATCH /lotes/{id}/revision</c>.</summary>
internal sealed record DecisionesRevisionBody
{
    public IReadOnlyList<DecisionRevisionBody?>? Decisiones { get; init; }
}

/// <summary>Una decisión; un campo ausente no cambia lo que ya había.</summary>
internal sealed record DecisionRevisionBody(Guid ArchivoId, bool? Incluir, string? DocTipo, Guid? InstanceId, bool? Reemplazar);

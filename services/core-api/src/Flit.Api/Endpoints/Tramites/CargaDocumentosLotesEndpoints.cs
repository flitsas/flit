using System.Net;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.Authorization;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100 §5.3-5.6) — recepción del lote de carga masiva de documentos entre trámites:
/// <c>POST /lotes</c> (crea y congela el conjunto), <c>POST /lotes/{id}/archivos</c> (un archivo o el zip de la plantilla),
/// <c>GET /lotes/activo</c> y <c>GET /lotes/{id}</c>. El análisis (<c>/iniciar</c>), la revisión y la confirmación son de F3.
/// Contrato: <c>contracts/openapi/core-api.v1.yaml</c> (tag <c>carga-documentos</c>).
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item><b>Tenant, usuario y perfil</b> salen del token y del middleware de tenant (la ruta está en
///   <c>RuntimeScopedRoutes</c>); NUNCA del cuerpo. El canal lo fija el servidor (<c>tramites</c>).</item>
///   <item><b>Permiso:</b> el mismo que hoy habilita adjuntar documentos a un trámite (usuario autenticado de compañía; el
///   endpoint de adjuntos tampoco exige un permiso RBAC extra). No se crea permiso nuevo.</item>
///   <item><b>Streaming:</b> el archivo se copia del cuerpo a un temporal en disco con tope (nunca a memoria) y se deja de leer en
///   cuanto lo supera; el límite de Kestrel se sube SOLO en <c>/archivos</c>, hasta el tope del zip vigente, como
///   <c>ExternalAttachmentEndpoints</c>. No usa <c>/ocr/lote</c> ni su límite de 32 MB.</item>
///   <item><b>Lote ajeno</b> = 404 siempre (nunca 403).</item>
/// </list>
/// </remarks>
internal static partial class CargaDocumentosLotesEndpoints
{
    public const string Ruta = "/api/v1/tramites/carga-documentos";
    private const long SobrecargaMultipart = 1024 * 1024;

    internal static IEndpointRouteBuilder MapCargaDocumentosLotesEndpoints(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup($"{Ruta}/lotes").RequireAuthorization().RequireModulePermission("tramites.create").WithTags("carga-documentos");

        grupo.MapPost("", CrearAsync)
            .WithName("CrearLoteCargaDocumentos")
            .WithSummary("Crea un lote de carga masiva de documentos y congela su conjunto de trámites")
            .Produces<LoteCargaDocumentosRespuesta>(StatusCodes.Status201Created)
            .Produces<LoteCargaDocumentosRespuesta>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        grupo.MapGet("activo", ActivoAsync)
            .WithName("GetLoteActivoCargaDocumentos")
            .WithSummary("Lote activo de quien consulta (204 si no tiene)")
            .Produces<LoteCargaDocumentosDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status204NoContent);

        grupo.MapGet("{id:guid}", PorIdAsync)
            .WithName("GetLoteCargaDocumentos")
            .WithSummary("Estado de un lote propio (404 si no existe o es de otra persona o compañía)")
            .Produces<LoteCargaDocumentosDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        grupo.MapPost("{id:guid}/archivos", SubirAsync)
            .WithName("SubirArchivoLoteCargaDocumentos")
            .WithSummary("Sube UN archivo del lote (modo por trámite) o el zip de la plantilla (modo zip)")
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<ArchivosRecibidosRespuesta>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .DisableAntiforgery();

        MapRevision(grupo);

        return app;
    }

    private static async Task<IResult> CrearAsync(
        HttpContext http,
        [FromBody] CrearLoteCargaDocumentosBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? claveIdempotencia,
        CrearLoteCargaDocumentosHandler handler,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();

        var comando = new CrearLoteCargaDocumentosCommand(
            principal,
            RolDelSolicitante(http, principal),
            NormalizarOrigen(body?.Origen),
            body?.Confirmacion,
            body?.InstanceIds,
            body?.Tramites?.Select(t => new TramiteSolicitado(t.Id, t.Placa)).ToList(),
            claveIdempotencia);

        var resultado = await handler.HandleAsync(comando, ct).ConfigureAwait(false);
        if (!resultado.Creado)
            return ProblemaDe(resultado.Error!, resultado.NoDisponibles);

        var respuesta = new LoteCargaDocumentosRespuesta(resultado.Lote!, resultado.NoDisponibles);
        return resultado.Repetido
            ? Results.Ok(respuesta)
            : Results.Created($"{Ruta}/lotes/{resultado.Lote!.Id}", respuesta);
    }

    private static async Task<IResult> ActivoAsync(
        HttpContext http,
        GetLoteCargaDocumentosHandler handler,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();

        var lote = await handler.ActivoAsync(principal, ct).ConfigureAwait(false);
        return lote is null || lote.Tipo != CargaDocumentosTipoLote.Documentos ? Results.NoContent() : Results.Ok(lote);
    }

    private static async Task<IResult> PorIdAsync(
        Guid id,
        HttpContext http,
        GetLoteCargaDocumentosHandler handler,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();

        var lote = await handler.PorIdAsync(principal, id, ct).ConfigureAwait(false);
        return lote is null || lote.Tipo != CargaDocumentosTipoLote.Documentos
            ? Problema(StatusCodes.Status404NotFound, CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado)
            : Results.Ok(lote);
    }

    /// <summary>
    /// HU #15066 — defensa de tipo: un lote de otro tipo es INDISTINGUIBLE de uno inexistente (404 <c>lote_no_encontrado</c>) en las
    /// rutas de la compañía (<c>documentos</c>) y en las del OT (<c>licencias_ot</c>). <c>null</c> = el lote es del tipo esperado o no existe (el handler responde su propio 404 y el resto de estados).
    /// </summary>
    internal static async Task<IResult?> GuardarTipoAsync(
        GetLoteCargaDocumentosHandler lectura, CargaDocumentosPrincipal principal, Guid id, string tipoEsperado, CancellationToken ct)
    {
        var tipo = await lectura.TipoAsync(principal, id, ct).ConfigureAwait(false);
        return tipo is not null && tipo != tipoEsperado
            ? Problema(StatusCodes.Status404NotFound, CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado)
            : null;
    }

    private static async Task<IResult> SubirAsync(
        Guid id,
        HttpContext http,
        SubirArchivoCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura,
        ICargaDocumentosOcrSwitch ocrSwitch,
        IOtClientProcedureRepository bandeja,
        CancellationToken ct)
    {
        if (await PrincipalAsync(http, bandeja, ct).ConfigureAwait(false) is not { } principal)
            return Results.Unauthorized();

        return await SubirConPrincipalAsync(id, http, principal, handler, lectura, ocrSwitch, CargaDocumentosTipoLote.Documentos, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Recepción de UN archivo del lote con el principal ya resuelto. La comparten la ruta de la compañía y la del OT
    /// (<c>/api/v1/admin/ot/licencias/lotes/{id}/archivos</c>, HU #15066): mismo streaming a temporal en disco, mismos topes.
    /// </summary>
    internal static async Task<IResult> SubirConPrincipalAsync(
        Guid id,
        HttpContext http,
        CargaDocumentosPrincipal principal,
        SubirArchivoCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura,
        ICargaDocumentosOcrSwitch ocrSwitch,
        string tipoEsperado,
        CancellationToken ct)
    {
        // Antes de leer nada: lote de otro tipo ⇒ 404 indistinguible.
        if (await GuardarTipoAsync(lectura, principal, id, tipoEsperado, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;

        // El tope se fija ANTES de leer el cuerpo. Documentos: el zip puede pesar hasta el límite vigente (200 MB por defecto), no los
        // 28 MB de Kestrel. Licencias del OT (HU #15066): un solo PDF, tope de la LT individual (20 MB) y 413 sin tocar el disco.
        var config = await ocrSwitch.GetAsync(ct).ConfigureAwait(false);
        var licencias = tipoEsperado == CargaDocumentosTipoLote.LicenciasOt;
        var tope = licencias ? Flit.Tramites.Application.UseCases.ProcedureInstances.AttachmentRules.MaxSizeBytes : config.MaxZipBytes;
        var mensajeGrande = licencias
            ? "El archivo supera los 20 MB permitidos para una licencia."
            : CargaDocumentosErrores.MensajeZipGrande(config.MaxZipMb);
        var topeCuerpo = tope + SobrecargaMultipart;
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limite)
            limite.MaxRequestBodySize = topeCuerpo;
        if (http.Request.ContentLength > topeCuerpo)
            return Problema(StatusCodes.Status413PayloadTooLarge, CargaDocumentosErrores.ArchivoMuyGrande, mensajeGrande);

        if (!MediaTypeHeaderValue.TryParse(http.Request.ContentType, out var media)
            || !"multipart/form-data".Equals(media.MediaType.Value, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(HeaderUtilities.RemoveQuotes(media.Boundary).Value))
            return Problema(StatusCodes.Status400BadRequest, CargaDocumentosErrores.ArchivoRequerido, "Falta el archivo.");

        var temporal = Path.Combine(Path.GetTempPath(), $"flit-carga-doc-up-{Guid.NewGuid():N}.tmp");
        await using var archivo = new FileStream(
            temporal, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);

        string? nombre = null;
        string? instanceTexto = null;
        var recibido = false;
        var demasiadoGrande = false;
        try
        {
            var lector = new MultipartReader(HeaderUtilities.RemoveQuotes(media.Boundary).Value!, http.Request.Body);
            while (await lector.ReadNextSectionAsync(ct).ConfigureAwait(false) is { } seccion)
            {
                var disposicion = seccion.GetContentDispositionHeader();
                var campo = disposicion is null ? null : HeaderUtilities.RemoveQuotes(disposicion.Name).Value;
                if (campo == "file" && !recibido)
                {
                    recibido = true;
                    nombre = disposicion?.FileName.Value is { Length: > 0 } fn ? HeaderUtilities.RemoveQuotes(fn).Value : null;
                    demasiadoGrande = !await CopiarConTopeAsync(seccion.Body, archivo, tope, ct).ConfigureAwait(false);
                    if (demasiadoGrande)
                        break;
                }
                else if (campo == "instanceId" && instanceTexto is null)
                {
                    using var texto = new StreamReader(seccion.Body, leaveOpen: true);
                    var valor = await texto.ReadToEndAsync(ct).ConfigureAwait(false);
                    instanceTexto = valor.Length <= 64 ? valor.Trim() : null;
                }
            }
        }
        catch (InvalidDataException)
        {
            return Problema(StatusCodes.Status400BadRequest, CargaDocumentosErrores.ArchivoRequerido, "El envío del archivo no es válido.");
        }
        catch (IOException) when (!ct.IsCancellationRequested)
        {
            return Problema(StatusCodes.Status400BadRequest, CargaDocumentosErrores.ArchivoRequerido, "El envío del archivo se interrumpió.");
        }

        if (demasiadoGrande)
            return Problema(StatusCodes.Status413PayloadTooLarge, CargaDocumentosErrores.ArchivoMuyGrande, mensajeGrande);
        if (!recibido)
            return Problema(StatusCodes.Status400BadRequest, CargaDocumentosErrores.ArchivoRequerido, "Falta el archivo.");

        Guid? instanceId = null;
        if (!string.IsNullOrEmpty(instanceTexto))
        {
            if (!Guid.TryParse(instanceTexto, out var parsed) || parsed == Guid.Empty)
                return Problema(StatusCodes.Status422UnprocessableEntity, CargaDocumentosErrores.TramiteNoSeleccionado, CargaDocumentosErrores.MensajeNoEncontrado);
            instanceId = parsed;
        }

        archivo.Position = 0;
        var resultado = await handler.HandleAsync(
            new SubirArchivoCargaDocumentosCommand(principal, id, nombre ?? string.Empty, archivo, archivo.Length, instanceId), ct)
            .ConfigureAwait(false);
        return resultado.Ok
            ? Results.Json(new ArchivosRecibidosRespuesta(resultado.Recibidos, resultado.Rechazados, resultado.TotalArchivos), statusCode: StatusCodes.Status202Accepted)
            : ProblemaDe(resultado.Error!, []);
    }

    /// <summary>Copia hasta <paramref name="tope"/> bytes. <c>false</c> si el origen trae más (se deja de leer).</summary>
    private static async Task<bool> CopiarConTopeAsync(Stream origen, Stream destino, long tope, CancellationToken ct)
    {
        var bufer = new byte[81920];
        long total = 0;
        int leidos;
        while ((leidos = await origen.ReadAsync(bufer, ct).ConfigureAwait(false)) > 0)
        {
            total += leidos;
            if (total > tope)
                return false;
            await destino.WriteAsync(bufer.AsMemory(0, leidos), ct).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Arma el principal desde el token y el middleware de tenant (nunca desde el cuerpo). Super Admin → compañía elegida con
    /// <c>X-Tenant-Id</c> (puede ser nula); organismo de tránsito (tiene perfil OT) → OT; el resto → Gestor.
    /// </summary>
    internal static async Task<CargaDocumentosPrincipal?> PrincipalAsync(
        HttpContext http, IOtClientProcedureRepository bandeja, CancellationToken ct)
    {
        if (ConsolidadoLoteEndpoints.UsuarioDelToken(http.User) is not { } usuarioId)
            return null;

        var (tenantId, esSuperAdmin) = RequestTenantResolver.FromItems(http);
        if (esSuperAdmin)
            return CargaDocumentosPrincipal.DeUsuario(usuarioId, CargaDocumentosPerfil.SuperAdmin, tenantId);

        var perfil = CargaDocumentosPerfil.Gestor;
        if (tenantId is { } tenant && tenant != Guid.Empty
            && await bandeja.ResolveTransitOfficeIdAsync(tenant, null, ct).ConfigureAwait(false) is { } organismo && organismo != Guid.Empty)
            perfil = CargaDocumentosPerfil.Ot;

        return CargaDocumentosPrincipal.DeUsuario(usuarioId, perfil, tenantId);
    }

    private static string RolDelSolicitante(HttpContext http, CargaDocumentosPrincipal principal) =>
        ConsolidadoLoteEndpoints.RolDelSolicitante(http.User, principal.Perfil == CargaDocumentosPerfil.SuperAdmin);

    /// <summary>El contrato dice <c>porTramite</c>; se tolera el valor de base <c>por_tramite</c>.</summary>
    private static string? NormalizarOrigen(string? origen) => origen?.Trim() switch
    {
        "porTramite" or "por_tramite" => "por_tramite",
        "zip" => "zip",
        var otro => otro,
    };

    private static int EstadoHttp(string codigo) => codigo switch
    {
        CargaDocumentosErrores.CanalNoRegistrado
            or CargaDocumentosErrores.CompaniaRequerida
            or CargaDocumentosErrores.SeleccionVacia
            or CargaDocumentosErrores.OrigenInvalido
            or CargaDocumentosErrores.ConfirmacionInvalida
            or CargaDocumentosErrores.ClaveIdempotenciaInvalida
            // AC de la HU 2.2: «Más de 100 trámites» responde 400 con mensaje claro.
            or CargaDocumentosErrores.ExcedeTopeTramites
            or CargaDocumentosErrores.ArchivoVacio
            or CargaDocumentosErrores.FormatoNoAdmitido
            or CargaDocumentosErrores.ZipInvalido
            or CargaDocumentosErrores.ArchivoRequerido
            // HU #15003: opciones de revisión inválidas (tipo o trámite fuera de lo permitido, no marcable, no reemplazable).
            or CargaDocumentosErrores.DecisionesVacias
            or CargaDocumentosErrores.DecisionArchivoInvalido
            or CargaDocumentosErrores.DecisionTipoInvalido
            or CargaDocumentosErrores.DecisionTramiteInvalido
            or CargaDocumentosErrores.DecisionNoMarcable
            or CargaDocumentosErrores.DecisionNoReemplazable
            // HU #15004: confirmar sin nada marcado. (El modo automático responde 422 al crear y 400 al confirmar: ver ConfirmarAsync.)
            or CargaDocumentosErrores.SinDocumentosMarcados => StatusCodes.Status400BadRequest,
        CargaDocumentosErrores.LoteNoEncontrado => StatusCodes.Status404NotFound,
        // HU #15066: el OT con Quipux no adjunta licencias (mismo 403 del endpoint individual).
        Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt.LicenciasOtErrores.QuipuxReadonly => StatusCodes.Status403Forbidden,
        CargaDocumentosErrores.LoteActivo
            or CargaDocumentosErrores.IdempotenciaConflicto
            or CargaDocumentosErrores.LoteNoAdmiteArchivos
            or CargaDocumentosErrores.LoteSinArchivos
            or CargaDocumentosErrores.LoteNoCancelable
            or CargaDocumentosErrores.LoteNoReintentable
            or CargaDocumentosErrores.LoteNoListo
            or CargaDocumentosErrores.ResultadoNoDisponible
            or CargaDocumentosErrores.LoteExpirado => StatusCodes.Status409Conflict,
        CargaDocumentosErrores.ArchivoMuyGrande => StatusCodes.Status413PayloadTooLarge,
        CargaDocumentosErrores.ArchivoNoDisponible => StatusCodes.Status410Gone,
        CargaDocumentosErrores.DemasiadasAperturas => StatusCodes.Status429TooManyRequests,
        CargaDocumentosErrores.ArchivoTipoNoVisible => StatusCodes.Status415UnsupportedMediaType,
        _ => StatusCodes.Status422UnprocessableEntity,
    };

    internal static IResult ProblemaDe(CargaDocumentosError error, IReadOnlyList<NoDisponibleLote> noDisponibles) =>
        Problema(EstadoHttp(error.Codigo), error.Codigo, error.Mensaje, error.LoteActivoId, noDisponibles);

    internal static IResult Problema(
        int status, string error, string detalle, Guid? loteActivoId = null, IReadOnlyList<NoDisponibleLote>? noDisponibles = null)
    {
        var extensiones = new Dictionary<string, object?> { ["error"] = error };
        if (loteActivoId is { } activo)
            extensiones["loteActivoId"] = activo;
        if (noDisponibles is { Count: > 0 })
            extensiones["noDisponibles"] = noDisponibles;
        return Results.Problem(statusCode: status, title: error, detail: detalle, extensions: extensiones);
    }
}

/// <summary>Cuerpo de <c>POST /lotes</c>. Sin canal ni tenant: los decide el servidor. Al menos <c>instanceIds</c> o <c>tramites</c>.</summary>
internal sealed record CrearLoteCargaDocumentosBody
{
    public IReadOnlyList<Guid>? InstanceIds { get; init; }

    /// <summary>Canales sin UI: trámite identificado por ID de negocio y/o placa, siempre dentro del alcance de quien llama.</summary>
    public IReadOnlyList<TramiteSolicitadoBody>? Tramites { get; init; }

    /// <summary><c>porTramite</c> | <c>zip</c>.</summary>
    public string? Origen { get; init; }

    /// <summary>Solo <c>manual</c> está activo.</summary>
    public string? Confirmacion { get; init; }
}

internal sealed record TramiteSolicitadoBody(string? Id, string? Placa);

/// <summary>Respuesta de crear: el lote más los trámites pedidos que no entraron (no editables, no encontrados).</summary>
internal sealed record LoteCargaDocumentosRespuesta(LoteCargaDocumentosDto Lote, IReadOnlyList<NoDisponibleLote> NoDisponibles);

internal sealed record ArchivosRecibidosRespuesta(
    IReadOnlyList<ArchivoRecibidoDto> Archivos,
    IReadOnlyList<ArchivoRechazadoDto> Rechazados,
    int TotalArchivos);

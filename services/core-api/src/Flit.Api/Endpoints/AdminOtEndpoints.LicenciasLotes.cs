using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.Endpoints.Tramites;
using Flit.Infrastructure.Persistence;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// Épica #14676 (HU #15066, ADR-0100 adenda) — lote de LICENCIAS DE TRÁNSITO del OT, bajo <c>/api/v1/admin/ot/licencias/lotes</c>.
/// Autorización = la de adjuntar una LT individual (<c>OtModulePolicy</c> del grupo; sin <c>tramites.create</c>). El tenant sale del
/// claim; el Super Admin opera UN organismo con <c>?transitOfficeId</c> (como los consolidados OT). Un lote ajeno o de otro tipo es 404.
/// El OT con Quipux recibe 403 <c>QUIPUX_READONLY</c> al crear y al confirmar. Nunca se cambia el estado de un trámite.
/// </summary>
public static partial class AdminOtEndpoints
{
    internal const string RutaLicenciasLotes = "/licencias/lotes";

    private static void MapLicenciasLotesOt(RouteGroupBuilder group)
    {
        var g = group.MapGroup(RutaLicenciasLotes).WithTags("carga-documentos");

        g.MapPost("", CrearLoteLicenciasAsync)
            .WithName("CrearLoteLicenciasOt")
            .WithSummary("Crea el lote de licencias de tránsito con los trámites marcados en la bandeja del OT")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        g.MapGet("activo", ActivoLicenciasAsync).WithName("GetLoteActivoLicenciasOt");
        g.MapGet("{id:guid}", PorIdLicenciasAsync).WithName("GetLoteLicenciasOt");
        g.MapPost("{id:guid}/archivos", SubirLicenciasAsync).WithName("SubirArchivoLoteLicenciasOt").DisableAntiforgery();
        g.MapPost("{id:guid}/iniciar", IniciarLicenciasAsync).WithName("IniciarLoteLicenciasOt");
        g.MapGet("{id:guid}/revision", RevisionLicenciasAsync).WithName("GetRevisionLoteLicenciasOt");
        g.MapPatch("{id:guid}/revision", GuardarLicenciasAsync).WithName("GuardarDecisionesLoteLicenciasOt");
        g.MapGet("{id:guid}/archivos/{archivoId:guid}/contenido", AbrirLicenciasAsync).WithName("GetContenidoArchivoLoteLicenciasOt");
        g.MapPost("{id:guid}/confirmar", ConfirmarLicenciasAsync).WithName("ConfirmarLoteLicenciasOt");
        g.MapPost("{id:guid}/reintentar", ReintentarLicenciasAsync).WithName("ReintentarLoteLicenciasOt");
        g.MapGet("{id:guid}/resultado", ResultadoLicenciasAsync).WithName("GetResultadoLoteLicenciasOt");
        g.MapPost("{id:guid}/cancelar", CancelarLicenciasAsync).WithName("CancelarLoteLicenciasOt");
    }

    /// <summary>Principal OT desde el token: tenant del claim (o el del organismo elegido por el Super Admin), nunca del cuerpo.</summary>
    private static async Task<(CargaDocumentosPrincipal? Principal, IResult? Error)> PrincipalLicenciasAsync(
        HttpContext http, Guid? transitOfficeId, IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo,
        FlitDbContext db, CancellationToken ct)
    {
        if (ConsolidadoLoteEndpoints.UsuarioDelToken(http.User) is not { } usuarioId)
            return (null, Results.Unauthorized());

        Guid? organismoElegido = null;
        if (IsSuperAdmin(http.User))
        {
            if (transitOfficeId is not { } elegido || elegido == Guid.Empty)
                return (null, ConsolidadoLoteEndpoints.Problema(StatusCodes.Status400BadRequest, TransitOfficeRequerido,
                    "Indique el organismo de tránsito (transitOfficeId)."));
            if (!catalogo.Exists(elegido))
                return (null, ConsolidadoLoteEndpoints.Problema(StatusCodes.Status400BadRequest, TransitOfficeInvalido,
                    "El organismo de tránsito indicado no existe en el catálogo."));
            organismoElegido = elegido;
        }

        var (otTenantId, scopeError) = await ResolveOtUserScopeAsync(http.User, organismoElegido, db, ct).ConfigureAwait(false);
        if (scopeError is not null)
            return (null, scopeError);

        var organismo = await bandeja.ResolveTransitOfficeIdAsync(otTenantId, organismoElegido, ct).ConfigureAwait(false);
        if (organismo is not { } otTransitOfficeId || otTransitOfficeId == Guid.Empty)
            return (null, ConsolidadoLoteEndpoints.Problema(StatusCodes.Status403Forbidden, LicenciasOtErrores.SinOrganismo,
                "El usuario no tiene un organismo de tránsito activo."));

        return (CargaDocumentosPrincipal.DeUsuario(usuarioId, CargaDocumentosPerfil.Ot, otTenantId, otTransitOfficeId), null);
    }

    private static async Task<IResult> CrearLoteLicenciasAsync(
        HttpContext http, [FromBody] CrearLoteLicenciasOtBody? body, [FromQuery] Guid? transitOfficeId,
        [FromHeader(Name = "Idempotency-Key")] string? claveIdempotencia,
        CrearLoteLicenciasOtHandler handler, IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo,
        FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;

        var comando = new CrearLoteLicenciasOtCommand(
            principal,
            ConsolidadoLoteEndpoints.RolDelSolicitante(http.User, IsSuperAdmin(http.User)),
            body?.InstanceIds,
            claveIdempotencia);
        var r = await handler.HandleAsync(comando, ct).ConfigureAwait(false);
        if (!r.Creado)
            return CargaDocumentosLotesEndpoints.ProblemaDe(r.Error!, r.NoDisponibles);

        var respuesta = new LoteCargaDocumentosRespuesta(r.Lote!, r.NoDisponibles);
        return r.Repetido
            ? Results.Ok(respuesta)
            : Results.Created($"/api/v1/admin/ot{RutaLicenciasLotes}/{r.Lote!.Id}", respuesta);
    }

    private static async Task<IResult> ActivoLicenciasAsync(
        HttpContext http, [FromQuery] Guid? transitOfficeId, GetLoteCargaDocumentosHandler handler,
        IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo, FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        var lote = await handler.ActivoAsync(principal, ct).ConfigureAwait(false);
        return lote is null || lote.Tipo != CargaDocumentosTipoLote.LicenciasOt ? Results.NoContent() : Results.Ok(lote);
    }

    private static async Task<IResult> PorIdLicenciasAsync(
        Guid id, HttpContext http, [FromQuery] Guid? transitOfficeId, GetLoteCargaDocumentosHandler handler,
        IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo, FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        var lote = await handler.PorIdAsync(principal, id, ct).ConfigureAwait(false);
        return lote is null || lote.Tipo != CargaDocumentosTipoLote.LicenciasOt
            ? CargaDocumentosLotesEndpoints.Problema(StatusCodes.Status404NotFound, CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado)
            : Results.Ok(lote);
    }

    private static async Task<IResult> SubirLicenciasAsync(
        Guid id, HttpContext http, [FromQuery] Guid? transitOfficeId, SubirArchivoCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura, ICargaDocumentosOcrSwitch ocrSwitch, IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo,
        FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        return await CargaDocumentosLotesEndpoints.SubirConPrincipalAsync(id, http, principal, handler, lectura, ocrSwitch, CargaDocumentosTipoLote.LicenciasOt, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> IniciarLicenciasAsync(
        Guid id, HttpContext http, [FromQuery] Guid? transitOfficeId, IniciarLoteCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura, IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo, FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        if (await CargaDocumentosLotesEndpoints.GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.LicenciasOt, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;
        var e = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return e is null ? Results.Accepted() : CargaDocumentosLotesEndpoints.ProblemaDe(e, []);
    }

    private static async Task<IResult> RevisionLicenciasAsync(
        Guid id, HttpContext http, [FromQuery] Guid? transitOfficeId, ConsultarRevisionLicenciasOtHandler handler,
        IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo, FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        var r = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return r.Ok ? Results.Ok(r.Valor) : CargaDocumentosLotesEndpoints.ProblemaDe(r.Error!, []);
    }

    private static async Task<IResult> GuardarLicenciasAsync(
        Guid id, [FromBody] DecisionesLicenciasBody? body, HttpContext http, [FromQuery] Guid? transitOfficeId,
        GuardarDecisionesLicenciasOtHandler handler, IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo,
        FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        var decisiones = body?.Decisiones?
            .Select(d => d is null ? null! : new DecisionLicenciaEntrada(d.ArchivoId, d.Incluir, d.InstanceId, d.Reemplazar))
            .ToList();
        var r = await handler.HandleAsync(principal, id, decisiones, ct).ConfigureAwait(false);
        return r.Ok ? Results.Ok(r.Valor) : CargaDocumentosLotesEndpoints.ProblemaDe(r.Error!, []);
    }

    private static async Task<IResult> AbrirLicenciasAsync(
        Guid id, Guid archivoId, HttpContext http, [FromQuery] Guid? transitOfficeId, AbrirArchivoCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura, IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo, FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        if (await CargaDocumentosLotesEndpoints.GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.LicenciasOt, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;
        return await CargaDocumentosLotesEndpoints.AbrirArchivoConPrincipalAsync(id, archivoId, http, principal, handler, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> ConfirmarLicenciasAsync(
        Guid id, HttpContext http, [FromQuery] Guid? transitOfficeId, ConfirmarLoteLicenciasOtHandler handler,
        IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo, FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        var r = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return r.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status202Accepted) : CargaDocumentosLotesEndpoints.ProblemaDe(r.Error!, []);
    }

    private static async Task<IResult> ReintentarLicenciasAsync(
        Guid id, [FromBody] ReintentarLoteBody? body, HttpContext http, [FromQuery] Guid? transitOfficeId,
        ReintentarLoteCargaDocumentosHandler handler, GetLoteCargaDocumentosHandler lectura,
        IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo, FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        if (await CargaDocumentosLotesEndpoints.GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.LicenciasOt, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;
        var r = await handler.HandleAsync(principal, id, body?.ArchivoIds, ct).ConfigureAwait(false);
        return r.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status202Accepted) : CargaDocumentosLotesEndpoints.ProblemaDe(r.Error!, []);
    }

    private static async Task<IResult> ResultadoLicenciasAsync(
        Guid id, HttpContext http, [FromQuery] Guid? transitOfficeId, ConsultarResultadoLicenciasOtHandler handler,
        IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo, FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        var r = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return r.Ok ? Results.Ok(r.Valor) : CargaDocumentosLotesEndpoints.ProblemaDe(r.Error!, []);
    }

    private static async Task<IResult> CancelarLicenciasAsync(
        Guid id, HttpContext http, [FromQuery] Guid? transitOfficeId, CancelarLoteCargaDocumentosHandler handler,
        GetLoteCargaDocumentosHandler lectura, IOtClientProcedureRepository bandeja, ITransitOfficeCatalog catalogo,
        FlitDbContext db, CancellationToken ct)
    {
        var (principal, error) = await PrincipalLicenciasAsync(http, transitOfficeId, bandeja, catalogo, db, ct).ConfigureAwait(false);
        if (principal is null)
            return error!;
        if (await CargaDocumentosLotesEndpoints.GuardarTipoAsync(lectura, principal, id, CargaDocumentosTipoLote.LicenciasOt, ct).ConfigureAwait(false) is { } ajeno)
            return ajeno;
        var r = await handler.HandleAsync(principal, id, ct).ConfigureAwait(false);
        return r.Ok ? Results.NoContent() : CargaDocumentosLotesEndpoints.ProblemaDe(r.Error!, []);
    }
}

/// <summary>Cuerpo de <c>POST /api/v1/admin/ot/licencias/lotes</c>: solo los trámites marcados; tenant, organismo y tipo los fija el servidor.</summary>
internal sealed record CrearLoteLicenciasOtBody
{
    public IReadOnlyList<Guid>? InstanceIds { get; init; }
}

internal sealed record DecisionesLicenciasBody
{
    public IReadOnlyList<DecisionLicenciaBody?>? Decisiones { get; init; }
}

internal sealed record DecisionLicenciaBody(Guid ArchivoId, bool? Incluir, Guid? InstanceId, bool? Reemplazar);

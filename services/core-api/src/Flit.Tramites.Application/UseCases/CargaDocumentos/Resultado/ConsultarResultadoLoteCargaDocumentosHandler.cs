using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Resultado;

/// <summary>
/// Épica #14676 (HU #15006, ADR-0100 §5.8) — resultado del lote terminado: cifras, por trámite (cargados, no cargados con su motivo y
/// lo que SIGUE faltando, recalculado después de adjuntar) y por archivo.
/// <list type="bullet">
///   <item>Solo del dueño (<c>lote_no_encontrado</c> si es ajeno o no existe: nunca 403).</item>
///   <item>Solo con el lote en <c>completado</c> o <c>completado_parcial</c>; en otro estado, <c>resultado_no_disponible</c>.
///   Vencido o purgado: <c>lote_expirado</c>. No descifra nada: lee solo columnas no cifradas.</item>
///   <item>Un trámite que el dueño YA NO ve (visibilidad vigente) se omite por completo: ni sus datos, ni sus archivos, ni sus
///   cifras. Falla cerrado.</item>
///   <item>Sin N+1: una lectura de trámites, una de archivos, UNA foto de faltantes del conjunto y UNA verificación de visibilidad.</item>
/// </list>
/// </summary>
/// <remarks>Uso de ejemplo: <c>var r = await handler.HandleAsync(principal, loteId, ct); // r.Ok ? r.Valor!.Resumen : r.Error</c></remarks>
public sealed class ConsultarResultadoLoteCargaDocumentosHandler(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosRevisionRepository archivosRepo,
    ICargaDocumentosContextoProveedor contexto,
    ICargaDocumentosVisibilidad visibilidad,
    TimeProvider? reloj = null)
{
    public async Task<ResultadoRevision<ResultadoLoteCargaDocumentosDto>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

        var lote = await lotes.ObtenerDelPrincipalAsync(loteId, tenantId, principalKey, ct).ConfigureAwait(false);
        if (lote is null || lote.Kind != CargaDocumentosTipoLote.Documentos)
            return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();
        if (lote.Status == CargaDocumentosLoteEstado.Expirado)
            return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);
        if (lote.Status is not (CargaDocumentosLoteEstado.Completado or CargaDocumentosLoteEstado.CompletadoParcial))
            return Falla(CargaDocumentosErrores.ResultadoNoDisponible, CargaDocumentosErrores.MensajeResultadoNoDisponible);
        if (lote.PurgedAt is not null || lote.ExpiresAt is { } vence && vence <= ahora)
            return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);

        var tramitesLote = await lotes.ObtenerTramitesAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var archivos = await archivosRepo.ObtenerArchivosAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var foto = await contexto.CargarAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var visibles = (await visibilidad.ResolverVisiblesAsync(principal, tramitesLote.Select(t => t.ProcedureInstanceId).ToList(), ct)
            .ConfigureAwait(false)).Select(r => r.Id).ToHashSet();

        var conjunto = tramitesLote.Where(t => visibles.Contains(t.ProcedureInstanceId)).ToList();
        var porId = conjunto.ToDictionary(t => t.ProcedureInstanceId);

        var items = new List<ArchivoResultadoDto>(archivos.Count);
        foreach (var f in archivos)
        {
            var instancia = f.DecisionInstanceId ?? f.TargetInstanceId;
            // Un archivo cuyo trámite el dueño ya no ve se omite; uno sin trámite (no asignado) sí aparece, sin datos de trámite.
            if (instancia is { } id && !porId.ContainsKey(id))
                continue;
            items.Add(ArchivoDe(f, instancia is { } i ? porId[i] : null, foto));
        }

        var grupos = new List<TramiteResultadoDto>(conjunto.Count);
        foreach (var t in conjunto)
        {
            var delTramite = items.Where(x => x.InstanceId == t.ProcedureInstanceId).ToList();
            var cargados = delTramite.Where(x => x.Estado == ResultadoArchivoEstado.Cargado).ToList();
            var noCargados = delTramite.Where(x => x.Estado == ResultadoArchivoEstado.NoCargado).ToList();
            var (situacion, texto, faltantes) = SituacionDe(foto.De(t.ProcedureInstanceId));
            grupos.Add(new TramiteResultadoDto(
                t.ProcedureInstanceId, t.TramiteCode, t.Plate, t.ProcedureId,
                cargados.Count, noCargados.Count, cargados, noCargados, situacion, texto, faltantes));
        }

        var resumen = new ResumenResultadoLoteDto(
            items.Count(x => x.Estado == ResultadoArchivoEstado.Cargado),
            items.Count(x => x.Estado == ResultadoArchivoEstado.NoCargado),
            items.Count(x => x.Reemplazado),
            grupos.Count,
            grupos.Count(g => g.Situacion == ResultadoTramiteSituacion.Completo),
            grupos.Count(g => g.Situacion == ResultadoTramiteSituacion.FaltanDocumentos));

        return ResultadoRevision<ResultadoLoteCargaDocumentosDto>.Exito(new ResultadoLoteCargaDocumentosDto(
            lote.Id, lote.Status, lote.FinishedAt, lote.ExpiresAt, resumen, grupos, items));
    }

    private static ArchivoResultadoDto ArchivoDe(CargaDocumentosFile f, CargaDocumentosBatchTramite? tramite, CargaDocumentosContextoLote foto)
    {
        var tipo = f.DecisionDocTipo ?? f.ProposedDocTipo;
        var cargado = f.ConfirmStatus == CargaDocumentosConfirmEstado.Adjuntado;
        var motivo = cargado ? null : f.ConfirmReasonCode ?? f.ErrorCode;
        var etiquetas = tramite is null ? null : EtiquetasDe(foto.De(tramite.ProcedureInstanceId));
        return new ArchivoResultadoDto(
            f.Id,
            f.OriginalName,
            tramite?.ProcedureInstanceId,
            tramite?.TramiteCode,
            tramite?.Plate,
            tipo,
            tipo is null ? null : CargaDocumentosResultadoTextos.EtiquetaTipo(tipo, etiquetas),
            cargado ? ResultadoArchivoEstado.Cargado : ResultadoArchivoEstado.NoCargado,
            cargado ? null : motivo ?? "sin_motivo",
            cargado ? null : CargaDocumentosResultadoTextos.Motivo(motivo),
            cargado && f.DecisionReplace);
    }

    private static Dictionary<string, string>? EtiquetasDe(TramiteContextoLote? t) =>
        t is null ? null : t.Faltantes.DistinctBy(f => f.DocTipo).ToDictionary(f => f.DocTipo, f => f.Label);

    private static (string Situacion, string? Texto, IReadOnlyList<FaltanteResultadoDto> Faltantes) SituacionDe(TramiteContextoLote? t)
    {
        if (t is not { Editable: true })
            return (ResultadoTramiteSituacion.NoEditable, CargaDocumentosResultadoTextos.NoEditable, []);

        var faltantes = t.Faltantes
            .Select(f => new FaltanteResultadoDto(
                f.DocTipo, f.Label, f.Obligatorio, !f.CargableEnLote,
                f.CargableEnLote ? null : CargaDocumentosResultadoTextos.SeCompletaEnElTramite))
            .ToList();
        // «Completo» = ningún faltante obligatorio; los opcionales (transformaciones) se listan pero no impiden «Completo».
        return faltantes.Any(f => f.Obligatorio)
            ? (ResultadoTramiteSituacion.FaltanDocumentos, null, faltantes)
            : (ResultadoTramiteSituacion.Completo, "Completo", faltantes);
    }

    private static ResultadoRevision<ResultadoLoteCargaDocumentosDto> Falla(string codigo, string mensaje) =>
        ResultadoRevision<ResultadoLoteCargaDocumentosDto>.Falla(codigo, mensaje);
}

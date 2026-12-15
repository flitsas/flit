using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;

/// <summary>
/// Épica #14676 (HU #15003, ADR-0100 §5.7) — consulta de la revisión del lote: los archivos analizados agrupados por trámite
/// (marcados y desmarcados, con motivo, tipo, conflictos «ya cargado», avisos de prenda y las opciones de tipo permitidas) y los
/// sin trámite aparte. SOLO el dueño: un lote ajeno responde igual que uno inexistente (<c>lote_no_encontrado</c>). Un lote
/// que no está en <c>listo_revision</c> responde <c>lote_no_listo</c>; uno vencido o purgado, <c>lote_expirado</c>, y NUNCA se
/// sirve su contenido. La foto de faltantes y ya cargados se arma con UNA carga por lote (sin N+1 con 100 trámites).
/// </summary>
/// <remarks>Uso de ejemplo: <c>var r = await handler.HandleAsync(principal, loteId, ct); // r.Ok ? r.Valor!.Tramites : r.Error</c></remarks>
public sealed class ConsultarRevisionLoteCargaDocumentosHandler(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosRevisionRepository revision,
    ICargaDocumentosContextoProveedor contexto)
{
    public async Task<ResultadoRevision<RevisionLoteCargaDocumentosDto>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var acceso = await RevisionLoteAcceso.ResolverAsync(lotes, principal, loteId, ct).ConfigureAwait(false);
        if (acceso.Error is { } error)
            return new ResultadoRevision<RevisionLoteCargaDocumentosDto>(null, error);

        var lote = acceso.Lote!;
        var tramites = await lotes.ObtenerTramitesAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var archivos = await revision.ObtenerArchivosAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var foto = await contexto.CargarAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);

        var evaluados = archivos.Select(f => (Archivo: f, Evaluado: CargaDocumentosRevisionRegla.Evaluar(f, foto))).ToList();
        var porTramite = evaluados
            .Where(x => x.Evaluado.InstanceId is { } id && tramites.Any(t => t.ProcedureInstanceId == id))
            .GroupBy(x => x.Evaluado.InstanceId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var grupos = new List<TramiteRevisionDto>(tramites.Count);
        foreach (var t in tramites)
        {
            var ctxTramite = foto.De(t.ProcedureInstanceId);
            var items = porTramite.GetValueOrDefault(t.ProcedureInstanceId) ?? [];
            var avisos = items.Any(i => i.Evaluado.MotivoCodigo == CargaDocumentosMotivos.PrendaSinDecision)
                ? new List<AvisoRevisionDto>
                {
                    new(CargaDocumentosMotivos.PrendaSinDecision,
                        CargaDocumentosRevisionRegla.Texto(CargaDocumentosMotivos.PrendaSinDecision)!),
                }
                : [];
            grupos.Add(new TramiteRevisionDto(
                t.ProcedureInstanceId,
                t.TramiteCode,
                t.Plate,
                t.ProcedureId,
                t.Vin,
                ctxTramite?.Editable ?? false,
                ctxTramite?.Faltantes ?? [],
                CargaDocumentosRevisionRegla.OpcionesTipo(ctxTramite),
                avisos,
                items.Select(x => CargaDocumentosRevisionRegla.Item(x.Archivo, x.Evaluado, foto)).ToList()));
        }

        var agrupados = porTramite.Values.SelectMany(v => v).Select(v => v.Archivo.Id).ToHashSet();
        var sinAsignar = evaluados
            .Where(x => !agrupados.Contains(x.Archivo.Id))
            .Select(x => CargaDocumentosRevisionRegla.Item(x.Archivo, x.Evaluado, foto))
            .ToList();

        return ResultadoRevision<RevisionLoteCargaDocumentosDto>.Exito(new RevisionLoteCargaDocumentosDto(
            lote.Id, lote.Status, lote.OcrApplied, CargaDocumentosRevisionRegla.Resumir(evaluados), grupos, sinAsignar));
    }
}

/// <summary>Acceso común a la revisión de un lote: dueño, estado y vigencia (nunca se sirve un lote purgado).</summary>
internal static class RevisionLoteAcceso
{
    internal sealed record Acceso(CargaDocumentosBatch? Lote, CargaDocumentosError? Error);

    internal static async Task<Acceso> ResolverAsync(
        ICargaDocumentosLoteRepository lotes, CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct)
    {
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

        var lote = await lotes.ObtenerDelPrincipalAsync(loteId, tenantId, principalKey, ct).ConfigureAwait(false);
        // Un lote de licencias del OT (HU #15066) se revisa por su propia ruta: aquí es «no encontrado».
        if (lote is null || lote.Kind != CargaDocumentosTipoLote.Documentos)
            return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

        if (lote.Status == CargaDocumentosLoteEstado.Expirado || lote.Status == CargaDocumentosLoteEstado.ListoRevision && lote.PurgedAt is not null)
            return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);
        if (lote.Status != CargaDocumentosLoteEstado.ListoRevision)
            return Falla(CargaDocumentosErrores.LoteNoListo, CargaDocumentosErrores.MensajeLoteNoListo);

        return new Acceso(lote, null);
    }

    private static Acceso Falla(string codigo, string mensaje) => new(null, new CargaDocumentosError(codigo, mensaje));
}

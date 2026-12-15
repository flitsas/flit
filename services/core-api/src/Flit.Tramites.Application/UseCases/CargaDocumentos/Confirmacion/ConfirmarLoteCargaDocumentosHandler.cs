using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;

/// <summary>
/// Épica #14676 (HU #15004, ADR-0100 §5.8) — confirma la revisión del lote: <c>listo_revision → confirmando</c> y deja el adjuntado
/// a cargo del worker (<c>CargaDocumentosProcessor</c>), archivo por archivo, por el camino del trámite. NO adjunta nada aquí.
/// <list type="bullet">
///   <item>Solo del dueño y de su compañía (otro recibe <c>lote_no_encontrado</c>, nunca 403).</item>
///   <item>Solo en <c>listo_revision</c> (<c>lote_no_listo</c> / <c>lote_expirado</c> en otro caso) y con el modo <c>manual</c>: la
///   confirmación automática por regla todavía no está activada (<c>confirmacion_automatica_no_habilitada</c>).</item>
///   <item>Sin nada marcado no hay nada que cargar: <c>sin_documentos_marcados</c> (400).</item>
///   <item><b>Idempotente</b>: un lote ya confirmándose o terminado (doble clic, reintento) devuelve el mismo lote, sin duplicar nada.</item>
/// </list>
/// El principal (canal e identidad) llega como parámetro: el mismo caso de uso lo pueden invocar mañana una integración o un buzón.
/// Sin datos personales en ningún registro.
/// </summary>
public sealed class ConfirmarLoteCargaDocumentosHandler(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosRevisionRepository revision,
    ICargaDocumentosContextoProveedor contexto,
    ICargaDocumentosConfirmacionRepository confirmacion,
    GetLoteCargaDocumentosHandler lectura,
    TimeProvider? reloj = null)
{
    public async Task<ResultadoRevision<LoteCargaDocumentosDto>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return NoEncontrado();

        var lote = await lotes.ObtenerDelPrincipalAsync(loteId, tenantId, principalKey, ct).ConfigureAwait(false);
        if (lote is null || lote.Kind != CargaDocumentosTipoLote.Documentos)
            return NoEncontrado();

        // Idempotencia: confirmar de nuevo un lote ya confirmado devuelve el mismo estado sin tocar nada.
        if (lote.Status is CargaDocumentosLoteEstado.Confirmando or CargaDocumentosLoteEstado.Completado
            or CargaDocumentosLoteEstado.CompletadoParcial)
            return await RespuestaAsync(principal, loteId, ct).ConfigureAwait(false);

        if (lote.Status == CargaDocumentosLoteEstado.Expirado
            || (lote.Status == CargaDocumentosLoteEstado.ListoRevision && lote.PurgedAt is not null))
            return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);
        if (lote.Status != CargaDocumentosLoteEstado.ListoRevision)
            return Falla(CargaDocumentosErrores.LoteNoListo, CargaDocumentosErrores.MensajeLoteNoListo);

        // Regla prevista, no activada: cargar solo lo que pase OCR y no tenga conflicto, y dejar el resto pendiente de revisión.
        if (!string.Equals(lote.ConfirmationMode, CargaDocumentosConfirmacion.Manual, StringComparison.Ordinal))
            return Falla(CargaDocumentosErrores.ConfirmacionAutomaticaNoHabilitada, CargaDocumentosErrores.MensajeConfirmacionAutomatica);

        var archivos = await revision.ObtenerArchivosAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var foto = await contexto.CargarAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var marcados = archivos.Count(f => CargaDocumentosRevisionRegla.Evaluar(f, foto).Marcado);
        if (marcados == 0)
            return Falla(CargaDocumentosErrores.SinDocumentosMarcados, CargaDocumentosErrores.MensajeSinDocumentosMarcados);

        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();
        var estado = await confirmacion
            .ConfirmarAsync(lote.Id, lote.TenantId, principalKey, principal.UsuarioId, marcados, ahora, ct).ConfigureAwait(false);
        return estado switch
        {
            ConfirmarLoteEstado.Confirmado or ConfirmarLoteEstado.YaConfirmado =>
                await RespuestaAsync(principal, loteId, ct).ConfigureAwait(false),
            ConfirmarLoteEstado.Expirado => Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado),
            ConfirmarLoteEstado.NoListo => Falla(CargaDocumentosErrores.LoteNoListo, CargaDocumentosErrores.MensajeLoteNoListo),
            _ => NoEncontrado(),
        };
    }

    private async Task<ResultadoRevision<LoteCargaDocumentosDto>> RespuestaAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct)
    {
        var dto = await lectura.PorIdAsync(principal, loteId, ct).ConfigureAwait(false);
        return dto is null ? NoEncontrado() : ResultadoRevision<LoteCargaDocumentosDto>.Exito(dto);
    }

    private static ResultadoRevision<LoteCargaDocumentosDto> NoEncontrado() =>
        Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

    private static ResultadoRevision<LoteCargaDocumentosDto> Falla(string codigo, string mensaje) =>
        ResultadoRevision<LoteCargaDocumentosDto>.Falla(codigo, mensaje);
}

using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;

/// <summary>
/// Épica #14676 (HU #15004, AC «Fallo parcial», ADR-0100 §5.8) — reintento manual de los archivos que no se pudieron cargar por una
/// causa técnica: <c>completado_parcial → confirmando</c> con esos archivos de vuelta en la cola del worker de adjuntado. NO adjunta
/// nada aquí: el worker repite el MISMO camino (revalida acceso, estado editable, prenda y FLITO con el estado de ese momento y
/// reconoce el adjunto que dejó un intento anterior, así que no duplica).
/// <list type="bullet">
///   <item>Solo del dueño y de su compañía (otro recibe <c>lote_no_encontrado</c>, nunca 403).</item>
///   <item>Solo desde <c>completado_parcial</c> y con archivos <c>fallido</c> por <c>error_almacenamiento</c> o <c>error_tecnico</c>:
///   si no hay nada reintentable, <c>lote_no_reintentable</c>. Los fallos de negocio no se reintentan.</item>
///   <item>Un lote vencido o purgado: <c>lote_expirado</c> (ya no existen sus temporales ni su clave).</item>
///   <item>Si el dueño ya empezó otra carga, <c>lote_activo</c> (un lote activo por principal).</item>
///   <item><b>Idempotente</b>: un lote ya <c>confirmando</c> (doble clic) devuelve el mismo lote, sin tocar nada.</item>
/// </list>
/// Sin datos personales en ningún registro: la auditoría lleva solo contadores.
/// </summary>
public sealed class ReintentarLoteCargaDocumentosHandler(
    ICargaDocumentosReintentoRepository reintento,
    GetLoteCargaDocumentosHandler lectura,
    TimeProvider? reloj = null)
{
    /// <param name="archivoIds">Opcional: solo estos archivos. Vacío o <c>null</c> = todos los reintentables.</param>
    public async Task<ResultadoRevision<LoteCargaDocumentosDto>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, IReadOnlyCollection<Guid>? archivoIds = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();
        var r = await reintento
            .ReintentarAsync(loteId, tenantId, principalKey, principal.UsuarioId, archivoIds, ahora, ct).ConfigureAwait(false);
        switch (r.Estado)
        {
            case ReintentarLoteEstado.Reintentado:
            case ReintentarLoteEstado.YaReintentando:
                var dto = await lectura.PorIdAsync(principal, loteId, ct).ConfigureAwait(false);
                return dto is null
                    ? Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado)
                    : ResultadoRevision<LoteCargaDocumentosDto>.Exito(dto);
            case ReintentarLoteEstado.Expirado:
                return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);
            case ReintentarLoteEstado.NoReintentable:
                return Falla(CargaDocumentosErrores.LoteNoReintentable, CargaDocumentosErrores.MensajeLoteNoReintentable);
            case ReintentarLoteEstado.LoteActivo:
                return new ResultadoRevision<LoteCargaDocumentosDto>(
                    null, new CargaDocumentosError(CargaDocumentosErrores.LoteActivo, CargaDocumentosErrores.MensajeLoteActivo, r.LoteActivoId));
            default:
                return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);
        }
    }

    private static ResultadoRevision<LoteCargaDocumentosDto> Falla(string codigo, string mensaje) =>
        ResultadoRevision<LoteCargaDocumentosDto>.Falla(codigo, mensaje);
}

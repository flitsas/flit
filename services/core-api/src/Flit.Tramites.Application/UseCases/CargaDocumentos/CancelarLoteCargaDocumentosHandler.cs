using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

public sealed record CancelarLoteCargaDocumentosResultado(bool Ok, CargaDocumentosError? Error)
{
    internal static CancelarLoteCargaDocumentosResultado Exito { get; } = new(true, null);
}

/// <summary>
/// Épica #14676 (HU #14999, ADR-0100 §11) — cancela un lote propio NO confirmado: en una transacción destruye la clave del lote
/// (borrado criptográfico de los temporales), anula ubicación y OCR de sus archivos y lo deja «cancelado» con <c>lote_cancelado</c> en
/// la auditoría; después intenta el borrado best-effort de los objetos. Un lote ajeno responde igual que uno inexistente
/// (<c>lote_no_encontrado</c>); cancelar un lote ya cancelado es un éxito sin efectos; uno que se está confirmando o ya terminó
/// responde <c>lote_no_cancelable</c>. El endpoint <c>POST /lotes/{id}/cancelar</c> es de la HU 3.3: solo debe invocar este handler.
/// </summary>
/// <remarks>Uso de ejemplo: <c>var r = await handler.HandleAsync(principal, loteId, ct); // r.Ok</c></remarks>
public sealed class CancelarLoteCargaDocumentosHandler(
    ICargaDocumentosLoteRepository repositorio,
    ICargaDocumentosTemporales temporales,
    TimeProvider? reloj = null,
    LicenciasOt.LicenciasOtContextoFresco? licencias = null)
{
    public async Task<CancelarLoteCargaDocumentosResultado> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return NoEncontrado();

        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();
        var r = await repositorio.CancelarAsync(loteId, tenantId, principalKey, principal.UsuarioId, ahora, ct).ConfigureAwait(false);
        switch (r.Estado)
        {
            case CancelarLoteCargaEstado.Cancelado:
                licencias?.Olvidar(loteId); // HU #15066: la foto fresca de un lote cancelado no se retiene
                if (r.Purga is { } purga)
                    temporales.Descartar(purga.RutasAlmacen);
                return CancelarLoteCargaDocumentosResultado.Exito;
            case CancelarLoteCargaEstado.YaCancelado:
                return CancelarLoteCargaDocumentosResultado.Exito;
            case CancelarLoteCargaEstado.NoCancelable:
                return new CancelarLoteCargaDocumentosResultado(
                    false, new CargaDocumentosError(CargaDocumentosErrores.LoteNoCancelable, CargaDocumentosErrores.MensajeNoCancelable));
            default:
                return NoEncontrado();
        }
    }

    private static CancelarLoteCargaDocumentosResultado NoEncontrado() => new(
        false, new CargaDocumentosError(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado));
}

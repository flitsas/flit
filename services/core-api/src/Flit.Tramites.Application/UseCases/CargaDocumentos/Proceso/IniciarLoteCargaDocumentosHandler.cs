using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>
/// Épica #14676 (HU #15001, ADR-0100 §5.5) — PUNTO DE ENTRADA del análisis: pasa el lote del usuario de <c>subiendo</c> a
/// <c>en_cola</c> para que el worker lo tome. Idempotente (un lote ya en cola o analizándose devuelve éxito) y solo del dueño y
/// de su compañía (otro recibe «no encontramos esta carga»). El endpoint <c>POST /lotes/{id}/iniciar</c> es de la HU 3.3: este
/// handler es lo que ese endpoint llama.
/// </summary>
public sealed class IniciarLoteCargaDocumentosHandler(ICargaDocumentosProcesoRepository repositorio, TimeProvider? reloj = null)
{
    public async Task<CargaDocumentosError?> HandleAsync(CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return NoEncontrado();

        var estado = await repositorio
            .IniciarAsync(loteId, tenantId, principalKey, (reloj ?? TimeProvider.System).GetUtcNow(), ct).ConfigureAwait(false);
        return estado switch
        {
            IniciarLoteCargaEstado.Iniciado => null,
            IniciarLoteCargaEstado.SinArchivos => new CargaDocumentosError(CargaDocumentosErrores.LoteSinArchivos, CargaDocumentosErrores.MensajeLoteSinArchivos),
            IniciarLoteCargaEstado.NoAdmite => new CargaDocumentosError(CargaDocumentosErrores.LoteNoAdmiteArchivos, CargaDocumentosErrores.MensajeNoAdmiteArchivos),
            _ => NoEncontrado(),
        };
    }

    private static CargaDocumentosError NoEncontrado() =>
        new(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);
}

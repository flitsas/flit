using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14997) — lectura del lote del propio principal: por id o el activo (rehidrata la tarjeta tras recargar la
/// página). Un lote de otra persona o de otra compañía devuelve <c>null</c> (HTTP 404, nunca 403: no se confirma que exista).
/// El avance detallado y la revisión son de F3.
/// </summary>
public sealed class GetLoteCargaDocumentosHandler(
    ICargaDocumentosLoteRepository repositorio,
    ICargaDocumentosOcrSwitch ocrSwitch,
    ICargaDocumentosConfirmacionRepository? confirmacion = null)
{
    public async Task<LoteCargaDocumentosDto?> PorIdAsync(CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return null;

        var lote = await repositorio.ObtenerDelPrincipalAsync(loteId, tenantId, principalKey, ct).ConfigureAwait(false);
        return lote is null ? null : await ADtoAsync(lote, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// HU #15066 — tipo (<c>documentos</c> | <c>licencias_ot</c>) del lote PROPIO, sin armar el DTO (una sola lectura). <c>null</c> si no
    /// existe o es de otra persona o compañía. Lo usan las rutas para responder 404 indistinguible ante un lote de otro tipo.
    /// </summary>
    public async Task<string?> TipoAsync(CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return null;

        return (await repositorio.ObtenerDelPrincipalAsync(loteId, tenantId, principalKey, ct).ConfigureAwait(false))?.Kind;
    }

    /// <summary>Lote activo del principal en la compañía con la que trabaja, o <c>null</c> (HTTP 204).</summary>
    public async Task<LoteCargaDocumentosDto?> ActivoAsync(CargaDocumentosPrincipal principal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return null;

        var lote = await repositorio.ObtenerActivoAsync(principalKey, ct).ConfigureAwait(false);
        // El índice único es por principal en cualquier compañía; el lote de otra compañía no se muestra aquí.
        return lote is null || lote.TenantId != tenantId ? null : await ADtoAsync(lote, ct).ConfigureAwait(false);
    }

    private async Task<LoteCargaDocumentosDto> ADtoAsync(Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosBatch lote, CancellationToken ct)
    {
        var settings = await repositorio.ObtenerSettingsAsync(ct).ConfigureAwait(false);
        var config = await ocrSwitch.GetAsync(ct).ConfigureAwait(false);
        // El avance de la confirmación se cuenta solo cuando el lote ya confirmó (una consulta agregada; el polling del resto no la paga).
        var avance = confirmacion is not null && lote.ConfirmedAt is not null
            ? await confirmacion.ObtenerAvanceConfirmacionAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false)
            : null;
        return LoteCargaDocumentosDto.Desde(lote, settings, config.MaxZipMb, avance);
    }
}

using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;

/// <summary>
/// Épica #14676 (HU #15004, ADR-0100 §7) — revalida, en el momento de adjuntar, que el DUEÑO del lote conserva acceso al trámite
/// destino: sigue activo y sin suspensión en la compañía, el trámite existe y es de su alcance (compañía, o bandeja y alcance de
/// clientes del OT). El worker no tiene JWT: lee todo por el id del dueño guardado en el lote. Falla cerrado.
/// </summary>
public interface ICargaDocumentosAccesoDueno
{
    /// <param name="lote">Lote en confirmación (compañía del lote, dueño y rol con el que lo creó).</param>
    /// <param name="instanceId">Trámite destino.</param>
    /// <param name="instanceTenantId">Compañía REAL del trámite (el OT ve trámites de varias compañías cliente).</param>
    Task<bool> TieneAccesoAsync(CargaDocumentosBatch lote, Guid instanceId, Guid instanceTenantId, CancellationToken ct = default);
}

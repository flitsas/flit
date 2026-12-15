namespace Flit.Tramites.Domain.Repositories;

/// <summary>Licencia de Tránsito vigente (no histórica) de un trámite. <c>Source</c>/<c>Provider</c> dicen quién la cargó (OT, compañía, FLITO).</summary>
public sealed record LicenciaVigenteLectura(
    Guid AttachmentId, string Filename, long SizeBytes, string Source, string? Provider, DateTimeOffset UploadedAt, Guid? UploadedBy);

/// <summary>Estado actual de un trámite del lote de licencias del OT y su licencia vigente, si la tiene.</summary>
public sealed record LicenciaTramiteLectura(Guid Id, Guid TenantId, string Status, LicenciaVigenteLectura? Vigente);

/// <summary>
/// Épica #14676 (HU #15066, ADR-0100 adenda) — lectura LEAN del estado y de la licencia vigente de varios trámites de VARIAS
/// compañías cliente (el OT), en UNA consulta por tabla y sin RLS, siempre acotada al par (id, tenant) de cada referencia. Quien
/// llama ya resolvió esas referencias como el conjunto congelado del lote (visibles para el dueño).
/// </summary>
public interface ICargaLicenciasOtLector
{
    Task<IReadOnlyList<LicenciaTramiteLectura>> LeerAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs, CancellationToken ct = default);
}

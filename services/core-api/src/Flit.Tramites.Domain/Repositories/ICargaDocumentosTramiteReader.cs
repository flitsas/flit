namespace Flit.Tramites.Domain.Repositories;

/// <summary>Datos del trámite que el lote congela para el cruce de la revisión.</summary>
public sealed record TramiteDatosLote(Guid Id, string ProcedureId, string? Vin);

/// <summary>Trámite hallado por ID o placa ANTES de filtrar por visibilidad: nunca se muestra a quien llama.</summary>
public sealed record TramiteCandidato(Guid Id, Guid TenantId, string ReferenceNumber, string? Plate);

/// <summary>
/// Épica #14676 (HU #14997) — lecturas lean de trámites para armar el lote. Una consulta por llamada, sin N+1.
/// </summary>
public interface ICargaDocumentosTramiteReader
{
    /// <summary>Tipo de trámite y VIN de trámites YA visibles para el principal (acotado por id y tenant de cada referencia).</summary>
    Task<IReadOnlyList<TramiteDatosLote>> LeerDatosAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs, bool cruzaTenants, CancellationToken ct = default);

    /// <summary>
    /// Candidatos por ID de negocio o placa (ya normalizados a mayúsculas). Solo devuelve ids: quien llama los pasa por
    /// <c>ICargaDocumentosVisibilidad</c> y descarta lo que el principal no ve, así que el resultado no se expone.
    /// <paramref name="tenantId"/> acota la búsqueda (Gestor, Super Admin); <c>null</c> solo para el OT (varias compañías cliente).
    /// </summary>
    Task<IReadOnlyList<TramiteCandidato>> BuscarCandidatosAsync(
        IReadOnlyCollection<string> referencias,
        IReadOnlyCollection<string> placas,
        Guid? tenantId,
        bool cruzaTenants,
        CancellationToken ct = default);
}

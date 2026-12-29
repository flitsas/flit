namespace Flit.Admin.Domain.Companies.MandateSigners;

/// <summary>
/// HU #15258 — escrituras y búsquedas propias del Mandatario de FLIT (ficha única sin organismo). La ficha y su estado
/// de identidad se leen con <see cref="IMandateSignerReader.GetByIdAsync"/>. Cada escritura deja su fila en
/// <c>admin.tenant_config_audit_logs</c> a nombre de la compañía Plataforma, en la misma transacción.
/// </summary>
public interface IFlitMandateSignerStore
{
    /// <summary>
    /// Compañía Plataforma (<c>identity.tenants</c> de tipo <c>FLIT</c>, activa, la más antigua). Ahí se registran la
    /// auditoría y la validación de identidad del Mandatario de FLIT. <c>null</c> si el ambiente no la tiene.
    /// </summary>
    Task<Guid?> GetPlatformTenantIdAsync(CancellationToken cancellationToken = default);

    /// <summary>Hay otra ficha de FLIT no eliminada (activa o inactiva) con ese tipo y número de documento.</summary>
    Task<bool> ExistsByDocumentAsync(
        string documentType, string documentNumber, Guid? excludeId, CancellationToken cancellationToken = default);

    /// <summary>Fichas de FLIT no eliminadas: activas primero, luego por nombre.</summary>
    Task<IReadOnlyList<Guid>> ListIdsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// HU #15259 — compañías asignadas a la ficha (HU #15263), por nombre, para el aviso de «el enlace vale para…».
    /// </summary>
    Task<IReadOnlyList<FlitMandateSignerCompanyName>> ListCompanyNamesAsync(
        Guid id, CancellationToken cancellationToken = default);

    /// <exception cref="FlitMandateSignerDuplicateException">Carrera contra el índice único por documento.</exception>
    Task<Guid> CreateAsync(SaveFlitMandateSignerData data, CancellationToken cancellationToken = default);

    /// <summary><c>false</c> si no existe, no es de FLIT, está inactiva o eliminada.</summary>
    /// <exception cref="FlitMandateSignerDuplicateException">Carrera contra el índice único por documento.</exception>
    Task<bool> UpdateAsync(Guid id, SaveFlitMandateSignerData data, CancellationToken cancellationToken = default);

    /// <summary><c>false</c> si no existe, no es de FLIT, ya está inactiva o eliminada.</summary>
    /// <summary>Vuelve a activar la ficha; conserva sus compañías. <c>false</c> si no existe o ya estaba activa.</summary>
    Task<bool> ReactivateAsync(
        Guid id, Guid platformTenantId, Guid? changedBy, CancellationToken cancellationToken = default);

    Task<bool> InactivateAsync(
        Guid id, Guid platformTenantId, Guid? changedBy, CancellationToken cancellationToken = default);
}

/// <summary>Compañía asociada al Mandatario de FLIT.</summary>
public sealed record FlitMandateSignerCompanyName(Guid CompanyTenantId, string Name);

/// <summary>Datos ya validados de la ficha. <c>DocumentNumber</c>/<c>Email</c> son PII: no loguear.</summary>
public sealed record SaveFlitMandateSignerData(
    Guid PlatformTenantId,
    string FullName,
    string DocumentType,
    string DocumentNumber,
    string Email,
    string IntegrityHash,
    DateTimeOffset RegisteredAt,
    string ValidityKind,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    Guid? ActorId);

/// <summary>Ya hay un Mandatario de FLIT con esa identificación (409). El mensaje no lleva el documento.</summary>
public sealed class FlitMandateSignerDuplicateException : Exception
{
    public const string DefaultMessage = "Ya existe un Mandatario de FLIT con esa identificación.";

    public FlitMandateSignerDuplicateException()
        : base(DefaultMessage)
    {
    }

    public FlitMandateSignerDuplicateException(string message)
        : base(message)
    {
    }

    public FlitMandateSignerDuplicateException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>
/// Persistencia de lotes y filas de plantilla OT (HU #15293).
/// Tablas globales en <c>admin</c>. No toca <c>admin.persona_natural_tariffs</c>.
/// </summary>
public interface IOtTariffImportRepository
{
    Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default);

    Task<(bool Exists, string? Code)> GetTransitOfficeAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, Guid>> GetClassIdsByCodeAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<string>> GetTemplateProcedureCodesAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, Guid>> GetActiveProcedureTypeIdsByCodeAsync(
        CancellationToken cancellationToken = default);

    Task<OtTariffImportItem> SaveRejectedAsync(
        Guid transitOfficeId,
        short year,
        string filename,
        string title,
        string officeCode,
        Guid? actorId,
        CancellationToken cancellationToken = default);

    Task<OtTariffImportItem> SavePreviewAsync(
        Guid transitOfficeId,
        short year,
        string filename,
        string title,
        string officeCode,
        IReadOnlyList<OtTariffRowDraft> rows,
        Guid? actorId,
        CancellationToken cancellationToken = default);

    Task<OtTariffImportItem?> GetImportAsync(
        Guid transitOfficeId,
        short year,
        Guid importId,
        CancellationToken cancellationToken = default);

    Task<OtTariffImportItem> ConfirmAsync(
        Guid transitOfficeId,
        short year,
        Guid importId,
        Guid? actorId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Historial de lotes del organismo × año, más recientes primero.
    /// Tope <see cref="OtTariffTemplateCatalog.MaxImportHistory"/> (B7).
    /// </summary>
    Task<IReadOnlyList<OtTariffImportItem>> ListImportsAsync(
        Guid transitOfficeId,
        short year,
        CancellationToken cancellationToken = default);
}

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

    /// <summary>Código activo de la plantilla → nombre del trámite.</summary>
    Task<IReadOnlyDictionary<string, string>> GetTemplateProcedureNamesAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, Guid>> GetActiveProcedureTypeIdsByCodeAsync(
        CancellationToken cancellationToken = default);

    Task SaveRejectedAsync(
        Guid transitOfficeId,
        short year,
        string filename,
        string title,
        string officeCode,
        string sourceFormat,
        Guid? actorId,
        CancellationToken cancellationToken = default);

    /// <summary>Compara el archivo con lo vigente y guarda lote, filas y cobros sin publicarlos.</summary>
    Task<OtTariffImportDetailItem> SavePreviewAsync(
        Guid transitOfficeId,
        short year,
        OtTariffPreviewDraft draft,
        Guid? actorId,
        CancellationToken cancellationToken = default);

    /// <summary>Lote con los avisos de su vista previa; null si no es de ese organismo × año.</summary>
    Task<OtTariffImportDetailItem?> GetImportDetailAsync(
        Guid transitOfficeId,
        short year,
        Guid importId,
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

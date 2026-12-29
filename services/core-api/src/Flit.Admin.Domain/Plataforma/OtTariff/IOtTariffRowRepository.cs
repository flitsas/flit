namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>
/// Lectura de filas vigentes, corrección de TOTAL y lookup cotizable (HU #15294).
/// Tablas globales en <c>admin</c>. No toca <c>admin.persona_natural_tariffs</c>.
/// </summary>
public interface IOtTariffRowRepository
{
    Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default);

    Task<bool> TransitOfficeExistsAsync(Guid transitOfficeId, CancellationToken cancellationToken = default);

    Task<bool> GetChargesTaxOrSemaforizacionAsync(
        Guid transitOfficeId,
        short year,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Filas vigentes del organismo × año, incluidas variantes y SIN TIPO ACTIVO.
    /// Tope <see cref="OtTariffTemplateCatalog.MaxCurrentRows"/> (B7).
    /// </summary>
    Task<IReadOnlyList<OtTariffRowItem>> ListCurrentRowsAsync(
        Guid transitOfficeId,
        short year,
        CancellationToken cancellationToken = default);

    Task<OtTariffRowItem?> GetCurrentRowAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        CancellationToken cancellationToken = default);

    Task<OtTariffRowItem> UpdateTotalAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        long totalCop,
        long rowVersion,
        Guid? actorId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fila base cotizable: tipo activo, misma clase, variante vacía, total_cop &gt; 0.
    /// </summary>
    Task<OtTariffQuoteMatch?> FindQuotableAsync(
        Guid transitOfficeId,
        short year,
        Guid procedureTypeId,
        Guid vehicleTariffClassId,
        CancellationToken cancellationToken = default);
}

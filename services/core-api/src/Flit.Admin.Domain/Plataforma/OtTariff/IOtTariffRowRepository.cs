namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>
/// Filas vigentes, sus escrituras a mano y lookup cotizable (HU #15294 y #15317).
/// Tablas globales en <c>admin</c>. No toca <c>admin.persona_natural_tariffs</c>.
/// </summary>
public interface IOtTariffRowRepository
{
    Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default);

    /// <summary>Null si el organismo no existe.</summary>
    Task<(string Name, string? Code)?> GetTransitOfficeAsync(
        Guid transitOfficeId, CancellationToken cancellationToken = default);

    Task<OtTariffRowOptions> GetOptionsAsync(CancellationToken cancellationToken = default);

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
        Guid actorId,
        CancellationToken cancellationToken = default);

    /// <summary>Crea la fila ya vigente y con origen manual.</summary>
    Task<OtTariffRowItem> CreateAsync(
        Guid transitOfficeId,
        short year,
        OtTariffRowDraft data,
        Guid actorId,
        CancellationToken cancellationToken = default);

    /// <summary>Reemplaza los datos de la fila. Si no cambia nada, no escribe.</summary>
    Task<OtTariffRowItem> UpdateAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        OtTariffRowDraft data,
        long rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default);

    /// <summary>La fila deja de estar vigente y queda en la base como historial.</summary>
    Task RetireAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        long rowVersion,
        Guid actorId,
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

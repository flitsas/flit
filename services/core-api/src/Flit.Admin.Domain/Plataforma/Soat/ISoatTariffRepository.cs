namespace Flit.Admin.Domain.Plataforma.Soat;

public sealed record SoatBandItem(
    Guid Id,
    string Code,
    string Name,
    int MinCc,
    int? MaxCc,
    bool IsActive,
    long RowVersion,
    DateTimeOffset UpdatedAt,
    bool HasTariffs);

public sealed record SoatBandUpdate(string Name, int MinCc, int? MaxCc, bool IsActive, long? RowVersion);

public sealed record SoatClassItem(Guid Id, string Code, string Name, bool IsActive);

public sealed record SoatTariffItem(
    Guid VehicleTariffClassId,
    Guid SoatDisplacementBandId,
    long AmountCop,
    long RowVersion,
    DateTimeOffset UpdatedAt);

/// <summary><paramref name="AmountCop"/> null retira la prima.</summary>
public sealed record SoatTariffChange(
    Guid VehicleTariffClassId,
    Guid SoatDisplacementBandId,
    long? AmountCop,
    long? RowVersion);

public enum SoatTariffLookupStatus
{
    Disponible,
    SinCilindraje,
    SinTramo,
    SinTarifa,
}

/// <summary>
/// Prima para el motor F4a. El monto y la fila usada solo vienen si está disponible; el id es interno y no sale por la API.
/// </summary>
public sealed record SoatTariffLookup(SoatTariffLookupStatus Status, long? AmountCop, Guid? TariffId);

/// <summary>Tramos de cilindraje y primas de renovación SOAT (HU #15298). Tablas globales, sin compañía.</summary>
public interface ISoatTariffRepository
{
    Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default);

    /// <summary>Tramos activos e inactivos, por límite inferior.</summary>
    Task<IReadOnlyList<SoatBandItem>> ListBandsAsync(CancellationToken cancellationToken = default);

    Task<SoatBandItem> CreateBandAsync(
        string code,
        string name,
        int minCc,
        int? maxCc,
        Guid actorId,
        CancellationToken cancellationToken = default);

    Task<SoatBandItem> UpdateBandAsync(
        Guid id,
        SoatBandUpdate update,
        Guid actorId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SoatClassItem>> ListClassesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SoatTariffItem>> ListTariffsAsync(short year, CancellationToken cancellationToken = default);

    /// <summary>
    /// Guarda todo el lote o nada. <paramref name="validatedBands"/> son los tramos con que se validó: si alguno
    /// cambió de límites o de estado desde entonces, no se guarda.
    /// </summary>
    Task SaveTariffsAsync(
        short year,
        IReadOnlyList<SoatTariffChange> changes,
        IReadOnlyDictionary<Guid, SoatBandItem> validatedBands,
        Guid actorId,
        CancellationToken cancellationToken = default);

    /// <summary>Nunca lanza ni devuelve 0 por falta de datos: dice qué falta.</summary>
    Task<SoatTariffLookup> FindTariffAsync(
        short year,
        Guid vehicleTariffClassId,
        int? displacementCc,
        CancellationToken cancellationToken = default);
}

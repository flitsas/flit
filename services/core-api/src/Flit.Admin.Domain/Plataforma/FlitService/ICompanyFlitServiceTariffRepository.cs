namespace Flit.Admin.Domain.Plataforma.FlitService;

/// <summary>Compañía a la que se le cargan los valores.</summary>
public sealed record FlitServiceCompany(string Name, bool IsPersonaNatural);

/// <summary>Un tipo de trámite con su valor del año; sin valor, los tres últimos son null.</summary>
public sealed record FlitServiceTariffItem(
    Guid ProcedureTypeId,
    string Code,
    string Name,
    string Family,
    bool IsActive,
    long? AmountCop,
    long? RowVersion,
    DateTimeOffset? UpdatedAt);

/// <summary><paramref name="AmountCop"/> null retira el valor.</summary>
public sealed record FlitServiceTariffChange(Guid ProcedureTypeId, long? AmountCop, long? RowVersion);

/// <summary>Valor cargado y su fila. El id es interno: no sale por la API.</summary>
public sealed record FlitServiceAmount(Guid TariffId, long AmountCop);

/// <summary>
/// Servicio FLIT por compañía, tipo y año (HU #15297). Toda operación recibe la compañía y filtra por ella:
/// la política RLS no protege a una aplicación dueña de la tabla (SF-2, SF-9).
/// </summary>
public interface ICompanyFlitServiceTariffRepository
{
    Task<FlitServiceCompany?> GetCompanyAsync(Guid tenantId, CancellationToken cancellationToken = default);

    Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default);

    /// <summary>Estado (activo o no) de los tipos pedidos que existen, en una sola consulta.</summary>
    Task<IReadOnlyDictionary<Guid, bool>> GetProcedureTypesAsync(
        IReadOnlyCollection<Guid> procedureTypeIds,
        CancellationToken cancellationToken = default);

    /// <summary>Todos los tipos activos y los inactivos que conservan valor, por familia y nombre.</summary>
    Task<IReadOnlyList<FlitServiceTariffItem>> ListAsync(
        Guid tenantId,
        short year,
        CancellationToken cancellationToken = default);

    /// <summary>Guarda todo el lote o nada.</summary>
    Task SaveAsync(
        Guid tenantId,
        short year,
        IReadOnlyList<FlitServiceTariffChange> changes,
        Guid actorId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Valor para el motor F4a. Null = la compañía no lo tiene para ese año y tipo, y el rubro sale No disponible;
    /// 0 es un valor cargado («sin costo»). No hereda de la empresa padre ni mira Persona Natural.
    /// </summary>
    Task<FlitServiceAmount?> FindAmountAsync(
        Guid tenantId,
        short year,
        Guid procedureTypeId,
        CancellationToken cancellationToken = default);
}

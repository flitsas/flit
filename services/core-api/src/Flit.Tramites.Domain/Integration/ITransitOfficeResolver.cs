namespace Flit.Tramites.Domain.Integration;

/// <summary>OT del catálogo FLIT resuelto para vincular al trámite (id + code + name + city).</summary>
public sealed record ResolvedTransitOffice(Guid Id, string Code, string Name, string? CityCode, string? CityName = null);

/// <summary>
/// Puerto para resolver un organismo de tránsito HABILITADO de la empresa a partir del nombre que
/// devuelve el RUNT (B11, HU #10659). En traspaso el OT ya viene fijado por el RUNT: tras hidratar
/// <c>transit_office_name</c> en el preflight, se resuelve contra los OT habilitados de la empresa
/// (grants + catálogo) para poblar también <c>transit_office_id</c>. Desacopla el módulo de trámites
/// del de Admin (mismo patrón que <see cref="IRnmcRequirementPolicy"/>). El match es por nombre,
/// case-insensitive (misma regla que <c>runtSuggestion</c> en el frontend).
/// </summary>
public interface ITransitOfficeResolver
{
    /// <summary>
    /// Devuelve el OT habilitado cuyo nombre coincide (case-insensitive) con
    /// <paramref name="transitOfficeName"/>, o <c>null</c> si el nombre RUNT no corresponde a ningún
    /// OT habilitado de la empresa (en cuyo caso NO se debe inventar un <c>transit_office_id</c>).
    /// </summary>
    Task<ResolvedTransitOffice?> ResolveEnabledByNameAsync(
        Guid tenantId,
        string transitOfficeName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// HU #11199 — devuelve el OT habilitado con ese <paramref name="transitOfficeId"/>, o <c>null</c>
    /// si no existe, si está INACTIVO en el catálogo o si la empresa no lo tiene habilitado. Es la
    /// contraparte por id de <see cref="ResolveEnabledByNameAsync"/>: la usa el paso 1 del wizard, donde
    /// el operador elige la secretaría de una lista y hay que confirmar en el servidor que sigue siendo
    /// elegible (la lista pudo cargarse antes de que un administrador revocara el grant o la desactivara).
    /// </summary>
    Task<ResolvedTransitOffice?> ResolveEnabledByIdAsync(
        Guid tenantId,
        Guid transitOfficeId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Bug #15233 — entrada del catálogo por id, SIN filtrar por grant (solo para derivar código, nombre y
    /// ciudad del organismo elegido; no habilita nada). Por defecto: no hay catálogo → <c>null</c>.
    /// </summary>
    Task<ResolvedTransitOffice?> FindInCatalogByIdAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ResolvedTransitOffice?>(null);

    /// <summary>
    /// Indica si el nombre RUNT corresponde a algún organismo del CATÁLOGO, sin filtrar por grant del
    /// tenant ni por activo (a diferencia de <see cref="ResolveEnabledByNameAsync"/>). Permite distinguir
    /// «el nombre no casa con ningún OT» (el gestor lo asigna) de «es un OT real pero no habilitado»
    /// (la integración debe fallar). Implementación por defecto: no hay catálogo → <c>false</c>.
    /// </summary>
    Task<bool> ExistsInCatalogByNameAsync(
        string transitOfficeName,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    /// <summary>
    /// ADR-0084 — devuelve el OT habilitado cuyo código del catálogo es <paramref name="transitOfficeCode"/>, con el mismo
    /// criterio que <see cref="ResolveEnabledByNameAsync"/> (grant de la lista efectiva + catálogo activo), o <c>null</c>.
    /// Lo usa la creación de borradores desde Diagnóstico cuando el nombre RUNT no casa y su réplica sí identificó el
    /// organismo por código. Implementación por defecto: no resuelve nada (fail-closed para los dobles de prueba).
    /// </summary>
    Task<ResolvedTransitOffice?> ResolveEnabledByCodeAsync(
        Guid tenantId,
        string transitOfficeCode,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ResolvedTransitOffice?>(null);
}

/// <summary>
/// Implementación que NUNCA resuelve un OT — default seguro para tests de dominio/aplicación que no
/// ejercitan la vinculación contra el catálogo de la empresa.
/// </summary>
public sealed class NullTransitOfficeResolver : ITransitOfficeResolver
{
    public static NullTransitOfficeResolver Instance { get; } = new();

    public Task<ResolvedTransitOffice?> ResolveEnabledByNameAsync(
        Guid tenantId,
        string transitOfficeName,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ResolvedTransitOffice?>(null);

    public Task<ResolvedTransitOffice?> ResolveEnabledByIdAsync(
        Guid tenantId,
        Guid transitOfficeId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ResolvedTransitOffice?>(null);

    public Task<ResolvedTransitOffice?> ResolveEnabledByCodeAsync(
        Guid tenantId,
        string transitOfficeCode,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ResolvedTransitOffice?>(null);
}

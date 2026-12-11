using Flit.Admin.Application.Companies.Hierarchy;
using Flit.Admin.Domain.Companies;

namespace Flit.Admin.Application.Companies.Children.BulkSetChildCompanyStatus;

/// <summary>Cuerpo de <c>POST .../children/status/bulk</c> (HU #14953).</summary>
public sealed record BulkSetChildCompanyStatusRequest(IReadOnlyList<Guid>? ChildTenantIds, bool EstadoActivo);

public sealed class BulkSetChildCompanyStatusCommand
{
    public required Guid HeadTenantId { get; init; }

    public required IReadOnlyList<Guid> ChildTenantIds { get; init; }

    public required bool EstadoActivo { get; init; }

    public Guid? ChangedBy { get; init; }
}

public enum BulkSetChildCompanyStatusOutcome
{
    Updated,

    /// <summary>Lista vacía o por encima del tope (HTTP 422).</summary>
    Invalid,

    /// <summary>Alguna compañía no es hija de la cabeza (HTTP 403); no se cambia nada.</summary>
    Forbidden,

    /// <summary>Alguna compañía no existe (HTTP 404); no se cambia nada.</summary>
    NotFound,
}

public sealed class BulkSetChildCompanyStatusResult
{
    private BulkSetChildCompanyStatusResult(
        BulkSetChildCompanyStatusOutcome outcome,
        IReadOnlyList<CompanyListItem> companies,
        string? error)
    {
        Outcome = outcome;
        Companies = companies;
        Error = error;
    }

    public BulkSetChildCompanyStatusOutcome Outcome { get; }

    public IReadOnlyList<CompanyListItem> Companies { get; }

    public string? Error { get; }

    public static BulkSetChildCompanyStatusResult Updated(IReadOnlyList<CompanyListItem> c) =>
        new(BulkSetChildCompanyStatusOutcome.Updated, c, null);

    public static BulkSetChildCompanyStatusResult Invalid(string error) =>
        new(BulkSetChildCompanyStatusOutcome.Invalid, [], error);

    public static BulkSetChildCompanyStatusResult Forbidden() =>
        new(BulkSetChildCompanyStatusOutcome.Forbidden, [], null);

    public static BulkSetChildCompanyStatusResult NotFound() =>
        new(BulkSetChildCompanyStatusOutcome.NotFound, [], null);
}

/// <summary>
/// HU #14953 — activar/desactivar varias hijas de una cabeza en una sola operación atómica.
/// Valida el parentesco de TODAS antes de escribir; el efecto por compañía es el del individual.
/// </summary>
public sealed class BulkSetChildCompanyStatusHandler
{
    public const int MaxChildren = 100;
    public const string EmptyCode = "CHILD_IDS_EMPTY";
    public const string TooManyCode = "CHILD_IDS_TOO_MANY";

    private readonly ICompanyHierarchyRepository _hierarchy;
    private readonly ICompanyWriteRepository _repository;

    public BulkSetChildCompanyStatusHandler(
        ICompanyHierarchyRepository hierarchy,
        ICompanyWriteRepository repository)
    {
        _hierarchy = hierarchy ?? throw new ArgumentNullException(nameof(hierarchy));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public async Task<BulkSetChildCompanyStatusResult> HandleAsync(
        BulkSetChildCompanyStatusCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var ids = command.ChildTenantIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return BulkSetChildCompanyStatusResult.Invalid(EmptyCode);
        }

        if (ids.Count > MaxChildren)
        {
            return BulkSetChildCompanyStatusResult.Invalid(TooManyCode);
        }

        foreach (var id in ids)
        {
            var guard = await GroupHeadParenthoodGuard
                .VerifyChildOfHeadAsync(command.HeadTenantId, id, _hierarchy, cancellationToken)
                .ConfigureAwait(false);
            if (!guard.IsAllowed)
            {
                return BulkSetChildCompanyStatusResult.Forbidden();
            }
        }

        var updated = await _repository
            .SetActiveManyAsync(ids, command.EstadoActivo, command.ChangedBy, cancellationToken)
            .ConfigureAwait(false);

        return updated is null
            ? BulkSetChildCompanyStatusResult.NotFound()
            : BulkSetChildCompanyStatusResult.Updated(updated);
    }
}

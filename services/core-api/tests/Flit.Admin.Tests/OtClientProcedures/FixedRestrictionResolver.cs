using Flit.Admin.Domain.Companies.TransitOffices;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>Resolver de prueba que devuelve siempre el mismo <see cref="OtClientRestriction"/> (null = sin restricción).</summary>
internal sealed class FixedRestrictionResolver(OtClientRestriction? restriction) : IOtUserClientScopeResolver
{
    public Task<OtClientRestriction?> GetRestrictionAsync(Guid transitOfficeId, CancellationToken cancellationToken = default) =>
        Task.FromResult(restriction);

    public Task<OtClientRestriction?> GetRestrictionForUserAsync(
        Guid userId, Guid transitOfficeId, CancellationToken cancellationToken = default) =>
        Task.FromResult(restriction);
}

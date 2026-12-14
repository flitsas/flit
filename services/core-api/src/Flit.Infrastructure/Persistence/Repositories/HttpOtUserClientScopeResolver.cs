using System.Security.Claims;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// <see cref="IOtUserClientScopeResolver"/> sobre el usuario del JWT de la petición en curso. Lee
/// <c>admin.ot_user_client_scopes</c> (sin RLS; el llamador ya está bajo <c>row_security = off</c> cuando
/// corresponde). El SuperAdmin no es usuario del OT: nunca se restringe. Sin petición HTTP o sin <c>sub</c>
/// (jobs, integraciones por API key) tampoco hay usuario al que restringir. Cachea por organismo durante la
/// petición (servicio scoped).
/// <para>Invariante de seguridad: devuelve <c>null</c> (sin restricción) cuando no hay autenticación ni <c>sub</c>
/// porque TODAS las rutas del OT exigen autenticación por política; los jobs y las integraciones por API key no son
/// usuarios del OT. Un proceso en segundo plano que actúa en nombre de un usuario debe usar
/// <see cref="GetRestrictionForUserAsync"/> con ese usuario, nunca <see cref="GetRestrictionAsync"/>.</para>
/// </summary>
internal sealed class HttpOtUserClientScopeResolver : IOtUserClientScopeResolver
{
    private const string SuperAdminRole = "SuperAdmin";

    private readonly FlitDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly Dictionary<Guid, OtClientRestriction?> _cache = [];

    public HttpOtUserClientScopeResolver(FlitDbContext db, IHttpContextAccessor http)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<OtClientRestriction?> GetRestrictionAsync(
        Guid transitOfficeId, CancellationToken cancellationToken = default)
    {
        var principal = _http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true || principal.IsInRole(SuperAdminRole))
        {
            return null;
        }

        if (!Guid.TryParse(principal.FindFirstValue("sub"), out var userId))
        {
            return null;
        }

        if (_cache.TryGetValue(transitOfficeId, out var cached))
        {
            return cached;
        }

        var restriction = await OtUserClientScopeReader
            .ReadAsync(_db, userId, transitOfficeId, cancellationToken).ConfigureAwait(false);
        _cache[transitOfficeId] = restriction;
        return restriction;
    }

    public Task<OtClientRestriction?> GetRestrictionForUserAsync(
        Guid userId, Guid transitOfficeId, CancellationToken cancellationToken = default) =>
        OtUserClientScopeReader.ReadAsync(_db, userId, transitOfficeId, cancellationToken);
}

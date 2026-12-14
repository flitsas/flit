using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence;

/// <summary>
/// Las tablas que necesita el alcance de compañías cliente de un usuario OT (HU #14962, ADR-0099): lo leen el resolver y el
/// hook de activación, y lo escribe el hook. Lo implementan los dos contextos (<c>FlitDbContext</c> en core-api e
/// <see cref="IdentityDbContext"/> en core-identity) para que la activación de una cuenta invitada escriba el alcance en el
/// MISMO SaveChanges que el alta del usuario, sin importar qué host atiende <c>POST /api/v1/auth/activate</c>.
/// </summary>
public interface IOtClientScopeDb
{
    DbSet<OtUserClientScopeEntity> OtUserClientScopes { get; }

    DbSet<OtUserClientScopeClientEntity> OtUserClientScopeClients { get; }

    DbSet<OtInvitationClientScopeClientEntity> OtInvitationClientScopeClients { get; }

    DbSet<OtInvitationClientScopeEntity> OtInvitationClientScopes { get; }

    DbSet<TransitOfficeProfile> TransitOfficeProfiles { get; }

    DbSet<User> Users { get; }
}

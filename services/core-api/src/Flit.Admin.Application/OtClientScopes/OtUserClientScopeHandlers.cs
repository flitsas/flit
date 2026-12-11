using Flit.Admin.Domain.Companies.TransitOffices;

namespace Flit.Admin.Application.OtClientScopes;

/// <summary>Resultado de validar/guardar un alcance de compañías.</summary>
public enum SetOtUserClientScopeStatus
{
    Ok,
    /// <summary>Modo fuera de <c>todos</c>|<c>especificos</c>|<c>excepto_reservados</c>.</summary>
    InvalidMode,
    /// <summary><c>especificos</c> sin ninguna compañía.</summary>
    Empty,
    /// <summary>Alguna compañía no es cliente visible del OT.</summary>
    InvalidClient,
    /// <summary>Nadie cambia su propio alcance.</summary>
    Self,
    /// <summary>El usuario no es del OT.</summary>
    UserNotFound,
    /// <summary>El actor está restringido y intenta ampliar: <c>todos</c>, <c>excepto_reservados</c> (si solo tiene lista) o compañías fuera de su alcance (403).</summary>
    ExceedsActor,
}

/// <summary>
/// Alcance del USUARIO que actúa (no del destinatario). Un actor restringido (<c>especificos</c>) no puede ampliar:
/// ni entregar <c>todos</c> ni compañías fuera de su propio alcance. Sin restricción (Admin OT sin alcance, Super Admin,
/// procesos sin usuario) devuelve <c>null</c> y nada cambia.
/// </summary>
public static class OtActorClientScope
{
    /// <returns><c>null</c> = sin restricción; una lista = solo esas compañías (vacía = ve nada, falla cerrado).</returns>
    public static async Task<OtClientRestriction?> GetRestrictionAsync(
        IOtUserClientScopeRepository repository,
        IOtUserClientScopeResolver? resolver,
        Guid otTenantId,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (resolver is null || actorUserId == Guid.Empty)
        {
            return null;
        }

        var office = await repository
            .ResolveTransitOfficeIdOfUserAsync(otTenantId, actorUserId, cancellationToken).ConfigureAwait(false);
        return office is null
            ? null
            : await resolver.GetRestrictionForUserAsync(actorUserId, office.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// ¿Lo que se quiere entregar excede el alcance del actor? Sin restricción da cualquier modo. Con lista (<c>Specific</c>):
    /// ni <c>todos</c> ni <c>excepto_reservados</c>, y <c>especificos</c> solo con ids de su lista. Con <c>ExceptReserved</c>:
    /// no da <c>todos</c>; sí <c>excepto_reservados</c>; y <c>especificos</c> solo con ids que alcanza (no reservados por otros).
    /// Un modo desconocido excede (falla cerrado).
    /// </summary>
    public static bool Exceeds(OtClientRestriction? actorRestriction, string? mode, IReadOnlyCollection<Guid> ids)
    {
        if (actorRestriction is null)
        {
            return false;
        }

        return mode switch
        {
            OtClientScopeModes.Especificos => ids.Any(i => !actorRestriction.Allows(i)),
            OtClientScopeModes.ExceptoReservados => actorRestriction.Kind != OtClientRestrictionKind.ExceptReserved,
            _ => true,
        };
    }
}

/// <summary>Alcance heredado del invitador (ver <see cref="ValidateOtInvitationClientScopeHandler.InheritFromActorAsync"/>).</summary>
public sealed record OtInheritedClientScope(bool Restricted, string Mode, IReadOnlyList<Guid> ClientTenantIds)
{
    /// <summary>¿Hay algo que guardar? <c>especificos</c> con lista, o el modo <c>excepto_reservados</c>.</summary>
    public bool IsDeliverable => Mode == OtClientScopeModes.ExceptoReservados || ClientTenantIds.Count > 0;

    /// <summary>Compatibilidad con la forma anterior <c>(restringido, ids)</c>.</summary>
    public void Deconstruct(out bool restricted, out IReadOnlyList<Guid> clientTenantIds)
    {
        restricted = Restricted;
        clientTenantIds = ClientTenantIds;
    }
}

public sealed record SetOtUserClientScopeCommand(
    Guid OtTenantId,
    Guid? TransitOfficeIdOverride,
    Guid TargetUserId,
    Guid ActorUserId,
    string? Mode,
    IReadOnlyCollection<Guid>? ClientTenantIds);

/// <summary>
/// Define qué compañías cliente puede ver/gestionar un usuario del OT. La autorización por rol (solo Admin OT y
/// Super Admin) la impone el endpoint; aquí viven las reglas de negocio: no editarse a uno mismo, mínimo una
/// compañía en <c>especificos</c> y solo compañías que el OT ve.
/// </summary>
public sealed class SetOtUserClientScopeHandler(
    IOtUserClientScopeRepository repository,
    IOtUserClientScopeResolver? actorScopeResolver = null)
{
    public async Task<SetOtUserClientScopeStatus> HandleAsync(
        SetOtUserClientScopeCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!OtClientScopeModes.IsValid(command.Mode))
        {
            return SetOtUserClientScopeStatus.InvalidMode;
        }

        if (command.TargetUserId == command.ActorUserId)
        {
            return SetOtUserClientScopeStatus.Self;
        }

        var office = await repository
            .ResolveTransitOfficeIdOfUserAsync(command.OtTenantId, command.TargetUserId, cancellationToken)
            .ConfigureAwait(false);
        if (office is null)
        {
            return SetOtUserClientScopeStatus.UserNotFound;
        }

        var ids = (command.ClientTenantIds ?? []).Where(i => i != Guid.Empty).Distinct().ToList();
        if (command.Mode != OtClientScopeModes.Especificos)
        {
            // 'todos' y 'excepto_reservados' no llevan lista: se ignora lo que mande el cliente.
            ids = [];
        }
        else if (ids.Count == 0)
        {
            return SetOtUserClientScopeStatus.Empty;
        }

        // Un actor restringido no puede ampliar: ni «todos» ni compañías fuera de su propio alcance.
        var actorRestriction = await OtActorClientScope
            .GetRestrictionAsync(repository, actorScopeResolver, command.OtTenantId, command.ActorUserId, cancellationToken)
            .ConfigureAwait(false);
        if (OtActorClientScope.Exceeds(actorRestriction, command.Mode, ids))
        {
            return SetOtUserClientScopeStatus.ExceedsActor;
        }

        if (command.Mode == OtClientScopeModes.Especificos)
        {
            var visible = (await repository
                    .ListClientCompaniesAsync(command.OtTenantId, command.TransitOfficeIdOverride, cancellationToken)
                    .ConfigureAwait(false))
                .Select(c => c.TenantId)
                .ToHashSet();
            if (ids.Exists(i => !visible.Contains(i)))
            {
                return SetOtUserClientScopeStatus.InvalidClient;
            }
        }

        await repository
            .SetAsync(command.OtTenantId, office.Value, command.TargetUserId, command.Mode!, ids, command.ActorUserId, cancellationToken)
            .ConfigureAwait(false);
        return SetOtUserClientScopeStatus.Ok;
    }
}

/// <summary>Validación del alcance que acompaña a una invitación (mismas reglas, sin usuario destino todavía).</summary>
public sealed class ValidateOtInvitationClientScopeHandler(
    IOtUserClientScopeRepository repository,
    IOtUserClientScopeResolver? actorScopeResolver = null)
{
    /// <summary>
    /// Alcance que hereda el invitado cuando quien invita está restringido y no manda <c>clientScope</c>: con lista, exactamente
    /// los clientes de quien invita; con <c>excepto_reservados</c>, el MODO (no una foto de ids). <c>Restricted=false</c> = quien
    /// invita no está restringido (el invitado queda en <c>todos</c>). Con <c>Restricted=true</c>, modo <c>especificos</c> y lista
    /// vacía (alcance huérfano) no hay nada que heredar: quien invita debe rechazar (falla cerrada), porque guardar «ninguna
    /// compañía» equivale a «todos».
    /// </summary>
    public async Task<OtInheritedClientScope> InheritFromActorAsync(
        Guid otTenantId, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var restriction = await OtActorClientScope
            .GetRestrictionAsync(repository, actorScopeResolver, otTenantId, actorUserId, cancellationToken)
            .ConfigureAwait(false);
        if (restriction is null)
        {
            return new OtInheritedClientScope(false, OtClientScopeModes.Todos, []);
        }

        return restriction.Kind == OtClientRestrictionKind.ExceptReserved
            ? new OtInheritedClientScope(true, OtClientScopeModes.ExceptoReservados, [])
            : new OtInheritedClientScope(true, OtClientScopeModes.Especificos, [.. restriction.Ids.Distinct()]);
    }

    /// <returns><see cref="SetOtUserClientScopeStatus.Ok"/> y la lista a guardar (vacía = todos).</returns>
    public Task<(SetOtUserClientScopeStatus Status, IReadOnlyList<Guid> ClientTenantIds)> HandleAsync(
        Guid otTenantId, Guid? transitOfficeIdOverride, string? mode, IReadOnlyCollection<Guid>? clientTenantIds,
        CancellationToken cancellationToken = default) =>
        HandleAsync(otTenantId, transitOfficeIdOverride, mode, clientTenantIds, Guid.Empty, cancellationToken);

    /// <param name="actorUserId">Quien invita: si está restringido no puede dar <c>todos</c> ni compañías fuera del suyo.</param>
    public async Task<(SetOtUserClientScopeStatus Status, IReadOnlyList<Guid> ClientTenantIds)> HandleAsync(
        Guid otTenantId, Guid? transitOfficeIdOverride, string? mode, IReadOnlyCollection<Guid>? clientTenantIds,
        Guid actorUserId, CancellationToken cancellationToken)
    {
        if (!OtClientScopeModes.IsValid(mode))
        {
            return (SetOtUserClientScopeStatus.InvalidMode, []);
        }

        var ids = mode == OtClientScopeModes.Especificos
            ? (clientTenantIds ?? []).Where(i => i != Guid.Empty).Distinct().ToList()
            : [];
        if (mode == OtClientScopeModes.Especificos && ids.Count == 0)
        {
            return (SetOtUserClientScopeStatus.Empty, []);
        }

        var actorRestriction = await OtActorClientScope
            .GetRestrictionAsync(repository, actorScopeResolver, otTenantId, actorUserId, cancellationToken)
            .ConfigureAwait(false);
        if (OtActorClientScope.Exceeds(actorRestriction, mode, ids))
        {
            return (SetOtUserClientScopeStatus.ExceedsActor, []);
        }

        if (mode != OtClientScopeModes.Especificos)
        {
            return (SetOtUserClientScopeStatus.Ok, []);
        }

        var visible = (await repository
                .ListClientCompaniesAsync(otTenantId, transitOfficeIdOverride, cancellationToken)
                .ConfigureAwait(false))
            .Select(c => c.TenantId)
            .ToHashSet();
        return ids.Exists(i => !visible.Contains(i))
            ? (SetOtUserClientScopeStatus.InvalidClient, [])
            : (SetOtUserClientScopeStatus.Ok, ids);
    }
}

public sealed class GetOtUserClientScopeHandler(IOtUserClientScopeRepository repository)
{
    /// <returns><c>null</c> si el usuario no es del OT (404).</returns>
    public async Task<OtUserClientScopeView?> HandleAsync(
        Guid otTenantId, Guid userId, CancellationToken cancellationToken = default)
    {
        var office = await repository
            .ResolveTransitOfficeIdOfUserAsync(otTenantId, userId, cancellationToken).ConfigureAwait(false);
        return office is null
            ? null
            : await repository.GetAsync(otTenantId, userId, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Quién reserva un cliente (solo nombre visible). <c>UserId = Guid.Empty</c> y nombre vacío = otro usuario sin identidad.</summary>
public sealed record OtClientReservedBy(Guid UserId, string Name);

/// <summary>
/// Compañías cliente elegibles para quien llama, si su propio alcance está restringido y de qué tipo
/// (<c>especificos</c> | <c>excepto_reservados</c>; <c>null</c> sin restricción), y quién reserva cada cliente.
/// </summary>
public sealed record OtClientCompaniesResult(
    IReadOnlyList<OtClientCompanyItem> Items,
    bool ActorRestricted,
    string? ActorScopeMode = null,
    IReadOnlyDictionary<Guid, IReadOnlyList<OtClientReservedBy>>? ReservedBy = null);

public sealed class ListOtClientCompaniesHandler(
    IOtUserClientScopeRepository repository,
    IOtUserClientScopeResolver? actorScopeResolver = null)
{
    public Task<IReadOnlyList<OtClientCompanyItem>> HandleAsync(
        Guid otTenantId, Guid? transitOfficeIdOverride, CancellationToken cancellationToken = default) =>
        repository.ListClientCompaniesAsync(otTenantId, transitOfficeIdOverride, cancellationToken);

    /// <summary>
    /// Lo que el llamador puede REPARTIR: con alcance restringido, solo sus propias compañías (no puede ampliar a otro usuario
    /// más allá de lo que él ve) y <c>ActorRestricted = true</c>; si no, todas las del OT. Con <paramref name="excludeUserId"/>
    /// (el usuario que se edita) «reservado por» no lo nombra. Un reservante cuyo alcance no cabe entero en el del actor
    /// restringido se devuelve sin identidad (no se filtran nombres fuera de su alcance).
    /// </summary>
    public async Task<OtClientCompaniesResult> HandleAsync(
        Guid otTenantId, Guid? transitOfficeIdOverride, Guid actorUserId, CancellationToken cancellationToken = default) =>
        await HandleAsync(otTenantId, transitOfficeIdOverride, actorUserId, null, cancellationToken).ConfigureAwait(false);

    public async Task<OtClientCompaniesResult> HandleAsync(
        Guid otTenantId, Guid? transitOfficeIdOverride, Guid actorUserId, Guid? excludeUserId,
        CancellationToken cancellationToken)
    {
        var items = await repository
            .ListClientCompaniesAsync(otTenantId, transitOfficeIdOverride, cancellationToken).ConfigureAwait(false);
        var restriction = await OtActorClientScope
            .GetRestrictionAsync(repository, actorScopeResolver, otTenantId, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        var visible = restriction is null ? items : [.. items.Where(c => restriction.Allows(c.TenantId))];
        var visibleIds = visible.Select(c => c.TenantId).ToHashSet();

        var reservers = await repository
            .ListReserversAsync(otTenantId, excludeUserId, cancellationToken).ConfigureAwait(false);
        var reservedBy = new Dictionary<Guid, List<OtClientReservedBy>>();
        foreach (var reserver in reservers)
        {
            var named = restriction is null
                || reserver.UserId == actorUserId
                || reserver.ClientTenantIds.All(restriction.Allows);
            var entry = named
                ? new OtClientReservedBy(reserver.UserId, reserver.Name)
                : new OtClientReservedBy(Guid.Empty, string.Empty);
            foreach (var clientId in reserver.ClientTenantIds.Where(visibleIds.Contains))
            {
                if (!reservedBy.TryGetValue(clientId, out var list))
                {
                    list = [];
                    reservedBy[clientId] = list;
                }

                list.Add(entry);
            }
        }

        var actorMode = restriction is null
            ? null
            : restriction.Kind == OtClientRestrictionKind.ExceptReserved
                ? OtClientScopeModes.ExceptoReservados
                : OtClientScopeModes.Especificos;
        return new OtClientCompaniesResult(
            visible,
            restriction is not null,
            actorMode,
            reservedBy.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<OtClientReservedBy>)kv.Value));
    }
}

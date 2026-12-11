using Flit.Modules.Security.Application.Auth.BulkInvitation;
using Flit.Modules.Security.Application.Auth.CancelInvitation;
using Flit.Modules.Security.Application.Auth.CreateInvitation;
using Flit.Modules.Security.Application.Auth.Network;
using Flit.Modules.Security.Application.Auth.ReactivateInvitation;
using Flit.Modules.Security.Application.Auth.ResendInvitation;
using Flit.Modules.Security.Application.Auth.UpdateInvitationRoles;
using Flit.Modules.Security.Application.Modules;
using Flit.Modules.Security.Application.PermissionOverrides;
using Flit.Modules.Security.Application.PermissionOverrides.GrantModule;
using Flit.Modules.Security.Application.Permissions;
using Flit.Modules.Security.Application.Roles;
using Flit.Modules.Security.Application.UserManagement.DeleteUser;
using Flit.Modules.Security.Application.UserManagement.RestoreUser;
using Flit.Modules.Security.Application.UserManagement.SuspendUser;
using Flit.Modules.Security.Application.UserManagement.UnsuspendUser;
using Flit.Modules.Security.Application.UserManagement.UpdateUser;
using Flit.Modules.Security.Application.UserRoles;
using Flit.Modules.Security.Application.UiPreferences.GetUserUiPreference;
using Flit.Modules.Security.Application.UiPreferences.UpsertUserUiPreference;
using Microsoft.Extensions.DependencyInjection;

namespace Flit.Modules.Security.Application;

public static class SecurityApplicationExtensions
{
    public static IServiceCollection AddSecurityApplication(this IServiceCollection services)
    {
        // HU #12423 (Feature #12369) — dirección base del enlace de correo por red MARCA_BLANCA;
        // sin E/S propia (delega en ITenantNetworkMembership, registrada en Infrastructure).
        services.AddScoped<INetworkUrlBaseResolver, NetworkUrlBaseResolver>();

        // Epic #13217 (HU #13232): login y recuperación de cuenta viven en Flit.Identity.Application
        // (AddIdentityAuthApplication), que registra core-identity y, durante la transición, core-api.

        services.AddScoped<CreateInvitationHandler>();
        services.AddScoped<ResendInvitationHandler>(); // HU #10625 — reenviar invitación pendiente
        services.AddScoped<UpdateInvitationRolesHandler>(); // HU #14955 — corregir roles de invitación pendiente
        services.AddScoped<CancelInvitationHandler>(); // HU #10627 — cancelar invitación pendiente
        services.AddScoped<ReactivateInvitationHandler>(); // HU #11552 — reactivar invitación cancelada

        // Feature #14420 / ADR-0077 — invitación masiva por Excel. La política es la ÚNICA fuente de «qué roles puede
        // asignar quien invita» (plantilla, dryRun y commit); BulkInvitationOptions, el parser, la plantilla y el
        // directorio de destino se registran en Infraestructura.
        services.AddScoped<IInvitationScopePolicy, InvitationScopePolicy>(); // HU #14421
        services.AddScoped<BulkInvitationService>(); // HU #14423

        // HU #10161 — CRUD módulos dinámicos Super Admin
        services.AddScoped<CreateModuleHandler>();
        services.AddScoped<UpdateModuleHandler>();
        services.AddScoped<DeactivateModuleHandler>();
        services.AddScoped<DeleteModuleHandler>();
        services.AddScoped<ListModulesHandler>();

        // HU #10162 — CRUD permisos granulares Super Admin
        services.AddScoped<CreatePermissionHandler>();
        services.AddScoped<DeactivatePermissionHandler>();
        services.AddScoped<DeletePermissionHandler>();
        services.AddScoped<ListPermissionsHandler>();

        // HU #10163 — CRUD roles y asociación de permisos Super Admin
        // HU #10505 — catálogo global de roles por tipo de entidad
        services.AddScoped<CreateRoleHandler>();
        services.AddScoped<DeleteRoleHandler>();
        services.AddScoped<SetRolePermissionsHandler>();
        services.AddScoped<SetRoleActiveHandler>();
        services.AddScoped<ListRolesHandler>();
        services.AddScoped<GetRoleHandler>();
        services.AddScoped<ListTenantRolesHandler>();
        services.AddScoped<GetTenantRoleHandler>();
        services.AddScoped<ListGrantablePermissionsHandler>();
        services.AddScoped<CreateTenantRoleHandler>();
        services.AddScoped<SetTenantRolePermissionsHandler>();
        services.AddScoped<UpdateTenantRoleHandler>();
        services.AddScoped<DeleteTenantRoleHandler>();

        // HU #10164 — Asignación única de rol por usuario tenant
        // HU #10506 — soporte multi-rol por usuario (modelo aditivo) + quitar rol puntual
        services.AddScoped<AssignRoleHandler>();
        services.AddScoped<RemoveRoleAssignmentHandler>();

        // Fase 2 — Endpoints AdminCompañía
        services.AddScoped<ListAccessibleModulesHandler>();

        // HU #10621 — Editar nombre/correo de un usuario (compartido entre SecurityEndpoints
        // y AdminOtEndpoints, mismo Handler).
        services.AddScoped<UpdateUserHandler>();

        // HU #10619 — unificación de suspensión/desactivación indefinida + fix de alcance SuperAdmin
        services.AddScoped<SuspendUserHandler>();
        services.AddScoped<UnsuspendUserHandler>();

        // HU #10623 — eliminar (soft-delete reversible) y restaurar (SOLO SuperAdmin) un usuario.
        services.AddScoped<DeleteUserHandler>();
        services.AddScoped<RestoreUserHandler>();

        // Preferencias de UI por usuario — base compartida de "elegir columnas visibles" en las
        // tablas de trámites (GET/PUT /api/v1/me/ui-preferences/{scope}).
        services.AddScoped<GetUserUiPreferenceHandler>();
        services.AddScoped<UpsertUserUiPreferenceHandler>();

        // HU #13642 (ADR-0073) - permisos individuales por usuario: foto de módulo completo.
        services.AddScoped<GrantModuleOverridesHandler>();
        services.AddScoped<PermissionCapCalculator>(); // HU #13644 - tope del administrador
        services.AddScoped<Flit.Modules.Security.Application.PermissionOverrides.SessionCutoffCoordinator>(); // HU #14827
        services.AddScoped<ManageUserPermissionOverridesHandler>(); // HU #13644
        services.AddScoped<QueryPermissionAuditHandler>(); // HU #13647

        // HU #13645 - reglas de permisos individuales (en este orden; la primera que rechaza gana).
        services.AddScoped<OverrideTargetLookup>();
        services.AddScoped<IPermissionOverrideRule, UserExistsRule>();
        services.AddScoped<IPermissionOverrideRule, SelfEditRule>();
        services.AddScoped<IPermissionOverrideRule, TargetSuperAdminRule>();
        services.AddScoped<IPermissionOverrideRule, TenantScopeRule>();
        services.AddScoped<IPermissionOverrideRule, TargetIsAdminRule>();
        services.AddScoped<IPermissionOverrideRule, ExcludedPermissionRule>();
        services.AddScoped<IPermissionOverrideRule, SuperAdminOnlyPermissionRule>(); // Épica #14644
        services.AddScoped<IPermissionOverrideRule, OtPermissionTenantRule>();
        services.AddScoped<IPermissionOverrideRule, InvitationPendingRule>();

        return services;
    }
}

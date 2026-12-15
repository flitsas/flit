using Flit.Api.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.SuperAdmin;

internal static class SuperAdminEndpointExtensions
{
    internal static IEndpointRouteBuilder MapSuperAdminEndpoints(this IEndpointRouteBuilder app)
    {
        // HU #10508 AC3: mecanismo de autorización SuperAdmin unificado — un único policy real
        // basado en el rol "SuperAdmin" del JWT (AddApiSecurity). El stub por header
        // X-Flit-SuperAdmin (policy "SuperAdminOnly") se eliminó.
        var group = app.MapGroup("/api/v1/superadmin")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy);

        ProcedureTypeEndpoints.Map(group);
        CatalogEndpoints.Map(group);
        SecurityModulesEndpoints.Map(group);
        SecurityPermissionsEndpoints.Map(group);
        SecurityRolesEndpoints.Map(group);
        SecurityUsersEndpoints.Map(group);
        // HU #10679 — consulta global del rastro de auditoría administrativa/seguridad.
        SecurityAuditEndpoints.Map(group);
        // Epic #13316 (HU #13345) — consumo de consultas por empresa, producto y fuente (vive en Consultas).
        ConsultasConsumoEndpoints.Map(group);
        // Epic #13316 (HU #13357) — mensajes muertos de Notificaciones (correos y webhooks que no salieron).
        MensajesMuertosEndpoints.Map(group);
        // HU #14642 — overrides manuales de persona RUNT por tenant (cortocircuito RUNT).
        TenantRuntPersonOverrideEndpoints.Map(group);
        // Épica #14775 (HU 1.2 y HU 2.1) — configuración general y muro de mensajes por trámite.
        SuperAdminProcedureMessageSettingsEndpoints.Map(group);
        SuperAdminProcedureMessagesEndpoints.Map(group);

        return app;
    }
}

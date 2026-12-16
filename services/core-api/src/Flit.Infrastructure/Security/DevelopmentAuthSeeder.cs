using System.Data;
using System.Security.Cryptography;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Modules.Security.Application.Products;
using Flit.Modules.Security.Domain.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace Flit.Infrastructure.Security;

public static class DevelopmentAuthSeeder
{
    public const string DemoEmail = "demo@flit.local";
    public const string DemoPassword = "DemoPass1!";
    public const string OtAdminEmail = "otadmin@flit.local";
    public const string OtAdminPassword = "OtAdminPass1!";

    /// <summary>Admin OT Sabaneta (DEV) — tenant vinculado al catálogo RUNT 5631000.</summary>
    public const string OtSabanetaEmail = "otsabaneta@flit.local";
    public const string OtSabanetaPassword = "OtSabaneta1!";

    /// <summary>Gestor OT de Sabaneta (DEV, HU #13655): operador no administrador del organismo.</summary>
    public const string GestorOtSabanetaEmail = "gestorot@flit.local";
    public const string GestorOtSabanetaPassword = "GestorOt1!";

    /// <summary>Código del rol de sistema «Gestor OT» (lo crea la migración HU13655_RolGestorOt, DDL 147).</summary>
    public const string GestorOtRoleCode = "gestor_tramites_ot";

    /// <summary>Admin OT Envigado (DEV) — tenant vinculado al catálogo RUNT 5266000.</summary>
    public const string OtEnvigadoEmail = "otenvigado@flit.local";
    public const string OtEnvigadoPassword = "OtEnvigado1!";

    /// <summary>Usuario fijo del tab Operación (HU #10200); el SQL seed crea la fila sin credencial.</summary>
    public const string DevOperacionEmail = "dev@flitsas.io";
    public const string DevOperacionPassword = "DevPass1!";
    /// <summary>
    /// NIT del tenant del SuperAdmin demo. HU #13606: los tenants semilla se identifican por NIT (único,
    /// <c>uq_tenants_tax_id</c>) y no por código, porque el código es el consecutivo COMP-XXXX que asigna Postgres.
    /// </summary>
    public const string DemoTenantTaxId = "9000000001";

    public const string DemoAdminCompanyEmail = "admin@empresa.local";
    public const string DemoAdminCompanyPassword = "AdminPass1!";
    /// <summary>NIT de la compañía demo del AdminCompany (antes buscada por el código EMPRESA_DEMO, HU #13606).</summary>
    public const string DemoEmpresaTenantTaxId = "9000000002";

    /// <summary>Radicador de pruebas en EMPRESA_DEMO (compañía sin configurar): rol propio con acceso
    /// al módulo Trámites (leer + crear). Sirve para probar el flujo de radicación / matrícula inicial.</summary>
    public const string DemoRadicadorEmail = "radicador@empresa.local";
    public const string DemoRadicadorPassword = "RadicadorPass1!";

    /// <summary>Tenant OT fijo para validación E2E del módulo /admin/transit-offices (HU #10133).</summary>
    public static readonly Guid OtDevTenantId =
        Guid.Parse("bbbbbbbb-0001-4000-8000-000000000001");

    /// <summary>Tenant OT Sabaneta (DEV) — perfil → catálogo <c>5631000</c>.</summary>
    public static readonly Guid OtSabanetaTenantId =
        Guid.Parse("bbbbbbbb-0003-4000-8000-000000000001");

    /// <summary>Oficina Sabaneta en <c>catalogs.transit_offices</c> (seed RUNT HU #10659).</summary>
    public static readonly Guid OtSabanetaCatalogOfficeId =
        Guid.Parse("ba575641-ea48-5cd2-ac51-ebba02584ba5");

    /// <summary>Usuario ot_admin fijo — alineado con seed SQL y FK changed_by en trámites.</summary>
    public static readonly Guid OtAdminUserId =
        Guid.Parse("ec4dddb9-ade5-43e8-b33b-c6036eba49d0");

    public static readonly Guid OtSabanetaUserId =
        Guid.Parse("ec4dddb9-ade5-43e8-b33b-c6036eba49d1");

    public static readonly Guid OtSabanetaProfileId =
        Guid.Parse("b9ec839d-7b78-4165-8860-cf29b104c76d");

    public static readonly Guid GestorOtSabanetaUserId =
        Guid.Parse("ec4dddb9-ade5-43e8-b33b-c6036eba49d3");

    /// <summary>Tenant OT Envigado (DEV) — perfil → catálogo <c>5266000</c>.</summary>
    public static readonly Guid OtEnvigadoTenantId =
        Guid.Parse("bbbbbbbb-0004-4000-8000-000000000001");

    /// <summary>Oficina Envigado en <c>catalogs.transit_offices</c> (seed RUNT HU #10659).</summary>
    public static readonly Guid OtEnvigadoCatalogOfficeId =
        Guid.Parse("69f48545-a7cf-5201-9198-6e3b3fab9a99");

    public static readonly Guid OtEnvigadoUserId =
        Guid.Parse("ec4dddb9-ade5-43e8-b33b-c6036eba49d2");

    public static readonly Guid OtEnvigadoProfileId =
        Guid.Parse("b9ec839d-7b78-4165-8860-cf29b104c76e");

    public static Task SeedAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        IHostEnvironment environment,
        CancellationToken cancellationToken) =>
        SeedAsync(db, passwordHasher, SeedSettings.From(environment), cancellationToken);

    /// <summary>
    /// HU #12895 (A-02) — el catálogo RBAC y los datos demo se siembran por separado (<see cref="SeedSettings"/>). El
    /// orden es el de siempre; cada paso corre solo si su parte está encendida.
    /// </summary>
    public static async Task SeedAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        SeedSettings settings,
        CancellationToken cancellationToken)
    {
        if (settings.DemoData)
        {
            await ExecuteRawSqlScriptAsync(db, EmbeddedDdl.LoadUp("12-HU10200-dev-seed.sql"), cancellationToken);
            await ExecuteRawSqlScriptAsync(db, EmbeddedDdl.LoadUp("15-tramites-traspaso-dev-seed.sql"), cancellationToken);
            await ExecuteRawSqlScriptAsync(db, EmbeddedDdl.LoadUp("16-HU10133-ot-admin-dev-seed.sql"), cancellationToken);
        }

        if (settings.RbacCatalog)
        {
            await ExecuteRawSqlScriptAsync(db, EmbeddedDdl.LoadUp("27-HU10659-transit-offices-runt-catalog-seed.sql"), cancellationToken);
            await ExecuteRawSqlScriptAsync(db, EmbeddedDdl.LoadUp("34-transit-offices-city-department-names.sql"), cancellationToken);
            await EnsureSuperAdminRoleAsync(db, cancellationToken);
            await EnsureAdminCompanyRoleAsync(db, cancellationToken);
        }

        if (settings.DemoData)
        {
            await SeedSuperAdminAsync(db, passwordHasher, cancellationToken);
            await SeedAdminCompanyUserAsync(db, passwordHasher, cancellationToken);
            await EnsureDevOperacionCredentialsAsync(db, passwordHasher, cancellationToken);
            await SeedSabanetaOtAdminAsync(db, passwordHasher, cancellationToken);
            await SeedSabanetaGestorOtAsync(db, passwordHasher, cancellationToken);
            await SeedEnvigadoOtAdminAsync(db, passwordHasher, cancellationToken);
        }

        if (settings.RbacCatalog)
        {
            await SeedRbacCatalogAsync(db, cancellationToken);
            // HU #13641: los permisos recién sembrados nacen con enforced='false'; los DDL del marcador (139 y los de
            // Feature #13105) los clasifican en orden (idempotentes).
            foreach (var script in EmbeddedDdl.EnforcedMarkerScripts())
                await ExecuteRawSqlScriptAsync(db, EmbeddedDdl.LoadUp(script), cancellationToken);
        }

        if (settings.DemoData)
            await SeedRadicadorUserAsync(db, passwordHasher, cancellationToken);
    }

    /// <summary>Módulos y permisos de cada funcionalidad, con sus concesiones a los roles de sistema.</summary>
    private static async Task SeedRbacCatalogAsync(FlitDbContext db, CancellationToken cancellationToken)
    {
        await SeedBaseModulesAsync(db, cancellationToken);
        await SeedReportesPermissionsAsync(db, cancellationToken);
        await SeedDetailedReportPermissionsAsync(db, cancellationToken);
        await SeedLogQxPermissionsAsync(db, cancellationToken);
        await SeedIctLogsPermissionsAsync(db, cancellationToken);
        await SeedIctPiiRevealPermissionAsync(db, cancellationToken);
        await SeedIctTrazabilidadYReportesPermissionsAsync(db, cancellationToken);
        await SeedHistorialPlacaPermissionsAsync(db, cancellationToken);
        await SeedIctClientsPermissionsAsync(db, cancellationToken);
        await SeedGeneracionDocumentalPermissionsAsync(db, cancellationToken);
        await SeedRuntConfirmationPermissionsAsync(db, cancellationToken);
        await SeedRuntContingencyPermissionsAsync(db, cancellationToken); // Épica #14644 — HU14648
        await SeedIdentityRoundsPermissionsAsync(db, cancellationToken); // configurador global de rondas de identidad
        await SeedCargaDocumentosOcrPermissionsAsync(db, cancellationToken); // Épica #14676 — HU15009
        await SeedBannersPermissionsAsync(db, cancellationToken);
        await SeedResetPasswordPermissionsAsync(db, cancellationToken);
        await SeedAdminTramiteAdvancedPermissionsAsync(db, cancellationToken);
        await SeedConsolidadoMasivoPermissionsAsync(db, cancellationToken); // Épica #13216 — HU13369
        await SeedEnvioOtMasivoPermissionsAsync(db, cancellationToken); // HU14910
    }

    /// <summary>
    /// Crea un usuario RADICADOR de pruebas (<see cref="DemoRadicadorEmail"/>) en el tenant
    /// EMPRESA_DEMO con un rol propio "Radicador" que solo tiene acceso al módulo Trámites
    /// (leer + crear) y al Dashboard. EMPRESA_DEMO no tiene configuración operativa, por lo que
    /// sirve para verificar que la matrícula inicial nace apagada (sin config → no permitida).
    /// Idempotente: reusa rol/usuario/credencial/asignación si ya existen.
    /// </summary>
    private static async Task SeedRadicadorUserAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        CancellationToken cancellationToken)
    {
        var empresaTenant = await db.Tenants
            .FirstOrDefaultAsync(t => t.TaxId == DemoEmpresaTenantTaxId, cancellationToken);
        if (empresaTenant is null)
            return;

        // 1. Rol "Radicador" (idempotente). HU #10505 / ADR-0023: security.roles es un catálogo
        //    GLOBAL (sin tenant_id) — se busca/crea por Code + target_entity_type, no por tenant.
        var role = await db.Roles.FirstOrDefaultAsync(
            r => r.Code == "Radicador" && r.TargetEntityType == "COMPANY" && r.DeletedAt == null,
            cancellationToken);
        if (role is null)
        {
            role = new Role
            {
                Id = Guid.CreateVersion7(),
                Code = "Radicador",
                Name = "Radicador",
                TargetEntityType = "COMPANY",
                IsSystem = false,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
                RowVersion = 0,
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync(cancellationToken);
        }

        // 2. Grants: acceso a Operación (trámites: leer + crear) y al dashboard. Solo se agregan
        //    los permisos que aún no tenga el rol (idempotente).
        var slugs = new[] { "dashboard.read", "tramites.read", "tramites.create" };
        var actions = await db.RbacActions
            .Where(a => slugs.Contains(a.Slug))
            .ToListAsync(cancellationToken);
        var existingGrants = await db.RoleGrants
            .Where(g => g.RoleId == role.Id)
            .Select(g => g.PermissionId)
            .ToListAsync(cancellationToken);
        var toGrant = actions.Where(a => !existingGrants.Contains(a.Id)).ToList();
        if (toGrant.Count > 0)
        {
            var grantedAt = DateTimeOffset.UtcNow;
            db.RoleGrants.AddRange(toGrant.Select(a => new RoleGrant
            {
                Id = Guid.CreateVersion7(),
                RoleId = role.Id,
                PermissionId = a.Id,
                CreatedAt = grantedAt,
            }));
            await db.SaveChangesAsync(cancellationToken);
        }

        // HU #13663: los permisos Ver/Crear por familia equivalentes a tramites.read / tramites.create.
        await GrantFamilyPermissionsLikeTramitesAsync(db, role.Id, cancellationToken);

        // 3. Usuario + credencial (idempotente).
        var user = await db.Users
            .FirstOrDefaultAsync(u => u.Email == DemoRadicadorEmail, cancellationToken);
        if (user is null)
        {
            user = new User
            {
                Id = Guid.CreateVersion7(),
                Email = DemoRadicadorEmail,
                DisplayName = "Radicador Empresa Demo",
                Status = "active",
                HomeTenantId = empresaTenant.Id,
                CreatedAt = DateTimeOffset.UtcNow,
                RowVersion = 0,
            };
            db.Users.Add(user);
            await db.SaveChangesAsync(cancellationToken);
        }

        await EnsureUserCredentialsAsync(db, user.Id, DemoRadicadorPassword, passwordHasher, cancellationToken);

        // 4. Asignación de rol: rol único por usuario/tenant (uq_ura_active_user_tenant).
        await EnsureSingleRoleAssignmentAsync(db, user.Id, empresaTenant.Id, role.Id, cancellationToken);
    }

    /// <summary>
    /// Deja al usuario con EXACTAMENTE una asignación activa en el producto del rol indicado.
    /// HU #12964 (decisión D1): el rol único es por producto, así que las asignaciones de otro producto
    /// (el admin_tramites que acompaña a AdminCompany) no se tocan.
    ///
    /// <para>Reusa la fila que ya exista en vez de crear otra, y cierra cualquier asignación
    /// activa sobrante: la tabla guarda histórico en soft-delete, así que un usuario puede
    /// arrastrar varias filas —incluidas las que dejó el modelo aditivo de la HU #10506— y
    /// reabrir una a ciegas viola <c>uq_ura_active_user_tenant</c> y tumba el arranque.</para>
    /// </summary>
    private static async Task EnsureSingleRoleAssignmentAsync(
        FlitDbContext db, Guid userId, Guid tenantId, Guid roleId, CancellationToken cancellationToken)
    {
        var product = await db.Roles.Where(r => r.Id == roleId).Select(r => r.ProductCode).FirstAsync(cancellationToken);
        var assignments = await (
            from a in db.UserRoleAssignments
            join r in db.Roles on a.RoleId equals r.Id
            where a.UserId == userId && a.TenantId == tenantId && r.ProductCode == product
            orderby a.AssignedAt descending
            select a).ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;

        // Se prefiere una fila activa; si no hay, se reutiliza la más reciente del histórico.
        var target = assignments.Find(a => a.DeletedAt is null) ?? assignments.FirstOrDefault();

        if (target is null)
        {
            db.UserRoleAssignments.Add(new UserRoleAssignment
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                UserId = userId,
                RoleId = roleId,
                AssignedAt = now,
                CreatedAt = now,
                RowVersion = 0,
            });
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        foreach (var other in assignments.Where(a => a != target && a.DeletedAt is null))
            other.DeletedAt = now;

        target.DeletedAt = null;
        target.DeletedBy = null;
        target.RoleId = roleId;
        target.AssignedAt = now;

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// HU #12895 (A-02) — rol SuperAdmin con el módulo <c>auth</c> y su permiso <c>auth.me.read</c>. Antes solo se
    /// creaba junto con la cuenta demo; ahora es catálogo y existe aunque no se siembren cuentas demo.
    ///
    /// HU #10505 / ADR-0023: security.roles es un catálogo GLOBAL (sin tenant_id). SuperAdmin es transversal a todos los
    /// tenants, pero el enum target_entity_type solo admite COMPANY|TRANSIT_OFFICE — se usa COMPANY como default y no se
    /// expone en las pantallas de gestión de roles por tipo de entidad (decisión documentada en ADR-0023). Su producto es
    /// <c>plataforma</c> (HU #12964); la entidad trae <c>tramites</c> por defecto, así que se fija y se repara.
    /// </summary>
    private static async Task<Guid> EnsureSuperAdminRoleAsync(FlitDbContext db, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules.FirstOrDefaultAsync(m => m.Code == "auth", cancellationToken);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "auth",
                Name = "Autenticación",
                ProductCode = PlatformProductCode,
                SortOrder = 0,
                IsActive = true,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(cancellationToken);
        }

        var permission = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == "auth.me.read", cancellationToken);
        if (permission is null)
        {
            permission = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = "auth.me.read",
                Name = "Ver perfil autenticado",
                HttpMethod = "GET",
                RoutePattern = "/api/v1/auth/me",
                IsActive = true,
            };
            db.RbacActions.Add(permission);
        }

        var role = await EnsureSystemRoleAsync(db, "SuperAdmin", "Super Administrador", cancellationToken);

        if (!await db.RoleGrants.AnyAsync(g => g.RoleId == role.Id && g.PermissionId == permission.Id, cancellationToken))
        {
            db.RoleGrants.Add(new RoleGrant
            {
                Id = Guid.CreateVersion7(),
                RoleId = role.Id,
                PermissionId = permission.Id,
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        return role.Id;
    }

    /// <summary>
    /// HU #12895 (A-02) — rol AdminCompany (administrador de la empresa en la plataforma, HU #12964). Catálogo: existe
    /// aunque no se siembre la cuenta demo que antes lo creaba.
    /// </summary>
    private static async Task<Role> EnsureAdminCompanyRoleAsync(FlitDbContext db, CancellationToken cancellationToken)
    {
        var role = await EnsureSystemRoleAsync(db, ProductRoleCodes.AdminCompany, "Administrador de Compañía", cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return role;
    }

    private const string PlatformProductCode = "plataforma";

    /// <summary>Busca o crea un rol de sistema de plataforma por código; si existe con otro producto, lo corrige.</summary>
    private static async Task<Role> EnsureSystemRoleAsync(
        FlitDbContext db, string code, string name, CancellationToken cancellationToken)
    {
        var role = await db.Roles.FirstOrDefaultAsync(
            r => r.Code == code && r.TargetEntityType == "COMPANY" && r.DeletedAt == null,
            cancellationToken);

        if (role is null)
        {
            role = new Role
            {
                Id = Guid.CreateVersion7(),
                Code = code,
                Name = name,
                TargetEntityType = "COMPANY",
                ProductCode = PlatformProductCode,
                IsSystem = true,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
                RowVersion = 0,
            };
            db.Roles.Add(role);
        }
        else if (role.ProductCode != PlatformProductCode)
        {
            role.ProductCode = PlatformProductCode;
        }

        return role;
    }

    private static async Task SeedSuperAdminAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        CancellationToken cancellationToken)
    {
        if (await db.Users.AnyAsync(u => u.Email == DemoEmail, cancellationToken))
        {
            await EnsureOtAdminUserAsync(db, passwordHasher, OtDevTenantId, cancellationToken);
            return;
        }

        var tenantId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();
        var roleId = await EnsureSuperAdminRoleAsync(db, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            LegalName = "Empresa Demo FLIT",
            TaxId = DemoTenantTaxId,
            TenantType = "FLIT",
            IsActive = true,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);

        db.Users.Add(new User
        {
            Id = userId,
            Email = DemoEmail,
            DisplayName = "Usuario Demo",
            Status = "active",
            CreatedAt = now,
            RowVersion = 0,
        });

        db.UserCredentials.Add(new UserCredential
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            PasswordHash = passwordHasher.Hash(DemoPassword),
            MustChangePassword = false,
            FailedLoginAttempts = 0,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);

        db.UserRoleAssignments.Add(new UserRoleAssignment
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            UserId = userId,
            RoleId = roleId,
            AssignedAt = now,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);

        await EnsureOtAdminUserAsync(db, passwordHasher, OtDevTenantId, cancellationToken);
    }

    /// <summary>
    /// Usuario demo ot_admin para validar el módulo OT en Development (HU #10218 / #10133).
    /// Se asigna al tenant fijo <see cref="OtDevTenantId"/>.
    /// </summary>
    private static async Task EnsureOtAdminUserAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        Guid? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedTenantId = tenantId ?? OtDevTenantId;

        var existingUser = await db.Users
            .FirstOrDefaultAsync(u => u.Email == OtAdminEmail, cancellationToken);

        if (existingUser is not null)
        {
            await EnsureUserCredentialsAsync(
                db, existingUser.Id, OtAdminPassword, passwordHasher, cancellationToken);
            await EnsureOtAdminAssignmentAsync(db, existingUser.Id, resolvedTenantId, cancellationToken);
            return;
        }

        var userId = OtAdminUserId;
        var now = DateTimeOffset.UtcNow;

        db.Users.Add(new User
        {
            Id = userId,
            Email = OtAdminEmail,
            DisplayName = "Administrador OT Demo",
            Status = "active",
            CreatedAt = now,
            RowVersion = 0,
        });

        db.UserCredentials.Add(new UserCredential
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            PasswordHash = passwordHasher.Hash(OtAdminPassword),
            MustChangePassword = false,
            FailedLoginAttempts = 0,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);

        // HU #10505 / ADR-0023: security.roles es un catálogo GLOBAL (sin tenant_id) — se
        // busca/crea "ot_admin" por Code + target_entity_type, nunca por tenant (UNIQUE(code,
        // target_entity_type) impediría una segunda fila si ya existe de un tenant OT previo).
        var role = await db.Roles.FirstOrDefaultAsync(
            r => r.Code == "ot_admin" && r.TargetEntityType == "TRANSIT_OFFICE" && r.DeletedAt == null,
            cancellationToken);
        if (role is null)
        {
            role = new Role
            {
                Id = Guid.CreateVersion7(),
                Code = "ot_admin",
                Name = "Administrador OT",
                TargetEntityType = "TRANSIT_OFFICE",
                IsSystem = true,
                IsActive = true,
                CreatedAt = now,
                RowVersion = 0,
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync(cancellationToken);
            await GrantOtModulePermissionsAsync(db, role.Id, cancellationToken);
        }

        db.UserRoleAssignments.Add(new UserRoleAssignment
        {
            Id = Guid.CreateVersion7(),
            TenantId = resolvedTenantId,
            UserId = userId,
            RoleId = role.Id,
            AssignedAt = now,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Tenant OT Sabaneta + perfil sobre catálogo RUNT 5631000 + usuario
    /// <see cref="OtSabanetaEmail"/> / <see cref="OtSabanetaPassword"/> (DEV).
    /// Idempotente. Requiere que el seed del catálogo RUNT (HU #10659) haya corrido.
    /// </summary>
    private static async Task SeedSabanetaOtAdminAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        CancellationToken cancellationToken)
    {
        var catalogExists = await db.TransitOffices
            .AnyAsync(o => o.Id == OtSabanetaCatalogOfficeId, cancellationToken);
        if (!catalogExists)
            return;

        var now = DateTimeOffset.UtcNow;

        // 1. Tenant OT-SABANETA
        var tenant = await db.Tenants
            .FirstOrDefaultAsync(t => t.Id == OtSabanetaTenantId || t.TaxId == "900273813-7", cancellationToken);
        if (tenant is null)
        {
            tenant = new Tenant
            {
                Id = OtSabanetaTenantId,
                LegalName = "Secretaría de Tránsito y Transporte de Sabaneta (DEV)",
                TaxId = "900273813-7",
                TenantType = "RENTING",
                IsActive = true,
                CreatedAt = now,
                RowVersion = 0,
            };
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(cancellationToken);
        }

        var tenantId = tenant.Id;

        // 2. Perfil OT → catálogo Sabaneta (una oficina física = un solo tenant)
        var existingProfileForOffice = await db.TransitOfficeProfiles
            .FirstOrDefaultAsync(p => p.TransitOfficeId == OtSabanetaCatalogOfficeId, cancellationToken);
        if (existingProfileForOffice is null)
        {
            db.TransitOfficeProfiles.Add(new TransitOfficeProfile
            {
                Id = OtSabanetaProfileId,
                TenantId = tenantId,
                TransitOfficeId = OtSabanetaCatalogOfficeId,
                OperationMode = "dashboard",
                QuipuxReadOnly = false,
                CreatedAt = now,
                RowVersion = 0,
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            // Si ya hay perfil (p. ej. creado por UI), asignar el usuario a ESE tenant.
            tenantId = existingProfileForOffice.TenantId;
        }

        // 3. Usuario + credencial
        var existingUser = await db.Users
            .FirstOrDefaultAsync(u => u.Email == OtSabanetaEmail, cancellationToken);
        if (existingUser is not null)
        {
            await EnsureUserCredentialsAsync(
                db, existingUser.Id, OtSabanetaPassword, passwordHasher, cancellationToken);
            await EnsureOtAdminAssignmentAsync(db, existingUser.Id, tenantId, cancellationToken);
            return;
        }

        db.Users.Add(new User
        {
            Id = OtSabanetaUserId,
            Email = OtSabanetaEmail,
            DisplayName = "Administrador OT Sabaneta",
            Status = "active",
            CreatedAt = now,
            RowVersion = 0,
        });

        db.UserCredentials.Add(new UserCredential
        {
            Id = Guid.CreateVersion7(),
            UserId = OtSabanetaUserId,
            PasswordHash = passwordHasher.Hash(OtSabanetaPassword),
            MustChangePassword = false,
            FailedLoginAttempts = 0,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);
        await EnsureOtAdminAssignmentAsync(db, OtSabanetaUserId, tenantId, cancellationToken);
    }

    /// <summary>
    /// HU #13655 — usuario <see cref="GestorOtSabanetaEmail"/> con el rol «Gestor OT» en el organismo de Sabaneta, para
    /// probar en pantalla que el Admin OT le ajusta permisos individuales. Solo datos demo (Development). Idempotente:
    /// si el usuario ya tiene un rol en Sabaneta no se toca (un cambio de rol hecho por la UI se conserva). Si el rol
    /// todavía no existe (migración sin aplicar) no se crea aquí: es de la migración.
    /// </summary>
    private static async Task SeedSabanetaGestorOtAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        CancellationToken cancellationToken)
    {
        var profile = await db.TransitOfficeProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.TransitOfficeId == OtSabanetaCatalogOfficeId, cancellationToken);
        var role = await db.Roles.AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.Code == GestorOtRoleCode && r.TargetEntityType == "TRANSIT_OFFICE" && r.TenantId == null
                    && r.DeletedAt == null,
                cancellationToken);
        if (profile is null || role is null)
            return;

        var tenantId = profile.TenantId;
        var now = DateTimeOffset.UtcNow;

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == GestorOtSabanetaEmail, cancellationToken);
        if (user is null)
        {
            user = new User
            {
                Id = GestorOtSabanetaUserId,
                Email = GestorOtSabanetaEmail,
                DisplayName = "Gestor OT Sabaneta",
                Status = "active",
                CreatedAt = now,
                RowVersion = 0,
            };
            db.Users.Add(user);
            db.UserCredentials.Add(new UserCredential
            {
                Id = Guid.CreateVersion7(),
                UserId = user.Id,
                PasswordHash = passwordHasher.Hash(GestorOtSabanetaPassword),
                MustChangePassword = false,
                FailedLoginAttempts = 0,
                CreatedAt = now,
                RowVersion = 0,
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            await EnsureUserCredentialsAsync(db, user.Id, GestorOtSabanetaPassword, passwordHasher, cancellationToken);
        }

        var hasRoleInTenant = await db.UserRoleAssignments
            .AnyAsync(a => a.UserId == user.Id && a.TenantId == tenantId && a.DeletedAt == null, cancellationToken);
        if (hasRoleInTenant)
            return;

        db.UserRoleAssignments.Add(new UserRoleAssignment
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            UserId = user.Id,
            RoleId = role.Id,
            AssignedAt = now,
            CreatedAt = now,
            RowVersion = 0,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Tenant OT Envigado + perfil sobre catálogo RUNT 5266000 + usuario
    /// <see cref="OtEnvigadoEmail"/> / <see cref="OtEnvigadoPassword"/> (DEV).
    /// Idempotente. Requiere que el seed del catálogo RUNT (HU #10659) haya corrido.
    /// </summary>
    private static async Task SeedEnvigadoOtAdminAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        CancellationToken cancellationToken)
    {
        var catalogExists = await db.TransitOffices
            .AnyAsync(o => o.Id == OtEnvigadoCatalogOfficeId, cancellationToken);
        if (!catalogExists)
            return;

        var now = DateTimeOffset.UtcNow;

        // 1. Tenant OT-ENVIGADO
        var tenant = await db.Tenants
            .FirstOrDefaultAsync(t => t.Id == OtEnvigadoTenantId || t.TaxId == "900000266-5", cancellationToken);
        if (tenant is null)
        {
            tenant = new Tenant
            {
                Id = OtEnvigadoTenantId,
                LegalName = "STRIA TTEyTTO ENVIGADO (DEV)",
                TaxId = "900000266-5",
                TenantType = "RENTING",
                IsActive = true,
                CreatedAt = now,
                RowVersion = 0,
            };
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(cancellationToken);
        }

        var tenantId = tenant.Id;

        // 2. Perfil OT → catálogo Envigado (una oficina física = un solo tenant)
        var existingProfileForOffice = await db.TransitOfficeProfiles
            .FirstOrDefaultAsync(p => p.TransitOfficeId == OtEnvigadoCatalogOfficeId, cancellationToken);
        if (existingProfileForOffice is null)
        {
            db.TransitOfficeProfiles.Add(new TransitOfficeProfile
            {
                Id = OtEnvigadoProfileId,
                TenantId = tenantId,
                TransitOfficeId = OtEnvigadoCatalogOfficeId,
                OperationMode = "dashboard",
                QuipuxReadOnly = false,
                CreatedAt = now,
                RowVersion = 0,
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            tenantId = existingProfileForOffice.TenantId;
        }

        // 3. Usuario + credencial
        var existingUser = await db.Users
            .FirstOrDefaultAsync(u => u.Email == OtEnvigadoEmail, cancellationToken);
        if (existingUser is not null)
        {
            await EnsureUserCredentialsAsync(
                db, existingUser.Id, OtEnvigadoPassword, passwordHasher, cancellationToken);
            await EnsureOtAdminAssignmentAsync(db, existingUser.Id, tenantId, cancellationToken);
            return;
        }

        db.Users.Add(new User
        {
            Id = OtEnvigadoUserId,
            Email = OtEnvigadoEmail,
            DisplayName = "Administrador OT Envigado",
            Status = "active",
            HomeTenantId = tenantId,
            CreatedAt = now,
            RowVersion = 0,
        });

        db.UserCredentials.Add(new UserCredential
        {
            Id = Guid.CreateVersion7(),
            UserId = OtEnvigadoUserId,
            PasswordHash = passwordHasher.Hash(OtEnvigadoPassword),
            MustChangePassword = false,
            FailedLoginAttempts = 0,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);
        await EnsureOtAdminAssignmentAsync(db, OtEnvigadoUserId, tenantId, cancellationToken);
    }

    /// <summary>
    /// El SQL seed HU #10200 inserta <see cref="DevOperacionEmail"/> sin fila en
    /// user_credentials; sin esto el login local devuelve 401 aunque el usuario exista.
    /// </summary>
    private static async Task EnsureDevOperacionCredentialsAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        CancellationToken cancellationToken)
    {
        var user = await db.Users
            .FirstOrDefaultAsync(u => u.Email == DevOperacionEmail, cancellationToken);
        if (user is null)
            return;

        await EnsureUserCredentialsAsync(
            db, user.Id, DevOperacionPassword, passwordHasher, cancellationToken);
    }

    private static async Task EnsureUserCredentialsAsync(
        FlitDbContext db,
        Guid userId,
        string plainPassword,
        IPasswordHasher passwordHasher,
        CancellationToken cancellationToken)
    {
        var hasCredential = await db.UserCredentials
            .AnyAsync(c => c.UserId == userId, cancellationToken);
        if (hasCredential)
            return;

        var now = DateTimeOffset.UtcNow;
        db.UserCredentials.Add(new UserCredential
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            PasswordHash = passwordHasher.Hash(plainPassword),
            MustChangePassword = false,
            FailedLoginAttempts = 0,
            CreatedAt = now,
            RowVersion = 0,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureOtAdminAssignmentAsync(
        FlitDbContext db,
        Guid userId,
        Guid otTenantId,
        CancellationToken cancellationToken)
    {
        var staleAssignments = await db.UserRoleAssignments
            .Where(a => a.UserId == userId && a.TenantId != otTenantId && a.DeletedAt == null)
            .ToListAsync(cancellationToken);

        if (staleAssignments.Count > 0)
        {
            db.UserRoleAssignments.RemoveRange(staleAssignments);
            await db.SaveChangesAsync(cancellationToken);
        }

        var hasOtAssignment = await db.UserRoleAssignments
            .AnyAsync(
                a => a.UserId == userId && a.TenantId == otTenantId && a.DeletedAt == null,
                cancellationToken);

        if (hasOtAssignment)
        {
            return;
        }

        // HU #10505 / ADR-0023: security.roles es un catálogo GLOBAL (sin tenant_id) — se
        // busca/crea "ot_admin" por Code + target_entity_type, nunca por tenant.
        var role = await db.Roles
            .FirstOrDefaultAsync(
                r => r.Code == "ot_admin" && r.TargetEntityType == "TRANSIT_OFFICE" && r.DeletedAt == null,
                cancellationToken);

        if (role is null)
        {
            var roleId = Guid.CreateVersion7();
            var now = DateTimeOffset.UtcNow;
            role = new Role
            {
                Id = roleId,
                Code = "ot_admin",
                Name = "Administrador OT",
                TargetEntityType = "TRANSIT_OFFICE",
                IsSystem = true,
                IsActive = true,
                CreatedAt = now,
                RowVersion = 0,
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync(cancellationToken);
            await GrantOtModulePermissionsAsync(db, role.Id, cancellationToken);
        }

        var assignedAt = DateTimeOffset.UtcNow;
        db.UserRoleAssignments.Add(new UserRoleAssignment
        {
            Id = Guid.CreateVersion7(),
            TenantId = otTenantId,
            UserId = userId,
            RoleId = role.Id,
            AssignedAt = assignedAt,
            CreatedAt = assignedAt,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedAdminCompanyUserAsync(
        FlitDbContext db,
        IPasswordHasher passwordHasher,
        CancellationToken cancellationToken)
    {
        var existingUser = await db.Users
            .FirstOrDefaultAsync(u => u.Email == DemoAdminCompanyEmail, cancellationToken);

        if (existingUser is not null)
        {
            // Reparar si el role assignment fue soft-deleted en una sesión previa
            await EnsureAdminCompanyRoleAssignmentAsync(db, existingUser.Id, cancellationToken);
            return;
        }

        // AdminCompany vive en su PROPIO tenant (EMPRESA_DEMO), separado del tenant
        // del SuperAdmin (DEMO). Esto garantiza aislamiento real en dev: AdminCompany
        // solo ve usuarios de su propia compañía, no los del SuperAdmin.
        var empresaTenant = await db.Tenants
            .FirstOrDefaultAsync(t => t.TaxId == DemoEmpresaTenantTaxId, cancellationToken);

        if (empresaTenant is null)
        {
            empresaTenant = new Tenant
            {
                Id = Guid.CreateVersion7(),
                LegalName = "Empresa Demo S.A.S",
                TaxId = DemoEmpresaTenantTaxId,
                TenantType = "RENTING",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
                RowVersion = 0,
            };
            db.Tenants.Add(empresaTenant);
            await db.SaveChangesAsync(cancellationToken);
        }

        var userId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;

        // HU #10505 / ADR-0023: security.roles es un catálogo GLOBAL (sin tenant_id) — se
        // busca/crea "AdminCompany" por Code + target_entity_type, nunca por tenant (evita
        // violar UNIQUE(code, target_entity_type) si ya existe de un run/tenant previo).
        var adminCompanyRole = await EnsureAdminCompanyRoleAsync(db, cancellationToken);

        db.Users.Add(new User
        {
            Id = userId,
            Email = DemoAdminCompanyEmail,
            DisplayName = "Admin Empresa Demo",
            Status = "active",
            HomeTenantId = empresaTenant.Id,
            CreatedAt = now,
            RowVersion = 0,
        });

        db.UserCredentials.Add(new UserCredential
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            PasswordHash = passwordHasher.Hash(DemoAdminCompanyPassword),
            MustChangePassword = false,
            FailedLoginAttempts = 0,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);

        db.UserRoleAssignments.Add(new UserRoleAssignment
        {
            Id = Guid.CreateVersion7(),
            TenantId = empresaTenant.Id,
            UserId = userId,
            RoleId = adminCompanyRole.Id,
            AssignedAt = now,
            CreatedAt = now,
            RowVersion = 0,
        });

        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureAdminCompanyRoleAssignmentAsync(
        FlitDbContext db,
        Guid userId,
        CancellationToken ct)
    {
        var empresaTenant = await db.Tenants
            .FirstOrDefaultAsync(t => t.TaxId == DemoEmpresaTenantTaxId, ct);
        if (empresaTenant is null) return;

        // HU #10505 / ADR-0023: security.roles es un catálogo GLOBAL (sin tenant_id).
        var adminCompanyRole = await db.Roles
            .FirstOrDefaultAsync(r => r.Code == "AdminCompany" && r.TargetEntityType == "COMPANY" && r.DeletedAt == null, ct);
        if (adminCompanyRole is null) return;

        await EnsureSingleRoleAssignmentAsync(db, userId, empresaTenant.Id, adminCompanyRole.Id, ct);
    }

    private static async Task SeedBaseModulesAsync(
        FlitDbContext db,
        CancellationToken cancellationToken)
    {
        if (await db.SecurityModules.AnyAsync(m => m.Code == "dashboard", cancellationToken))
            return;

        var now = DateTimeOffset.UtcNow;

        var modules = new SecurityModule[]
        {
            new() { Id = Guid.CreateVersion7(), Code = "dashboard",    Name = "Dashboard",                SortOrder = 1, IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), Code = "tramites",     Name = "Trámites",                 SortOrder = 2, IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), Code = "reportes",     Name = "Reportes",                 SortOrder = 3, IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), Code = "validaciones", Name = "Validaciones",             SortOrder = 4, IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), Code = "usuarios",     Name = "Usuarios y Permisos",      SortOrder = 5, IsActive = true, CreatedAt = now, ProductCode = "plataforma" },
            new() { Id = Guid.CreateVersion7(), Code = "rbac",         Name = "RBAC Admin",               SortOrder = 6, IsActive = true, CreatedAt = now, ProductCode = "plataforma" },
            new() { Id = Guid.CreateVersion7(), Code = "improntas",    Name = "Improntas",                SortOrder = 7, IsActive = true, CreatedAt = now },
        };

        db.SecurityModules.AddRange(modules);
        await db.SaveChangesAsync(cancellationToken);

        var mid = modules.ToDictionary(m => m.Code, m => m.Id);

        var actions = new RbacAction[]
        {
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["dashboard"],    Slug = "dashboard.read",        Name = "Ver dashboard",                 HttpMethod = "GET",  RoutePattern = "/api/v1/analytics/overview",         IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["tramites"],     Slug = "tramites.read",         Name = "Ver trámites",                  HttpMethod = "GET",  RoutePattern = "/api/v1/tramites",                   IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["tramites"],     Slug = "tramites.create",       Name = "Crear trámite",                 HttpMethod = "POST", RoutePattern = "/api/v1/tramites",                   IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["reportes"],     Slug = "reportes.read",         Name = "Ver reportes",                  HttpMethod = "GET",  RoutePattern = "/api/v1/reportes",                   IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["validaciones"], Slug = "validaciones.read",     Name = "Ver validaciones",              HttpMethod = "GET",  RoutePattern = "/api/v1/validaciones",               IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["validaciones"], Slug = "validaciones.manage",   Name = "Gestionar validaciones",        HttpMethod = "PUT",  RoutePattern = "/api/v1/validaciones/{id}/approve",  IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["usuarios"],     Slug = "usuarios.manage",       Name = "Gestionar usuarios y permisos", HttpMethod = "GET",  RoutePattern = "/api/v1/security/users",             IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["rbac"],         Slug = "rbac.manage",           Name = "Administrar RBAC",              HttpMethod = "GET",  RoutePattern = "/api/v1/superadmin/modules",         IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["improntas"],    Slug = "improntas.read",        Name = "Ver improntas",                 HttpMethod = "GET",  RoutePattern = "/api/v1/admin/improntas",            IsActive = true, CreatedAt = now },
            new() { Id = Guid.CreateVersion7(), ModuleId = mid["improntas"],    Slug = "improntas.generate",    Name = "Generar impronta",              HttpMethod = "POST", RoutePattern = "/api/v1/admin/improntas/generate",   IsActive = true, CreatedAt = now },
        };

        db.RbacActions.AddRange(actions);
        await db.SaveChangesAsync(cancellationToken);

        // SuperAdmin: todos los permisos
        var superAdminRole = await db.Roles.FirstOrDefaultAsync(r => r.Code == "SuperAdmin", cancellationToken);
        if (superAdminRole is not null)
        {
            var existingSA = await db.RoleGrants
                .Where(g => g.RoleId == superAdminRole.Id)
                .Select(g => g.PermissionId)
                .ToListAsync(cancellationToken);

            db.RoleGrants.AddRange(actions
                .Where(a => !existingSA.Contains(a.Id))
                .Select(a => new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = superAdminRole.Id,
                    PermissionId = a.Id,
                    CreatedAt = now,
                }));
        }

        // AdminCompany + admin_tramites: todo excepto rbac.manage, repartido por producto (HU #12964,
        // decisión D1): los módulos de plataforma van a AdminCompany y los de Trámites a admin_tramites.
        // tr_role_permissions_same_product rechaza cualquier otra combinación.
        var productByModule = modules.ToDictionary(m => m.Id, m => m.ProductCode);
        foreach (var (roleCode, product) in new[] { (ProductRoleCodes.AdminCompany, "plataforma"), (ProductRoleCodes.AdminTramites, "tramites") })
        {
            var adminRole = await db.Roles.FirstOrDefaultAsync(r => r.Code == roleCode && r.DeletedAt == null, cancellationToken);
            if (adminRole is null)
                continue;

            var existing = await db.RoleGrants
                .Where(g => g.RoleId == adminRole.Id)
                .Select(g => g.PermissionId)
                .ToListAsync(cancellationToken);

            db.RoleGrants.AddRange(actions
                .Where(a => a.Slug != "rbac.manage" && productByModule[a.ModuleId] == product && !existing.Contains(a.Id))
                .Select(a => new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = adminRole.Id,
                    PermissionId = a.Id,
                    CreatedAt = now,
                }));
        }

        await db.SaveChangesAsync(cancellationToken);

        // HU #13663: en una base nueva el DDL 145 corrió antes de que existieran estos grants, así que el backfill
        // por familia no los alcanzó. Este camino solo corre al sembrar el catálogo base (early-return en bases ya
        // sembradas), así que no re-otorga lo que un administrador haya quitado (HU #13640).
        var adminTramitesId = await db.Roles
            .Where(r => r.Code == ProductRoleCodes.AdminTramites && r.DeletedAt == null)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (adminTramitesId is { } atId)
            await GrantFamilyPermissionsLikeTramitesAsync(db, atId, cancellationToken);
    }

    /// <summary>
    /// HU #13663: un rol con <c>tramites.read</c> / <c>tramites.create</c> recibe los <c>.read</c> / <c>.create</c> de las tres
    /// familias (matriculas, traspasos, otros-tramites), igual que el backfill del DDL 145. Solo agrega lo que falta.
    /// </summary>
    internal static async Task GrantFamilyPermissionsLikeTramitesAsync(FlitDbContext db, Guid roleId, CancellationToken ct)
    {
        var pairs = new (string Base, string[] Familias)[]
        {
            ("tramites.read", ["matriculas.read", "traspasos.read", "otros-tramites.read"]),
            ("tramites.create", ["matriculas.create", "traspasos.create", "otros-tramites.create"]),
        };
        var slugs = pairs.SelectMany(p => p.Familias.Append(p.Base)).ToArray();
        var idBySlug = await db.RbacActions.Where(a => slugs.Contains(a.Slug)).ToDictionaryAsync(a => a.Slug, a => a.Id, ct);
        var existing = (await db.RoleGrants.Where(g => g.RoleId == roleId).Select(g => g.PermissionId).ToListAsync(ct)).ToHashSet();
        var now = DateTimeOffset.UtcNow;
        foreach (var (baseSlug, familias) in pairs)
        {
            if (!idBySlug.TryGetValue(baseSlug, out var baseId) || !existing.Contains(baseId))
                continue;
            foreach (var slug in familias)
            {
                if (idBySlug.TryGetValue(slug, out var id) && existing.Add(id))
                    db.RoleGrants.Add(new RoleGrant { Id = Guid.CreateVersion7(), RoleId = roleId, PermissionId = id, CreatedAt = now });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Reportes 2.0 — permisos por pestaña + administración de programación/alertas
    /// (docs/contratos-reportes-v2.md §3). Idempotente y separado de SeedBaseModulesAsync
    /// (que hace early-return en BDs ya sembradas): agrega solo los slugs que falten al
    /// módulo "reportes" y los concede a SuperAdmin y AdminCompany.
    /// </summary>
    private static async Task SeedReportesPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var reportesModule = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "reportes" && m.DeletedAt == null, ct);
        if (reportesModule is null)
            return;

        var now = DateTimeOffset.UtcNow;

        var slugs = new (string Slug, string Name, string RoutePattern)[]
        {
            ("reportes.resumen.read",        "Ver pestaña Resumen general",        "/api/v1/analytics/overview"),
            ("reportes.operacion.read",      "Ver pestaña Operación/Trámites",     "/api/v1/analytics/funnel"),
            ("reportes.ot.read",             "Ver pestaña Organismo de Tránsito",  "/api/v1/analytics/ot-metrics"),
            ("reportes.uso.read",            "Ver pestaña Uso del aplicativo",     "/api/v1/analytics/usage"),
            ("reportes.productividad.read",  "Ver pestaña Productividad",          "/api/v1/analytics/productivity/top"),
            ("reportes.consultas.read",      "Ver pestaña Consultas",              "/api/v1/analytics/queries/run"),
            ("reportes.programacion.manage", "Administrar informes programados y alertas", "/api/v1/analytics/report-schedules"),
        };

        var existingSlugs = await db.RbacActions
            .Where(a => a.ModuleId == reportesModule.Id)
            .Select(a => a.Slug)
            .ToListAsync(ct);

        var newActions = slugs
            .Where(s => !existingSlugs.Contains(s.Slug))
            .Select(s => new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = reportesModule.Id,
                Slug = s.Slug,
                Name = s.Name,
                HttpMethod = s.Slug.EndsWith(".manage", StringComparison.Ordinal) ? "POST" : "GET",
                RoutePattern = s.RoutePattern,
                IsActive = true,
                CreatedAt = now,
            })
            .ToArray();

        if (newActions.Length == 0)
            return;

        db.RbacActions.AddRange(newActions);
        await db.SaveChangesAsync(ct);

        // Grants: SuperAdmin y admin_tramites reciben todos los permisos nuevos de reportes (HU #12964: los
        // permisos de Trámites ya no van a AdminCompany, que es de plataforma).
        foreach (var roleCode in new[] { "SuperAdmin", ProductRoleCodes.AdminTramites })
        {
            var roles = await db.Roles.Where(r => r.Code == roleCode).ToListAsync(ct);
            foreach (var role in roles)
            {
                var existing = await db.RoleGrants
                    .Where(g => g.RoleId == role.Id)
                    .Select(g => g.PermissionId)
                    .ToListAsync(ct);

                db.RoleGrants.AddRange(newActions
                    .Where(a => !existing.Contains(a.Id))
                    .Select(a => new RoleGrant
                    {
                        Id = Guid.CreateVersion7(),
                        RoleId = role.Id,
                        PermissionId = a.Id,
                        CreatedAt = now,
                    }));
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Feature #10813 — permisos de lectura y export de Reportes Detallados. Desde la HU #13580 (Épica #13271)
    /// son una pestaña del módulo <c>reportes</c>: se siembran ahí y una base que aún los tenga en el módulo
    /// <c>reportes-detallados</c> converge igual que con el DDL 135 (mueve los permisos, conservando sus grants, y
    /// retira el módulo con borrado lógico). Idempotente sobre BDs ya sembradas.
    /// </summary>
    private static async Task SeedDetailedReportPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "reportes" && m.DeletedAt == null, ct);
        if (module is null)
            return;

        var slugs = new (string Slug, string Name, string RoutePattern, string Method)[]
        {
            ("reportes.detallados.read",   "Ver reportes detallados",   "/api/v1/detailed-report/procedures",        "GET"),
            ("reportes.detallados.export", "Exportar reportes detallados", "/api/v1/detailed-report/procedures/export", "GET"),
        };
        var slugCodes = slugs.Select(s => s.Slug).ToArray();

        var seeded = await db.RbacActions
            .Where(a => slugCodes.Contains(a.Slug))
            .ToListAsync(ct);
        foreach (var action in seeded.Where(a => a.ModuleId != module.Id))
        {
            action.ModuleId = module.Id;
            action.UpdatedAt = now;
        }

        var legacyModule = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "reportes-detallados" && m.DeletedAt == null, ct);
        if (legacyModule is not null)
        {
            legacyModule.IsActive = false;
            legacyModule.DeletedAt = now;
            legacyModule.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        var existingSlugs = seeded.Select(a => a.Slug).ToList();
        var newActions = slugs
            .Where(s => !existingSlugs.Contains(s.Slug))
            .Select(s => new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = s.Slug,
                Name = s.Name,
                HttpMethod = s.Method,
                RoutePattern = s.RoutePattern,
                IsActive = true,
                CreatedAt = now,
            })
            .ToArray();

        if (newActions.Length == 0)
            return;

        db.RbacActions.AddRange(newActions);
        await db.SaveChangesAsync(ct);

        foreach (var roleCode in new[] { "SuperAdmin", ProductRoleCodes.AdminTramites })
        {
            var roles = await db.Roles.Where(r => r.Code == roleCode).ToListAsync(ct);
            foreach (var role in roles)
            {
                var existing = await db.RoleGrants
                    .Where(g => g.RoleId == role.Id)
                    .Select(g => g.PermissionId)
                    .ToListAsync(ct);

                db.RoleGrants.AddRange(newActions
                    .Where(a => !existing.Contains(a.Id))
                    .Select(a => new RoleGrant
                    {
                        Id = Guid.CreateVersion7(),
                        RoleId = role.Id,
                        PermissionId = a.Id,
                        CreatedAt = now,
                    }));
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// LOG QX (HU #10794) — módulo <c>logqx</c> + permiso <c>logqx.read</c> que protege
    /// <c>GET /api/v1/admin/log-qx</c>. Idempotente y separado de <see cref="SeedBaseModulesAsync"/>
    /// (que hace early-return en BDs ya sembradas): crea el módulo y el permiso si faltan y concede el
    /// permiso a SuperAdmin. SuperAdmin además bypassa por rol en runtime; el grant deja el permiso
    /// asignado y visible para gestión RBAC (p. ej. para asignarlo luego a un rol de soporte). No se
    /// concede a AdminCompany: el LOG QX es una herramienta de diagnóstico cross-tenant de
    /// soporte/administración FLIT, no de administradores de compañía.
    /// </summary>
    private static async Task SeedLogQxPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "logqx" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "logqx",
                Name = "LOG QX",
                SortOrder = 8,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        var action = await db.RbacActions
            .FirstOrDefaultAsync(a => a.Slug == "logqx.read", ct);
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = "logqx.read",
                Name = "Ver LOG QX",
                HttpMethod = "GET",
                RoutePattern = "/api/v1/admin/log-qx",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        // Grant a SuperAdmin (idempotente): solo si aún no lo tiene.
        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin")
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Observabilidad ICT (Feature #10888, §A.11) — módulo <c>ict-logs</c> + permiso <c>ict.logs.read</c>
    /// que protege <c>GET /api/v1/ict/logs</c> (submódulo frontend de logs/alertas ICT). Mismo patrón e
    /// idempotencia que <see cref="SeedLogQxPermissionsAsync"/>: crea módulo y permiso si faltan y concede
    /// el permiso a SuperAdmin (que además bypassa por rol). Sin este seed, ningún usuario no-superadmin
    /// podía recibir el permiso por el flujo RBAC estándar.
    /// </summary>
    private static async Task SeedIctLogsPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "ict-logs" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "ict-logs",
                Name = "Logs ICT",
                SortOrder = 9,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        var action = await db.RbacActions
            .FirstOrDefaultAsync(a => a.Slug == "ict.logs.read", ct);
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = "ict.logs.read",
                Name = "Ver logs ICT",
                HttpMethod = "GET",
                RoutePattern = "/api/v1/ict/logs",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        // Grant a SuperAdmin (idempotente): solo si aún no lo tiene.
        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin")
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Revelado de datos personales en la Trazabilidad ICT (Feature #11814, HU #11820) — permiso
    /// <c>ict.pii.reveal</c> que protege <c>POST /api/v1/ict/trazabilidad/tramites/{numero}/datos/revelar</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Cuelga del módulo <c>ict-logs</c> que ya existe, y no de uno nuevo: es el mismo módulo que
    /// gobierna la observabilidad ICT, así que quien administra roles encuentra «Ver logs ICT» y
    /// «Revelar datos personales» uno al lado del otro, que es como se deciden juntos.
    /// </para>
    /// <para>
    /// Es una acción DISTINTA de <c>ict.logs.read</c> a propósito: si se reutilizara aquel, cualquiera
    /// que pudiera abrir la pantalla vería la PII en claro y el enmascarado no protegería de nada.
    /// Al ser un permiso propio, el valor por defecto es «cerrado» —el correcto para datos
    /// personales— y abrirlo es una decisión explícita de quien administra los roles.
    /// </para>
    /// <para>
    /// Sin este seed el permiso solo existía dentro del código: ningún usuario que no fuera
    /// SuperAdmin podía recibirlo por el flujo RBAC, ni siquiera el administrador de una empresa,
    /// porque la acción no aparecía en el catálogo para poder concederla.
    /// </para>
    /// </remarks>
    private static async Task SeedIctPiiRevealPermissionAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        // El módulo lo crea SeedIctLogsPermissionsAsync, que corre justo antes. Si no estuviera, se
        // omite en vez de crear un módulo suelto: un permiso huérfano no se puede administrar.
        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "ict-logs" && m.DeletedAt == null, ct);
        if (module is null)
        {
            return;
        }

        var action = await db.RbacActions
            .FirstOrDefaultAsync(a => a.Slug == "ict.pii.reveal", ct);
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = "ict.pii.reveal",
                Name = "Revelar datos personales de un trámite ICT",
                HttpMethod = "POST",
                RoutePattern = "/api/v1/ict/trazabilidad/tramites/{numero}/datos/revelar",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        // Solo a SuperAdmin (que además bypassa por rol). NO se concede a los roles de empresa: el
        // acceso a datos personales lo abre quien administra los roles, caso por caso.
        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin")
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Bug #13445, punto 4 (decisión D10) — permisos propios de Trazabilidad ICT (<c>ict.trazabilidad.read</c>)
    /// y Reportes ICT (<c>ict.reportes.read</c>), en el módulo <c>ict-logs</c>, concedidos a SuperAdmin y a
    /// <c>admin_tramites</c> (el rol de Trámites que acompaña a AdminCompany).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Logs ICT queda solo para SuperAdmin por regla de rol en core-ict, así que <c>ict.logs.read</c> NO se
    /// concede aquí; tampoco <c>ict.pii.reveal</c> (D11): el administrador de la empresa ve la trazabilidad
    /// enmascarada y el revelado lo abre quien administra los roles, caso por caso.
    /// </para>
    /// <para>
    /// Paso propio e idempotente, como <see cref="SeedIctLogsPermissionsAsync"/>: corre en cada arranque con
    /// <c>Seed:RbacCatalog</c> encendido, también sobre bases ya sembradas, y solo agrega lo que falta. El
    /// módulo <c>ict-logs</c> es del producto <c>tramites</c> (DDL 120), por eso el grant va a
    /// <c>admin_tramites</c> y no a AdminCompany (<c>tr_role_permissions_same_product</c> lo rechazaría).
    /// </para>
    /// </remarks>
    private static async Task SeedIctTrazabilidadYReportesPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        // El módulo lo crea SeedIctLogsPermissionsAsync, que corre antes. Sin él no se crean permisos huérfanos.
        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "ict-logs" && m.DeletedAt == null, ct);
        if (module is null)
        {
            return;
        }

        (string Slug, string Name, string RoutePattern)[] permisos =
        [
            ("ict.trazabilidad.read", "Ver trazabilidad ICT", "/api/v1/ict/trazabilidad/tramites"),
            ("ict.reportes.read", "Ver reportes ICT", "/api/v1/analytics/ict-reports"),
        ];

        string[] targetRoleCodes = ["SuperAdmin", ProductRoleCodes.AdminTramites];
        var roles = await db.Roles
            .Where(r => targetRoleCodes.Contains(r.Code) && r.DeletedAt == null)
            .ToListAsync(ct);

        foreach (var (slug, name, routePattern) in permisos)
        {
            var action = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == slug, ct);
            var actionCreated = action is null;
            if (action is null)
            {
                action = new RbacAction
                {
                    Id = Guid.CreateVersion7(),
                    ModuleId = module.Id,
                    Slug = slug,
                    Name = name,
                    HttpMethod = "GET",
                    RoutePattern = routePattern,
                    IsActive = true,
                    CreatedAt = now,
                };
                db.RbacActions.Add(action);
                await db.SaveChangesAsync(ct);
            }

            // HU #13640: admin_tramites recibe el default solo cuando el permiso se crea en esta ejecución;
            // SuperAdmin se re-concilia siempre. Un grant retirado por el Super Admin no vuelve al reiniciar.
            foreach (var role in roles.Where(r => actionCreated || r.Code == "SuperAdmin"))
            {
                var alreadyGranted = await db.RoleGrants
                    .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
                if (!alreadyGranted)
                {
                    db.RoleGrants.Add(new RoleGrant
                    {
                        Id = Guid.CreateVersion7(),
                        RoleId = role.Id,
                        PermissionId = action.Id,
                        CreatedAt = now,
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Historial operativo por placa (Feature #12189, HU #12191) — módulo <c>historial-placa</c> +
    /// permiso <c>historial-placa.read</c> que protege <c>GET /api/v1/tramites/instances/plate-history</c>.
    /// Mismo patrón e idempotencia que <see cref="SeedIctLogsPermissionsAsync"/>: crea módulo y permiso
    /// si faltan y concede el permiso sin duplicar si ya estaba concedido.
    /// </summary>
    /// <remarks>
    /// <para>
    /// El módulo se protege por PERMISO y no por nombre de rol. Los roles son DATOS gobernados por el
    /// CRUD de SuperAdmin (<c>POST /api/v1/superadmin/roles</c>, <c>PUT /roles/{id}/permissions</c>), no
    /// código: cada ambiente puede tener un catálogo distinto. Los nombres del borrador del PO
    /// —Documentador, OperarioFull, Validador, Gestor— no existen como <c>role code</c> en ninguna parte
    /// del código, así que cablearlos habría dejado el módulo abierto a roles inexistentes y cerrado a
    /// los reales. Con un slug propio basta que SuperAdmin lo asigne al rol que exista en cada ambiente.
    /// </para>
    /// <para>
    /// Se concede a <c>SuperAdmin</c>, <c>AdminCompany</c> y <c>Radicador</c> (decisión D4 del PO): los tres
    /// sí existen en el código. SuperAdmin además bypassa por rol, pero el grant explícito hace que el
    /// permiso aparezca marcado en la pantalla RBAC. Sin este seed la acción no figura en el catálogo y
    /// ningún usuario no-superadmin podría recibirla por el flujo RBAC estándar.
    /// </para>
    /// </remarks>
    private static async Task SeedHistorialPlacaPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "historial-placa" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "historial-placa",
                Name = "Historial por placa",
                SortOrder = 11,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        var action = await db.RbacActions
            .FirstOrDefaultAsync(a => a.Slug == "historial-placa.read", ct);
        var actionCreated = action is null;
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = "historial-placa.read",
                Name = "Ver historial por placa",
                HttpMethod = "GET",
                RoutePattern = "/api/v1/tramites/instances/plate-history",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        // Grant a los tres roles de D4 (idempotente): solo si aún no lo tienen. HU #12964: el de AdminCompany
        // pasa a admin_tramites, porque historial-placa es un módulo de Trámites. Se excluyen los roles
        // borrados lógicamente — conceder permisos a un rol eliminado no sirve a nadie.
        // HU #13640: solo SuperAdmin se re-concilia en cada arranque; los demás roles reciben el default
        // únicamente cuando el permiso se crea en esta ejecución, para no revertir lo que el Super Admin quitó.
        string[] targetRoleCodes = ["SuperAdmin", ProductRoleCodes.AdminTramites, "Radicador"];
        var roles = await db.Roles
            .Where(r => targetRoleCodes.Contains(r.Code) && r.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var role in roles.Where(r => actionCreated || r.Code == "SuperAdmin"))
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Descarga masiva de consolidados (épica #13216, HU #13369) — módulo <c>consolidado-masivo</c> +
    /// permiso <c>consolidado-masivo.download</c> que protege <c>POST /api/v1/tramites/consolidados/lotes</c>
    /// (y, con #13308, la creación desde la bandeja del OT). Calcado de
    /// <see cref="SeedHistorialPlacaPermissionsAsync"/>: crea módulo y permiso si faltan y concede el
    /// permiso sin duplicar si ya estaba concedido.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Grants directos: <c>SuperAdmin</c>, <c>admin_tramites</c>, <c>Radicador</c> y <c>ot_admin</c>
    /// (ADR-0070 A3.5 y A5.4). Los demás roles del OT no lo reciben por defecto: se conceden por RBAC.
    /// </para>
    /// <para>
    /// <b>AdminCompany NO recibe grant directo</b>, aunque el PO lo pidió (Q4). <c>AdminCompany</c> es de
    /// producto <c>plataforma</c> y el módulo es de <c>tramites</c>: el disparador
    /// <c>security.tr_role_permissions_same_product</c> (DDL 120, HU #12964) rechaza con
    /// <c>check_violation</c> ese grant, y la excepción en <c>SaveChangesAsync</c> tumbaría el sembrado del
    /// catálogo RBAC en el arranque de los tres ambientes. AdminCompany lo obtiene por el espejo
    /// AdminCompany → <c>admin_tramites</c> del mismo DDL (backfill y <c>tr_ura_mirror_admin_tramites</c>).
    /// <c>ot_admin</c> sí es de producto <c>tramites</c>, así que el disparador lo admite.
    /// </para>
    /// </remarks>
    private static async Task SeedConsolidadoMasivoPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "consolidado-masivo" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "consolidado-masivo",
                Name = "Descarga masiva de consolidados",
                SortOrder = 13,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        var action = await db.RbacActions
            .FirstOrDefaultAsync(a => a.Slug == "consolidado-masivo.download", ct);
        var actionCreated = action is null;
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = "consolidado-masivo.download",
                Name = "Descargar consolidados en lote",
                HttpMethod = "POST",
                RoutePattern = "/api/v1/tramites/consolidados/lotes",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        // Sin AdminCompany (ver remarks). Se excluyen los roles borrados lógicamente.
        string[] targetRoleCodes = ["SuperAdmin", ProductRoleCodes.AdminTramites, "Radicador", "ot_admin"];
        var roles = await db.Roles
            .Where(r => targetRoleCodes.Contains(r.Code) && r.DeletedAt == null)
            .ToListAsync(ct);
        // HU #13640: solo SuperAdmin se re-concilia en cada arranque; el resto recibe el default únicamente
        // cuando el permiso se crea en esta ejecución (un grant retirado por el Super Admin no vuelve).
        foreach (var role in roles.Where(r => actionCreated || r.Code == "SuperAdmin"))
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Cambio masivo de trámites asignado → entregado (HU #14910) — módulo <c>envio-ot-masivo</c> + permiso
    /// <c>tramites.enviar-al-ot.masivo</c> que protege <c>/api/v1/tramites/envio-ot-masivo/*</c>. Calcado de
    /// <see cref="SeedConsolidadoMasivoPermissionsAsync"/>: crea módulo y permiso si faltan y concede el permiso sin
    /// duplicar. Grants directos: <c>SuperAdmin</c> (bypass; se re-concilia en cada arranque) y <c>admin_tramites</c> (solo al
    /// crear el permiso: un grant retirado por el Super Admin no vuelve; AdminCompany lo hereda por el espejo hacia
    /// admin_tramites, ver SeedConsolidadoMasivoPermissionsAsync). Los demás roles lo reciben por RBAC.
    /// </summary>
    private static async Task SeedEnvioOtMasivoPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "envio-ot-masivo" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "envio-ot-masivo",
                Name = "Cambio masivo a entregado",
                SortOrder = 14,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        var action = await db.RbacActions
            .FirstOrDefaultAsync(a => a.Slug == "tramites.enviar-al-ot.masivo", ct);
        var actionCreated = action is null;
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = "tramites.enviar-al-ot.masivo",
                Name = "Enviar al OT en lote (asignado → entregado)",
                HttpMethod = "POST",
                RoutePattern = "/api/v1/tramites/envio-ot-masivo/lotes",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        string[] targetRoleCodes = ["SuperAdmin", ProductRoleCodes.AdminTramites];
        var roles = await db.Roles
            .Where(r => targetRoleCodes.Contains(r.Code) && r.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var role in roles.Where(r => actionCreated || r.Code == "SuperAdmin"))
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Administración de clientes ICT (Feature #10888, ronda 2) — módulo <c>ict-clients</c> + permiso
    /// <c>ict.clients.manage</c> que protege el CRUD de <c>ict.integration_clients</c>
    /// (<c>/api/v1/ict/clients</c>, submódulo "Clientes ICT" dentro de Usuarios y Roles). Mismo patrón e
    /// idempotencia que <see cref="SeedIctLogsPermissionsAsync"/>: crea módulo y permiso si faltan y concede
    /// el permiso a SuperAdmin (que además bypassa por rol).
    /// </summary>
    private static async Task SeedIctClientsPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "ict-clients" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "ict-clients",
                Name = "Clientes ICT",
                SortOrder = 10,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        var action = await db.RbacActions
            .FirstOrDefaultAsync(a => a.Slug == "ict.clients.manage", ct);
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = "ict.clients.manage",
                Name = "Administrar clientes ICT",
                HttpMethod = "POST",
                RoutePattern = "/api/v1/ict/clients",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        // Grant a SuperAdmin (idempotente): solo si aún no lo tiene.
        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin")
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Confirmación RUNT (Epic #12234, Feature #12276, HU #12313) — módulo <c>confirmacion-runt</c> con los
    /// permisos <c>runt_confirmation.settings.manage</c> (configuración global del proceso) y
    /// <c>runt_confirmation.history.read</c> (historial interno de intentos y corridas).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Es un submódulo de Administración → Plataforma, pero en el catálogo RBAC vive como módulo propio
    /// (no existe un módulo «plataforma» en <c>security.modules</c>: cada pantalla de Plataforma se ha
    /// protegido hasta hoy por <c>SuperAdminPolicy</c>). Un módulo propio es lo que permite concederle a un
    /// rol el historial SIN darle la configuración, que es la razón de ser de tener dos slugs.
    /// </para>
    /// <para>
    /// Solo se concede a SuperAdmin (que además bypassa por rol): abrir cualquiera de los dos a un rol
    /// concreto es un acto explícito de RBAC posterior a este seed. El grant explícito hace que el permiso
    /// aparezca marcado en la pantalla RBAC. Sin este seed la acción no figura en el catálogo y ningún
    /// usuario no-superadmin podría recibirla por el flujo RBAC estándar — lo que faltó en Trazabilidad ICT.
    /// </para>
    /// <para>
    /// Idempotente en los tres niveles (módulo por Code, acción por Slug, grant por RoleId+PermissionId),
    /// como <see cref="SeedHistorialPlacaPermissionsAsync"/>.
    /// </para>
    /// </remarks>
    private static async Task SeedRuntConfirmationPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "confirmacion-runt" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "confirmacion-runt",
                Name = "Plataforma · Confirmación RUNT",
                SortOrder = 12,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        var definitions = new (string Slug, string Name, string Method, string Route)[]
        {
            ("runt_confirmation.settings.manage",
                "Administrar la configuración de Confirmación RUNT",
                "PUT", "/api/v1/admin/runt-confirmation/settings"),
            ("runt_confirmation.history.read",
                "Ver el historial de Confirmación RUNT",
                "GET", "/api/v1/admin/runt-confirmation/history"),
        };

        var actions = new List<RbacAction>(definitions.Length);
        foreach (var d in definitions)
        {
            var action = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == d.Slug, ct);
            if (action is null)
            {
                action = new RbacAction
                {
                    Id = Guid.CreateVersion7(),
                    ModuleId = module.Id,
                    Slug = d.Slug,
                    Name = d.Name,
                    HttpMethod = d.Method,
                    RoutePattern = d.Route,
                    IsActive = true,
                    CreatedAt = now,
                };
                db.RbacActions.Add(action);
                await db.SaveChangesAsync(ct);
            }
            actions.Add(action);
        }

        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin" && r.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            foreach (var action in actions)
            {
                var alreadyGranted = await db.RoleGrants
                    .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
                if (!alreadyGranted)
                {
                    db.RoleGrants.Add(new RoleGrant
                    {
                        Id = Guid.CreateVersion7(),
                        RoleId = role.Id,
                        PermissionId = action.Id,
                        CreatedAt = now,
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Contingencia de proveedor RUNT (Épica #14644, Feature #14645, HU #14648) — módulo <c>contingencia-runt</c> con el permiso
    /// <c>runt_contingency.manage</c>, concedido SOLO a SuperAdmin (Super Admin FLIT): ningún rol de compañía lo trae, así la
    /// pantalla de permisos por usuario lo deja en «Solo SA» y la empresa no puede ver ni tocar la contingencia. Idempotente en los
    /// tres niveles (módulo por Code, acción por Slug, grant por RoleId+PermissionId), como
    /// <see cref="SeedRuntConfirmationPermissionsAsync"/>. El DDL <c>204-HU14648-runt-contingency-enforced.sql</c> lo marca exigido.
    /// </summary>
    private static async Task SeedRuntContingencyPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "contingencia-runt" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "contingencia-runt",
                Name = "Plataforma · Contingencia RUNT",
                SortOrder = 13,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        const string slug = "runt_contingency.manage";
        var action = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == slug, ct);
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = slug,
                Name = "Administrar la contingencia de proveedor RUNT",
                HttpMethod = "PUT",
                RoutePattern = "/api/v1/admin/platform/runt-contingency/{kind}",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin" && r.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Interruptor de OCR y límite de zip de la carga masiva de documentos (Épica #14676, HU #15009) — módulo <c>carga-documentos-ocr</c> con el
    /// permiso <c>carga_documentos_ocr.manage</c>, concedido SOLO a SuperAdmin (<c>PrivilegeCeiling.IsSuperAdminOnly</c>). Mismo patrón idempotente
    /// que <see cref="SeedRuntContingencyPermissionsAsync"/>; el DDL <c>216-Epica14676-carga-documentos-ocr-enforced.sql</c> lo marca exigido.
    /// </summary>
    private static async Task SeedCargaDocumentosOcrPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "carga-documentos-ocr" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "carga-documentos-ocr",
                Name = "Plataforma · Carga masiva de documentos",
                SortOrder = 15,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        const string slug = "carga_documentos_ocr.manage";
        var action = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == slug, ct);
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = slug,
                Name = "Administrar el OCR y el límite de zip de la carga masiva de documentos",
                HttpMethod = "PUT",
                RoutePattern = "/api/v1/admin/platform/carga-documentos-ocr",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin" && r.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Configurador GLOBAL de rondas de validación de identidad — módulo <c>identidad-rondas</c> con el permiso
    /// <c>identity_rounds.manage</c>, concedido SOLO a SuperAdmin (Super Admin FLIT): ningún rol de compañía lo trae
    /// (<c>PrivilegeCeiling.IsSuperAdminOnly</c>). Mismo patrón idempotente que <see cref="SeedRuntContingencyPermissionsAsync"/>.
    /// </summary>
    private static async Task SeedIdentityRoundsPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "identidad-rondas" && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "identidad-rondas",
                Name = "Plataforma · Rondas de validación de identidad",
                SortOrder = 14,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        const string slug = "identity_rounds.manage";
        var action = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == slug, ct);
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = slug,
                Name = "Administrar las rondas de validación de identidad",
                HttpMethod = "PUT",
                RoutePattern = "/api/v1/admin/platform/identity-rounds",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin" && r.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Generación documental autónoma (Feature #12201, HU #12205, ADR-0056-generacion-documental-standalone)
    /// — módulo <c>generacion-documental</c> + permisos <c>generacion-documental.read</c> y
    /// <c>generacion-documental.generate</c>, concedidos a SuperAdmin y AdminCompany.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Método propio e idempotente, DELIBERADAMENTE separado de <see cref="SeedBaseModulesAsync"/>: ese
    /// método hace early-return en cuanto existe el módulo <c>dashboard</c>, de modo que agregar una
    /// entrada a su array NO crearía el módulo en ninguna base ya sembrada (DEV/QA/PDN). Mismo patrón que
    /// <see cref="SeedLogQxPermissionsAsync"/>, <see cref="SeedIctLogsPermissionsAsync"/> y
    /// <see cref="SeedResetPasswordPermissionsAsync"/>.
    /// </para>
    /// <para>
    /// A diferencia de <c>logqx</c> / <c>ict-*</c> (herramientas de soporte FLIT), aquí el permiso SÍ se
    /// concede a AdminCompany: la generación documental es una función de negocio del administrador de la
    /// compañía. SuperAdmin además bypassa por rol en runtime; el grant deja el permiso visible y
    /// administrable en RBAC.
    /// </para>
    /// <para>
    /// La autorización de las rutas del módulo se resuelve por permiso
    /// (<c>RequirePermission("generacion-documental.*")</c>) y nunca por
    /// <c>AdminAuthorization.SuperAdminPolicy</c>: una policy de grupo dejaría a AdminCompany fuera del
    /// módulo pese a tener el permiso concedido aquí.
    /// </para>
    /// <para>
    /// Idempotencia en ambos sentidos: el módulo, cada permiso y cada grant se crean solo si faltan, de
    /// forma que un segundo arranque sobre la misma base no duplica filas ni lanza excepción.
    /// </para>
    /// </remarks>
    // internal (no private): Flit.Infrastructure.Tests (InternalsVisibleTo) verifica la idempotencia
    // del seeder sobre una base donde SeedBaseModulesAsync ya hizo early-return, que es el escenario
    // real de DEV/QA/PDN y no se puede reproducir llamando a SeedAsync (ejecuta DDL crudo).
    internal static async Task SeedGeneracionDocumentalPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        const string moduleCode = "generacion-documental";
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == moduleCode && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = moduleCode,
                Name = "Generación documental",
                SortOrder = 10,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        // (slug, nombre, método HTTP, ruta canónica que protege)
        var permissions = new[]
        {
            (Slug: "generacion-documental.read",
             Name: "Ver generación documental",
             HttpMethod: "GET",
             RoutePattern: "/api/v1/admin/generacion-documental"),
            (Slug: "generacion-documental.generate",
             Name: "Generar documentos sin trámite",
             HttpMethod: "POST",
             RoutePattern: "/api/v1/admin/generacion-documental/rues/generate"),
        };

        foreach (var permission in permissions)
        {
            var action = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == permission.Slug, ct);
            var actionCreated = action is null;
            if (action is null)
            {
                action = new RbacAction
                {
                    Id = Guid.CreateVersion7(),
                    ModuleId = module.Id,
                    Slug = permission.Slug,
                    Name = permission.Name,
                    HttpMethod = permission.HttpMethod,
                    RoutePattern = permission.RoutePattern,
                    IsActive = true,
                    CreatedAt = now,
                };
                db.RbacActions.Add(action);
                await db.SaveChangesAsync(ct);
            }

            // HU #13640: admin_tramites recibe el default solo cuando el permiso se crea en esta ejecución.
            foreach (var roleCode in actionCreated ? new[] { "SuperAdmin", ProductRoleCodes.AdminTramites } : new[] { "SuperAdmin" })
            {
                var roles = await db.Roles.Where(r => r.Code == roleCode).ToListAsync(ct);
                foreach (var role in roles)
                {
                    var alreadyGranted = await db.RoleGrants
                        .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
                    if (!alreadyGranted)
                    {
                        db.RoleGrants.Add(new RoleGrant
                        {
                            Id = Guid.CreateVersion7(),
                            RoleId = role.Id,
                            PermissionId = action.Id,
                            CreatedAt = now,
                        });
                    }
                }
            }

            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// HU #13638 (Épica #12753): al crear el rol global <c>ot_admin</c> en una base nueva le concede los
    /// permisos de los módulos OT (<c>ot-*</c>) que la migración <c>20261016150000_HU13638_SlugsOt</c> ya dejó
    /// en el catálogo. La migración corre antes que este seeder y no encuentra el rol, así que sin esto el
    /// Admin OT de una base nueva quedaría sin sus slugs. Solo se llama cuando el rol se crea (HU #13640).
    /// </summary>
    private static async Task GrantOtModulePermissionsAsync(FlitDbContext db, Guid roleId, CancellationToken ct)
    {
        var otModuleIds = await db.SecurityModules
            .Where(m => m.Code.StartsWith("ot-"))
            .Select(m => m.Id)
            .ToListAsync(ct);
        var actionIds = await db.RbacActions
            .Where(a => otModuleIds.Contains(a.ModuleId))
            .Select(a => a.Id)
            .ToListAsync(ct);
        var existing = await db.RoleGrants
            .Where(g => g.RoleId == roleId)
            .Select(g => g.PermissionId)
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        db.RoleGrants.AddRange(actionIds
            .Where(id => !existing.Contains(id))
            .Select(id => new RoleGrant
            {
                Id = Guid.CreateVersion7(),
                RoleId = roleId,
                PermissionId = id,
                CreatedAt = now,
            }));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// HU #12239 (Feature #12236) -- banners promocionales
    /// (ADR-0058-banners-tabla-global-sin-tenant-excepcion) -- modulo banners + permiso
    /// banners.manage, concedido SOLO a SuperAdmin (HU #13438, Épica #12750). Metodo propio e idempotente,
    /// separado de SeedBaseModulesAsync por el mismo motivo que SeedGeneracionDocumentalPermissionsAsync
    /// (ese metodo hace early-return si el modulo dashboard ya existe).
    /// </summary>
    internal static async Task SeedBannersPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        const string moduleCode = "banners";
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == moduleCode && m.DeletedAt == null, ct);
        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = moduleCode,
                Name = "Banners promocionales",
                ProductCode = "plataforma",
                SortOrder = 11,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        const string slug = "banners.manage";
        var action = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == slug, ct);
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = slug,
                Name = "Gestionar banners promocionales",
                HttpMethod = "POST",
                RoutePattern = "/api/v1/admin/banners",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        // HU #13438: la gestión de banners es exclusiva del Super Admin FLIT. Además de conceder el permiso a
        // SuperAdmin, retira cualquier grant sobre otro rol (bases ya sembradas con AdminCompany o roles
        // personalizados), de modo que el seeder converge al mismo estado que la migración 133.
        var superAdminRoleIds = await db.Roles
            .Where(r => r.Code == "SuperAdmin")
            .Select(r => r.Id)
            .ToListAsync(ct);
        foreach (var roleId in superAdminRoleIds)
        {
            var alreadyGranted = await db.RoleGrants
                .AnyAsync(g => g.RoleId == roleId && g.PermissionId == action.Id, ct);
            if (!alreadyGranted)
            {
                db.RoleGrants.Add(new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = roleId,
                    PermissionId = action.Id,
                    CreatedAt = now,
                });
            }
        }

        var strayGrants = await db.RoleGrants
            .Where(g => g.PermissionId == action.Id && !superAdminRoleIds.Contains(g.RoleId))
            .ToListAsync(ct);
        db.RoleGrants.RemoveRange(strayGrants);

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Reset administrativo de contraseña (HU #10170 + AdminCompany auth-parity): permiso
    /// <c>security.users.reset_password</c> en el módulo <c>usuarios</c>, concedido a
    /// AdminCompany (mismo tenant en runtime) y SuperAdmin (catálogo / bypass por rol).
    /// Idempotente; separado de <see cref="SeedBaseModulesAsync"/> porque ese método hace
    /// early-return si el módulo dashboard ya existe.
    /// </summary>
    private static async Task SeedResetPasswordPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        const string slug = "security.users.reset_password";
        var now = DateTimeOffset.UtcNow;

        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "usuarios" && m.DeletedAt == null, ct);
        if (module is null)
            return;

        var action = await db.RbacActions.FirstOrDefaultAsync(a => a.Slug == slug, ct);
        var actionCreated = action is null;
        if (action is null)
        {
            action = new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = slug,
                Name = "Restablecer contraseña de usuarios del tenant",
                HttpMethod = "POST",
                RoutePattern = "/api/v1/auth/admin/reset-password",
                IsActive = true,
                CreatedAt = now,
            };
            db.RbacActions.Add(action);
            await db.SaveChangesAsync(ct);
        }

        // HU #13640: AdminCompany recibe el default solo cuando el permiso se crea en esta ejecución; si el
        // Super Admin se lo quitó, el reinicio no lo devuelve. SuperAdmin se re-concilia siempre.
        foreach (var roleCode in actionCreated ? new[] { "SuperAdmin", "AdminCompany" } : new[] { "SuperAdmin" })
        {
            var roles = await db.Roles.Where(r => r.Code == roleCode).ToListAsync(ct);
            foreach (var role in roles)
            {
                var alreadyGranted = await db.RoleGrants
                    .AnyAsync(g => g.RoleId == role.Id && g.PermissionId == action.Id, ct);
                if (!alreadyGranted)
                {
                    db.RoleGrants.Add(new RoleGrant
                    {
                        Id = Guid.CreateVersion7(),
                        RoleId = role.Id,
                        PermissionId = action.Id,
                        CreatedAt = now,
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Feature #12155 (HU #12157) — módulo <c>admin-tramites-avanzado</c> + 6 permisos granulares
    /// para las acciones de gestión avanzada del administrador sobre trámites en el Dashboard:
    /// cambiar estado, anular, limpiar/cargar consolidado, reenviar validación de identidad y
    /// reasignar gestor. Mismo patrón e idempotencia que
    /// <see cref="SeedDetailedReportPermissionsAsync"/>: crea módulo y permisos si faltan.
    ///
    /// Catálogo cerrado por defecto (AC3 — slugs independientes entre sí): solo se concede a
    /// SuperAdmin (que además bypassa por rol en runtime), igual que
    /// <see cref="SeedIctPiiRevealPermissionAsync"/>. Ningún rol de empresa recibe estos permisos
    /// por seed; asignarlos a un rol concreto es una decisión explícita de quien administra RBAC,
    /// que es justamente el propósito de que cada acción tenga su propio slug.
    ///
    /// Esta HU no implementa los endpoints de negocio (los protegen las HUs dependientes
    /// #12158-#12162 con <c>.RequirePermission(...)</c>); el <c>RoutePattern</c> queda como
    /// referencia del endpoint planeado para el catálogo RBAC.
    /// </summary>
    private static async Task SeedAdminTramiteAdvancedPermissionsAsync(FlitDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var module = await db.SecurityModules
            .FirstOrDefaultAsync(m => m.Code == "admin-tramites-avanzado" && m.DeletedAt == null, ct);

        if (module is null)
        {
            module = new SecurityModule
            {
                Id = Guid.CreateVersion7(),
                Code = "admin-tramites-avanzado",
                Name = "Gestión avanzada de trámites (Admin)",
                SortOrder = 11,
                IsActive = true,
                CreatedAt = now,
            };
            db.SecurityModules.Add(module);
            await db.SaveChangesAsync(ct);
        }

        var slugs = new (string Slug, string Name, string RoutePattern, string Method)[]
        {
            ("AdminTramiteCambiarEstado",       "Cambiar estado de un trámite",              "/api/v1/admin/tramites/{id}/estado",                 "PUT"),
            ("AdminTramiteAnular",              "Anular un trámite",                         "/api/v1/admin/tramites/{id}/anular",                 "POST"),
            ("AdminTramiteLimpiarConsolidado",  "Limpiar el consolidado de un trámite",      "/api/v1/admin/tramites/{id}/consolidado/limpiar",    "POST"),
            ("AdminTramiteCargarConsolidado",   "Cargar el consolidado de un trámite",       "/api/v1/admin/tramites/{id}/consolidado/cargar",     "POST"),
            ("AdminTramiteReenviarValidacion",  "Reenviar validación de identidad",          "/api/v1/admin/tramites/{id}/reenviar-validacion",    "POST"),
            ("AdminTramiteReasignarGestor",     "Reasignar gestor de un trámite",            "/api/v1/admin/tramites/{id}/gestor",                 "PUT"),
            ("AdminTramiteCargarDocumento",     "Cargar un documento a un trámite",          "/api/v1/admin/tramites/{id}/documentos",             "POST"),
        };

        var existingSlugs = await db.RbacActions
            .Where(a => a.ModuleId == module.Id)
            .Select(a => a.Slug)
            .ToListAsync(ct);

        var newActions = slugs
            .Where(s => !existingSlugs.Contains(s.Slug))
            .Select(s => new RbacAction
            {
                Id = Guid.CreateVersion7(),
                ModuleId = module.Id,
                Slug = s.Slug,
                Name = s.Name,
                HttpMethod = s.Method,
                RoutePattern = s.RoutePattern,
                IsActive = true,
                CreatedAt = now,
            })
            .ToArray();

        if (newActions.Length > 0)
        {
            db.RbacActions.AddRange(newActions);
            await db.SaveChangesAsync(ct);
        }

        var allActions = await db.RbacActions
            .Where(a => a.ModuleId == module.Id)
            .ToListAsync(ct);

        // Grant a SuperAdmin (idempotente): solo si aún no lo tiene. Sin grant a AdminCompany u
        // otros roles de empresa — abrir cada permiso a un rol concreto es un acto explícito de
        // RBAC posterior a este seed (AC3).
        var superAdminRoles = await db.Roles
            .Where(r => r.Code == "SuperAdmin")
            .ToListAsync(ct);
        foreach (var role in superAdminRoles)
        {
            var existingGrants = await db.RoleGrants
                .Where(g => g.RoleId == role.Id)
                .Select(g => g.PermissionId)
                .ToListAsync(ct);

            db.RoleGrants.AddRange(allActions
                .Where(a => !existingGrants.Contains(a.Id))
                .Select(a => new RoleGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionId = a.Id,
                    CreatedAt = now,
                }));
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task ExecuteRawSqlScriptAsync(FlitDbContext db, string sql, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed)
            await connection.OpenAsync(cancellationToken);

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            if (wasClosed)
                await connection.CloseAsync();
        }
    }
}

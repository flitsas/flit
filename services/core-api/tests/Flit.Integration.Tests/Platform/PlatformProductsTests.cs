using System.Text;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Platform;
using Flit.Infrastructure.Persistence.Repositories.Platform;
using Flit.Infrastructure.Platform;
using Flit.Integration.Tests.Postgres;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.Platform;

/// <summary>
/// HU #12958 (B-03, ADR-0063) — schema <c>platform</c> contra PostgreSQL real: catálogo sembrado,
/// <c>tramites</c> encendido para las empresas existentes (backfill) y para las nuevas (disparador),
/// y el repositorio que enciende o apaga con auditoría en <c>admin.tenant_config_audit_logs</c>.
/// </summary>
public sealed class PlatformProductsTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string DdlResource = "Flit.Infrastructure.Persistence.Sql.Ddl.119-HU12958-platform-products.sql";
    private const string RetirarDemoResource = "Flit.Infrastructure.Persistence.Sql.Ddl.125-suite-retirar-producto-demo.sql";

    private async Task SeedTenantAsync(Guid? id = null, string code = "IT-LONE")
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.Lone(id, code));
        await ctx.SaveChangesAsync();
    }

    private static string LoadDdl(string resource = DdlResource)
    {
        using var stream = typeof(FlitDbContext).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // ── AC1 — catálogo ─────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task AC1_ElCatalogoTraeLosSeisProductosEnElOrdenDelContrato()
    {
        await using var ctx = NewContext();
        var products = await new ProductCatalogRepository(ctx).ListAsync();

        // `caja` (DDL 199) existe porque el rol ot_caja es de ese producto; no es una app de la suite (ListMyApps la excluye, ADR-0082).
        // `impuestos` (DDL 205, HU #14694) va en sort_order 60 e `iruc` (DDL 210, épica #14780) en 70 y `flotas` (DDL 222, ADR-0102) en 80.
        products.Select(p => p.Code).Should().Equal("plataforma", "tramites", "comparendos", "diagnostico", "caja", "impuestos", "iruc", "resoluciones");
        // BLOQ-1 (a, HU #14694): `impuestos` nace inactivo y se activa por ambiente (docs/impuestos/guia-despliegue.md).
        products.Where(p => p.Code != "impuestos").Should().OnlyContain(p => p.IsActive);
        products.Single(p => p.Code == "impuestos").IsActive.Should().BeFalse();
        products.Single(p => p.Code == "tramites").Name.Should().Be("Trámites");
    }

    // ── AC2 — tramites encendido para todas las empresas ──────────────────────────

    [PostgresFact]
    public async Task AC2_EmpresaNueva_NaceConTramitesEncendido()
    {
        await SeedTenantAsync();

        await using var ctx = NewContext();
        var rows = await ctx.Set<TenantProductEntity>().AsNoTracking()
            .Where(r => r.TenantId == TenantSeed.LoneId).ToListAsync();

        rows.Should().ContainSingle();
        rows[0].ProductCode.Should().Be("tramites");
        rows[0].Enabled.Should().BeTrue();
        rows[0].UpdatedBy.Should().BeNull("lo encendió el disparador, no un usuario");
    }

    [PostgresFact]
    public async Task AC2_Backfill_EnciendeTramitesAEmpresasQueNoLoTenian_YEsIdempotente()
    {
        // Simula una empresa anterior a la migración: sin disparador, nace sin filas.
        await using (var ctx = NewContext())
        {
            await ctx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.tenants DISABLE TRIGGER tr_tenants_default_products");
        }

        try
        {
            await SeedTenantAsync();
        }
        finally
        {
            await using var ctx = NewContext();
            await ctx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.tenants ENABLE TRIGGER tr_tenants_default_products");
        }

        await using (var ctx = NewContext())
        {
            (await ctx.Set<TenantProductEntity>().CountAsync(r => r.TenantId == TenantSeed.LoneId)).Should().Be(0);

            // Correr el DDL dos veces: la segunda no duplica ni falla. Comando Npgsql directo porque
            // ExecuteSqlRaw lee las llaves del regex ({1,39}) como parámetros de formato.
            await ctx.Database.OpenConnectionAsync();
            try
            {
                for (var i = 0; i < 2; i++)
                {
                    await using var cmd = ctx.Database.GetDbConnection().CreateCommand();
                    cmd.CommandText = LoadDdl();
                    await cmd.ExecuteNonQueryAsync();
                }

                // Cuatro del catálogo + `caja` (DDL 199) + `impuestos` (DDL 205) + `iruc` (épica #14780) + `flotas` (ADR-0102) + `demo`, que el
                // DDL 119 vuelve a sembrar: sin duplicados.
                (await ctx.Set<ProductEntity>().CountAsync()).Should().Be(9);
            }
            finally
            {
                // platform.products se preserva entre pruebas (PreservedSeededTables): el DDL 125 vuelve a retirar
                // `demo`, como en la cadena real de migraciones. Sin esto, AC1 ve `demo` si corre después.
                await using var cmd = ctx.Database.GetDbConnection().CreateCommand();
                cmd.CommandText = LoadDdl(RetirarDemoResource);
                await cmd.ExecuteNonQueryAsync();
            }
        }

        await using var check = NewContext();
        var rows = await check.Set<TenantProductEntity>().AsNoTracking()
            .Where(r => r.TenantId == TenantSeed.LoneId).ToListAsync();
        rows.Should().ContainSingle(r => r.ProductCode == "tramites" && r.Enabled);
        (await check.Set<ProductEntity>().AnyAsync(p => p.Code == "demo")).Should().BeFalse();
    }

    // ── AC3 — encender o apagar con auditoría ─────────────────────────────────────

    // changedBy va nulo: tenant_config_audit_logs.changed_by tiene FK a identity.users. La atribución
    // al usuario la cubre SetTenantProductEnabledHandlerTests.
    [PostgresFact]
    public async Task AC3_EncenderUnProductoNuevo_CreaLaFilaYAuditaEnabledYNotes()
    {
        await SeedTenantAsync();

        await using (var ctx = NewContext())
        {
            var change = await new TenantProductRepository(ctx)
                .SetAsync(TenantSeed.LoneId, "comparendos", enabled: true, notes: "Piloto", changedBy: null);

            change.Changed.Should().BeTrue();
            change.Current.Enabled.Should().BeTrue();
        }

        await using var check = NewContext();
        var audit = await check.TenantConfigAuditLogs.AsNoTracking()
            .Where(a => a.TenantId == TenantSeed.LoneId && a.EntityName == "TenantProduct")
            .OrderBy(a => a.FieldName).ToListAsync();

        audit.Select(a => a.FieldName).Should().Equal("enabled", "notes");
        audit.Should().OnlyContain(a => a.Operation == "create" && a.TargetEntityType == "TENANT_PRODUCT");
        audit[0].NewValue.Should().Be("true");
        audit[1].NewValue.Should().Be("\"Piloto\"");
    }

    [PostgresFact]
    public async Task AC3_ApagarTramites_AuditaElCambioYRepetirNoEscribeNada()
    {
        await SeedTenantAsync();

        await using (var ctx = NewContext())
        {
            var repo = new TenantProductRepository(ctx);
            (await repo.SetAsync(TenantSeed.LoneId, "tramites", enabled: false, notes: null, changedBy: null)).Changed.Should().BeTrue();
        }

        await using (var ctx = NewContext())
        {
            var repeat = await new TenantProductRepository(ctx).SetAsync(TenantSeed.LoneId, "tramites", enabled: false, notes: null, changedBy: null);
            repeat.Changed.Should().BeFalse();
        }

        await using var check = NewContext();
        var audit = await check.TenantConfigAuditLogs.AsNoTracking()
            .Where(a => a.TenantId == TenantSeed.LoneId && a.EntityName == "TenantProduct").ToListAsync();

        // El disparador dejó notas de la migración; apagar sin notas también las borra: dos campos.
        audit.Should().HaveCount(2);
        var enabled = audit.Single(a => a.FieldName == "enabled");
        enabled.OldValue.Should().Be("true");
        enabled.NewValue.Should().Be("false");
        enabled.Operation.Should().Be("update");
        audit.Single(a => a.FieldName == "notes").NewValue.Should().BeNull();
    }

    // ── Restricciones del motor ───────────────────────────────────────────────────

    [PostgresFact]
    public async Task Plataforma_NoSeHabilitaPorEmpresa_ElMotorLoRechaza()
    {
        await SeedTenantAsync();

        await using var ctx = NewContext();
        ctx.Set<TenantProductEntity>().Add(new TenantProductEntity { TenantId = TenantSeed.LoneId, ProductCode = "plataforma", Enabled = true });

        var act = () => ctx.SaveChangesAsync();
        (await act.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>()
            .Which.ConstraintName.Should().Be("ck_tenant_products_not_plataforma");
    }

    [PostgresFact]
    public async Task ProductoInexistente_ElMotorLoRechazaPorFk()
    {
        await SeedTenantAsync();

        await using var ctx = NewContext();
        var act = () => new TenantProductRepository(ctx).SetAsync(TenantSeed.LoneId, "resoluciones", enabled: true, notes: null, changedBy: null);

        (await act.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>()
            .Which.ConstraintName.Should().Be("fk_tenant_products_products");
    }

    // ── B-07 (HU #12967): los booleans de módulos pasan a la habilitación de productos ──

    [PostgresFact]
    public async Task B07_MigracionCopiaLosBooleans_YElLectorLeeLaHabilitacion()
    {
        await SeedTenantAsync();
        await using (var ctx = NewContext())
        {
            await ctx.Database.OpenConnectionAsync();
            await using var cmd = ctx.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = $"""
                INSERT INTO admin.tenant_operational_policies (tenant_id, tramites_module_enabled, comparendos_module_enabled)
                VALUES ('{TenantSeed.LoneId}', false, true);
                """;
            await cmd.ExecuteNonQueryAsync();

            using var stream = typeof(FlitDbContext).Assembly.GetManifestResourceStream("Flit.Infrastructure.Persistence.Sql.Ddl.121-HU12967-booleans-a-habilitacion.sql")!;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            cmd.CommandText = reader.ReadToEnd();
            await cmd.ExecuteNonQueryAsync();
        }

        await using var check = NewContext();
        var flags = await new TenantProductFlagsReader(check).GetAsync(TenantSeed.LoneId, TestContext.Current.CancellationToken);
        flags.Tramites.Should().BeFalse();
        flags.Comparendos.Should().BeTrue();
    }

    [PostgresFact]
    public async Task B07_LaMigracionNoPisaLoQueCambioUnSuperAdmin()
    {
        await SeedTenantAsync();
        await using (var ctx = NewContext())
        {
            // Un SuperAdmin ya decidió Trámites a mano (updated_by no nulo).
            await ctx.Database.ExecuteSqlRawAsync(
                "UPDATE platform.tenant_products SET updated_by = gen_random_uuid() WHERE tenant_id = {0} AND product_code = 'tramites'",
                TenantSeed.LoneId);
            await ctx.Database.OpenConnectionAsync();
            await using var cmd = ctx.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = $"INSERT INTO admin.tenant_operational_policies (tenant_id, tramites_module_enabled) VALUES ('{TenantSeed.LoneId}', false);";
            await cmd.ExecuteNonQueryAsync();
            using var stream = typeof(FlitDbContext).Assembly.GetManifestResourceStream("Flit.Infrastructure.Persistence.Sql.Ddl.121-HU12967-booleans-a-habilitacion.sql")!;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            cmd.CommandText = reader.ReadToEnd();
            await cmd.ExecuteNonQueryAsync();
        }

        await using var check = NewContext();
        (await new TenantProductFlagsReader(check).GetAsync(TenantSeed.LoneId, TestContext.Current.CancellationToken)).Tramites.Should().BeTrue();
    }

    // ── HU #14694 — datos del alta en el proveedor y precondición de activación (plan §1.3, D-EMAIL, DA-8) ──────

    private static readonly Guid AdminViejo = new("14694300-0000-4000-8000-0000000000b1");
    private static readonly Guid AdminNuevo = new("14694300-0000-4000-8000-0000000000b2");
    private static readonly Guid AdminPendiente = new("14694300-0000-4000-8000-0000000000b3");
    private static readonly Guid AdminRetirado = new("14694300-0000-4000-8000-0000000000b4");

    // Hija de una cabeza: cuatro usuarios con AdminCompany en la hija. Solo cuentan los activos con asignación vigente;
    // el más antiguo es el de la asignación más vieja (assigned_at).
    private async Task SeedAltaAsync(bool conAdminsActivos = true)
    {
        await using (var ctx = NewContext())
        {
            var cabeza = TenantSeed.GroupParent();
            cabeza.TaxId = "900.123.456-7";
            var hija = TenantSeed.ChildOf(cabeza.Id);
            hija.TaxId = "800111222-3";
            hija.LegalName = "Transportes Hija S.A.S.";
            ctx.Tenants.AddRange(cabeza, hija);
            await ctx.SaveChangesAsync();
        }

        var child = TenantSeed.ChildId;
        var activos = conAdminsActivos
            ? $"""
              ('{AdminViejo}','viejo14694@it.local','Viejo','active','{child}',now()),
              ('{AdminNuevo}','nuevo14694@it.local','Nuevo','active','{child}',now() - interval '30 days'),
              """
            : string.Empty;
        await using var cn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            $"""
            INSERT INTO identity.users (id, email, display_name, status, home_tenant_id, created_at) VALUES
              {activos}
              ('{AdminPendiente}','pendiente14694@it.local','Pendiente','pending','{child}',now()),
              ('{AdminRetirado}','retirado14694@it.local','Retirado','active','{child}',now());
            INSERT INTO security.roles (code, name, is_system, is_active, target_entity_type, product_code, tenant_id)
              VALUES ('AdminCompany','Administrador de Compañía',true,true,'COMPANY','plataforma',NULL);
            INSERT INTO security.user_role_assignments (tenant_id, user_id, role_id, assigned_at, deleted_at)
              SELECT '{child}', u.id, r.id, now() - (u.dias || ' days')::interval, u.borrado
                FROM security.roles r
               CROSS JOIN (VALUES
                 {(conAdminsActivos ? $"('{AdminViejo}'::uuid, 20, NULL::timestamptz), ('{AdminNuevo}'::uuid, 10, NULL::timestamptz)," : string.Empty)}
                 ('{AdminPendiente}'::uuid, 40, NULL::timestamptz),
                 ('{AdminRetirado}'::uuid, 50, now())) AS u(id, dias, borrado)
               WHERE r.code = 'AdminCompany';
            """,
            cn);
        await cmd.ExecuteNonQueryAsync();
    }

    [PostgresFact]
    public async Task DatosAlta_TraeRazonSocialNitYNitsDeLaCadena_YElAdminCompanyActivoMasAntiguo()
    {
        await SeedAltaAsync();

        await using var ctx = NewContext();
        var datos = await new DatosAltaProveedorStore(ctx).ObtenerAsync(TenantSeed.ChildId, TestContext.Current.CancellationToken);

        datos.Should().NotBeNull();
        datos!.LegalName.Should().Be("Transportes Hija S.A.S.");
        datos.TaxId.Should().Be("800111222-3");
        datos.Activa.Should().BeTrue();
        datos.TaxIdsAncestros.Should().Equal("900.123.456-7");
        datos.ContactEmail.Should().Be("viejo14694@it.local", "es la asignación de AdminCompany vigente más vieja de un usuario activo");
    }

    [PostgresFact]
    public async Task DatosAlta_SinAdminCompanyActivo_CorreoNulo_YLaPrecondicionNoSeCumple()
    {
        await SeedAltaAsync(conAdminsActivos: false);

        await using var ctx = NewContext();
        (await new DatosAltaProveedorStore(ctx).ObtenerAsync(TenantSeed.ChildId, TestContext.Current.CancellationToken))!
            .ContactEmail.Should().BeNull("el pendiente no está activo y el retirado no tiene la asignación vigente");
        (await new PrecondicionAdminCompanyActivo(ctx).CumpleAsync(TenantSeed.ChildId, "impuestos", TestContext.Current.CancellationToken))
            .Should().BeFalse();
    }

    [PostgresFact]
    public async Task Precondicion_ConAdminCompanyActivo_SeCumple()
    {
        await SeedAltaAsync();

        await using var ctx = NewContext();
        (await new PrecondicionAdminCompanyActivo(ctx).CumpleAsync(TenantSeed.ChildId, "impuestos", TestContext.Current.CancellationToken))
            .Should().BeTrue();
        (await new PrecondicionAdminCompanyActivo(ctx).CumpleAsync(TenantSeed.ParentId, "impuestos", TestContext.Current.CancellationToken))
            .Should().BeFalse("el AdminCompany de la hija no cuenta para la cabeza");
    }

    [PostgresFact]
    public async Task DatosAlta_EmpresaInexistente_EsNull()
    {
        await using var ctx = NewContext();
        (await new DatosAltaProveedorStore(ctx).ObtenerAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Should().BeNull();
    }
}

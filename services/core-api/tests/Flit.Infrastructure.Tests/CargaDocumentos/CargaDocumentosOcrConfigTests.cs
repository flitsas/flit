using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Flit.Admin.Application.Plataforma.CargaDocumentosOcr;
using Flit.Infrastructure.CargaDocumentos;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Infrastructure.Security;
using Flit.Modules.Security.Application.Roles;
using Flit.Tramites.Application.Storage;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Infrastructure.Tests.CargaDocumentos;

/// <summary>
/// Épica #14676, HU #15009 — DDL 216, modelo EF, almacén, lectura con caché de 15 s, permiso solo SuperAdmin y migración con
/// los atributos que la hacen descubrible.
/// </summary>
public sealed class CargaDocumentosOcrConfigTests
{
    private const string Slug = "carga_documentos_ocr.manage";

    private static string Ddl(string name)
    {
        using var stream = typeof(FlitDbContext).Assembly.GetManifestResourceStream("Flit.Infrastructure.Persistence.Sql.Ddl." + name);
        stream.Should().NotBeNull($"el DDL embebido {name} debe existir");
        using var reader = new StreamReader(stream!, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string Statements(string name) => Regex.Replace(Ddl(name), @"(?m)^\s*--.*$", string.Empty);

    [Fact]
    public void AC1_AC4_Ddl216_CreaFilaUnicaEncendidaYZipDe200_ConRango20a1024_SinTenantNiRls()
    {
        var sql = Ddl("216-Epica14676-carga-documentos-ocr-interruptor.sql");
        sql.Should().Contain("CREATE TABLE IF NOT EXISTS admin.carga_documentos_ocr_settings");
        sql.Should().Contain("ocr_enabled boolean NOT NULL DEFAULT true");
        sql.Should().Contain("max_zip_mb integer NOT NULL DEFAULT 200");
        sql.Should().Contain("CHECK (max_zip_mb BETWEEN 20 AND 1024)");
        sql.Should().Contain("CHECK (reason IS NULL OR length(reason) <= 500)");
        sql.Should().Contain("uq_carga_documentos_ocr_settings_singleton");
        sql.Should().Contain("tr_carga_documentos_ocr_settings_row_version").And.Contain("tr_carga_documentos_ocr_settings_audit");
        Statements("216-Epica14676-carga-documentos-ocr-interruptor.sql").Should().MatchRegex(@"INSERT INTO admin\.carga_documentos_ocr_settings \(ocr_enabled, max_zip_mb\)\s+SELECT true, 200");

        var stmts = Statements("216-Epica14676-carga-documentos-ocr-interruptor.sql");
        stmts.Should().NotMatchRegex(@"(?m)^\s*tenant_id\s");
        stmts.Should().NotContain("ROW LEVEL SECURITY").And.NotContain("CREATE POLICY");
    }

    [Fact]
    public void Ddl216_MarcaElPermisoComoExcluded_ConNombreEnforced_ParaQueElSeederLoReaplique()
    {
        const string file = "216-Epica14676-carga-documentos-ocr-enforced.sql";
        Statements(file).Should().Contain(Slug).And.Contain("'excluded'");
        EmbeddedDdl.EnforcedMarkerScripts().Should().Contain(file);
    }

    [Fact]
    public void Migracion_LlevaLosAtributosInline_YEjecutaLosDosScripts216()
    {
        var type = typeof(FlitDbContext).Assembly.GetType("Flit.Infrastructure.Migrations.Epica14676_CargaDocumentosOcrInterruptor");
        type.Should().NotBeNull();
        type!.GetCustomAttribute<DbContextAttribute>()!.ContextType.Should().Be<FlitDbContext>();
        type!.GetCustomAttribute<Microsoft.EntityFrameworkCore.Migrations.MigrationAttribute>()!.Id
            .Should().Be("20261211130000_Epica14676_CargaDocumentosOcrInterruptor");
    }

    [Fact]
    public void ModeloEf_MapeaLaTablaGlobalDeAdmin_ExcluidaDeMigracionesEf()
    {
        using var db = NewRelationalContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(CargaDocumentosOcrSettingsRow))!;
        entity.GetTableName().Should().Be("carga_documentos_ocr_settings");
        entity.GetSchema().Should().Be("admin");
        entity.FindProperty(nameof(CargaDocumentosOcrSettingsRow.OcrEnabled))!.GetColumnName().Should().Be("ocr_enabled");
        entity.FindProperty(nameof(CargaDocumentosOcrSettingsRow.MaxZipMb))!.GetColumnName().Should().Be("max_zip_mb");
        entity.FindProperty("TenantId").Should().BeNull();
        entity.IsTableExcludedFromMigrations().Should().BeTrue();
    }

    [Fact]
    public async Task AC1_AC4_Store_SinFila_DevuelveEncendidoY200()
    {
        await using var db = NewMemoryContext(Guid.NewGuid().ToString());
        var store = new CargaDocumentosOcrSettingsStore(db);

        var settings = await store.GetAsync(TestContext.Current.CancellationToken);

        settings.Enabled.Should().BeTrue();
        settings.MaxZipMb.Should().Be(200);
        settings.Reason.Should().BeNull();
        (await db.CargaDocumentosOcrSettings.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0, "leer no escribe");
    }

    [Fact]
    public async Task AC2_AC5_Store_Guarda_ConservaLoQueNoCambia_YNoDuplicaLaFila()
    {
        var ct = TestContext.Current.CancellationToken;
        var name = Guid.NewGuid().ToString();
        var actor = Guid.NewGuid();
        await using (var db = NewMemoryContext(name))
        {
            var saved = await new CargaDocumentosOcrSettingsStore(db).SaveAsync(false, null, "Proveedor caído", "Ana", actor, ct);
            saved.Enabled.Should().BeFalse();
            saved.MaxZipMb.Should().Be(200);
        }

        await using (var db = NewMemoryContext(name))
        {
            var saved = await new CargaDocumentosOcrSettingsStore(db).SaveAsync(null, 350, "Más capacidad", "Beto", actor, ct);
            saved.Enabled.Should().BeFalse("no se tocó el interruptor");
            saved.MaxZipMb.Should().Be(350);
        }

        await using var check = NewMemoryContext(name);
        var row = await check.CargaDocumentosOcrSettings.SingleAsync(ct);
        row.Reason.Should().Be("Más capacidad");
        row.UpdatedBy.Should().Be(actor);
        row.UpdatedByName.Should().Be("Beto");
        row.UpdatedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task AC7_Switch_DaElValorVigente_ConCacheDe15s_YSeRefrescaAlVencer()
    {
        var store = new CuentaStore { Value = new CargaDocumentosOcrSettings(false, 300, "x", null, null) };
        var cache = new MemoryCache(new MemoryCacheOptions());
        var sw = NewSwitch(store, cache);

        (await sw.GetAsync(TestContext.Current.CancellationToken)).Should().Be(new CargaDocumentosOcrConfig(false, 300));
        store.Value = CargaDocumentosOcrSettings.Default;
        (await sw.GetAsync(TestContext.Current.CancellationToken)).OcrEnabled.Should().BeFalse("dentro de los 15 s se sirve de la caché");
        store.Reads.Should().Be(1);

        cache.Remove("carga-documentos-ocr-config");
        (await sw.GetAsync(TestContext.Current.CancellationToken)).Should().Be(new CargaDocumentosOcrConfig(true, 200));
        store.Reads.Should().Be(2);
        CargaDocumentosOcrSwitch.CacheTtl.Should().Be(TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task AC7_Switch_SiLaLecturaFalla_NoRompeLaCarga_UsaElUltimoValorOElDefault()
    {
        var store = new CuentaStore { Value = new CargaDocumentosOcrSettings(false, 250, null, null, null) };
        var cache = new MemoryCache(new MemoryCacheOptions());
        var sw = NewSwitch(store, cache);

        store.Fail = true;
        (await sw.GetAsync(TestContext.Current.CancellationToken)).Should().Be(CargaDocumentosOcrConfig.Default, "sin valor previo: encendido y 200 MB");

        store.Fail = false;
        await sw.GetAsync(TestContext.Current.CancellationToken);
        cache.Remove("carga-documentos-ocr-config");
        store.Fail = true;
        (await sw.GetAsync(TestContext.Current.CancellationToken)).Should().Be(new CargaDocumentosOcrConfig(false, 250), "el último valor conocido");
    }

    [Fact]
    public void LosLimitesDeAdminYElDefaultDeTramites_Coinciden()
    {
        CargaDocumentosOcrConfig.DefaultMaxZipMb.Should().Be(CargaDocumentosOcrCatalog.DefaultMaxZipMb).And.Be(200);
        CargaDocumentosOcrCatalog.MinZipMb.Should().Be(20);
        CargaDocumentosOcrCatalog.MaxZipMb.Should().Be(1024);
        new CargaDocumentosOcrConfig(true, 200).MaxZipBytes.Should().Be(200L * 1024 * 1024);
    }

    [Fact]
    public void AC6_ElPermiso_EsSoloDeSuperAdmin_NoSeOtorgaAUnRolDeEmpresaNiPorUsuario()
    {
        PrivilegeCeiling.IsSuperAdminOnly(Slug).Should().BeTrue();
        PrivilegeCeiling.IsSuperAdminOnly("tramites.adjuntar").Should().BeFalse();
    }

    [Fact]
    public async Task Seed_CreaElModuloYElPermiso_ConcedidoSoloASuperAdmin_Idempotente()
    {
        var ct = TestContext.Current.CancellationToken;
        var name = Guid.NewGuid().ToString();
        await using (var seed = NewMemoryContext(name))
        {
            AddRole(seed, "SuperAdmin");
            AddRole(seed, "AdminCompany");
            await seed.SaveChangesAsync(ct);
        }

        for (var i = 0; i < 2; i++)
        {
            await using var db = NewMemoryContext(name);
            var method = typeof(DevelopmentAuthSeeder).GetMethod("SeedCargaDocumentosOcrPermissionsAsync", BindingFlags.NonPublic | BindingFlags.Static);
            method.Should().NotBeNull();
            await (Task)method!.Invoke(null, [db, ct])!;
        }

        await using var check = NewMemoryContext(name);
        (await check.SecurityModules.CountAsync(m => m.Code == "carga-documentos-ocr", ct)).Should().Be(1);
        var action = await check.RbacActions.SingleAsync(a => a.Slug == Slug, ct);
        action.HttpMethod.Should().Be("PUT");
        var roleIds = await check.RoleGrants.Where(g => g.PermissionId == action.Id).Select(g => g.RoleId).ToListAsync(ct);
        (await check.Roles.Where(r => roleIds.Contains(r.Id)).Select(r => r.Code).ToListAsync(ct)).Should().BeEquivalentTo(["SuperAdmin"]);
    }

    private static CargaDocumentosOcrSwitch NewSwitch(CuentaStore store, IMemoryCache cache)
    {
        var services = new ServiceCollection();
        services.AddScoped<ICargaDocumentosOcrSettingsStore>(_ => store);
        var provider = services.BuildServiceProvider();
        return new CargaDocumentosOcrSwitch(provider.GetRequiredService<IServiceScopeFactory>(), cache, NullLogger<CargaDocumentosOcrSwitch>.Instance);
    }

    private sealed class CuentaStore : ICargaDocumentosOcrSettingsStore
    {
        public CargaDocumentosOcrSettings Value { get; set; } = CargaDocumentosOcrSettings.Default;

        public bool Fail { get; set; }

        public int Reads { get; private set; }

        public Task<CargaDocumentosOcrSettings> GetAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Fail ? throw new InvalidOperationException("BD caída") : Task.FromResult(Value);
        }

        public Task<CargaDocumentosOcrSettings> SaveAsync(bool? enabled, int? maxZipMb, string reason, string actorName, Guid? actorUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private static void AddRole(FlitDbContext db, string code) =>
        db.Roles.Add(new Role
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Name = code,
            TargetEntityType = "COMPANY",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

    private static FlitDbContext NewMemoryContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(dbName).Options);

    private static FlitDbContext NewRelationalContext() =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseNpgsql("Host=localhost;Database=flit_model_only;Username=none;Password=none")
            .Options);
}

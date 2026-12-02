using System.Text;
using System.Text.RegularExpressions;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence;

/// <summary>
/// HU #14836 — verificación estática del DDL 209: un cambio de padre, tipo o NIT mueve <c>sync_version</c>
/// de los trámites afectados con el mismo patrón de «toque» del DDL 123.
/// </summary>
public sealed class SyncJerarquiaCompaniaGestoraSchemaTests
{
    private const string DdlResource =
        "Flit.Infrastructure.Persistence.Sql.Ddl.209-HU14836-sync-jerarquia-compania-gestora.sql";

    private static string Load()
    {
        using var stream = typeof(FlitDbContext).Assembly.GetManifestResourceStream(DdlResource);
        stream.Should().NotBeNull($"el DDL embebido {DdlResource} debe existir");
        using var reader = new StreamReader(stream!, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public void AC3_DisparaSoloAlCambiarPadreTipoONit()
    {
        var sql = Load();
        sql.Should().Contain("AFTER UPDATE OF parent_tenant_id, tenant_type, tax_id ON identity.tenants");
        sql.Should().Contain("OLD.parent_tenant_id IS DISTINCT FROM NEW.parent_tenant_id");
        sql.Should().Contain("OLD.tenant_type IS DISTINCT FROM NEW.tenant_type");
        sql.Should().Contain("OLD.tax_id IS DISTINCT FROM NEW.tax_id");
    }

    [Fact]
    public void AC3_ToqueSoloSyncChangedAtYSaltaLosYaSelladosEnLaTransaccion()
    {
        var sql = Regex.Replace(Load(), @"(?m)^\s*--.*$", string.Empty);
        sql.Should().Contain("SET sync_changed_at = now()");
        sql.Should().Contain("p.sync_xact IS DISTINCT FROM pg_current_xact_id()");
        sql.Should().NotContain("SET sync_version", "la versión la asigna solo tr_procedure_instances_sync_stamp");
        sql.Should().NotContain("row_version");
    }

    [Fact]
    public void AC3_AlcanceIgualAlDelFeed()
    {
        var sql = Load();
        sql.Should().Contain("p.is_migrated = false");
        sql.Should().Contain("00000000-0000-0000-0000-0000000f1171");
        sql.Should().Contain("h.to_status IN ('preasignacion', 'entregado')");
        sql.Should().Contain("c.parent_tenant_id = NEW.id", "el NIT del padre viaja en los trámites de sus hijos");
    }
}

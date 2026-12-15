using System.Text;
using Flit.Infrastructure.Migrations;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence;

/// <summary>
/// HU #14996 (Feature #14995, épica #14676) — paridad del DDL 217 con su migración: descubrible por atributos, Up que
/// carga el DDL embebido, Down que solo elimina las cinco tablas nuevas, y las convenciones del checklist (tenant_id,
/// RLS, índices, idempotencia, canal alineado con DDL 172). El comportamiento contra el motor lo cubre
/// <c>CargaDocumentosLotesSchemaMigrationTests</c> en Flit.Integration.Tests.
/// </summary>
public sealed class CargaDocumentosLotesDdlParityTests
{
    private const string DdlFile = "217-Epica14676-carga-documentos-lotes.sql";
    private static readonly string[] ConTenant =
        ["carga_documentos_batches", "carga_documentos_batch_tramites", "carga_documentos_files", "carga_documentos_audit"];

    private static string LoadDdl(string file = DdlFile)
    {
        var resource = "Flit.Infrastructure.Persistence.Sql.Ddl." + file;
        using var stream = typeof(FlitDbContext).Assembly.GetManifestResourceStream(resource);
        stream.Should().NotBeNull($"el DDL embebido {resource} debe existir");
        using var reader = new StreamReader(stream!, Encoding.UTF8);
        return string.Join('\n', reader.ReadToEnd().Split('\n').Select(l =>
        {
            var corte = l.IndexOf("--", StringComparison.Ordinal);
            return corte >= 0 ? l[..corte] : l;
        }));
    }

    private static string Tabla(string ddl, string nombre)
    {
        var ini = ddl.IndexOf($"CREATE TABLE IF NOT EXISTS tramites.{nombre} (", StringComparison.Ordinal);
        ini.Should().BeGreaterThan(-1, $"debe crearse tramites.{nombre}");
        var fin = ddl.IndexOf("\n);", ini, StringComparison.Ordinal);
        return ddl[ini..fin];
    }

    [Fact]
    public void LaMigracionEsDescubribleCargaElDdlYSuDownSoloEliminaLasTablasNuevas()
    {
        var m = new Epica14676_CargaDocumentosLotes();
        var t = m.GetType();
        t.GetCustomAttributes(typeof(DbContextAttribute), false).Cast<DbContextAttribute>()
            .Should().ContainSingle().Which.ContextType.Should().Be<FlitDbContext>();
        t.GetCustomAttributes(typeof(MigrationAttribute), false).Cast<MigrationAttribute>()
            .Should().ContainSingle().Which.Id.Should().Be("20261211140000_Epica14676_CargaDocumentosLotes");

        m.UpOperations.OfType<SqlOperation>().Single().Sql.Should().Contain("carga_documentos_batches");
        var down = m.DownOperations.OfType<SqlOperation>().Single().Sql;
        down.Should().Contain("DROP TABLE IF EXISTS tramites.carga_documentos_audit")
            .And.Contain("DROP TABLE IF EXISTS tramites.carga_documentos_files")
            .And.Contain("DROP TABLE IF EXISTS tramites.carga_documentos_batch_tramites")
            .And.Contain("DROP TABLE IF EXISTS tramites.carga_documentos_batches")
            .And.Contain("DROP TABLE IF EXISTS tramites.carga_documentos_settings");
        down.Should().NotContain("procedure_instance_attachments").And.NotContain("CASCADE");
        down.IndexOf("carga_documentos_files", StringComparison.Ordinal)
            .Should().BeLessThan(down.IndexOf("carga_documentos_batches", StringComparison.Ordinal), "las hijas caen primero");
    }

    [Fact]
    public void CadaTablaConTenantLoTieneNotNullFkRlsYPolitica()
    {
        var ddl = LoadDdl();
        foreach (var tabla in ConTenant)
        {
            System.Text.RegularExpressions.Regex.IsMatch(Tabla(ddl, tabla), @"tenant_id\s+uuid\s+NOT NULL").Should().BeTrue(tabla);
            ddl.Should().Contain($"ALTER TABLE tramites.{tabla} ENABLE ROW LEVEL SECURITY");
            ddl.Should().Contain($"CREATE POLICY tenant_isolation ON tramites.{tabla}");
        }

        ddl.Should().NotContain("FORCE ROW LEVEL SECURITY", "RLS decorativa, convención vigente");
        Tabla(ddl, "carga_documentos_settings").Should().NotContain("tenant_id", "los parámetros son globales de plataforma");
        ddl.Should().NotContain("max_zip_mb", "el tope del zip vive solo en admin.carga_documentos_ocr_settings (DDL 216, F4)");
    }

    [Fact]
    public void ElLoteGuardaCanalModoConfirmacionIdempotenciaYActividad()
    {
        var ddl = LoadDdl();
        var lote = Tabla(ddl, "carga_documentos_batches");

        // Mismos valores que ck_procedure_instances_channel (DDL 172).
        var ddl172 = LoadDdl("172-HU14317-canal-tramite.sql");
        const string canales = "'tramites', 'pn_web', 'pn_punto', 'integracion', 'aplicacion'";
        ddl172.Should().Contain($"channel IN ({canales})");
        lote.Should().Contain($"CHECK (channel IN ({canales}))").And.Contain("DEFAULT 'tramites'");

        lote.Should().Contain("origin IN ('por_tramite', 'zip')");
        lote.Should().Contain("confirmation_mode IN ('manual', 'automatica_por_regla')");
        lote.Should().Contain("ocr_applied").And.Contain("last_activity_at").And.Contain("expires_at")
            .And.Contain("request_hash").And.Contain("result_notified_at")
            .And.Contain("principal_type").And.Contain("principal_key");

        ddl.Should().Contain("CREATE UNIQUE INDEX IF NOT EXISTS uq_cd_batches_idempotency")
            .And.Contain("(tenant_id, channel, idempotency_key)")
            .And.Contain("WHERE idempotency_key IS NOT NULL");
        ddl.Should().Contain("ix_cd_batches_tenant_user_status")
            .And.Contain("(tenant_id, requested_by_user_id, status)")
            .And.Contain("ix_cd_batches_purge");
    }

    [Fact]
    public void ElArchivoGuardaDestinoTipoFuenteVeredictoEstadoYMotivo()
    {
        var f = Tabla(LoadDdl(), "carga_documentos_files");
        foreach (var col in new[]
                 {
                     "original_name", "storage_path", "proposed_doc_tipo",
                     "doc_tipo_source", "ocr_ok", "analysis_status", "confirm_status", "error_code", "confirm_reason_code",
                 })
        {
            f.Should().Contain(col);
        }

        f.Should().Contain("doc_tipo_source IS NULL OR doc_tipo_source IN ('nombre', 'ocr', 'manual')");
    }

    [Fact]
    public void TodaFkTieneOnDeleteOnUpdateEIndiceQueLaCubre_YSinTiposProhibidos()
    {
        var ddl = LoadDdl();
        var fks = System.Text.RegularExpressions.Regex.Matches(ddl, @"CONSTRAINT (fk_cd_\w+) FOREIGN KEY \((\w+)\)\s+REFERENCES [\w.]+ \(\w+\)(?<rest>[^,\n]*)");
        fks.Count.Should().Be(11);
        foreach (System.Text.RegularExpressions.Match fk in fks)
        {
            fk.Groups["rest"].Value.Should().Contain("ON DELETE").And.Contain("ON UPDATE", fk.Groups[1].Value);
            var col = fk.Groups[2].Value;
            System.Text.RegularExpressions.Regex.IsMatch(ddl, $@"CREATE (UNIQUE )?INDEX IF NOT EXISTS ix_cd_\w+\s+ON tramites\.\w+ \((tenant_id, )?{col}\b|UNIQUE \({col}\b")
                .Should().BeTrue($"la FK {fk.Groups[1].Value} ({col}) necesita índice");
        }

        ddl.Should().NotMatchRegex(@"(?i)\b(float|real|serial|bigserial)\b");
        ddl.Should().NotMatchRegex(@"(?i)\bjson\b(?!b)");
        ddl.Should().NotContain("timestamp ").And.NotContain("deleted_at", "sin soft delete: excepción E2 documentada");
    }

    [Fact]
    public void ElDdlEsIdempotenteYNoTocaTablasExistentes()
    {
        var ddl = LoadDdl();
        System.Text.RegularExpressions.Regex.Count(ddl, @"CREATE TABLE (?!IF NOT EXISTS)").Should().Be(0);
        System.Text.RegularExpressions.Regex.Count(ddl, @"CREATE (UNIQUE )?INDEX (?!IF NOT EXISTS)").Should().Be(0);
        ddl.Should().NotMatchRegex(@"ALTER TABLE tramites\.(?!carga_documentos_)");
        ddl.Should().NotMatchRegex(@"(ALTER|DROP|INSERT INTO|UPDATE|DELETE FROM)[^;]*procedure_instance_attachments");
        ddl.Should().Contain("WHERE NOT EXISTS (SELECT 1 FROM tramites.carga_documentos_settings)");
        ddl.Should().Contain("tr_carga_documentos_settings_audit");
        ddl.Should().NotContain("tr_carga_documentos_batches_audit").And.NotContain("tr_carga_documentos_files_audit");
    }
}

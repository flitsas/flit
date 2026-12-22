using System.Text;
using System.Text.RegularExpressions;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Tramites;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence;

/// <summary>
/// Épica #14775 (HU 1.1, ADR-0091) — validación estática de los DDLs 217/219 y mapeos EF Core
/// contra el checklist <c>db-schema-validator</c>.
/// </summary>
public sealed class ProcedureMessageWallSchemaTests
{
    private const string Ddl217 =
        "Flit.Infrastructure.Persistence.Sql.Ddl.217-Epica14775-configuracion-mensajes-tramite.sql";
    private const string Ddl219 =
        "Flit.Infrastructure.Persistence.Sql.Ddl.219-Epica14775-muro-mensajes-tramite.sql";

    private const string Ddl220 =
        "Flit.Infrastructure.Persistence.Sql.Ddl.220-Epica14775-muro-hilos-gestor.sql";

    private static string Load(string resource)
    {
        var assembly = typeof(FlitDbContext).Assembly;
        using var stream = assembly.GetManifestResourceStream(resource);
        stream.Should().NotBeNull($"el DDL embebido {resource} debe existir");
        using var reader = new StreamReader(stream!, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string Statements(string resource) =>
        Regex.Replace(Load(resource), @"(?m)^\s*--.*$", string.Empty);

    [Fact]
    public void Ddl217_CreaTablasGlobalesDeConfiguracionYSemilla1000Caracteres()
    {
        var sql = Load(Ddl217);
        sql.Should().Contain("CREATE TABLE IF NOT EXISTS admin.procedure_message_settings");
        sql.Should().Contain("uq_procedure_message_settings_singleton");
        sql.Should().Contain("max_characters integer NOT NULL DEFAULT 1000");
        sql.Should().Contain("CREATE TABLE IF NOT EXISTS admin.transit_office_message_recipients");
        sql.Should().Contain("uq_to_msg_recipients_office");
        sql.Should().Contain("@pii:medium");
        sql.Should().Contain("tr_procedure_message_settings_row_version");
        sql.Should().Contain("tr_procedure_message_settings_audit");
        sql.Should().Contain("tr_to_msg_recipients_row_version");
        sql.Should().Contain("tr_to_msg_recipients_audit");

        var stmts = Statements(Ddl217);
        stmts.Should().NotMatchRegex(@"(?m)^\s*tenant_id\s");
        stmts.Should().NotContain("ROW LEVEL SECURITY");
    }

    [Fact]
    public void Ddl219_CreaTablasDelMuroConRlsTriggersUnicidadYPii()
    {
        var sql = Load(Ddl219);
        sql.Should().Contain("CREATE TABLE IF NOT EXISTS tramites.procedure_instance_messages");
        sql.Should().Contain("CREATE TABLE IF NOT EXISTS tramites.procedure_instance_message_revisions");
        sql.Should().Contain("CREATE TABLE IF NOT EXISTS tramites.procedure_message_email_dispatches");
        sql.Should().Contain("uq_pi_msg_revisions_number");
        sql.Should().Contain("uq_pm_email_dispatches_message");
        sql.Should().Contain("ENABLE ROW LEVEL SECURITY");
        sql.Should().Contain("CREATE POLICY tenant_isolation ON tramites.procedure_instance_messages");
        sql.Should().Contain("CREATE POLICY tenant_isolation ON tramites.procedure_instance_message_revisions");
        sql.Should().Contain("CREATE POLICY tenant_isolation ON tramites.procedure_message_email_dispatches");
        sql.Should().Contain("@pii:low");
        sql.Should().Contain("@pii:medium");
        sql.Should().Contain("tr_pi_messages_row_version");
        sql.Should().Contain("tr_pi_messages_audit");
        sql.Should().Contain("tr_pm_email_dispatches_audit");
    }

    /// <summary>
    /// HU #15072 (A1, SP-1) — la columna <c>thread</c> nace sin DEFAULT (fail-closed), pasa a NOT NULL después
    /// del backfill a <c>organismo-plataforma</c> y solo admite los tres literales del canal.
    /// </summary>
    [Fact]
    public void Ddl220_AgregaHiloSinDefaultConBackfillYCheckDeLosTresCanales()
    {
        var stmts = Statements(Ddl220);

        stmts.Should().Contain(
            "ALTER TABLE tramites.procedure_instance_messages ADD COLUMN IF NOT EXISTS thread varchar(24) NULL;");
        stmts.Should().MatchRegex(
            @"UPDATE tramites\.procedure_instance_messages m\s+SET thread = 'organismo-plataforma',[^;]*WHERE m\.thread IS NULL;",
            "el backfill solo toca filas sin hilo: reaplicar no reescribe nada (AC1)");
        stmts.Should().Contain("ALTER TABLE tramites.procedure_instance_messages ALTER COLUMN thread SET NOT NULL;");
        stmts.Should().NotMatchRegex(@"(?i)thread[^;]*SET\s+DEFAULT");
        stmts.Should().NotMatchRegex(@"(?i)ADD COLUMN IF NOT EXISTS thread[^;]*DEFAULT");
        stmts.Should().Contain(
            "CHECK (thread IN ('organismo-plataforma', 'gestor-organismo', 'gestor-plataforma'))");

        // El backfill va ANTES del NOT NULL: si no, la migración falla con filas existentes.
        stmts.IndexOf("SET thread = 'organismo-plataforma'", StringComparison.Ordinal)
            .Should().BeLessThan(stmts.IndexOf("ALTER COLUMN thread SET NOT NULL", StringComparison.Ordinal));
    }

    /// <summary>HU #15072 (A1, SP-1) — coherencia hilo–lado y lado GESTOR en mensajes y despachos.</summary>
    [Fact]
    public void Ddl220_CoherenciaHiloLadoYLadoGestorEnMensajesYDespachos()
    {
        var stmts = Statements(Ddl220);

        stmts.Should().MatchRegex(@"ADD\s+CONSTRAINT ck_pi_messages_author_side\s");
        stmts.Should().Contain("CHECK (author_side IN ('SUPER_ADMIN', 'OT', 'GESTOR'))");
        stmts.Should().MatchRegex(@"ADD\s+CONSTRAINT ck_pi_messages_thread_author\s");
        stmts.Should().Contain("(thread = 'organismo-plataforma' AND author_side IN ('SUPER_ADMIN', 'OT'))");
        stmts.Should().Contain("(thread = 'gestor-organismo'     AND author_side IN ('GESTOR', 'OT'))");
        stmts.Should().Contain("(thread = 'gestor-plataforma'    AND author_side IN ('GESTOR', 'SUPER_ADMIN'))");
        stmts.Should().MatchRegex(@"ADD\s+CONSTRAINT ck_pm_email_dispatches_recipient_side\s");
        stmts.Should().Contain("CHECK (recipient_side IN ('SUPER_ADMIN', 'OT', 'GESTOR'))");

        // Idempotente: cada CHECK se suelta antes de recrearse.
        stmts.Should().Contain("DROP CONSTRAINT IF EXISTS ck_pi_messages_author_side;");
        stmts.Should().Contain("DROP CONSTRAINT IF EXISTS ck_pi_messages_thread;");
        stmts.Should().Contain("DROP CONSTRAINT IF EXISTS ck_pi_messages_thread_author;");
        stmts.Should().Contain("DROP CONSTRAINT IF EXISTS ck_pm_email_dispatches_recipient_side;");
    }

    /// <summary>HU #15072 (A1) — índice de la lectura por hilo y COMMENT con PII (SP-20, SP-21).</summary>
    [Fact]
    public void Ddl220_IndicePorHiloYCommentsConPii()
    {
        var stmts = Statements(Ddl220);

        stmts.Should().MatchRegex(
            @"CREATE INDEX IF NOT EXISTS ix_pi_messages_instance_thread_created\s+ON tramites\.procedure_instance_messages " +
            @"\(procedure_instance_id, thread, created_at ASC, id ASC\)\s+WHERE deleted_at IS NULL;");
        stmts.Should().Contain(
            "ALTER TABLE tramites.procedure_instance_messages ADD COLUMN IF NOT EXISTS author_entity_name varchar(200) NULL;");
        stmts.Should().MatchRegex(
            @"COMMENT ON COLUMN tramites\.procedure_message_email_dispatches\.recipients IS\s+'@pii:high ");
        stmts.Should().MatchRegex(
            @"COMMENT ON COLUMN tramites\.procedure_instance_messages\.author_entity_name IS\s+'@pii:low ");
        stmts.Should().MatchRegex(@"COMMENT ON COLUMN tramites\.procedure_instance_messages\.thread IS\s+'");
        stmts.Should().MatchRegex(@"COMMENT ON TABLE tramites\.procedure_instance_messages IS\s+'");
        stmts.Should().NotContain("@pii:medium");
    }

    /// <summary>HU #15072 (A1, diseño §1.3) — el modelo EF mapea el hilo (requerido, 24) y la entidad del autor (200).</summary>
    [Fact]
    public void ModeloEf_MapeaHiloRequeridoYEntidadDelAutorOpcional()
    {
        using var db = new FlitDbContext(
            new DbContextOptionsBuilder<FlitDbContext>()
                .UseNpgsql("Host=localhost;Database=flit_model_only;Username=none;Password=none")
                .Options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ProcedureInstanceMessageRow))!;

        var thread = entity.FindProperty("Thread")!;
        thread.Should().NotBeNull("la fila del mensaje debe exponer el hilo");
        thread.GetColumnName().Should().Be("thread");
        thread.IsNullable.Should().BeFalse();
        thread.GetMaxLength().Should().Be(24);
        thread.GetDefaultValueSql().Should().BeNull("sin default: un INSERT sin hilo debe fallar (SP-1)");

        var entidad = entity.FindProperty("AuthorEntityName")!;
        entidad.Should().NotBeNull("la fila del mensaje debe exponer la entidad del autor");
        entidad.GetColumnName().Should().Be("author_entity_name");
        entidad.IsNullable.Should().BeTrue();
        entidad.GetMaxLength().Should().Be(200);
    }

    [Fact]
    public void ModeloEf_MapeaLasCincoTablasExcluidasDeMigracionesYConConcurrencia()
    {
        using var db = new FlitDbContext(
            new DbContextOptionsBuilder<FlitDbContext>()
                .UseNpgsql("Host=localhost;Database=flit_model_only;Username=none;Password=none")
                .Options);
        var model = db.GetService<IDesignTimeModel>().Model;

        AssertEntity(model, typeof(ProcedureMessageSettingsRow), "admin", "procedure_message_settings");
        AssertEntity(model, typeof(TransitOfficeMessageRecipientRow), "admin", "transit_office_message_recipients");
        AssertEntity(model, typeof(ProcedureInstanceMessageRow), "tramites", "procedure_instance_messages");
        AssertEntity(model, typeof(ProcedureInstanceMessageRevisionRow), "tramites", "procedure_instance_message_revisions");
        AssertEntity(model, typeof(ProcedureMessageEmailDispatchRow), "tramites", "procedure_message_email_dispatches");
    }

    private static void AssertEntity(IModel model, Type clrType, string expectedSchema, string expectedTable)
    {
        var entity = model.FindEntityType(clrType);
        entity.Should().NotBeNull($"la configuración EF debe registrar {clrType.Name}");
        entity!.GetSchema().Should().Be(expectedSchema);
        entity!.GetTableName().Should().Be(expectedTable);
        entity!.IsTableExcludedFromMigrations().Should().BeTrue();
        entity!.FindProperty("RowVersion")!.IsConcurrencyToken.Should().BeTrue();
    }
}

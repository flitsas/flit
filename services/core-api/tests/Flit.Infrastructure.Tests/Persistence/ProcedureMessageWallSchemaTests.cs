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
/// Épica #14775 (HU 1.1, ADR-0091) — validación estática de los DDLs 217/218 y mapeos EF Core
/// contra el checklist <c>db-schema-validator</c>.
/// </summary>
public sealed class ProcedureMessageWallSchemaTests
{
    private const string Ddl217 =
        "Flit.Infrastructure.Persistence.Sql.Ddl.217-Epica14775-configuracion-mensajes-tramite.sql";
    private const string Ddl218 =
        "Flit.Infrastructure.Persistence.Sql.Ddl.218-Epica14775-muro-mensajes-tramite.sql";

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
    public void Ddl218_CreaTablasDelMuroConRlsTriggersUnicidadYPii()
    {
        var sql = Load(Ddl218);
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

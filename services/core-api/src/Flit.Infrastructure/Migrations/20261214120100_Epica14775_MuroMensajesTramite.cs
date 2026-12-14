using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14775 (ADR-0091) — tablas del muro de mensajes por trámite:
/// <c>tramites.procedure_instance_messages</c>, <c>tramites.procedure_instance_message_revisions</c>
/// y <c>tramites.procedure_message_email_dispatches</c>.
/// DDL: <c>218-Epica14775-muro-mensajes-tramite.sql</c>.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261214120100_Epica14775_MuroMensajesTramite")]
public partial class Epica14775_MuroMensajesTramite : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("218-Epica14775-muro-mensajes-tramite.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS tr_pm_email_dispatches_audit ON tramites.procedure_message_email_dispatches;
            DROP TRIGGER IF EXISTS tr_pm_email_dispatches_row_version ON tramites.procedure_message_email_dispatches;
            DROP TABLE IF EXISTS tramites.procedure_message_email_dispatches;

            DROP TRIGGER IF EXISTS tr_pi_msg_revisions_audit ON tramites.procedure_instance_message_revisions;
            DROP TRIGGER IF EXISTS tr_pi_msg_revisions_row_version ON tramites.procedure_instance_message_revisions;
            DROP TABLE IF EXISTS tramites.procedure_instance_message_revisions;

            DROP TRIGGER IF EXISTS tr_pi_messages_audit ON tramites.procedure_instance_messages;
            DROP TRIGGER IF EXISTS tr_pi_messages_row_version ON tramites.procedure_instance_messages;
            DROP TABLE IF EXISTS tramites.procedure_instance_messages;
            """);
}

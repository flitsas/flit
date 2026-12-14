using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14775 (ADR-0091) — tablas globales de configuración del muro de mensajes por trámite:
/// <c>admin.procedure_message_settings</c> y <c>admin.transit_office_message_recipients</c>.
/// DDL: <c>217-Epica14775-configuracion-mensajes-tramite.sql</c>.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261214120000_Epica14775_ConfiguracionMensajesTramite")]
public partial class Epica14775_ConfiguracionMensajesTramite : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("217-Epica14775-configuracion-mensajes-tramite.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS tr_to_msg_recipients_audit ON admin.transit_office_message_recipients;
            DROP TRIGGER IF EXISTS tr_to_msg_recipients_row_version ON admin.transit_office_message_recipients;
            DROP TABLE IF EXISTS admin.transit_office_message_recipients;

            DROP TRIGGER IF EXISTS tr_procedure_message_settings_audit ON admin.procedure_message_settings;
            DROP TRIGGER IF EXISTS tr_procedure_message_settings_row_version ON admin.procedure_message_settings;
            DROP TABLE IF EXISTS admin.procedure_message_settings;
            """);
}

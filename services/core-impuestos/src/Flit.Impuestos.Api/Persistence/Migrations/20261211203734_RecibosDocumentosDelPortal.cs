using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecibosDocumentosDelPortal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_recibos_tipo",
                schema: "impuestos",
                table: "recibos");

            migrationBuilder.AlterColumn<string>(
                name: "tipo",
                schema: "impuestos",
                table: "recibos",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(12)",
                oldMaxLength: 12);

            migrationBuilder.AddCheckConstraint(
                name: "ck_recibos_tipo",
                schema: "impuestos",
                table: "recibos",
                sql: "tipo IN ('VIGENCIA', 'CONSOLIDADO', 'PAZ_Y_SALVO', 'HISTORIAL_PAGOS', 'ESTADO_CUENTA', 'NOTIFICACION', 'CONSTANCIA_CONSULTA')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Los documentos del portal y la constancia no existen antes de esta migración: sin borrarlos no caben en varchar(12)
            // ni en el CHECK anterior. Los recibos de siempre no se tocan.
            migrationBuilder.Sql("DELETE FROM impuestos.recibos WHERE tipo IN ('HISTORIAL_PAGOS', 'ESTADO_CUENTA', 'NOTIFICACION', 'CONSTANCIA_CONSULTA');");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recibos_tipo",
                schema: "impuestos",
                table: "recibos");

            migrationBuilder.AlterColumn<string>(
                name: "tipo",
                schema: "impuestos",
                table: "recibos",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(24)",
                oldMaxLength: 24);

            migrationBuilder.AddCheckConstraint(
                name: "ck_recibos_tipo",
                schema: "impuestos",
                table: "recibos",
                sql: "tipo IN ('VIGENCIA', 'CONSOLIDADO', 'PAZ_Y_SALVO')");
        }
    }
}

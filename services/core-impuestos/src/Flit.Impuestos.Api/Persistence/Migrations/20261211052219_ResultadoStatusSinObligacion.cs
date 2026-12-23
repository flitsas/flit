using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResultadoStatusSinObligacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "resultado_status",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true,
                comment: "result.status: con_deuda, paz_y_salvo, sin_obligacion (14) o error.",
                oldClrType: typeof(string),
                oldType: "character varying(12)",
                oldMaxLength: 12,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 'sin_obligacion' (14) no cabe en varchar(12): esos ítems vuelven sin status, como antes de conocerlo.
            migrationBuilder.Sql("UPDATE impuestos.liquidacion_items SET resultado_status = NULL WHERE length(resultado_status) > 12;");

            migrationBuilder.AlterColumn<string>(
                name: "resultado_status",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "character varying(12)",
                maxLength: 12,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16,
                oldNullable: true,
                oldComment: "result.status: con_deuda, paz_y_salvo, sin_obligacion (14) o error.");
        }
    }
}

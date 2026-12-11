using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Diagnostico.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IntentoResultadoImpuesto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "monto_total",
                schema: "diagnostico",
                table: "intentos_consulta",
                type: "bigint",
                nullable: true,
                comment: "Impuesto (HU #14959): monto_total en pesos del intento exitoso; null si no se informó o en otras fuentes.");

            migrationBuilder.AddColumn<bool>(
                name: "tiene_deuda",
                schema: "diagnostico",
                table: "intentos_consulta",
                type: "boolean",
                nullable: true,
                comment: "Impuesto (HU #14959): tiene_deuda del resultado del intento exitoso; null en otras fuentes, en error o sin dato.");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "monto_total",
                schema: "diagnostico",
                table: "intentos_consulta");

            migrationBuilder.DropColumn(
                name: "tiene_deuda",
                schema: "diagnostico",
                table: "intentos_consulta");
        }
    }
}

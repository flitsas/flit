using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VentanaReciboPorVencer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ventana_recibo_por_vencer_dias",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "integer",
                nullable: false,
                defaultValue: 15,
                comment: "Días de aviso de recibo por vencer (B12, D5): 1 a 90.");

            migrationBuilder.AddCheckConstraint(
                name: "ck_configuracion_empresa_ventana_recibo",
                schema: "impuestos",
                table: "configuracion_empresa",
                sql: "ventana_recibo_por_vencer_dias BETWEEN 1 AND 90");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_configuracion_empresa_ventana_recibo",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "ventana_recibo_por_vencer_dias",
                schema: "impuestos",
                table: "configuracion_empresa");
        }
    }
}

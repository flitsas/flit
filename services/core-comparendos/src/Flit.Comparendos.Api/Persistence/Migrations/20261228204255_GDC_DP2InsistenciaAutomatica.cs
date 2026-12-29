using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_DP2InsistenciaAutomatica : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "dp_insistencia_automatica_activa",
                schema: "comparendos",
                table: "configuracion_empresa",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "envio_automatico",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_automaticas",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                columns: new[] { "tenant_id", "creado_en" },
                filter: "envio_automatico");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_carta_dp_insistencia_automaticas",
                schema: "comparendos",
                table: "carta_dp_insistencia");

            migrationBuilder.DropColumn(
                name: "dp_insistencia_automatica_activa",
                schema: "comparendos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "envio_automatico",
                schema: "comparendos",
                table: "carta_dp_insistencia");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU15173_EnvioOmitido : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_envios_consulta_estado",
                schema: "iruc",
                table: "envios_consulta");

            migrationBuilder.AddCheckConstraint(
                name: "ck_envios_consulta_estado",
                schema: "iruc",
                table: "envios_consulta",
                sql: "estado IN (1, 2, 3, 4)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // La versión anterior no conoce los envíos omitidos: son solo la constancia de que no salió correo.
            migrationBuilder.Sql("DELETE FROM iruc.envios_consulta WHERE estado = 4;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_envios_consulta_estado",
                schema: "iruc",
                table: "envios_consulta");

            migrationBuilder.AddCheckConstraint(
                name: "ck_envios_consulta_estado",
                schema: "iruc",
                table: "envios_consulta",
                sql: "estado IN (1, 2, 3)");
        }
    }
}

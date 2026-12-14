using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarEndpointYMapeoServicio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "method",
                schema: "iruc",
                table: "catalog_services",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "response_map",
                schema: "iruc",
                table: "catalog_services",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "url",
                schema: "iruc",
                table: "catalog_services",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // Servicios anteriores: método deducido de sus parámetros (GET si todos van en la URL, POST si alguno va en el cuerpo).
            migrationBuilder.Sql("UPDATE iruc.catalog_services SET method = CASE WHEN EXISTS (SELECT 1 FROM jsonb_array_elements(parameters) e WHERE e->>'ubicacion' = 'cuerpo') THEN 'POST' ELSE 'GET' END WHERE method IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "method",
                schema: "iruc",
                table: "catalog_services");

            migrationBuilder.DropColumn(
                name: "response_map",
                schema: "iruc",
                table: "catalog_services");

            migrationBuilder.DropColumn(
                name: "url",
                schema: "iruc",
                table: "catalog_services");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_F5CambioProveedorConsultas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "primera_consulta_tras_cambio",
                schema: "comparendos",
                table: "log_migracion",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "revision_proveedor",
                schema: "comparendos",
                table: "log_migracion",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "revision_proveedor",
                schema: "comparendos",
                table: "configuracion_consulta_canal",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "primera_consulta_tras_cambio",
                schema: "comparendos",
                table: "log_migracion");

            migrationBuilder.DropColumn(
                name: "revision_proveedor",
                schema: "comparendos",
                table: "log_migracion");

            migrationBuilder.DropColumn(
                name: "revision_proveedor",
                schema: "comparendos",
                table: "configuracion_consulta_canal");
        }
    }
}

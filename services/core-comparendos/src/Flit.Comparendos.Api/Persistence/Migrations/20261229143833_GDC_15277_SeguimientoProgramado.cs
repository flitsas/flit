using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_15277_SeguimientoProgramado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cubierto_hasta",
                schema: "comparendos",
                table: "informe_programado",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tipo",
                schema: "comparendos",
                table: "informe_programado",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "gerencial");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cubierto_hasta",
                schema: "comparendos",
                table: "informe_programado");

            migrationBuilder.DropColumn(
                name: "tipo",
                schema: "comparendos",
                table: "informe_programado");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_F5CoberturaProveedor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cobertura_proveedor",
                schema: "comparendos",
                table: "log_migracion",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "revision_proveedor",
                schema: "comparendos",
                table: "comparendo_fuente",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cobertura_proveedor",
                schema: "comparendos",
                table: "log_migracion");

            migrationBuilder.DropColumn(
                name: "revision_proveedor",
                schema: "comparendos",
                table: "comparendo_fuente");
        }
    }
}

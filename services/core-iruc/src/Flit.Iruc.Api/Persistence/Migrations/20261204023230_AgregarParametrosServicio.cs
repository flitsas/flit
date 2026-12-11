using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarParametrosServicio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "parameters",
                schema: "iruc",
                table: "catalog_services",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "parameters",
                schema: "iruc",
                table: "catalog_services");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU15195_ContratoServicio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "contrato",
                schema: "iruc",
                table: "catalog_services",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "contrato_origen",
                schema: "iruc",
                table: "catalog_services",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "contrato_probado_en",
                schema: "iruc",
                table: "catalog_services",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_services_contrato_origen",
                schema: "iruc",
                table: "catalog_services",
                sql: "contrato_origen IS NULL OR contrato_origen IN ('teorico','probado')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_services_contrato_origen",
                schema: "iruc",
                table: "catalog_services");

            migrationBuilder.DropColumn(
                name: "contrato",
                schema: "iruc",
                table: "catalog_services");

            migrationBuilder.DropColumn(
                name: "contrato_origen",
                schema: "iruc",
                table: "catalog_services");

            migrationBuilder.DropColumn(
                name: "contrato_probado_en",
                schema: "iruc",
                table: "catalog_services");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU15179_EcontratoHabilitaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "econtrato_cargado_en",
                schema: "iruc",
                table: "enablements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "econtrato_clave",
                schema: "iruc",
                table: "enablements",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "econtrato_nombre",
                schema: "iruc",
                table: "enablements",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "econtrato_tamano",
                schema: "iruc",
                table: "enablements",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_enablements_econtrato_complete",
                schema: "iruc",
                table: "enablements",
                sql: "(econtrato_clave IS NULL AND econtrato_nombre IS NULL AND econtrato_tamano IS NULL AND econtrato_cargado_en IS NULL) OR (econtrato_clave IS NOT NULL AND econtrato_nombre IS NOT NULL AND econtrato_tamano IS NOT NULL AND econtrato_cargado_en IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_enablements_econtrato_nombre",
                schema: "iruc",
                table: "enablements",
                sql: "econtrato_nombre IS NULL OR econtrato_nombre !~ '[/\\\\]'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_enablements_econtrato_tamano",
                schema: "iruc",
                table: "enablements",
                sql: "econtrato_tamano IS NULL OR econtrato_tamano > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_enablements_econtrato_complete",
                schema: "iruc",
                table: "enablements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_enablements_econtrato_nombre",
                schema: "iruc",
                table: "enablements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_enablements_econtrato_tamano",
                schema: "iruc",
                table: "enablements");

            migrationBuilder.DropColumn(
                name: "econtrato_cargado_en",
                schema: "iruc",
                table: "enablements");

            migrationBuilder.DropColumn(
                name: "econtrato_clave",
                schema: "iruc",
                table: "enablements");

            migrationBuilder.DropColumn(
                name: "econtrato_nombre",
                schema: "iruc",
                table: "enablements");

            migrationBuilder.DropColumn(
                name: "econtrato_tamano",
                schema: "iruc",
                table: "enablements");
        }
    }
}

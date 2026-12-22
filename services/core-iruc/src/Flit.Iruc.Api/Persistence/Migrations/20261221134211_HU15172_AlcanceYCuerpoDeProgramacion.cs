using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU15172_AlcanceYCuerpoDeProgramacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_programaciones_consulta_consulta_id",
                schema: "iruc",
                table: "programaciones_consulta");

            migrationBuilder.AlterColumn<string>(
                name: "cuerpo",
                schema: "iruc",
                table: "programaciones_consulta",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(2000)",
                oldMaxLength: 2000,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "alcance_global",
                schema: "iruc",
                table: "programaciones_consulta",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "alcance_tenant_id",
                schema: "iruc",
                table: "programaciones_consulta",
                type: "uuid",
                nullable: true);

            // Lo que ya exista queda con el alcance más estrecho: la compañía de la propia programación.
            migrationBuilder.Sql("UPDATE iruc.programaciones_consulta SET alcance_tenant_id = tenant_id;");

            migrationBuilder.CreateIndex(
                name: "ix_programaciones_consulta_consulta_id",
                schema: "iruc",
                table: "programaciones_consulta",
                column: "consulta_id",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_programaciones_consulta_alcance",
                schema: "iruc",
                table: "programaciones_consulta",
                sql: "alcance_global = (alcance_tenant_id IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_programaciones_consulta_consulta_id",
                schema: "iruc",
                table: "programaciones_consulta");

            migrationBuilder.DropCheckConstraint(
                name: "ck_programaciones_consulta_alcance",
                schema: "iruc",
                table: "programaciones_consulta");

            migrationBuilder.DropColumn(
                name: "alcance_global",
                schema: "iruc",
                table: "programaciones_consulta");

            migrationBuilder.DropColumn(
                name: "alcance_tenant_id",
                schema: "iruc",
                table: "programaciones_consulta");

            migrationBuilder.AlterColumn<string>(
                name: "cuerpo",
                schema: "iruc",
                table: "programaciones_consulta",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20000)",
                oldMaxLength: 20000,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_programaciones_consulta_consulta_id",
                schema: "iruc",
                table: "programaciones_consulta",
                column: "consulta_id");
        }
    }
}

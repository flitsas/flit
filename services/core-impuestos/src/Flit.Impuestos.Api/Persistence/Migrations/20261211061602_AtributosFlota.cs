using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AtributosFlota : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "activa",
                schema: "impuestos",
                table: "placas_compania",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "atributos_actualizados_en",
                schema: "impuestos",
                table: "placas_compania",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "avaluo_fuente",
                schema: "impuestos",
                table: "placas_compania",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true,
                comment: "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).");

            migrationBuilder.AddColumn<decimal>(
                name: "avaluo_ultimo",
                schema: "impuestos",
                table: "placas_compania",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true,
                comment: "@pii:none Último avalúo conocido; null = sin dato, nunca 0.");

            migrationBuilder.AddColumn<string>(
                name: "centro_costo",
                schema: "impuestos",
                table: "placas_compania",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true,
                comment: "@pii:none Centro de costo de la compañía.");

            migrationBuilder.AddColumn<string>(
                name: "clase",
                schema: "impuestos",
                table: "placas_compania",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true,
                comment: "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).");

            migrationBuilder.AddColumn<string>(
                name: "combustible_runt",
                schema: "impuestos",
                table: "placas_compania",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true,
                comment: "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).");

            migrationBuilder.AddColumn<string>(
                name: "departamento_matricula",
                schema: "impuestos",
                table: "placas_compania",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true,
                comment: "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).");

            migrationBuilder.AddColumn<string>(
                name: "energia",
                schema: "impuestos",
                table: "placas_compania",
                type: "character varying(12)",
                maxLength: 12,
                nullable: true,
                comment: "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).");

            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_matricula",
                schema: "impuestos",
                table: "placas_compania",
                type: "date",
                nullable: true,
                comment: "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).");

            migrationBuilder.AddColumn<int>(
                name: "modelo_anio",
                schema: "impuestos",
                table: "placas_compania",
                type: "integer",
                nullable: true,
                comment: "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).");

            migrationBuilder.AddColumn<string>(
                name: "servicio",
                schema: "impuestos",
                table: "placas_compania",
                type: "character varying(12)",
                maxLength: 12,
                nullable: true,
                comment: "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).");

            migrationBuilder.AddCheckConstraint(
                name: "ck_placas_compania_avaluo_fuente",
                schema: "impuestos",
                table: "placas_compania",
                sql: "avaluo_fuente IS NULL OR avaluo_fuente IN ('PORTAL', 'VIGENCIA')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_placas_compania_energia",
                schema: "impuestos",
                table: "placas_compania",
                sql: "energia IS NULL OR energia IN ('COMBUSTION', 'HIBRIDO', 'ELECTRICO', 'OTRO')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_placas_compania_avaluo_fuente",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropCheckConstraint(
                name: "ck_placas_compania_energia",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "activa",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "atributos_actualizados_en",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "avaluo_fuente",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "avaluo_ultimo",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "centro_costo",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "clase",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "combustible_runt",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "departamento_matricula",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "energia",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "fecha_matricula",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "modelo_anio",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "servicio",
                schema: "impuestos",
                table: "placas_compania");
        }
    }
}

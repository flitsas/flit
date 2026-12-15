using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_F7SimitResolucionesYReporte : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_comparendo",
                schema: "comparendos",
                table: "resolucion",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "fotodeteccion",
                schema: "comparendos",
                table: "resolucion",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "nombre_infractor",
                schema: "comparendos",
                table: "resolucion",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origen",
                schema: "comparendos",
                table: "resolucion",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "simit");

            migrationBuilder.AddColumn<bool>(
                name: "adjuntar_excel",
                schema: "comparendos",
                table: "consulta_programada",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "asunto",
                schema: "comparendos",
                table: "consulta_programada",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "cc",
                schema: "comparendos",
                table: "consulta_programada",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "cuerpo",
                schema: "comparendos",
                table: "consulta_programada",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true);

            migrationBuilder.AddColumn<List<int>>(
                name: "dias_semana",
                schema: "comparendos",
                table: "consulta_programada",
                type: "integer[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ultimo_corte",
                schema: "comparendos",
                table: "consulta_programada",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "consultar_resoluciones",
                schema: "comparendos",
                table: "configuracion_empresa",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "etapa_simit",
                schema: "comparendos",
                table: "comparendo",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "etapa_simit_cambiada_en",
                schema: "comparendos",
                table: "comparendo",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lista_simit",
                schema: "comparendos",
                table: "comparendo",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_resolucion_tenant_id_numero_comparendo",
                schema: "comparendos",
                table: "resolucion",
                columns: new[] { "tenant_id", "numero_comparendo" });

            // Las programaciones semanales que ya existen conservan su día en la lista nueva.
            migrationBuilder.Sql("UPDATE comparendos.consulta_programada SET dias_semana = ARRAY[dia_semana] WHERE dia_semana IS NOT NULL AND cardinality(dias_semana) = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_resolucion_tenant_id_numero_comparendo",
                schema: "comparendos",
                table: "resolucion");

            migrationBuilder.DropColumn(
                name: "fecha_comparendo",
                schema: "comparendos",
                table: "resolucion");

            migrationBuilder.DropColumn(
                name: "fotodeteccion",
                schema: "comparendos",
                table: "resolucion");

            migrationBuilder.DropColumn(
                name: "nombre_infractor",
                schema: "comparendos",
                table: "resolucion");

            migrationBuilder.DropColumn(
                name: "origen",
                schema: "comparendos",
                table: "resolucion");

            migrationBuilder.DropColumn(
                name: "adjuntar_excel",
                schema: "comparendos",
                table: "consulta_programada");

            migrationBuilder.DropColumn(
                name: "asunto",
                schema: "comparendos",
                table: "consulta_programada");

            migrationBuilder.DropColumn(
                name: "cc",
                schema: "comparendos",
                table: "consulta_programada");

            migrationBuilder.DropColumn(
                name: "cuerpo",
                schema: "comparendos",
                table: "consulta_programada");

            migrationBuilder.DropColumn(
                name: "dias_semana",
                schema: "comparendos",
                table: "consulta_programada");

            migrationBuilder.DropColumn(
                name: "ultimo_corte",
                schema: "comparendos",
                table: "consulta_programada");

            migrationBuilder.DropColumn(
                name: "consultar_resoluciones",
                schema: "comparendos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "etapa_simit",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "etapa_simit_cambiada_en",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "lista_simit",
                schema: "comparendos",
                table: "comparendo");
        }
    }
}

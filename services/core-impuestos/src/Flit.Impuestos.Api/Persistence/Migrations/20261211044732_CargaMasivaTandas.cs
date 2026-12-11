using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CargaMasivaTandas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<byte[]>(
                name: "contenido",
                schema: "impuestos",
                table: "cargas_masivas",
                type: "bytea",
                nullable: true,
                oldClrType: typeof(byte[]),
                oldType: "bytea");

            migrationBuilder.AddColumn<string>(
                name: "codigo_error",
                schema: "impuestos",
                table: "cargas_masivas",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "intentos",
                schema: "impuestos",
                table: "cargas_masivas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "reclamada_en",
                schema: "impuestos",
                table: "cargas_masivas",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "referencia_archivo",
                schema: "impuestos",
                table: "cargas_masivas",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "terminada_en",
                schema: "impuestos",
                table: "cargas_masivas",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ultima_fila",
                schema: "impuestos",
                table: "cargas_masivas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "ux_items_liquidacion_fila",
                schema: "impuestos",
                table: "liquidacion_items",
                columns: new[] { "liquidacion_id", "fila" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_items_liquidacion_fila",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "codigo_error",
                schema: "impuestos",
                table: "cargas_masivas");

            migrationBuilder.DropColumn(
                name: "intentos",
                schema: "impuestos",
                table: "cargas_masivas");

            migrationBuilder.DropColumn(
                name: "reclamada_en",
                schema: "impuestos",
                table: "cargas_masivas");

            migrationBuilder.DropColumn(
                name: "referencia_archivo",
                schema: "impuestos",
                table: "cargas_masivas");

            migrationBuilder.DropColumn(
                name: "terminada_en",
                schema: "impuestos",
                table: "cargas_masivas");

            migrationBuilder.DropColumn(
                name: "ultima_fila",
                schema: "impuestos",
                table: "cargas_masivas");

            // Las cargas que ya guardaban el archivo en el almacén (contenido NULL) quedan con contenido vacío: al revertir, el
            // archivo del almacén se pierde para esa carga (referencia_archivo ya se borró arriba).
            migrationBuilder.Sql("UPDATE impuestos.cargas_masivas SET contenido = ''::bytea WHERE contenido IS NULL;");

            migrationBuilder.AlterColumn<byte[]>(
                name: "contenido",
                schema: "impuestos",
                table: "cargas_masivas",
                type: "bytea",
                nullable: false,
                defaultValue: Array.Empty<byte>(),
                oldClrType: typeof(byte[]),
                oldType: "bytea",
                oldNullable: true);
        }
    }
}

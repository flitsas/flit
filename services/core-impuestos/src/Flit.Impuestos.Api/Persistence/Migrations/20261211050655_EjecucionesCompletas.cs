using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EjecucionesCompletas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_recibos_item_file",
                schema: "impuestos",
                table: "recibos");

            migrationBuilder.AlterTable(
                name: "liquidacion_item_intentos",
                schema: "impuestos",
                comment: "Ejecuciones de cada ítem (C.0): una fila por intento desde que se abre; cerrada, inmutable. PII cifrada.",
                oldComment: "Intentos cerrados de cada ítem al relanzarlo (R3). Sin PII del propietario ni resultado cifrado.");

            migrationBuilder.AddColumn<int>(
                name: "intento_numero",
                schema: "impuestos",
                table: "recibos",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "intento_numero",
                schema: "impuestos",
                table: "liquidacion_periodos",
                type: "integer",
                nullable: false,
                defaultValue: 1,
                comment: "Intento del ítem (C.0). Las vigencias de un intento cerrado no se modifican ni se borran (trigger).");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "creado_en",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "abierto",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "boolean",
                nullable: false,
                defaultValue: false,
                comment: "True solo para el intento en curso. Un intento cerrado es inmutable (trigger trg_intentos_cerrados_inmutables).");

            migrationBuilder.AddColumn<int>(
                name: "attempt_api",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "capa_fallo",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "consulta_api_id",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "consulta_runt_id",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "consultado_en",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "contacto_id",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "disparo",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "CARGA");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "iniciado_en",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<string>(
                name: "iniciado_por",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                comment: "@pii:medium Nombre del usuario interno (en claro por decisión del usuario)");

            migrationBuilder.AddColumn<string>(
                name: "origen_correo",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origen_direccion",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origen_telefono",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "parcial",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "paz_y_salvo_archivo_id",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "propietario_cifrado",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "bytea",
                nullable: true,
                comment: "@pii:high Documento del propietario con que se liquidó, cifrado (impuestos.pii.v1).");

            migrationBuilder.AddColumn<byte[]>(
                name: "resultado_cifrado",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "bytea",
                nullable: true,
                comment: "@pii:high Cuerpo completo del resultado del intento, cifrado (impuestos.resultado.v1).");

            migrationBuilder.AddColumn<string>(
                name: "resultado_status",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "status_motivo",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "terminado_en",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ultimo_pago_fecha",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ultimo_pago_monto",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ultimo_pago_vigencia",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warnings",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'",
                comment: "[{code, field, period}] de result.warnings, sin el message del portal.");

            migrationBuilder.CreateIndex(
                name: "ux_recibos_item_intento_file",
                schema: "impuestos",
                table: "recibos",
                columns: new[] { "item_id", "intento_numero", "file_id_api" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_intentos_consulta_runt",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                column: "consulta_runt_id",
                filter: "consulta_runt_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_intentos_tenant_iniciado",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                columns: new[] { "tenant_id", "iniciado_en" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ux_intentos_item_abierto",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                column: "item_id",
                unique: true,
                filter: "abierto");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_item_intentos_disparo",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                sql: "disparo IN ('CARGA', 'EXPRESS', 'REPROCESO', 'LIQUIDAR_AHORA')");

            migrationBuilder.AddForeignKey(
                name: "fk_liquidacion_item_intentos_consultas_runt",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                column: "consulta_runt_id",
                principalSchema: "impuestos",
                principalTable: "consultas_runt",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            // HU #14959 (C.0): backfill del intento abierto de cada ítem y, después, los triggers de inmutabilidad.
            migrationBuilder.Sql(global::Flit.Impuestos.Api.Persistence.EjecucionesCompletas.SqlBackfill);
            migrationBuilder.Sql(global::Flit.Impuestos.Api.Persistence.EjecucionesCompletas.SqlTriggers);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(global::Flit.Impuestos.Api.Persistence.EjecucionesCompletas.SqlQuitarTriggers);
            // Antes de M2 solo existían los intentos cerrados: se descartan los abiertos.
            migrationBuilder.Sql("DELETE FROM impuestos.liquidacion_item_intentos WHERE abierto;");

            migrationBuilder.DropForeignKey(
                name: "fk_liquidacion_item_intentos_consultas_runt",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropIndex(
                name: "ux_recibos_item_intento_file",
                schema: "impuestos",
                table: "recibos");

            migrationBuilder.DropIndex(
                name: "ix_intentos_consulta_runt",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropIndex(
                name: "ix_intentos_tenant_iniciado",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropIndex(
                name: "ux_intentos_item_abierto",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_item_intentos_disparo",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "intento_numero",
                schema: "impuestos",
                table: "recibos");

            migrationBuilder.DropColumn(
                name: "intento_numero",
                schema: "impuestos",
                table: "liquidacion_periodos");

            migrationBuilder.DropColumn(
                name: "creado_en",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "abierto",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "attempt_api",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "capa_fallo",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "consulta_api_id",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "consulta_runt_id",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "consultado_en",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "contacto_id",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "disparo",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "iniciado_en",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "iniciado_por",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "origen_correo",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "origen_direccion",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "origen_telefono",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "parcial",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "paz_y_salvo_archivo_id",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "propietario_cifrado",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "resultado_cifrado",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "resultado_status",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "status_motivo",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "terminado_en",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "ultimo_pago_fecha",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "ultimo_pago_monto",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "ultimo_pago_vigencia",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "warnings",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.AlterTable(
                name: "liquidacion_item_intentos",
                schema: "impuestos",
                comment: "Intentos cerrados de cada ítem al relanzarlo (R3). Sin PII del propietario ni resultado cifrado.",
                oldComment: "Ejecuciones de cada ítem (C.0): una fila por intento desde que se abre; cerrada, inmutable. PII cifrada.");

            migrationBuilder.CreateIndex(
                name: "ux_recibos_item_file",
                schema: "impuestos",
                table: "recibos",
                columns: new[] { "item_id", "file_id_api" },
                unique: true);
        }
    }
}

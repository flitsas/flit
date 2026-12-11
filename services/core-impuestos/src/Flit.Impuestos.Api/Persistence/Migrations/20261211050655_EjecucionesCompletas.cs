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

            // HU #14959 (C.0): backfill del intento abierto de cada ítem y, después, los triggers de inmutabilidad. SQL literal
            // (copia de Persistence/EjecucionesCompletas.cs al crear la migración): la migración no depende de código que cambie.
            // La marca impuestos.reescribir_intentos es local a la transacción de la migración.
            migrationBuilder.Sql("""
                SELECT set_config('impuestos.reescribir_intentos', 'on', true);

                UPDATE impuestos.liquidacion_items i
                   SET creado_en = l.creada_en
                  FROM impuestos.liquidaciones l
                 WHERE l.id = i.liquidacion_id AND i.creado_en IS NULL;

                UPDATE impuestos.liquidacion_item_intentos t
                   SET iniciado_en = CASE WHEN t.iniciado_en > t.registrado_en THEN t.registrado_en ELSE t.iniciado_en END,
                       disparo = CASE WHEN l.tipo = 'INDIVIDUAL' AND t.disparo = 'CARGA' THEN 'EXPRESS' ELSE t.disparo END
                  FROM impuestos.liquidacion_items i
                  JOIN impuestos.liquidaciones l ON l.id = i.liquidacion_id
                 WHERE i.id = t.item_id AND NOT t.abierto
                   AND (t.iniciado_en > t.registrado_en OR (l.tipo = 'INDIVIDUAL' AND t.disparo = 'CARGA'));

                INSERT INTO impuestos.liquidacion_item_intentos (
                    id, item_id, tenant_id, numero, estado, error_codigo, error_clase, error_mensaje, campo_faltante, total_a_pagar,
                    registrado_en, disparo, iniciado_en, terminado_en, abierto, capa_fallo, resultado_status, parcial, warnings,
                    consulta_api_id, attempt_api, consulta_runt_id, resultado_cifrado, propietario_cifrado,
                    origen_direccion, origen_correo, origen_telefono)
                SELECT gen_random_uuid(), i.id, i.tenant_id, i.numero_intento, i.estado, i.error_codigo, i.error_clase, i.error_mensaje,
                       i.campo_faltante, i.total_a_pagar, now(),
                       CASE WHEN l.tipo = 'INDIVIDUAL' THEN 'EXPRESS' ELSE 'CARGA' END,
                       COALESCE(i.creado_en, l.creada_en), NULL, true, i.capa_fallo, i.resultado_status, i.parcial,
                       COALESCE((SELECT jsonb_agg(jsonb_build_object('code', w, 'field', NULL, 'period', NULL)) FROM unnest(i.warnings) AS w), '[]'::jsonb),
                       i.consulta_api_id, NULLIF(i.attempt_api_max, 0), i.consulta_runt_id, i.resultado_cifrado, i.documento_numero_cifrado,
                       i.origen_direccion, i.origen_correo, i.origen_telefono
                  FROM impuestos.liquidacion_items i
                  JOIN impuestos.liquidaciones l ON l.id = i.liquidacion_id
                 WHERE NOT EXISTS (SELECT 1 FROM impuestos.liquidacion_item_intentos t WHERE t.item_id = i.id AND t.numero = i.numero_intento);

                UPDATE impuestos.liquidacion_periodos p
                   SET intento_numero = i.numero_intento
                  FROM impuestos.liquidacion_items i
                 WHERE i.id = p.item_id AND p.intento_numero <> i.numero_intento;

                UPDATE impuestos.recibos r
                   SET intento_numero = i.numero_intento
                  FROM impuestos.liquidacion_items i
                 WHERE i.id = r.item_id AND r.intento_numero <> i.numero_intento;
                """);

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION impuestos.fn_intentos_cerrados_inmutables() RETURNS trigger LANGUAGE plpgsql SET search_path = impuestos, pg_temp AS $$
                BEGIN
                    IF current_setting('impuestos.reescribir_intentos', true) = 'on' THEN
                        RETURN NEW;
                    END IF;
                    IF NOT OLD.abierto THEN
                        RAISE EXCEPTION 'El intento % del ítem % está cerrado y es inmutable.', OLD.numero, OLD.item_id USING ERRCODE = 'P0001';
                    END IF;
                    RETURN NEW;
                END
                $$;

                CREATE TRIGGER trg_intentos_cerrados_inmutables
                    BEFORE UPDATE ON impuestos.liquidacion_item_intentos
                    FOR EACH ROW EXECUTE FUNCTION impuestos.fn_intentos_cerrados_inmutables();

                CREATE OR REPLACE FUNCTION impuestos.fn_vigencias_de_intento_cerrado() RETURNS trigger LANGUAGE plpgsql SET search_path = impuestos, pg_temp AS $$
                BEGIN
                    IF current_setting('impuestos.reescribir_intentos', true) = 'on' THEN
                        RETURN COALESCE(NEW, OLD);
                    END IF;
                    IF EXISTS (SELECT 1 FROM impuestos.liquidacion_item_intentos t
                                WHERE t.item_id = OLD.item_id AND t.numero = OLD.intento_numero AND NOT t.abierto) THEN
                        RAISE EXCEPTION 'Las vigencias del intento % del ítem % están cerradas y son inmutables.', OLD.intento_numero, OLD.item_id
                            USING ERRCODE = 'P0001';
                    END IF;
                    RETURN COALESCE(NEW, OLD);
                END
                $$;

                CREATE TRIGGER trg_vigencias_intento_cerrado
                    BEFORE UPDATE OR DELETE ON impuestos.liquidacion_periodos
                    FOR EACH ROW EXECUTE FUNCTION impuestos.fn_vigencias_de_intento_cerrado();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_vigencias_intento_cerrado ON impuestos.liquidacion_periodos;
                DROP FUNCTION IF EXISTS impuestos.fn_vigencias_de_intento_cerrado();
                DROP TRIGGER IF EXISTS trg_intentos_cerrados_inmutables ON impuestos.liquidacion_item_intentos;
                DROP FUNCTION IF EXISTS impuestos.fn_intentos_cerrados_inmutables();
                """);

            // Antes de M2 solo había vigencias y recibos del intento en curso: los de intentos anteriores no caben en
            // ux_recibos_item_file ni tienen sentido sin intento_numero, así que se descartan.
            migrationBuilder.Sql("""
                DELETE FROM impuestos.recibos r
                 USING impuestos.liquidacion_items i
                 WHERE i.id = r.item_id AND r.intento_numero <> i.numero_intento;
                DELETE FROM impuestos.liquidacion_periodos p
                 USING impuestos.liquidacion_items i
                 WHERE i.id = p.item_id AND p.intento_numero <> i.numero_intento;
                """);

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

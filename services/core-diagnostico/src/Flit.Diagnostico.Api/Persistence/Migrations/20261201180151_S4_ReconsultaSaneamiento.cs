using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Diagnostico.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class S4_ReconsultaSaneamiento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // HU #14810 (Seg D1, ADR-0095): cada llamada de la reconsulta es consumo con disparador SANEAMIENTO.
            migrationBuilder.DropCheckConstraint(
                name: "ck_intentos_consulta_disparador",
                schema: "diagnostico",
                table: "intentos_consulta");

            migrationBuilder.AddCheckConstraint(
                name: "ck_intentos_consulta_disparador",
                schema: "diagnostico",
                table: "intentos_consulta",
                sql: "disparador IN ('AUTO', 'REPROCESO', 'MANUAL', 'SANEAMIENTO')");

            migrationBuilder.AddColumn<string>(
                name: "reconsulta",
                schema: "diagnostico",
                table: "saneamientos",
                type: "jsonb",
                nullable: true,
                comment: "@pii:medium Reconsulta al marcar (F#14803, ADR-0095). payload_parcial transitorio con datos de proveedor de personas; null al terminar. Alta: LanzadorReconsulta; cambios: EscritorReconsulta (SQL atómico por consulta). Nunca en logs.");

            migrationBuilder.AddCheckConstraint(
                name: "ck_saneamientos_reconsulta_forma",
                schema: "diagnostico",
                table: "saneamientos",
                sql: "reconsulta IS NULL OR (jsonb_typeof(reconsulta) = 'object' AND reconsulta -> 'v' = '1'::jsonb AND reconsulta ?& ARRAY['iniciada_en','vence_en','consultas'] AND reconsulta - ARRAY['v','iniciada_en','vence_en','consultas'] = '{}'::jsonb AND jsonb_typeof(reconsulta -> 'consultas') = 'object' AND NOT jsonb_path_exists(reconsulta, 'strict $.consultas.keyvalue() ? (!(@.key like_regex \"^(RUNT|SIMIT_VEHICULO|SIMIT_PROPIETARIO|SIMIT_LOCATARIO|IMPUESTO_DEPARTAMENTAL)$\") || @.value.type() != \"object\")', '{}', true) AND NOT jsonb_path_exists(reconsulta, 'strict $.consultas.*.keyvalue() ? (!(@.key like_regex \"^(fuentes|motivo|intentos_auto|trabajo_id|disponible_desde|lanzada_en|terminada_en|payload_parcial)$\"))', '{}', true) AND NOT jsonb_path_exists(reconsulta, 'strict $.consultas.*.fuentes.keyvalue() ? (!(@.key like_regex \"^(SIMIT_VEHICULO|SIMIT_PROPIETARIO|SIMIT_LOCATARIO|IMPUESTO|SOAT|RTM)$\") || @.value.type() != \"string\" || !(@.value like_regex \"^(EN_CURSO|SANEADO|NO_SANEADO|NO_CONFIRMADO)$\"))', '{}', true) AND NOT jsonb_path_exists(reconsulta, 'strict $.consultas.*.motivo ? (@.type() != \"null\" && (@.type() != \"string\" || !(@ like_regex \"^(REINTENTOS_AGOTADOS|ERROR_DEFINITIVO|DESDE_CACHE|VENCIDA|CANCELADA)$\")))', '{}', true) AND NOT jsonb_path_exists(reconsulta, 'strict $.consultas.*.intentos_auto ? (@.type() != \"number\" || @ < 0 || @ > 3)', '{}', true) AND NOT jsonb_path_exists(reconsulta, 'strict $.consultas.* ? (@.terminada_en != null && @.payload_parcial != null)', '{}', true) AND NOT jsonb_path_exists(reconsulta, 'strict $.consultas.keyvalue() ? (!(@.key like_regex \"^(SIMIT_PROPIETARIO|SIMIT_LOCATARIO)$\") && @.value.payload_parcial != null)', '{}', true))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Guarda del rollback del disparador (HU #14810): volver al CHECK anterior fallaría con el consumo SANEAMIENTO ya registrado.
            migrationBuilder.Sql(@"DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM diagnostico.intentos_consulta WHERE disparador = 'SANEAMIENTO') THEN
    RAISE EXCEPTION 'Rollback de S4_ReconsultaSaneamiento bloqueado: hay intentos de consulta con disparador SANEAMIENTO (consumo de reconsultas). Exportar y decidir con el LT antes del rollback.';
  END IF;
END $$;");

            // Guarda del rollback (patrón S1): bajar la columna borraría el resultado de las reconsultas que ya ve el cliente.
            migrationBuilder.Sql(@"DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM diagnostico.saneamientos WHERE reconsulta IS NOT NULL) THEN
    RAISE EXCEPTION 'Rollback de S4_ReconsultaSaneamiento bloqueado: hay saneamientos con reconsulta. Exportar y decidir con el LT antes del rollback.';
  END IF;
END $$;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_saneamientos_reconsulta_forma",
                schema: "diagnostico",
                table: "saneamientos");

            migrationBuilder.DropColumn(
                name: "reconsulta",
                schema: "diagnostico",
                table: "saneamientos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_intentos_consulta_disparador",
                schema: "diagnostico",
                table: "intentos_consulta");

            migrationBuilder.AddCheckConstraint(
                name: "ck_intentos_consulta_disparador",
                schema: "diagnostico",
                table: "intentos_consulta",
                sql: "disparador IN ('AUTO', 'REPROCESO', 'MANUAL')");
        }
    }
}

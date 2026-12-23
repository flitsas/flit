using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlertasYReliquidacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "liquidacion_id",
                schema: "impuestos",
                table: "notificaciones",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "referencia",
                schema: "impuestos",
                table: "notificaciones",
                type: "jsonb",
                nullable: true,
                comment: "@pii:none Referencia del aviso (sin placas ni PII).");

            migrationBuilder.AddColumn<string>(
                name: "texto",
                schema: "impuestos",
                table: "notificaciones",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                comment: "@pii:none Texto del aviso.");

            migrationBuilder.AddColumn<int>(
                name: "alertas_umbral_reproceso_minutos",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "integer",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<int>(
                name: "alertas_ventana_horas",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "integer",
                nullable: false,
                defaultValue: 24);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "aviso_recibos_ultimo_en",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "reliquidacion_activa",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "reliquidacion_frecuencia_dias",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "reliquidacion_ultima_en",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "resumen_semanal_ultimo_en",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_configuracion_empresa_reliquidacion",
                schema: "impuestos",
                table: "configuracion_empresa",
                sql: "reliquidacion_frecuencia_dias IS NULL OR reliquidacion_frecuencia_dias IN (1, 7, 15, 30)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_configuracion_empresa_umbral_reproceso",
                schema: "impuestos",
                table: "configuracion_empresa",
                sql: "alertas_umbral_reproceso_minutos BETWEEN 1 AND 1440");

            migrationBuilder.AddCheckConstraint(
                name: "ck_configuracion_empresa_ventana_alertas",
                schema: "impuestos",
                table: "configuracion_empresa",
                sql: "alertas_ventana_horas BETWEEN 1 AND 720");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_configuracion_empresa_reliquidacion",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropCheckConstraint(
                name: "ck_configuracion_empresa_umbral_reproceso",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropCheckConstraint(
                name: "ck_configuracion_empresa_ventana_alertas",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "referencia",
                schema: "impuestos",
                table: "notificaciones");

            migrationBuilder.DropColumn(
                name: "texto",
                schema: "impuestos",
                table: "notificaciones");

            migrationBuilder.DropColumn(
                name: "alertas_umbral_reproceso_minutos",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "alertas_ventana_horas",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "aviso_recibos_ultimo_en",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "reliquidacion_activa",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "reliquidacion_frecuencia_dias",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "reliquidacion_ultima_en",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "resumen_semanal_ultimo_en",
                schema: "impuestos",
                table: "configuracion_empresa");

            // Los avisos sin lote (alertas de flota) no existían antes de esta migración y no caben en el NOT NULL.
            migrationBuilder.Sql("DELETE FROM impuestos.notificaciones WHERE liquidacion_id IS NULL;");

            migrationBuilder.AlterColumn<Guid>(
                name: "liquidacion_id",
                schema: "impuestos",
                table: "notificaciones",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}

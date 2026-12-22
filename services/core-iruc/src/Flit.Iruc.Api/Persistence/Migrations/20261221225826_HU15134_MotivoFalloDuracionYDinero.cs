using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <summary>
    /// Épica #15134 (Inicio): motivo y duración de cada consulta, cuántos correos salieron en un aviso de cupo (con su índice por
    /// compañía) y si un envío programado puede llevar valores en dinero. Todo aditivo y nulo o en falso por defecto: sin backfill.
    /// </summary>
    /// <inheritdoc />
    public partial class HU15134_MotivoFalloDuracionYDinero : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "duration_ms",
                schema: "iruc",
                table: "usage_records",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "failure_reason",
                schema: "iruc",
                table: "usage_records",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "emails_count",
                schema: "iruc",
                table: "quota_alerts",
                type: "integer",
                nullable: true);

            // Fail-closed: las programaciones anteriores quedan sin dinero.
            migrationBuilder.AddColumn<bool>(
                name: "incluye_dinero",
                schema: "iruc",
                table: "programaciones_consulta",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_usage_records_duration",
                schema: "iruc",
                table: "usage_records",
                sql: "duration_ms IS NULL OR duration_ms >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_quota_alerts_tenant_id_created_at",
                schema: "iruc",
                table: "quota_alerts",
                columns: new[] { "tenant_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_usage_records_duration",
                schema: "iruc",
                table: "usage_records");

            migrationBuilder.DropIndex(
                name: "ix_quota_alerts_tenant_id_created_at",
                schema: "iruc",
                table: "quota_alerts");

            migrationBuilder.DropColumn(
                name: "duration_ms",
                schema: "iruc",
                table: "usage_records");

            migrationBuilder.DropColumn(
                name: "failure_reason",
                schema: "iruc",
                table: "usage_records");

            migrationBuilder.DropColumn(
                name: "emails_count",
                schema: "iruc",
                table: "quota_alerts");

            migrationBuilder.DropColumn(
                name: "incluye_dinero",
                schema: "iruc",
                table: "programaciones_consulta");
        }
    }
}

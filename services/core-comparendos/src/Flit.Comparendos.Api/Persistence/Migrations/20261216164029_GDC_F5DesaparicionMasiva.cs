using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_F5DesaparicionMasiva : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ausencias_masivas_aceptadas",
                schema: "comparendos",
                table: "log_migracion",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid[]>(
                name: "comparendos_en_revision_por_ausencia",
                schema: "comparendos",
                table: "log_migracion",
                type: "uuid[]",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "desaparicion_masiva_pendiente",
                schema: "comparendos",
                table: "log_migracion",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_log_migracion_tenant_id_canal",
                schema: "comparendos",
                table: "log_migracion",
                columns: new[] { "tenant_id", "canal" },
                filter: "comparendos_en_revision_por_ausencia IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_log_migracion_tenant_id_canal",
                schema: "comparendos",
                table: "log_migracion");

            migrationBuilder.DropColumn(
                name: "ausencias_masivas_aceptadas",
                schema: "comparendos",
                table: "log_migracion");

            migrationBuilder.DropColumn(
                name: "comparendos_en_revision_por_ausencia",
                schema: "comparendos",
                table: "log_migracion");

            migrationBuilder.DropColumn(
                name: "desaparicion_masiva_pendiente",
                schema: "comparendos",
                table: "log_migracion");
        }
    }
}

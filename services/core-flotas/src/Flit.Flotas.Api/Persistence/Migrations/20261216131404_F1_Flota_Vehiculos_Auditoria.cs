using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Flotas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class F1_Flota_Vehiculos_Auditoria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "auditoria",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    accion = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    detalle = table.Column<string>(type: "jsonb", nullable: false),
                    fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_auditoria", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vehiculos",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    origen = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    soat_vence = table.Column<DateOnly>(type: "date", nullable: true),
                    rtm_vence = table.Column<DateOnly>(type: "date", nullable: true),
                    documentos_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    documentos_origen = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vehiculos", x => x.id);
                    table.CheckConstraint("ck_vehiculos_documentos_origen", "documentos_origen IS NULL OR documentos_origen IN ('empresa','plataforma')");
                    table.CheckConstraint("ck_vehiculos_origen", "origen IN ('manual','nit')");
                    table.CheckConstraint("ck_vehiculos_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
                });

            migrationBuilder.CreateIndex(
                name: "ix_auditoria_empresa_fecha",
                schema: "flotas",
                table: "auditoria",
                columns: new[] { "tenant_id", "fecha" });

            migrationBuilder.CreateIndex(
                name: "ix_vehiculos_empresa_rtm",
                schema: "flotas",
                table: "vehiculos",
                columns: new[] { "tenant_id", "rtm_vence" });

            migrationBuilder.CreateIndex(
                name: "ix_vehiculos_empresa_soat",
                schema: "flotas",
                table: "vehiculos",
                columns: new[] { "tenant_id", "soat_vence" });

            migrationBuilder.CreateIndex(
                name: "ux_vehiculos_empresa_placa",
                schema: "flotas",
                table: "vehiculos",
                columns: new[] { "tenant_id", "placa" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "auditoria",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "vehiculos",
                schema: "flotas");
        }
    }
}

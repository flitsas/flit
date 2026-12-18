using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Flotas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class F7_SoloFlotas_Webhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "consulta_externa",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    pendientes = table.Column<int>(type: "integer", nullable: false),
                    valor = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    coactivo = table.Column<int>(type: "integer", nullable: false),
                    consultado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consulta_externa", x => new { x.tenant_id, x.placa });
                });

            migrationBuilder.CreateTable(
                name: "consumo_externo",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dia = table.Column<DateOnly>(type: "date", nullable: false),
                    consultas = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consumo_externo", x => new { x.tenant_id, x.dia });
                });

            migrationBuilder.CreateTable(
                name: "solo_flotas_empresa",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    habilitada = table.Column<bool>(type: "boolean", nullable: false),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solo_flotas_empresa", x => x.tenant_id);
                });

            migrationBuilder.CreateTable(
                name: "webhook_empresa",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    habilitado = table.Column<bool>(type: "boolean", nullable: false),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    secreto = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhook_empresa", x => x.tenant_id);
                });

            migrationBuilder.CreateTable(
                name: "webhook_entrega",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    aviso_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cuerpo = table.Column<string>(type: "text", nullable: false),
                    estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    intentos = table.Column<int>(type: "integer", nullable: false),
                    proximo_intento = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ultimo_codigo = table.Column<int>(type: "integer", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhook_entrega", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_webhook_entrega_estado_proximo_intento",
                schema: "flotas",
                table: "webhook_entrega",
                columns: new[] { "estado", "proximo_intento" });

            migrationBuilder.CreateIndex(
                name: "IX_webhook_entrega_tenant_id_creado_en",
                schema: "flotas",
                table: "webhook_entrega",
                columns: new[] { "tenant_id", "creado_en" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consulta_externa",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "consumo_externo",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "solo_flotas_empresa",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "webhook_empresa",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "webhook_entrega",
                schema: "flotas");
        }
    }
}

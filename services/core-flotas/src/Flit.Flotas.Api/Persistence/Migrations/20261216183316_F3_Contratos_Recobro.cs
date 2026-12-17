using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Flotas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class F3_Contratos_Recobro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contratos",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    referencia = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    desde = table.Column<DateOnly>(type: "date", nullable: false),
                    hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contratos", x => x.id);
                    table.CheckConstraint("ck_contratos_fechas", "hasta IS NULL OR hasta >= desde");
                    table.CheckConstraint("ck_contratos_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
                    table.CheckConstraint("ck_contratos_referencia", "length(referencia) BETWEEN 1 AND 40");
                });

            migrationBuilder.CreateTable(
                name: "recobros",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    nota = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recobros", x => new { x.tenant_id, x.numero });
                    table.CheckConstraint("ck_recobros_estado", "estado IN ('cobrado','recuperado','no_aplica')");
                    table.CheckConstraint("ck_recobros_nota", "nota IS NULL OR length(nota) <= 300");
                });

            migrationBuilder.CreateIndex(
                name: "ix_contratos_empresa_placa",
                schema: "flotas",
                table: "contratos",
                columns: new[] { "tenant_id", "placa", "desde" });

            migrationBuilder.CreateIndex(
                name: "ux_contratos_empresa_placa_referencia",
                schema: "flotas",
                table: "contratos",
                columns: new[] { "tenant_id", "placa", "referencia" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contratos",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "recobros",
                schema: "flotas");
        }
    }
}

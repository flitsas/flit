using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU14857_RegistroDeConsumo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "usage_records",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enablement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cycle = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    charged_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_usage_records", x => x.id);
                    table.CheckConstraint("ck_usage_records_charged", "charged_amount >= 0 AND unit_cost >= 0");
                    table.CheckConstraint("ck_usage_records_status", "status IN (1, 2)");
                    table.ForeignKey(
                        name: "fk_usage_records_catalog_services",
                        column: x => x.service_id,
                        principalSchema: "iruc",
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_usage_records_enablements",
                        column: x => x.enablement_id,
                        principalSchema: "iruc",
                        principalTable: "enablements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "Consultas ejecutadas: quién, desde dónde, resultado y cobro. NUNCA el dato consultado ni la respuesta del proveedor.");

            migrationBuilder.CreateIndex(
                name: "ix_usage_records_enablement_id",
                schema: "iruc",
                table: "usage_records",
                column: "enablement_id");

            migrationBuilder.CreateIndex(
                name: "ix_usage_records_service_id_occurred_at",
                schema: "iruc",
                table: "usage_records",
                columns: new[] { "service_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_usage_records_tenant_id_occurred_at",
                schema: "iruc",
                table: "usage_records",
                columns: new[] { "tenant_id", "occurred_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "usage_records",
                schema: "iruc");
        }
    }
}

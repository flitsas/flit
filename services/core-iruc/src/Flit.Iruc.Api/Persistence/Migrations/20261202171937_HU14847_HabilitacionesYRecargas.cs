using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU14847_HabilitacionesYRecargas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "enablements",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    quota_total = table.Column<long>(type: "bigint", nullable: false),
                    balance = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    cycle = table.Column<int>(type: "integer", nullable: false),
                    period_start = table.Column<DateOnly>(type: "date", nullable: false),
                    period_end = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    alert_email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_enablements", x => x.id);
                    table.CheckConstraint("ck_enablements_balance", "balance >= 0");
                    table.CheckConstraint("ck_enablements_period", "period_end IS NULL OR period_end >= period_start");
                    table.CheckConstraint("ck_enablements_price", "unit_price > 0");
                    table.CheckConstraint("ck_enablements_quota", "quota_total > 0");
                    table.ForeignKey(
                        name: "fk_enablements_catalog_services",
                        column: x => x.service_id,
                        principalSchema: "iruc",
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "recharges",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    enablement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    paid_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    quota = table.Column<long>(type: "bigint", nullable: false),
                    previous_balance = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    new_balance = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    recharged_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    recharged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recharges", x => x.id);
                    table.CheckConstraint("ck_recharges_amount", "paid_amount > 0");
                    table.CheckConstraint("ck_recharges_quota", "quota >= 0");
                    table.ForeignKey(
                        name: "fk_recharges_enablements",
                        column: x => x.enablement_id,
                        principalSchema: "iruc",
                        principalTable: "enablements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_enablements_service_id",
                schema: "iruc",
                table: "enablements",
                column: "service_id");

            migrationBuilder.CreateIndex(
                name: "uq_enablements_tenant_id_service_id",
                schema: "iruc",
                table: "enablements",
                columns: new[] { "tenant_id", "service_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_recharges_enablement_id_recharged_at",
                schema: "iruc",
                table: "recharges",
                columns: new[] { "enablement_id", "recharged_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recharges",
                schema: "iruc");

            migrationBuilder.DropTable(
                name: "enablements",
                schema: "iruc");
        }
    }
}

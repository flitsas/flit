using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU14845_PrecioPactadoPorCliente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_price_history",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    previous_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: true),
                    new_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: true),
                    changed_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_price_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_customer_price_history_catalog_services",
                        column: x => x.service_id,
                        principalSchema: "iruc",
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_price_history_service_plans",
                        column: x => x.plan_id,
                        principalSchema: "iruc",
                        principalTable: "service_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_prices",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_prices", x => x.id);
                    table.CheckConstraint("ck_customer_prices_amount", "amount >= 0");
                    table.ForeignKey(
                        name: "fk_customer_prices_catalog_services",
                        column: x => x.service_id,
                        principalSchema: "iruc",
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_prices_service_plans",
                        column: x => x.plan_id,
                        principalSchema: "iruc",
                        principalTable: "service_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_customer_price_history_plan_id",
                schema: "iruc",
                table: "customer_price_history",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_price_history_service_id",
                schema: "iruc",
                table: "customer_price_history",
                column: "service_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_price_history_tenant_id_service_id_changed_at",
                schema: "iruc",
                table: "customer_price_history",
                columns: new[] { "tenant_id", "service_id", "changed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_prices_plan_id",
                schema: "iruc",
                table: "customer_prices",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_prices_service_id",
                schema: "iruc",
                table: "customer_prices",
                column: "service_id");

            migrationBuilder.CreateIndex(
                name: "uq_customer_prices_tenant_id_service_id",
                schema: "iruc",
                table: "customer_prices",
                columns: new[] { "tenant_id", "service_id" },
                unique: true,
                filter: "plan_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "uq_customer_prices_tenant_id_service_id_plan_id",
                schema: "iruc",
                table: "customer_prices",
                columns: new[] { "tenant_id", "service_id", "plan_id" },
                unique: true,
                filter: "plan_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "customer_price_history",
                schema: "iruc");

            migrationBuilder.DropTable(
                name: "customer_prices",
                schema: "iruc");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU14844_PreciosPlanesEHistorial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "base_prices",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_base_prices", x => x.id);
                    table.CheckConstraint("ck_base_prices_amount", "amount >= 0");
                    table.ForeignKey(
                        name: "fk_base_prices_catalog_services",
                        column: x => x.service_id,
                        principalSchema: "iruc",
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_plans",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    quota = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_plans", x => x.id);
                    table.CheckConstraint("ck_service_plans_amount", "amount >= 0");
                    table.CheckConstraint("ck_service_plans_quota", "quota > 0");
                    table.CheckConstraint("ck_service_plans_status", "status IN ('Activo','Inactivo')");
                    table.ForeignKey(
                        name: "fk_service_plans_catalog_services",
                        column: x => x.service_id,
                        principalSchema: "iruc",
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "price_history",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    previous_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: true),
                    new_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    changed_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_price_history_catalog_services",
                        column: x => x.service_id,
                        principalSchema: "iruc",
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_price_history_service_plans",
                        column: x => x.plan_id,
                        principalSchema: "iruc",
                        principalTable: "service_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "quota_purchases",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quota = table.Column<int>(type: "integer", nullable: false),
                    paid_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    purchased_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    purchased_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quota_purchases", x => x.id);
                    table.CheckConstraint("ck_quota_purchases_amount", "paid_amount >= 0");
                    table.CheckConstraint("ck_quota_purchases_quota", "quota > 0");
                    table.ForeignKey(
                        name: "fk_quota_purchases_catalog_services",
                        column: x => x.service_id,
                        principalSchema: "iruc",
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_quota_purchases_service_plans",
                        column: x => x.plan_id,
                        principalSchema: "iruc",
                        principalTable: "service_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "uq_base_prices_service_id",
                schema: "iruc",
                table: "base_prices",
                column: "service_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_history_plan_id",
                schema: "iruc",
                table: "price_history",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_history_service_id_changed_at",
                schema: "iruc",
                table: "price_history",
                columns: new[] { "service_id", "changed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_quota_purchases_plan_id",
                schema: "iruc",
                table: "quota_purchases",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_quota_purchases_service_id",
                schema: "iruc",
                table: "quota_purchases",
                column: "service_id");

            migrationBuilder.CreateIndex(
                name: "ix_quota_purchases_tenant_id_service_id",
                schema: "iruc",
                table: "quota_purchases",
                columns: new[] { "tenant_id", "service_id" });

            migrationBuilder.CreateIndex(
                name: "uq_service_plans_service_id_code",
                schema: "iruc",
                table: "service_plans",
                columns: new[] { "service_id", "code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "base_prices",
                schema: "iruc");

            migrationBuilder.DropTable(
                name: "price_history",
                schema: "iruc");

            migrationBuilder.DropTable(
                name: "quota_purchases",
                schema: "iruc");

            migrationBuilder.DropTable(
                name: "service_plans",
                schema: "iruc");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU14865_CredencialPorCliente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_credentials",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    encrypted_credential = table.Column<byte[]>(type: "bytea", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_credentials", x => x.id);
                    table.ForeignKey(
                        name: "fk_customer_credentials_providers",
                        column: x => x.provider_id,
                        principalSchema: "iruc",
                        principalTable: "providers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "Credencial cifrada (AES-GCM) de un cliente ante un proveedor. Nunca en texto claro.");

            migrationBuilder.CreateIndex(
                name: "ix_customer_credentials_provider_id",
                schema: "iruc",
                table: "customer_credentials",
                column: "provider_id");

            migrationBuilder.CreateIndex(
                name: "uq_customer_credentials_tenant_id_provider_id",
                schema: "iruc",
                table: "customer_credentials",
                columns: new[] { "tenant_id", "provider_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "customer_credentials",
                schema: "iruc");
        }
    }
}

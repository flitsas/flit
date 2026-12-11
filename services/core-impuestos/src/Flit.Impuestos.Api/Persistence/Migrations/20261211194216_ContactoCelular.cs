using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContactoCelular : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_contacto_algo",
                schema: "impuestos",
                table: "contactos_liquidacion");

            migrationBuilder.AddColumn<byte[]>(
                name: "celular_cifrado",
                schema: "impuestos",
                table: "contactos_liquidacion",
                type: "bytea",
                nullable: true,
                comment: "@pii:high Celular de liquidación cifrado (impuestos.pii.v1).");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contacto_algo",
                schema: "impuestos",
                table: "contactos_liquidacion",
                sql: "direccion_cifrada IS NOT NULL OR correo_cifrado IS NOT NULL OR telefono_cifrado IS NOT NULL OR celular_cifrado IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_contacto_algo",
                schema: "impuestos",
                table: "contactos_liquidacion");

            migrationBuilder.DropColumn(
                name: "celular_cifrado",
                schema: "impuestos",
                table: "contactos_liquidacion");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contacto_algo",
                schema: "impuestos",
                table: "contactos_liquidacion",
                sql: "direccion_cifrada IS NOT NULL OR correo_cifrado IS NOT NULL OR telefono_cifrado IS NOT NULL");
        }
    }
}

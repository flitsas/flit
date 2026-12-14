using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarContenidoCifradoConsulta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterTable(
                name: "usage_records",
                schema: "iruc",
                comment: "Consultas ejecutadas: quién, desde dónde, resultado, cobro y el contenido cifrado de la consulta.",
                oldComment: "Consultas ejecutadas: quién, desde dónde, resultado y cobro. NUNCA el dato consultado ni la respuesta del proveedor.");

            migrationBuilder.AddColumn<byte[]>(
                name: "content_encrypted",
                schema: "iruc",
                table: "usage_records",
                type: "bytea",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "content_encrypted",
                schema: "iruc",
                table: "usage_records");

            migrationBuilder.AlterTable(
                name: "usage_records",
                schema: "iruc",
                comment: "Consultas ejecutadas: quién, desde dónde, resultado y cobro. NUNCA el dato consultado ni la respuesta del proveedor.",
                oldComment: "Consultas ejecutadas: quién, desde dónde, resultado, cobro y el contenido cifrado de la consulta.");
        }
    }
}

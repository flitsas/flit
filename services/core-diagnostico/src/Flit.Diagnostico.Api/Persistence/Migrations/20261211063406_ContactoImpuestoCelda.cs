using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Diagnostico.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContactoImpuestoCelda : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "contacto_impuesto",
                schema: "diagnostico",
                table: "consultas",
                type: "jsonb",
                nullable: true,
                comment: "@pii:low Solo IMPUESTO_DEPARTAMENTAL (HU #14959 D5): estado de la configuración de contacto de la compañía y origen (RUNT, CONFIGURACION o NINGUNO) de dirección, correo y teléfono, con el nombre del contacto aplicado. Nunca los datos de contacto.");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "contacto_impuesto",
                schema: "diagnostico",
                table: "consultas");
        }
    }
}

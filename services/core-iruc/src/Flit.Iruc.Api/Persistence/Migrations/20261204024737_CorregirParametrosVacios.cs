using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CorregirParametrosVacios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Filas creadas antes de la columna: quedaron con un valor que no es una lista. Sin parámetros = [].
            migrationBuilder.Sql("UPDATE iruc.catalog_services SET parameters = '[]'::jsonb WHERE parameters::text NOT LIKE '[%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}

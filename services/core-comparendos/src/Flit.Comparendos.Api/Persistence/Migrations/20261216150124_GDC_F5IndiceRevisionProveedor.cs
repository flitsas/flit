using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_F5IndiceRevisionProveedor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Una creación concurrente interrumpida puede dejar un índice inválido con este nombre.
            migrationBuilder.Sql(
                "DROP INDEX CONCURRENTLY IF EXISTS comparendos.ix_log_migracion_revision_proveedor",
                suppressTransaction: true);
            migrationBuilder.Sql(
                """
                CREATE INDEX CONCURRENTLY ix_log_migracion_revision_proveedor
                ON comparendos.log_migracion (revision_proveedor)
                WHERE primera_consulta_tras_cambio
                """,
                suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP INDEX CONCURRENTLY IF EXISTS comparendos.ix_log_migracion_revision_proveedor",
                suppressTransaction: true);
        }
    }
}

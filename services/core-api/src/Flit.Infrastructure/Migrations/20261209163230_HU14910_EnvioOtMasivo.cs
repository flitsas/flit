using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations
{
    /// <summary>
    /// HU #14910 — <c>tramites.envio_ot_masivo_lotes</c> y <c>tramites.envio_ot_masivo_items</c>: cambio masivo de trámites
    /// asignado → entregado. DDL: <c>210-HU14910-envio-ot-masivo.sql</c> (CHECK, FK, RLS y triggers viven allí; el modelo EF
    /// declara las tablas e índices para el snapshot). Descubrible al arrancar por el Designer.cs.
    /// </summary>
    public partial class HU14910_EnvioOtMasivo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(EmbeddedDdl.LoadUp("210-HU14910-envio-ot-masivo.sql"));

        /// <inheritdoc />
        /// <remarks>Los índices, la política RLS y los triggers caen con su tabla. Revertir en QA/PDN pierde los lotes.</remarks>
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(
                """
                DROP TABLE IF EXISTS tramites.envio_ot_masivo_items;
                DROP TABLE IF EXISTS tramites.envio_ot_masivo_lotes;
                """);
    }
}

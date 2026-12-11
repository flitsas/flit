using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// HU #14910 — marca <c>enforced = 'true'</c> el permiso <c>tramites.enviar-al-ot.masivo</c> (lo exige la API en
/// <c>/api/v1/tramites/envio-ot-masivo/*</c>). DDL: <c>211-HU14910-envio-ot-masivo-enforced.sql</c>. Lleva los atributos inline
/// (sin Designer): sin ellos la migración no se descubre y no corre al arrancar.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261209163300_HU14910_EnvioOtMasivoEnforced")]
public partial class HU14910_EnvioOtMasivoEnforced : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("211-HU14910-envio-ot-masivo-enforced.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("UPDATE security.permissions SET enforced = 'false' WHERE slug = 'tramites.enviar-al-ot.masivo';");
}

using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// HU #14949 — el trigger de inmutabilidad de <c>field_values</c> admite <c>fur_observations</c> con el trámite en
/// <c>entregado</c> (observación del FUR editable en Entregado). DDL: <c>212-HU14949-fur-observaciones-entregado.sql</c>.
/// Lleva los atributos inline (sin Designer): sin ellos la migración no se descubre y no corre al arrancar.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261210120000_HU14949_FurObservacionesEntregado")]
public partial class HU14949_FurObservacionesEntregado : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("212-HU14949-fur-observaciones-entregado.sql"));

    /// <inheritdoc />
    /// <remarks>Restaura la versión del DDL 203 (Bug #14625).</remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("203-BUG14625-impuesto-pagado-flito-cualquier-estado.sql"));
}

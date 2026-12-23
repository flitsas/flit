using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Bug #15233 — reparación de datos: columna del organismo de borradores y anulados.
/// DDL: <c>225-Bug15233-ot-columna-borradores.sql</c>. Sin Designer (atributos inline).
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261224120000_Bug15233_OtColumnaBorradores")]
public partial class Bug15233_OtColumnaBorradores : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("225-Bug15233-ot-columna-borradores.sql"));

    /// <inheritdoc />
    /// <remarks>
    /// Sin reversa automática: los valores anteriores están en <c>audit.audit_logs</c> y restaurarlos a ciegas
    /// pisaría los cambios de organismo posteriores.
    /// </remarks>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}

using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>Bug #15233 — reparación de datos (DDL 225). Sin Designer (atributos inline).</summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261224120000_Bug15233_OtColumnaBorradores")]
public partial class Bug15233_OtColumnaBorradores : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("225-Bug15233-ot-columna-borradores.sql"));

    /// <remarks>Sin reversa: los valores anteriores quedan en <c>audit.audit_logs</c>.</remarks>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}

using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>HU #15249 (ADR-0105) — almacén reservado de versiones de documentos (DDL 226). Sin Designer (atributos inline).</summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261228120000_HU15249_AttachmentVersions")]
public partial class HU15249_AttachmentVersions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("226-HU15249-attachment-versions.sql"));

    /// <remarks>
    /// Sin efecto, a propósito (ADR-0105): la tabla es evidencia de solo inserción. Revertir la migración no la borra ni
    /// devuelve a la vista los documentos reservados. El código anterior no la lee; volver a aplicar <c>Up</c> es seguro.
    /// </remarks>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}

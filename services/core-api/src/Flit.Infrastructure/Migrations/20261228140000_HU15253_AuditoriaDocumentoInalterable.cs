using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// HU #15253 — línea de auditoría del cambio de documento inalterable (DDL 228). Sin Designer (atributos inline).
/// El <c>Down</c> no hace nada: la línea es evidencia.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261228140000_HU15253_AuditoriaDocumentoInalterable")]
public partial class HU15253_AuditoriaDocumentoInalterable : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("228-HU15253-auditoria-documento-inalterable.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}

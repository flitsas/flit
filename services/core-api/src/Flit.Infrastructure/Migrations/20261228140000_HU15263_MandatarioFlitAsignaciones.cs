using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>HU #15263 — asignaciones del Mandatario de FLIT (DDL 228). Sin Designer; el snapshot va actualizado.</summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261228140000_HU15263_MandatarioFlitAsignaciones")]
public partial class HU15263_MandatarioFlitAsignaciones : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("228-HU15263-mandatario-flit-asignaciones.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE IF EXISTS admin.flit_mandatary_assignments;");
}

using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>HU #15258 — Mandatario de FLIT (DDL 227). Sin Designer (atributos inline); el snapshot va actualizado.</summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261228130000_HU15258_MandatarioFlit")]
public partial class HU15258_MandatarioFlit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("227-HU15258-mandatario-flit.sql"));

    /// <remarks>Falla a propósito si ya hay fichas de FLIT: no se borran datos para revertir.</remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP INDEX IF EXISTS admin.uq_mandate_signers_flit_document;
            ALTER TABLE admin.mandate_signers DROP CONSTRAINT IF EXISTS ck_mandate_signers_flit_model;
            ALTER TABLE admin.mandate_signers DROP CONSTRAINT IF EXISTS ck_mandate_signers_flit_office;
            ALTER TABLE admin.mandate_signers ALTER COLUMN transit_office_id SET NOT NULL;
            ALTER TABLE admin.mandate_signers DROP COLUMN IF EXISTS is_flit;
            """);
}

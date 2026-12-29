using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>HU #15251 (ADR-0105) — marca de documento puesto por el Super Admin (DDL 227). Sin Designer (atributos inline).</summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261228130000_HU15251_AttachmentSuperAdmin")]
public partial class HU15251_AttachmentSuperAdmin : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("227-HU15251-attachment-super-admin.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            "ALTER TABLE tramites.procedure_instance_attachments DROP COLUMN IF EXISTS is_super_admin_upload;");
}

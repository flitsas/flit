using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// HU #14825 (Épica #14492, ADR-0097): <c>identity.users.session_valid_after</c> y <c>security.session_activity</c>.
/// DDL: <c>189-HU14825-session-valid-after-y-session-activity.sql</c>. Sin Designer: sin atributos no se descubre.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261202120000_HU14825_SchemaSesion")]
public partial class HU14825_SchemaSesion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("189-HU14825-session-valid-after-y-session-activity.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TABLE IF EXISTS security.session_activity;
            ALTER TABLE identity.users DROP COLUMN IF EXISTS session_valid_after;
            """);
}

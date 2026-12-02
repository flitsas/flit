using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// HU #14836 (Épica FLITO #14821) — contrato v3.5 del feed externo: un cambio de padre, tipo o NIT de una
/// compañía mueve <c>sync_version</c> de los trámites afectados.
/// DDL: <c>209-HU14836-sync-jerarquia-compania-gestora.sql</c>. Sin Designer (atributos inline).
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261202160000_HU14836_SyncJerarquiaCompaniaGestora")]
public partial class HU14836_SyncJerarquiaCompaniaGestora : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("209-HU14836-sync-jerarquia-compania-gestora.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS tr_tenants_sync_hierarchy_touch ON identity.tenants;
            DROP FUNCTION IF EXISTS identity.trg_tenant_sync_hierarchy_touch();
            """);
}

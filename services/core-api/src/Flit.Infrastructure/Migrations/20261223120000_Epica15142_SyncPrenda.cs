using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica FLITO #15142 — contrato v3.6 del feed externo: un cambio de prenda mueve <c>sync_version</c>.
/// DDL: <c>224-Epica15142-sync-prenda.sql</c>. Sin Designer (atributos inline).
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261223120000_Epica15142_SyncPrenda")]
public partial class Epica15142_SyncPrenda : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("224-Epica15142-sync-prenda.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS tr_procedure_instance_prenda_sync_touch_ins ON tramites.procedure_instance_prenda;
            DROP TRIGGER IF EXISTS tr_procedure_instance_prenda_sync_touch_upd ON tramites.procedure_instance_prenda;
            DROP TRIGGER IF EXISTS tr_procedure_instance_prenda_sync_touch_del ON tramites.procedure_instance_prenda;
            """);
}

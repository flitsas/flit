using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14777 — <c>tramites.identity_help_requests.ticket_orphan_id</c>: Bug creado en ADO cuyo id no se pudo guardar (evita un
/// segundo Bug). DDL: <c>210-Epica14777-identidad-ayuda-ticket-huerfano.sql</c>. Atributos inline (sin Designer); sin entidad EF.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261201120000_Epica14777_IdentidadAyudaTicketHuerfano")]
public partial class Epica14777_IdentidadAyudaTicketHuerfano : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("210-Epica14777-identidad-ayuda-ticket-huerfano.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("ALTER TABLE tramites.identity_help_requests DROP COLUMN IF EXISTS ticket_orphan_id;");
}

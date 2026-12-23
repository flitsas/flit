using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Bug #15224 — ciclo y reintento del outbox de identidad, y validación de origen del certificado adjunto.
/// DDL: <c>224-Bug15224-identidad-ciclo-reintento.sql</c>. Sin Designer.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261222120000_Bug15224_IdentidadCicloReintento")]
public partial class Bug15224_IdentidadCicloReintento : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("224-Bug15224-identidad-ciclo-reintento.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE tramites.procedure_instance_attachments DROP COLUMN IF EXISTS source_validation_id;
            DELETE FROM tramites.identity_validation_outbox WHERE event_type = 'identity_validation.completed' AND cycle > 1;
            DROP INDEX IF EXISTS tramites.uq_identity_validation_outbox_completed;
            CREATE UNIQUE INDEX IF NOT EXISTS uq_identity_validation_outbox_completed
              ON tramites.identity_validation_outbox(validation_id) WHERE event_type = 'identity_validation.completed';
            ALTER TABLE tramites.identity_validation_outbox DROP COLUMN IF EXISTS cycle;
            ALTER TABLE tramites.identity_validation_outbox DROP COLUMN IF EXISTS next_attempt_at;
            """);
}

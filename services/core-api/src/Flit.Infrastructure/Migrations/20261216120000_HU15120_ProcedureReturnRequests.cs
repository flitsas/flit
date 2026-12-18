using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations
{
    /// <remarks>
    /// HU #15120 — tabla propia <c>tramites.procedure_return_requests</c> para la solicitud de
    /// devolución del estado de un trámite (Aprobado → Asignado o viceversa). No reutiliza
    /// <c>procedure_revocation_requests</c> ni toca <c>TramiteEstado</c>/<c>TramiteStateMachine</c>.
    ///
    /// Regla fundamental: una sola fila por trámite para siempre — el índice único
    /// <c>uq_procedure_return_requests_per_instance</c> (UNIQUE procedure_instance_id, sin filtro
    /// de estado) garantiza que pendiente, aprobada y rechazada igualmente bloquean un nuevo intento.
    ///
    /// DDL en <c>Persistence/Sql/Ddl/189-HU15120-procedure-return-requests.sql</c>: tabla con
    /// RLS por tenant (<c>tenant_isolation</c>), CHECKs de estado y consistencia de decisión,
    /// índice único global por procedure_instance_id y triggers estándar row_version + audit_log.
    ///
    /// Migración de SQL crudo (misma estrategia que <c>20260915110000_HU12570_ProcedureRevocationRequests</c>):
    /// los atributos [DbContext]/[Migration] van inline; no hay Designer.cs separado.
    /// </remarks>
    [DbContext(typeof(FlitDbContext))]
    [Migration("20261216120000_HU15120_ProcedureReturnRequests")]
    public partial class HU15120_ProcedureReturnRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(EmbeddedDdl.LoadUp("189-HU15120-procedure-return-requests.sql"));

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(
                """
                DROP TRIGGER IF EXISTS tr_procedure_return_requests_audit ON tramites.procedure_return_requests;
                DROP TRIGGER IF EXISTS tr_procedure_return_requests_row_version ON tramites.procedure_return_requests;
                DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_return_requests;

                DROP TABLE IF EXISTS tramites.procedure_return_requests;
                """);
    }
}

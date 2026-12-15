using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations
{
    /// <summary>
    /// Épica #14775 · F#15070 · HU #15072 (ADR-0102, Propuesto) — el hilo de un mensaje del muro es inmutable:
    /// <c>tr_pi_messages_thread_immutable</c> (BEFORE UPDATE OF thread) rechaza moverlo a otro canal (23514).
    /// DDL: <c>221-Epica14775-muro-hilo-inmutable.sql</c> (idempotente). Sin cambios de modelo EF.
    /// </summary>
    public partial class Epica14775_MuroHiloInmutable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(EmbeddedDdl.LoadUp("221-Epica14775-muro-hilo-inmutable.sql"));

        /// <summary>Quita el trigger y su función; los mensajes y sus hilos no cambian.</summary>
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(
                """
                DROP TRIGGER IF EXISTS tr_pi_messages_thread_immutable ON tramites.procedure_instance_messages;
                DROP FUNCTION IF EXISTS tramites.trg_pi_messages_thread_immutable();
                """);
    }
}

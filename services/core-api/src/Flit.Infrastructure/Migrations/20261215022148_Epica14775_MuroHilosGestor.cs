using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations
{
    /// <summary>
    /// Épica #14775 · F#15070 · HU #15072 (ADR-0102, Propuesto) — muro de mensajes por canal:
    /// columna <c>thread</c> (NOT NULL, sin default), <c>author_entity_name</c>, lado <c>GESTOR</c> en mensajes y
    /// despachos, CHECK de coherencia hilo–lado, índice de lectura por hilo y backfill de lo existente a
    /// <c>organismo-plataforma</c>. DDL: <c>220-Epica14775-muro-hilos-gestor.sql</c> (idempotente).
    /// <para>
    /// El <c>Up</c> solo aplica el DDL 220: las tablas del muro están excluidas de migraciones EF y la deriva del
    /// snapshot que la herramienta detectó al generar esta migración (tablas de sesión del DDL 189, ya creadas por
    /// <c>20261202120000_HU14825_SchemaSesion</c>) no se vuelve a crear aquí.
    /// </para>
    /// </summary>
    public partial class Epica14775_MuroHilosGestor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(EmbeddedDdl.LoadUp("220-Epica14775-muro-hilos-gestor.sql"));

        /// <summary>
        /// <b>Destructivo:</b> borra los mensajes de <c>gestor-organismo</c> y <c>gestor-plataforma</c> (en cascada,
        /// sus revisiones y despachos) y los despachos al lado GESTOR, porque los CHECK del DDL 219 no los admiten.
        /// Luego restaura los CHECK y COMMENT del 219 y quita el índice y las dos columnas. Lo de
        /// <c>organismo-plataforma</c> se conserva.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(
                """
                DELETE FROM tramites.procedure_message_email_dispatches WHERE recipient_side = 'GESTOR';
                DELETE FROM tramites.procedure_instance_messages
                 WHERE thread IN ('gestor-organismo', 'gestor-plataforma') OR author_side = 'GESTOR';

                ALTER TABLE tramites.procedure_message_email_dispatches DROP CONSTRAINT IF EXISTS ck_pm_email_dispatches_recipient_side;
                ALTER TABLE tramites.procedure_message_email_dispatches ADD  CONSTRAINT ck_pm_email_dispatches_recipient_side
                    CHECK (recipient_side IN ('SUPER_ADMIN', 'OT'));
                COMMENT ON COLUMN tramites.procedure_message_email_dispatches.recipients IS
                    '@pii:medium Lista JSON de destinatarios resueltos al publicar el mensaje.';

                DROP INDEX IF EXISTS tramites.ix_pi_messages_instance_thread_created;

                ALTER TABLE tramites.procedure_instance_messages DROP CONSTRAINT IF EXISTS ck_pi_messages_thread_author;
                ALTER TABLE tramites.procedure_instance_messages DROP CONSTRAINT IF EXISTS ck_pi_messages_thread;
                ALTER TABLE tramites.procedure_instance_messages DROP CONSTRAINT IF EXISTS ck_pi_messages_author_side;
                ALTER TABLE tramites.procedure_instance_messages ADD  CONSTRAINT ck_pi_messages_author_side
                    CHECK (author_side IN ('SUPER_ADMIN', 'OT'));

                ALTER TABLE tramites.procedure_instance_messages DROP COLUMN IF EXISTS author_entity_name;
                ALTER TABLE tramites.procedure_instance_messages DROP COLUMN IF EXISTS thread;

                COMMENT ON TABLE tramites.procedure_instance_messages IS
                    'Épica #14775 — mensajes del muro por trámite entre organismo de tránsito (OT) y Super Admin. Nada se borra.';
                """);
    }
}

using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #15203 · HU #15312 — conciliación: importes obligatorios, historial inalterable (CG-7) y cotización del
/// mismo trámite y empresa (CG-8). DDL: <c>232-Epica15203-conciliacion.sql</c>. ADR-0108 (Propuesto).
/// Sin Designer (atributos inline), como la 229, la 230 y la 231.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261229150000_Epica15203_Conciliacion")]
public partial class Epica15203_Conciliacion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("232-Epica15203-conciliacion.sql"));

    /// <summary>Restaura el esquema del DDL 231. No pierde datos: solo retira controles.</summary>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS tr_procedure_instance_quote_reconciliations_immutable
                ON tramites.procedure_instance_quote_reconciliations;
            DROP FUNCTION IF EXISTS tramites.trg_quote_reconciliation_immutable();

            ALTER TABLE tramites.procedure_instance_quote_reconciliations
                DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_reconciliations_values,
                DROP CONSTRAINT IF EXISTS fk_procedure_instance_quote_reconciliations_quotes,
                ALTER COLUMN quoted_organism_amount_cop DROP NOT NULL,
                ALTER COLUMN difference_cop DROP NOT NULL,
                ALTER COLUMN reconciled_by DROP NOT NULL;
            ALTER TABLE tramites.procedure_instance_quotes
                DROP CONSTRAINT IF EXISTS uq_procedure_instance_quotes_id_instance_tenant;
            ALTER TABLE tramites.procedure_instance_quote_reconciliations
                ADD CONSTRAINT fk_procedure_instance_quote_reconciliations_quotes
                    FOREIGN KEY (quote_id) REFERENCES tramites.procedure_instance_quotes (id)
                    ON DELETE RESTRICT ON UPDATE RESTRICT;

            COMMENT ON COLUMN tramites.procedure_instance_quote_reconciliations.note IS NULL;
            """);
}

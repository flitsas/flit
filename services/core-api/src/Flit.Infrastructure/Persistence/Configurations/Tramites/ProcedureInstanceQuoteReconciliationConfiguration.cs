using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>El repositorio filtra <c>tenant_id</c>: la RLS no lleva FORCE. La columna <c>note</c> no se mapea.</summary>
internal sealed class ProcedureInstanceQuoteReconciliationConfiguration : IEntityTypeConfiguration<ProcedureInstanceQuoteReconciliation>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceQuoteReconciliation> builder)
    {
        builder.ToTable("procedure_instance_quote_reconciliations", SchemaNames.Tramites, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_procedure_instance_quote_reconciliations_row_version");
            t.HasTrigger("tr_procedure_instance_quote_reconciliations_audit");
            t.HasTrigger("tr_procedure_instance_quote_reconciliations_immutable");
        });
        builder.HasKey(x => x.Id).HasName("pk_procedure_instance_quote_reconciliations");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.ProcedureInstanceId).HasColumnName("procedure_instance_id").IsRequired();
        builder.Property(x => x.QuoteId).HasColumnName("quote_id").IsRequired();
        builder.Property(x => x.InvoiceAmountCop).HasColumnName("invoice_amount_cop").IsRequired();
        builder.Property(x => x.QuotedOrganismAmountCop).HasColumnName("quoted_organism_amount_cop").IsRequired();
        builder.Property(x => x.DifferenceCop).HasColumnName("difference_cop").IsRequired();
        builder.Property(x => x.IsCurrent).HasColumnName("is_current").IsRequired().HasDefaultValue(true);
        builder.Property(x => x.ReconciledAt).HasColumnName("reconciled_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.ReconciledBy).HasColumnName("reconciled_by").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.HasIndex(x => x.ProcedureInstanceId, "uq_procedure_instance_quote_reconciliations_current")
            .IsUnique()
            .HasFilter("is_current")
            .HasDatabaseName("uq_procedure_instance_quote_reconciliations_current");
        builder.HasIndex(x => x.ProcedureInstanceId, "ix_procedure_instance_quote_reconciliations_instance")
            .HasDatabaseName("ix_procedure_instance_quote_reconciliations_instance");
        builder.HasIndex(x => new { x.TenantId, x.ProcedureInstanceId, x.ReconciledAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("ix_procedure_instance_quote_reconciliations_tenant_instance");
        builder.HasIndex(x => x.QuoteId).HasDatabaseName("ix_procedure_instance_quote_reconciliations_quote");
        builder.HasOne<ProcedureInstance>()
            .WithMany()
            .HasForeignKey(x => x.ProcedureInstanceId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_procedure_instance_quote_reconciliations_instances");

        // En la base la FK es compuesta, con trámite y empresa (CG-8). Aquí basta quote_id: EF no crea la tabla.
        builder.HasOne<ProcedureInstanceQuote>()
            .WithMany()
            .HasForeignKey(x => x.QuoteId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_procedure_instance_quote_reconciliations_quotes");
    }
}

using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

internal sealed class ProcedureInstanceQuoteFineConfiguration : IEntityTypeConfiguration<ProcedureInstanceQuoteFine>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceQuoteFine> builder)
    {
        builder.ToTable("procedure_instance_quote_fines", SchemaNames.Tramites, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_procedure_instance_quote_fines_row_version");
        });
        builder.HasKey(x => x.Id).HasName("pk_procedure_instance_quote_fines");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.QuoteId).HasColumnName("quote_id").IsRequired();
        builder.Property(x => x.FineNumber).HasColumnName("fine_number").HasMaxLength(40);
        builder.Property(x => x.AmountCop).HasColumnName("amount_cop").IsRequired();
        builder.Property(x => x.SourceKind).HasColumnName("source_kind").HasMaxLength(20).IsRequired();
        builder.Property(x => x.DocumentType).HasColumnName("document_type").HasMaxLength(10);
        builder.Property(x => x.DocumentNumber).HasColumnName("document_number").HasMaxLength(20);
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.HasIndex(x => new { x.TenantId, x.QuoteId }).HasDatabaseName("ix_procedure_instance_quote_fines_tenant_quote");
        builder.HasIndex(x => x.QuoteId).HasDatabaseName("ix_procedure_instance_quote_fines_quote");
        builder.HasOne<ProcedureInstanceQuote>()
            .WithMany(x => x.Fines)
            .HasForeignKey(x => x.QuoteId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_procedure_instance_quote_fines_quotes");
    }
}

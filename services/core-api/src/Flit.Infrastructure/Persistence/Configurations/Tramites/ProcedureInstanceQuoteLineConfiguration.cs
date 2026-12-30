using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

internal sealed class ProcedureInstanceQuoteLineConfiguration : IEntityTypeConfiguration<ProcedureInstanceQuoteLine>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceQuoteLine> builder)
    {
        builder.ToTable("procedure_instance_quote_lines", SchemaNames.Tramites, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_procedure_instance_quote_lines_row_version");
            t.HasTrigger("tr_procedure_instance_quote_lines_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_procedure_instance_quote_lines");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.QuoteId).HasColumnName("quote_id").IsRequired();
        builder.Property(x => x.Concept).HasColumnName("concept").HasMaxLength(40).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
        builder.Property(x => x.AmountCop).HasColumnName("amount_cop");
        builder.Property(x => x.Label).HasColumnName("label").HasMaxLength(120).IsRequired();
        builder.Property(x => x.ReasonCode).HasColumnName("reason_code").HasMaxLength(60);
        builder.Property(x => x.Warning).HasColumnName("warning").HasMaxLength(300);
        builder.Property(x => x.SourceRef).HasColumnName("source_ref").HasMaxLength(80);
        builder.Property(x => x.Detail).HasColumnName("detail").HasColumnType("jsonb").IsRequired()
            .HasDefaultValueSql("'{}'::jsonb");
        builder.Property(x => x.SortOrder).HasColumnName("sort_order").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.HasIndex(x => new { x.QuoteId, x.Concept })
            .IsUnique()
            .HasDatabaseName("uq_procedure_instance_quote_lines_concept");
        builder.HasIndex(x => new { x.TenantId, x.QuoteId }).HasDatabaseName("ix_procedure_instance_quote_lines_tenant_quote");
        builder.HasIndex(x => x.QuoteId).HasDatabaseName("ix_procedure_instance_quote_lines_quote");
        builder.HasOne<ProcedureInstanceQuote>()
            .WithMany(x => x.Lines)
            .HasForeignKey(x => x.QuoteId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_procedure_instance_quote_lines_quotes");
    }
}

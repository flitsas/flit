using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>Mapea <c>tramites.procedure_message_email_dispatches</c> (Épica #14775). Excluida de migraciones EF.</summary>
internal sealed class ProcedureMessageEmailDispatchConfiguration : IEntityTypeConfiguration<ProcedureMessageEmailDispatchRow>
{
    public void Configure(EntityTypeBuilder<ProcedureMessageEmailDispatchRow> builder)
    {
        builder.ToTable("procedure_message_email_dispatches", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id");
        builder.Property(x => x.MessageId).HasColumnName("message_id");
        builder.Property(x => x.ProcedureInstanceId).HasColumnName("procedure_instance_id");
        builder.Property(x => x.RecipientSide).HasColumnName("recipient_side").HasMaxLength(16).IsRequired();
        builder.Property(x => x.RecipientsJson).HasColumnName("recipients").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).IsRequired();
        builder.Property(x => x.FailureReason).HasColumnName("failure_reason").HasMaxLength(80);
        builder.Property(x => x.Attempts).HasColumnName("attempts");
        builder.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
        builder.Property(x => x.LeaseUntil).HasColumnName("lease_until");
        builder.Property(x => x.DispatchedAt).HasColumnName("dispatched_at");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");

        builder.HasIndex(x => x.MessageId)
            .IsUnique()
            .HasDatabaseName("uq_pm_email_dispatches_message");
    }
}

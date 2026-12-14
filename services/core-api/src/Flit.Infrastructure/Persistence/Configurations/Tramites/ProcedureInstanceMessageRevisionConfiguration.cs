using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>Mapea <c>tramites.procedure_instance_message_revisions</c> (Épica #14775). Excluida de migraciones EF.</summary>
internal sealed class ProcedureInstanceMessageRevisionConfiguration : IEntityTypeConfiguration<ProcedureInstanceMessageRevisionRow>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceMessageRevisionRow> builder)
    {
        builder.ToTable("procedure_instance_message_revisions", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id");
        builder.Property(x => x.MessageId).HasColumnName("message_id");
        builder.Property(x => x.RevisionNumber).HasColumnName("revision_number");
        builder.Property(x => x.PreviousBody).HasColumnName("previous_body").IsRequired();
        builder.Property(x => x.PreviousRecordedAt).HasColumnName("previous_recorded_at");
        builder.Property(x => x.EditedAt).HasColumnName("edited_at").HasDefaultValueSql("now()");
        builder.Property(x => x.EditedBy).HasColumnName("edited_by");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");

        builder.HasIndex(x => new { x.MessageId, x.RevisionNumber })
            .IsUnique()
            .HasDatabaseName("uq_pi_msg_revisions_number");
    }
}

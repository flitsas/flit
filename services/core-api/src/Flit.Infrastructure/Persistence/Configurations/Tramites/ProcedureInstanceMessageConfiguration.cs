using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>
/// Mapea <c>tramites.procedure_instance_messages</c> (Épica #14775; hilo y entidad del autor: HU #15072, DDL 220).
/// Excluida de migraciones EF.
/// </summary>
internal sealed class ProcedureInstanceMessageConfiguration : IEntityTypeConfiguration<ProcedureInstanceMessageRow>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceMessageRow> builder)
    {
        builder.ToTable("procedure_instance_messages", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id");
        builder.Property(x => x.ProcedureInstanceId).HasColumnName("procedure_instance_id");
        builder.Property(x => x.TransitOfficeId).HasColumnName("transit_office_id");
        builder.Property(x => x.Thread).HasColumnName("thread").HasMaxLength(24).IsRequired(); // DDL 220, sin default
        builder.Property(x => x.AuthorSide).HasColumnName("author_side").HasMaxLength(16).IsRequired();
        builder.Property(x => x.AuthorUserId).HasColumnName("author_user_id");
        builder.Property(x => x.AuthorDisplayName).HasColumnName("author_display_name").HasMaxLength(200).IsRequired();
        builder.Property(x => x.AuthorEntityName).HasColumnName("author_entity_name").HasMaxLength(200);
        builder.Property(x => x.Body).HasColumnName("body").IsRequired();
        builder.Property(x => x.IsEdited).HasColumnName("is_edited");
        builder.Property(x => x.EditedAt).HasColumnName("edited_at");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");
    }
}

using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

/// <summary>Mapea <c>admin.procedure_message_settings</c> (Épica #14775). Excluida de migraciones EF.</summary>
internal sealed class ProcedureMessageSettingsConfiguration : IEntityTypeConfiguration<ProcedureMessageSettingsRow>
{
    public void Configure(EntityTypeBuilder<ProcedureMessageSettingsRow> builder)
    {
        builder.ToTable("procedure_message_settings", SchemaNames.Admin, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.SuperAdminEmailsJson)
            .HasColumnName("super_admin_emails")
            .HasColumnType("jsonb")
            .IsRequired();
        builder.Property(x => x.MaxCharacters).HasColumnName("max_characters");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
    }
}

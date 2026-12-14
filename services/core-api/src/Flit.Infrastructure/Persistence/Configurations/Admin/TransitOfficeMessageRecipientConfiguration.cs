using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

/// <summary>Mapea <c>admin.transit_office_message_recipients</c> (Épica #14775). Excluida de migraciones EF.</summary>
internal sealed class TransitOfficeMessageRecipientConfiguration : IEntityTypeConfiguration<TransitOfficeMessageRecipientRow>
{
    public void Configure(EntityTypeBuilder<TransitOfficeMessageRecipientRow> builder)
    {
        builder.ToTable("transit_office_message_recipients", SchemaNames.Admin, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TransitOfficeId).HasColumnName("transit_office_id");
        builder.Property(x => x.EmailsJson)
            .HasColumnName("emails")
            .HasColumnType("jsonb")
            .IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("row_version").IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");

        builder.HasIndex(x => x.TransitOfficeId).IsUnique().HasDatabaseName("uq_to_msg_recipients_office");
    }
}

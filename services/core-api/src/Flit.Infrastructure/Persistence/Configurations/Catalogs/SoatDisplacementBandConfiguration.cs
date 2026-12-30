using Flit.Admin.Domain.Plataforma.Soat;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Catalogs;

/// <summary>El EXCLUDE <c>ex_soat_displacement_bands_overlap</c> solo está en el DDL 231: EF no lo modela.</summary>
internal sealed class SoatDisplacementBandConfiguration : IEntityTypeConfiguration<SoatDisplacementBand>
{
    public void Configure(EntityTypeBuilder<SoatDisplacementBand> builder)
    {
        builder.ToTable("soat_displacement_bands", SchemaNames.Catalogs, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_soat_displacement_bands_row_version");
            t.HasTrigger("tr_soat_displacement_bands_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_soat_displacement_bands");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(40).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(80).IsRequired();
        builder.Property(x => x.MinCc).HasColumnName("min_cc").IsRequired();
        builder.Property(x => x.MaxCc).HasColumnName("max_cc");
        builder.Property(x => x.IsActive).HasColumnName("is_active").IsRequired().HasDefaultValue(true);
        builder.Property(x => x.ExternalRefs).HasColumnName("external_refs").HasColumnType("jsonb").IsRequired()
            .HasDefaultValueSql("'{}'::jsonb");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("uq_soat_displacement_bands_code");
        builder.HasQueryFilter(x => x.DeletedAt == null);
    }
}

using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Catalogs;

internal sealed class VehicleTariffClassConfiguration : IEntityTypeConfiguration<VehicleTariffClass>
{
    public void Configure(EntityTypeBuilder<VehicleTariffClass> builder)
    {
        builder.ToTable("vehicle_tariff_classes", SchemaNames.Catalogs, t => t.ExcludeFromMigrations());
        builder.HasKey(x => x.Id).HasName("pk_vehicle_tariff_classes");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(40).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(80).IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").IsRequired().HasDefaultValue(true);
        builder.Property(x => x.ExternalRefs).HasColumnName("external_refs").HasColumnType("jsonb").IsRequired()
            .HasDefaultValueSql("'{}'::jsonb");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("uq_vehicle_tariff_classes_code");
        builder.HasQueryFilter(x => x.DeletedAt == null);
    }
}

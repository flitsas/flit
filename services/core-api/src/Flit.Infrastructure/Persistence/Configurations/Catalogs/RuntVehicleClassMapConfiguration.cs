using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Catalogs;

internal sealed class RuntVehicleClassMapConfiguration : IEntityTypeConfiguration<RuntVehicleClassMap>
{
    public void Configure(EntityTypeBuilder<RuntVehicleClassMap> builder)
    {
        builder.ToTable("runt_vehicle_class_maps", SchemaNames.Catalogs, t => t.ExcludeFromMigrations());
        builder.HasKey(x => x.Id).HasName("pk_runt_vehicle_class_maps");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.RuntClassNormalized).HasColumnName("runt_class_normalized").HasMaxLength(80).IsRequired();
        builder.Property(x => x.VehicleTariffClassId).HasColumnName("vehicle_tariff_class_id").IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").IsRequired().HasDefaultValue(true);
        builder.Property(x => x.ExternalRefs).HasColumnName("external_refs").HasColumnType("jsonb").IsRequired()
            .HasDefaultValueSql("'{}'::jsonb");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");
        builder.HasIndex(x => x.RuntClassNormalized).IsUnique().HasDatabaseName("uq_runt_vehicle_class_maps_runt");
        builder.HasIndex(x => x.VehicleTariffClassId).HasDatabaseName("ix_runt_vehicle_class_maps_class");
        builder.HasOne(x => x.VehicleTariffClass)
            .WithMany()
            .HasForeignKey(x => x.VehicleTariffClassId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_runt_vehicle_class_maps_vehicle_tariff_classes");
        builder.HasQueryFilter(x => x.DeletedAt == null);
    }
}

using Flit.Admin.Domain.Plataforma.Soat;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

internal sealed class SoatRenewalTariffConfiguration : IEntityTypeConfiguration<SoatRenewalTariff>
{
    public void Configure(EntityTypeBuilder<SoatRenewalTariff> builder)
    {
        builder.ToTable("soat_renewal_tariffs", SchemaNames.Admin, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_soat_renewal_tariffs_row_version");
            t.HasTrigger("tr_soat_renewal_tariffs_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_soat_renewal_tariffs");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TariffYear).HasColumnName("tariff_year").IsRequired();
        builder.Property(x => x.VehicleTariffClassId).HasColumnName("vehicle_tariff_class_id").IsRequired();
        builder.Property(x => x.SoatDisplacementBandId).HasColumnName("soat_displacement_band_id").IsRequired();
        builder.Property(x => x.AmountCop).HasColumnName("amount_cop").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");
        builder.HasIndex(x => new { x.TariffYear, x.VehicleTariffClassId, x.SoatDisplacementBandId })
            .IsUnique()
            .HasFilter("deleted_at IS NULL")
            .HasDatabaseName("uq_soat_renewal_tariffs_current");
        builder.HasIndex(x => x.TariffYear).HasDatabaseName("ix_soat_renewal_tariffs_year");
        builder.HasIndex(x => x.VehicleTariffClassId).HasDatabaseName("ix_soat_renewal_tariffs_class");
        builder.HasIndex(x => x.SoatDisplacementBandId).HasDatabaseName("ix_soat_renewal_tariffs_band");
        builder.HasOne<CompanyTariffYear>()
            .WithMany()
            .HasForeignKey(x => x.TariffYear)
            .HasPrincipalKey(x => x.Year)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_soat_renewal_tariffs_years");
        builder.HasOne<VehicleTariffClass>()
            .WithMany()
            .HasForeignKey(x => x.VehicleTariffClassId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_soat_renewal_tariffs_classes");
        builder.HasOne<SoatDisplacementBand>()
            .WithMany()
            .HasForeignKey(x => x.SoatDisplacementBandId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_soat_renewal_tariffs_bands");
        builder.HasQueryFilter(x => x.DeletedAt == null);
    }
}

using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

internal sealed class TransitOfficeYearSettingsConfiguration : IEntityTypeConfiguration<TransitOfficeYearSettings>
{
    public void Configure(EntityTypeBuilder<TransitOfficeYearSettings> builder)
    {
        builder.ToTable("transit_office_year_settings", SchemaNames.Admin, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_transit_office_year_settings_row_version");
            t.HasTrigger("tr_transit_office_year_settings_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_transit_office_year_settings");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TariffYear).HasColumnName("tariff_year").HasColumnType("smallint").IsRequired();
        builder.Property(x => x.TransitOfficeId).HasColumnName("transit_office_id").IsRequired();
        builder.Property(x => x.ChargesTaxOrSemaforizacion)
            .HasColumnName("charges_tax_or_semaforizacion")
            .IsRequired()
            .HasDefaultValue(false);
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.HasIndex(x => new { x.TariffYear, x.TransitOfficeId }).IsUnique()
            .HasDatabaseName("uq_transit_office_year_settings");
        builder.HasIndex(x => x.TariffYear).HasDatabaseName("ix_transit_office_year_settings_year");
        builder.HasIndex(x => x.TransitOfficeId).HasDatabaseName("ix_transit_office_year_settings_office");
        builder.HasOne<CompanyTariffYear>()
            .WithMany()
            .HasForeignKey(x => x.TariffYear)
            .HasPrincipalKey(x => x.Year)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_year_settings_years");
        builder.HasOne<TransitOffice>()
            .WithMany()
            .HasForeignKey(x => x.TransitOfficeId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_year_settings_transit_offices");
    }
}

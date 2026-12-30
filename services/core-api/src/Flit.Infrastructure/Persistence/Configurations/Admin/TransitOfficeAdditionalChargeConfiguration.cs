using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

/// <summary>
/// El índice único <c>uq_transit_office_additional_charges_current</c> usa expresiones que EF no modela; solo está en el DDL 230.
/// </summary>
internal sealed class TransitOfficeAdditionalChargeConfiguration : IEntityTypeConfiguration<TransitOfficeAdditionalCharge>
{
    public void Configure(EntityTypeBuilder<TransitOfficeAdditionalCharge> builder)
    {
        builder.ToTable("transit_office_additional_charges", SchemaNames.Admin, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_transit_office_additional_charges_row_version");
            t.HasTrigger("tr_transit_office_additional_charges_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_transit_office_additional_charges");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TariffYear).HasColumnName("tariff_year").HasColumnType("smallint").IsRequired();
        builder.Property(x => x.TransitOfficeId).HasColumnName("transit_office_id").IsRequired();
        builder.Property(x => x.ImportId).HasColumnName("import_id");
        builder.Property(x => x.Concept).HasColumnName("concept").HasMaxLength(120).IsRequired();
        builder.Property(x => x.ConceptNormalized).HasColumnName("concept_normalized").HasMaxLength(120).IsRequired();
        builder.Property(x => x.Applies).HasColumnName("applies").HasMaxLength(20).IsRequired();
        builder.Property(x => x.ProceduresText)
            .HasColumnName("procedures_text")
            .HasMaxLength(300)
            .IsRequired()
            .HasDefaultValue(string.Empty);
        builder.Property(x => x.VehicleTariffClassId).HasColumnName("vehicle_tariff_class_id");
        builder.Property(x => x.ValueType).HasColumnName("value_type").HasMaxLength(30).IsRequired();
        builder.Property(x => x.AmountCop).HasColumnName("amount_cop");
        builder.Property(x => x.Rate).HasColumnName("rate").HasColumnType("numeric(9,6)");
        builder.Property(x => x.Observation).HasColumnName("observation").HasMaxLength(500);
        builder.Property(x => x.Origin).HasColumnName("origin").HasMaxLength(20).IsRequired().HasDefaultValue("import");
        builder.Property(x => x.IsCurrent).HasColumnName("is_current").IsRequired().HasDefaultValue(true);
        builder.Property(x => x.RetiredAt).HasColumnName("retired_at");
        builder.Property(x => x.RetiredBy).HasColumnName("retired_by");
        builder.Property(x => x.RetiredByImportId).HasColumnName("retired_by_import_id");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.HasIndex(x => x.TariffYear).HasDatabaseName("ix_transit_office_additional_charges_year");
        builder.HasIndex(x => new { x.TransitOfficeId, x.TariffYear })
            .HasDatabaseName("ix_transit_office_additional_charges_office_year");
        builder.HasIndex(x => x.ImportId).HasDatabaseName("ix_transit_office_additional_charges_import");
        builder.HasIndex(x => x.VehicleTariffClassId).HasDatabaseName("ix_transit_office_additional_charges_class");
        builder.HasIndex(x => x.RetiredByImportId)
            .HasDatabaseName("ix_transit_office_additional_charges_retired_by_import");
        builder.HasOne<CompanyTariffYear>()
            .WithMany()
            .HasForeignKey(x => x.TariffYear)
            .HasPrincipalKey(x => x.Year)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_additional_charges_years");
        builder.HasOne<TransitOffice>()
            .WithMany()
            .HasForeignKey(x => x.TransitOfficeId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_additional_charges_transit_offices");
        builder.HasOne<TransitOfficeTariffImport>()
            .WithMany()
            .HasForeignKey(x => x.ImportId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_transit_office_additional_charges_imports");
        builder.HasOne<VehicleTariffClass>()
            .WithMany()
            .HasForeignKey(x => x.VehicleTariffClassId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_additional_charges_classes");
        builder.HasOne<TransitOfficeTariffImport>()
            .WithMany()
            .HasForeignKey(x => x.RetiredByImportId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_transit_office_additional_charges_retired_by_import");
    }
}

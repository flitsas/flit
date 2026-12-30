using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

internal sealed class TransitOfficeTariffRowConfiguration : IEntityTypeConfiguration<TransitOfficeTariffRow>
{
    public void Configure(EntityTypeBuilder<TransitOfficeTariffRow> builder)
    {
        builder.ToTable("transit_office_tariff_rows", SchemaNames.Admin, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_transit_office_tariff_rows_row_version");
            t.HasTrigger("tr_transit_office_tariff_rows_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_transit_office_tariff_rows");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TariffYear).HasColumnName("tariff_year").HasColumnType("smallint").IsRequired();
        builder.Property(x => x.TransitOfficeId).HasColumnName("transit_office_id").IsRequired();
        builder.Property(x => x.ImportId).HasColumnName("import_id");
        builder.Property(x => x.TemplateProcedureCode).HasColumnName("template_procedure_code").HasMaxLength(60).IsRequired();
        builder.Property(x => x.ProcedureName).HasColumnName("procedure_name").HasMaxLength(150);
        builder.Property(x => x.Variant).HasColumnName("variant").HasMaxLength(120).IsRequired().HasDefaultValue(string.Empty);
        builder.Property(x => x.VehicleTariffClassId).HasColumnName("vehicle_tariff_class_id").IsRequired();
        builder.Property(x => x.DocumentName).HasColumnName("document_name").HasMaxLength(200);
        builder.Property(x => x.FlitTypeRaw).HasColumnName("flit_type_raw").HasMaxLength(60).IsRequired();
        builder.Property(x => x.ProcedureTypeId).HasColumnName("procedure_type_id");
        builder.Property(x => x.OrganismRightsCop).HasColumnName("organism_rights_cop");
        builder.Property(x => x.MinistryRightsCop).HasColumnName("ministry_rights_cop");
        builder.Property(x => x.RuntRightsCop).HasColumnName("runt_rights_cop");
        builder.Property(x => x.CuplCop).HasColumnName("cupl_cop");
        builder.Property(x => x.LicenseOrPlateCop).HasColumnName("license_or_plate_cop");
        builder.Property(x => x.PlateSpeciesCop).HasColumnName("plate_species_cop");
        builder.Property(x => x.PlateIssueCop).HasColumnName("plate_issue_cop");
        builder.Property(x => x.ProvisionalPermitCop).HasColumnName("provisional_permit_cop");
        builder.Property(x => x.TaxiStickersCop).HasColumnName("taxi_stickers_cop");
        builder.Property(x => x.OperationCardCop).HasColumnName("operation_card_cop");
        builder.Property(x => x.TotalCop).HasColumnName("total_cop");
        builder.Property(x => x.ConceptsSumCop).HasColumnName("concepts_sum_cop");
        builder.Property(x => x.ControlStatus).HasColumnName("control_status").HasMaxLength(30).IsRequired();
        builder.Property(x => x.SourcePage).HasColumnName("source_page").HasMaxLength(40);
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
        builder.HasIndex(x => new
            {
                x.TariffYear,
                x.TransitOfficeId,
                x.TemplateProcedureCode,
                x.Variant,
                x.VehicleTariffClassId,
            })
            .IsUnique()
            .HasFilter("is_current")
            .HasDatabaseName("uq_transit_office_tariff_rows_grain_current");
        builder.HasIndex(x => new { x.TariffYear, x.TransitOfficeId, x.ProcedureTypeId, x.VehicleTariffClassId })
            .IsUnique()
            .HasFilter("is_current AND variant = '' AND procedure_type_id IS NOT NULL")
            .HasDatabaseName("uq_transit_office_tariff_rows_type_class_current");
        builder.HasIndex(x => x.TariffYear).HasDatabaseName("ix_transit_office_tariff_rows_year");
        builder.HasIndex(x => new { x.TransitOfficeId, x.TariffYear })
            .HasDatabaseName("ix_transit_office_tariff_rows_office_year");
        builder.HasIndex(x => x.ImportId).HasDatabaseName("ix_transit_office_tariff_rows_import");
        builder.HasIndex(x => x.RetiredByImportId)
            .HasDatabaseName("ix_transit_office_tariff_rows_retired_by_import");
        builder.HasIndex(x => x.VehicleTariffClassId).HasDatabaseName("ix_transit_office_tariff_rows_class");
        builder.HasIndex(x => x.ProcedureTypeId).HasDatabaseName("ix_transit_office_tariff_rows_procedure_type");
        builder.HasIndex(x => x.TemplateProcedureCode).HasDatabaseName("ix_transit_office_tariff_rows_template_code");
        builder.HasOne<CompanyTariffYear>()
            .WithMany()
            .HasForeignKey(x => x.TariffYear)
            .HasPrincipalKey(x => x.Year)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_tariff_rows_years");
        builder.HasOne<TransitOffice>()
            .WithMany()
            .HasForeignKey(x => x.TransitOfficeId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_tariff_rows_transit_offices");
        builder.HasOne<TransitOfficeTariffImport>()
            .WithMany()
            .HasForeignKey(x => x.ImportId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_transit_office_tariff_rows_imports");
        builder.HasOne<TransitOfficeTariffImport>()
            .WithMany()
            .HasForeignKey(x => x.RetiredByImportId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_transit_office_tariff_rows_retired_by_import");
        builder.HasOne<VehicleTariffClass>()
            .WithMany()
            .HasForeignKey(x => x.VehicleTariffClassId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_tariff_rows_classes");
        builder.HasOne<ProcedureType>()
            .WithMany()
            .HasForeignKey(x => x.ProcedureTypeId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_tariff_rows_procedure_types");
        builder.HasOne<OtTariffProcedureCode>()
            .WithMany()
            .HasForeignKey(x => x.TemplateProcedureCode)
            .HasPrincipalKey(x => x.Code)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_tariff_rows_template_codes");
    }
}

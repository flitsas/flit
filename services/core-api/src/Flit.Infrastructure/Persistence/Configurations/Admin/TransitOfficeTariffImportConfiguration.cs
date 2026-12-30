using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

internal sealed class TransitOfficeTariffImportConfiguration : IEntityTypeConfiguration<TransitOfficeTariffImport>
{
    public void Configure(EntityTypeBuilder<TransitOfficeTariffImport> builder)
    {
        builder.ToTable("transit_office_tariff_imports", SchemaNames.Admin, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_transit_office_tariff_imports_row_version");
            t.HasTrigger("tr_transit_office_tariff_imports_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_transit_office_tariff_imports");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TariffYear).HasColumnName("tariff_year").HasColumnType("smallint").IsRequired();
        builder.Property(x => x.TransitOfficeId).HasColumnName("transit_office_id").IsRequired();
        builder.Property(x => x.SourceFilename).HasColumnName("source_filename").HasMaxLength(200).IsRequired();
        builder.Property(x => x.SourceTitle).HasColumnName("source_title").HasMaxLength(200).IsRequired();
        builder.Property(x => x.SourceOfficeCode).HasColumnName("source_office_code").HasMaxLength(10).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
        builder.Property(x => x.RowCount).HasColumnName("row_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.InsertedCount).HasColumnName("inserted_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.UpdatedCount).HasColumnName("updated_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.RetiredCount).HasColumnName("retired_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.SourceFormat)
            .HasColumnName("source_format")
            .HasMaxLength(20)
            .IsRequired()
            .HasDefaultValue("single_sheet");
        builder.Property(x => x.SinTipoActivoCount).HasColumnName("sin_tipo_activo_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.VarianteCount).HasColumnName("variante_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.ControlNoOkCount).HasColumnName("control_no_ok_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.TipoNoReconocidoCount).HasColumnName("tipo_no_reconocido_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.ManualUpdatedCount).HasColumnName("manual_updated_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.ManualRetiredCount).HasColumnName("manual_retired_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.AdditionalChargeCount).HasColumnName("additional_charge_count");
        builder.Property(x => x.FileTaxFlag).HasColumnName("file_tax_flag").HasMaxLength(20);
        builder.Property(x => x.BaseFingerprint).HasColumnName("base_fingerprint").HasMaxLength(64);
        builder.Property(x => x.PreviewNotices)
            .HasColumnName("preview_notices")
            .HasColumnType("jsonb")
            .IsRequired()
            .HasDefaultValueSql("'{}'::jsonb");
        builder.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at");
        builder.Property(x => x.ConfirmedBy).HasColumnName("confirmed_by");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.HasIndex(x => x.TariffYear).HasDatabaseName("ix_transit_office_tariff_imports_year");
        builder.HasIndex(x => new { x.TransitOfficeId, x.TariffYear, x.CreatedAt })
            .HasDatabaseName("ix_transit_office_tariff_imports_office_year");
        builder.HasOne<CompanyTariffYear>()
            .WithMany()
            .HasForeignKey(x => x.TariffYear)
            .HasPrincipalKey(x => x.Year)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_tariff_imports_years");
        builder.HasOne<TransitOffice>()
            .WithMany()
            .HasForeignKey(x => x.TransitOfficeId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transit_office_tariff_imports_transit_offices");
    }
}

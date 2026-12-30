using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>El repositorio filtra <c>tenant_id</c>: la RLS no lleva FORCE (SF-6).</summary>
internal sealed class ProcedureInstanceQuoteConfiguration : IEntityTypeConfiguration<ProcedureInstanceQuote>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceQuote> builder)
    {
        builder.ToTable("procedure_instance_quotes", SchemaNames.Tramites, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_procedure_instance_quotes_row_version");
            t.HasTrigger("tr_procedure_instance_quotes_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_procedure_instance_quotes");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.ProcedureInstanceId).HasColumnName("procedure_instance_id").IsRequired();
        builder.Property(x => x.TariffYear).HasColumnName("tariff_year").IsRequired();
        builder.Property(x => x.QuotedAt).HasColumnName("quoted_at").IsRequired();
        builder.Property(x => x.QuotedBy).HasColumnName("quoted_by");
        builder.Property(x => x.TotalCop).HasColumnName("total_cop").IsRequired();
        builder.Property(x => x.OrganismAmountCop).HasColumnName("organism_amount_cop");
        builder.Property(x => x.IsCurrent).HasColumnName("is_current").IsRequired().HasDefaultValue(true);
        builder.Property(x => x.FrozenAt).HasColumnName("frozen_at");
        builder.Property(x => x.RuntClass).HasColumnName("runt_class").HasMaxLength(80);
        builder.Property(x => x.VehicleTariffClassId).HasColumnName("vehicle_tariff_class_id");
        builder.Property(x => x.TransitOfficeId).HasColumnName("transit_office_id");
        builder.Property(x => x.AppraisalCop).HasColumnName("appraisal_cop");
        builder.Property(x => x.SaleCop).HasColumnName("sale_cop");
        builder.Property(x => x.SaleBelowAppraisal).HasColumnName("sale_below_appraisal").IsRequired().HasDefaultValue(false);
        builder.Property(x => x.ChargesTaxOrSemaforizacion)
            .HasColumnName("charges_tax_or_semaforizacion")
            .IsRequired()
            .HasDefaultValue(false);
        builder.Property(x => x.InputsFingerprint).HasColumnName("inputs_fingerprint").HasMaxLength(64);
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.HasIndex(x => x.ProcedureInstanceId, "uq_procedure_instance_quotes_current")
            .IsUnique()
            .HasFilter("is_current")
            .HasDatabaseName("uq_procedure_instance_quotes_current");
        builder.HasIndex(x => x.ProcedureInstanceId, "ix_procedure_instance_quotes_instance")
            .HasDatabaseName("ix_procedure_instance_quotes_instance");
        builder.HasIndex(x => new { x.TenantId, x.ProcedureInstanceId, x.QuotedAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("ix_procedure_instance_quotes_tenant_instance");
        builder.HasIndex(x => x.TariffYear).HasDatabaseName("ix_procedure_instance_quotes_year");
        builder.HasIndex(x => x.VehicleTariffClassId).HasDatabaseName("ix_procedure_instance_quotes_class");
        builder.HasIndex(x => x.TransitOfficeId).HasDatabaseName("ix_procedure_instance_quotes_office");
        builder.HasOne<ProcedureInstance>()
            .WithMany()
            .HasForeignKey(x => x.ProcedureInstanceId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_procedure_instance_quotes_instances");
        builder.HasOne<VehicleTariffClass>()
            .WithMany()
            .HasForeignKey(x => x.VehicleTariffClassId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_procedure_instance_quotes_classes");
        builder.HasOne<TransitOffice>()
            .WithMany()
            .HasForeignKey(x => x.TransitOfficeId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_procedure_instance_quotes_transit_offices");
    }
}

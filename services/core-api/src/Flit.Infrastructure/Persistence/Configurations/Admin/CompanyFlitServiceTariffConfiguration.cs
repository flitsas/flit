using Flit.Admin.Domain.Plataforma.FlitService;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

/// <summary>El filtro global solo oculta lo retirado; el repositorio filtra <c>tenant_id</c> (SF-2).</summary>
internal sealed class CompanyFlitServiceTariffConfiguration : IEntityTypeConfiguration<CompanyFlitServiceTariff>
{
    public void Configure(EntityTypeBuilder<CompanyFlitServiceTariff> builder)
    {
        builder.ToTable("company_flit_service_tariffs", SchemaNames.Admin, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_company_flit_service_tariffs_row_version");
            t.HasTrigger("tr_company_flit_service_tariffs_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_company_flit_service_tariffs");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.TariffYear).HasColumnName("tariff_year").IsRequired();
        builder.Property(x => x.ProcedureTypeId).HasColumnName("procedure_type_id").IsRequired();
        builder.Property(x => x.AmountCop).HasColumnName("amount_cop").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");
        builder.HasIndex(x => new { x.TenantId, x.TariffYear, x.ProcedureTypeId })
            .IsUnique()
            .HasFilter("deleted_at IS NULL")
            .HasDatabaseName("uq_company_flit_service_tariffs_current");
        builder.HasIndex(x => new { x.TenantId, x.TariffYear }).HasDatabaseName("ix_company_flit_service_tariffs_tenant_year");
        builder.HasIndex(x => x.TariffYear).HasDatabaseName("ix_company_flit_service_tariffs_year");
        builder.HasIndex(x => x.ProcedureTypeId).HasDatabaseName("ix_company_flit_service_tariffs_procedure_type");
        builder.HasOne<CompanyTariffYear>()
            .WithMany()
            .HasForeignKey(x => x.TariffYear)
            .HasPrincipalKey(x => x.Year)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_company_flit_service_tariffs_years");
        builder.HasOne<ProcedureType>()
            .WithMany()
            .HasForeignKey(x => x.ProcedureTypeId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_company_flit_service_tariffs_procedure_types");
        builder.HasQueryFilter(x => x.DeletedAt == null);
    }
}

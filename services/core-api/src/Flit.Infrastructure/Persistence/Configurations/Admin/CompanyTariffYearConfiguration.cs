using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

internal sealed class CompanyTariffYearConfiguration : IEntityTypeConfiguration<CompanyTariffYear>
{
    public void Configure(EntityTypeBuilder<CompanyTariffYear> builder)
    {
        builder.ToTable("company_tariff_years", SchemaNames.Admin, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_company_tariff_years_row_version");
            t.HasTrigger("tr_company_tariff_years_audit");
        });
        builder.HasKey(x => x.Id).HasName("pk_company_tariff_years");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.Year).HasColumnName("year").HasColumnType("smallint").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.HasAlternateKey(x => x.Year).HasName("uq_company_tariff_years_year");
    }
}

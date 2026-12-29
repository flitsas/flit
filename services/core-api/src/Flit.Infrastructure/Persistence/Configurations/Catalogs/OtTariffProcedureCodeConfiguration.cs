using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Catalogs;

internal sealed class OtTariffProcedureCodeConfiguration : IEntityTypeConfiguration<OtTariffProcedureCode>
{
    public void Configure(EntityTypeBuilder<OtTariffProcedureCode> builder)
    {
        builder.ToTable("ot_tariff_procedure_codes", SchemaNames.Catalogs, t => t.ExcludeFromMigrations());
        builder.HasKey(x => x.Id).HasName("pk_ot_tariff_procedure_codes");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(60).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").IsRequired().HasDefaultValue(true);
        builder.Property(x => x.ExternalRefs).HasColumnName("external_refs").HasColumnType("jsonb").IsRequired()
            .HasDefaultValueSql("'{}'::jsonb");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");
        builder.HasAlternateKey(x => x.Code).HasName("uq_ot_tariff_procedure_codes_code");
        builder.HasQueryFilter(x => x.DeletedAt == null);
    }
}

using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

internal sealed class FlitMandataryAssignmentConfiguration : IEntityTypeConfiguration<FlitMandataryAssignment>
{
    public void Configure(EntityTypeBuilder<FlitMandataryAssignment> builder)
    {
        builder.ToTable("flit_mandatary_assignments", SchemaNames.Admin);

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.IsActive).IsRequired().HasDefaultValue(true);
        builder.Property(x => x.AssignedAt).IsRequired();

        // Las FK viven en el DDL 228.
        builder.HasIndex(x => x.CompanyTenantId)
            .IsUnique()
            .HasFilter("is_active")
            .HasDatabaseName("uq_flit_mandatary_assignments_company");
        builder.HasIndex(x => x.MandateSignerId)
            .HasDatabaseName("ix_flit_mandatary_assignments_signer");
    }
}

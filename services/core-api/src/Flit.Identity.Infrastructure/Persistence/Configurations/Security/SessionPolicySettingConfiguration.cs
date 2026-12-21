using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Security;

/// <summary>HU #14834. DDL: <c>190-HU14834-session-policy-settings.sql</c>.</summary>
internal sealed class SessionPolicySettingConfiguration : IEntityTypeConfiguration<SessionPolicySetting>
{
    public void Configure(EntityTypeBuilder<SessionPolicySetting> builder)
    {
        builder.ToTable("session_policy_settings", SchemaNames.Security);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.IdleTimeoutMinutes).IsRequired();
        builder.Property(x => x.WarnAfterMinutes).IsRequired();
        builder.Property(x => x.UpdatedAt).IsRequired();
        builder.Property(x => x.UpdatedBy);
    }
}

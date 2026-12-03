using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Security;

/// <summary>HU #14825 (ADR-0097 B1). DDL: <c>189-HU14825-session-valid-after-y-session-activity.sql</c>.</summary>
internal sealed class SessionActivityConfiguration : IEntityTypeConfiguration<SessionActivity>
{
    public void Configure(EntityTypeBuilder<SessionActivity> builder)
    {
        builder.ToTable("session_activity", SchemaNames.Security);

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(x => x.Sid).HasMaxLength(128).IsRequired();
        builder.HasIndex(x => x.Sid).IsUnique().HasDatabaseName("uq_session_activity_sid");

        builder.Property(x => x.UserId).IsRequired();
        builder.HasIndex(x => x.UserId).HasDatabaseName("ix_session_activity_user_id");

        builder.Property(x => x.LastActivityAt).IsRequired();
        builder.HasIndex(x => x.LastActivityAt).HasDatabaseName("ix_session_activity_last_activity_at");

        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .HasConstraintName("fk_session_activity_users")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

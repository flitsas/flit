using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>HU #14997 — mapea <c>tramites.carga_documentos_settings</c> (fila única; DDL 217; excluida de migraciones EF).</summary>
internal sealed class CargaDocumentosSettingsConfiguration : IEntityTypeConfiguration<CargaDocumentosSettings>
{
    public void Configure(EntityTypeBuilder<CargaDocumentosSettings> builder)
    {
        builder.ToTable("carga_documentos_settings", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id).HasName("pk_carga_documentos_settings");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.MaxTramitesPerBatch).HasColumnName("max_tramites_per_batch");
        builder.Property(x => x.MaxFilesPerBatch).HasColumnName("max_files_per_batch");
        builder.Property(x => x.MaxTotalMb).HasColumnName("max_total_mb");
        builder.Property(x => x.ItemSlots).HasColumnName("item_slots");
        builder.Property(x => x.ItemTimeoutSeconds).HasColumnName("item_timeout_seconds");
        builder.Property(x => x.ItemLeaseSeconds).HasColumnName("item_lease_seconds");
        builder.Property(x => x.MaxItemAttempts).HasColumnName("max_item_attempts");
        builder.Property(x => x.RetentionHours).HasColumnName("retention_hours");
        builder.Property(x => x.InactivityExpiryDays).HasColumnName("inactivity_expiry_days");
        builder.Ignore(x => x.MaxTotalBytes);
    }
}

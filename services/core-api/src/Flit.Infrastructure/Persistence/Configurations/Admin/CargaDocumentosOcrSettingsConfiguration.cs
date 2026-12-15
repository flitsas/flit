using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Admin;

/// <summary>Mapea <c>admin.carga_documentos_ocr_settings</c> (HU #15009). DDL por SQL crudo (216); excluida de migraciones EF.</summary>
internal sealed class CargaDocumentosOcrSettingsConfiguration : IEntityTypeConfiguration<CargaDocumentosOcrSettingsRow>
{
    public void Configure(EntityTypeBuilder<CargaDocumentosOcrSettingsRow> builder)
    {
        builder.ToTable("carga_documentos_ocr_settings", SchemaNames.Admin, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.OcrEnabled).HasColumnName("ocr_enabled");
        builder.Property(x => x.MaxZipMb).HasColumnName("max_zip_mb");
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.UpdatedByName).HasColumnName("updated_by_name");
    }
}

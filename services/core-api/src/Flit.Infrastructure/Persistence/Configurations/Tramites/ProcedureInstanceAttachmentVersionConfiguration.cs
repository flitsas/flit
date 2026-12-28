using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>HU #15249 (ADR-0105) — almacén reservado de versiones. DDL en <c>226-HU15249-…</c> (ExcludeFromMigrations).</summary>
internal sealed class ProcedureInstanceAttachmentVersionConfiguration
    : IEntityTypeConfiguration<ProcedureInstanceAttachmentVersion>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceAttachmentVersion> builder)
    {
        builder.ToTable("procedure_instance_attachment_versions", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.ProcedureInstanceId).HasColumnName("procedure_instance_id").IsRequired();
        builder.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(40).IsRequired();
        builder.Property(x => x.Filename).HasColumnName("filename").HasMaxLength(500).IsRequired();
        builder.Property(x => x.Mimetype).HasColumnName("mimetype").HasMaxLength(150).IsRequired();
        builder.Property(x => x.SizeBytes).HasColumnName("size_bytes").IsRequired();
        builder.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64).IsRequired();
        builder.Property(x => x.StoragePath).HasColumnName("storage_path").HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Source).HasColumnName("source").HasMaxLength(20).IsRequired();
        builder.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(40);
        builder.Property(x => x.OcrStatus).HasColumnName("ocr_status").HasMaxLength(20);
        builder.Property(x => x.OcrReason).HasColumnName("ocr_reason").HasMaxLength(30);
        builder.Property(x => x.UploadedAt).HasColumnName("uploaded_at").IsRequired();
        builder.Property(x => x.UploadedBy).HasColumnName("uploaded_by");
        builder.Property(x => x.ReplacedAt).HasColumnName("replaced_at").IsRequired();
        builder.Property(x => x.ReplacedBy).HasColumnName("replaced_by");
        builder.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(1000).IsRequired();
        builder.Property(x => x.ReplacementAttachmentId).HasColumnName("replacement_attachment_id");

        builder.HasIndex(x => new { x.TenantId, x.ProcedureInstanceId })
            .HasDatabaseName("ix_procedure_instance_attachment_versions_tenant_id_instance");
    }
}

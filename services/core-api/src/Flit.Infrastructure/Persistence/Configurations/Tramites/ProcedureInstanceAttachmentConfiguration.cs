using Flit.Tramites.Domain.Entities;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

internal sealed class ProcedureInstanceAttachmentConfiguration : IEntityTypeConfiguration<ProcedureInstanceAttachment>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceAttachment> builder)
    {
        builder.ToTable("procedure_instance_attachments", SchemaNames.Tramites, t =>
        {
            t.HasTrigger("tr_procedure_instance_attachments_audit");
            // Bug #14559 (ADR-0085) — mismos nombres y expresiones que el DDL 196.
            t.HasCheckConstraint(
                "ck_procedure_instance_attachments_ocr_status",
                "ocr_status IS NULL OR ocr_status IN ('verified','rejected','skipped')");
            t.HasCheckConstraint(
                "ck_procedure_instance_attachments_ocr_reason",
                "ocr_reason IS NULL OR (ocr_status IS NOT NULL AND ocr_status IN ('rejected','skipped') AND ocr_reason IN "
                + "('vin_mismatch','tipo_invalido','no_confirmado','ilegible','excede_tamano','analisis_fallido'))");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(40).IsRequired();
        builder.Property(x => x.Filename).HasColumnName("filename").HasMaxLength(500).IsRequired();
        builder.Property(x => x.Mimetype).HasColumnName("mimetype").HasMaxLength(150).IsRequired();
        builder.Property(x => x.SizeBytes).HasColumnName("size_bytes").IsRequired();
        builder.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64).IsRequired();
        builder.Property(x => x.StoragePath).HasColumnName("storage_path").HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Source).HasColumnName("source").HasMaxLength(20).IsRequired().HasDefaultValue("user");
        // Procedencia Kyverum vs manual (impronta): no reutiliza Source (DT-4).
        builder.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(40);
        builder.Property(x => x.UploadedAt).HasColumnName("uploaded_at").IsRequired();
        builder.Property(x => x.UploadedBy).HasColumnName("uploaded_by");
        // HU #10936 — escritura utilizada (admin.company_deeds.id) para las escrituras de sistema.
        builder.Property(x => x.SourceDeedId).HasColumnName("source_deed_id");
        // HU #11313/#11316 — versión de documento personalizado utilizada (espejo de SourceDeedId).
        builder.Property(x => x.SourcePersonalizedDocumentId).HasColumnName("source_personalized_document_id");
        builder.Property(x => x.SourceValidationId).HasColumnName("source_validation_id");
        // HU #12166 (Feature #12156) — FUR/certificados marcados como históricos al revocar (OT).
        builder.Property(x => x.IsHistorico).HasColumnName("is_historico").IsRequired().HasDefaultValue(false);
        builder.Property(x => x.IsSuperAdminUpload).HasColumnName("is_super_admin_upload").IsRequired().HasDefaultValue(false);
        // HU #13172 (Feature #13118) — formato y versión de plantilla con que se emitió el contrato de mandato.
        builder.Property(x => x.MandateFormatCode).HasColumnName("mandate_format_code").HasMaxLength(30);
        builder.Property(x => x.MandateFormatVersion).HasColumnName("mandate_format_version");
        // Bug #14559 (ADR-0085) — veredicto OCR declarado por el cliente (informativo, nunca compuerta).
        builder.Property(x => x.OcrStatus).HasColumnName("ocr_status").HasMaxLength(20);
        builder.Property(x => x.OcrReason).HasColumnName("ocr_reason").HasMaxLength(30);

        builder.HasIndex(x => new { x.TenantId, x.ProcedureInstanceId })
            .HasDatabaseName("ix_procedure_instance_attachments_tenant_id_instance");

        builder.HasOne(x => x.ProcedureInstance)
            .WithMany(x => x.Attachments)
            .HasForeignKey(x => x.ProcedureInstanceId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_procedure_instance_attachments_procedure_instances");
    }
}

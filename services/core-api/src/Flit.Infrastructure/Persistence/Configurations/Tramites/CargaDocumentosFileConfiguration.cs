using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>HU #14997 — mapea <c>tramites.carga_documentos_files</c> (DDL 217; excluida de migraciones EF).</summary>
internal sealed class CargaDocumentosFileConfiguration : IEntityTypeConfiguration<CargaDocumentosFile>
{
    public void Configure(EntityTypeBuilder<CargaDocumentosFile> builder)
    {
        builder.ToTable("carga_documentos_files", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id).HasName("pk_carga_documentos_files");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(x => x.ParentFileId).HasColumnName("parent_file_id");
        builder.Property(x => x.TargetInstanceId).HasColumnName("target_instance_id");
        builder.Property(x => x.OriginalName).HasColumnName("original_name").HasColumnType("text").IsRequired();
        builder.Property(x => x.FolderCode).HasColumnName("folder_code").HasColumnType("text");
        builder.Property(x => x.Mimetype).HasColumnName("mimetype").HasColumnType("text").IsRequired();
        builder.Property(x => x.SizeBytes).HasColumnName("size_bytes");
        builder.Property(x => x.Sha256).HasColumnName("sha256").HasColumnType("text").IsRequired();
        builder.Property(x => x.StoragePath).HasColumnName("storage_path").HasColumnType("text");
        builder.Property(x => x.IsZip).HasColumnName("is_zip");
        builder.Property(x => x.AnalysisStatus).HasColumnName("analysis_status").HasColumnType("text").IsRequired();
        builder.Property(x => x.Attempts).HasColumnName("attempts");
        builder.Property(x => x.LeaseUntil).HasColumnName("lease_until");
        builder.Property(x => x.ProposedDocTipo).HasColumnName("proposed_doc_tipo").HasColumnType("text");
        builder.Property(x => x.DocTipoSource).HasColumnName("doc_tipo_source").HasColumnType("text");
        builder.Property(x => x.AssignSource).HasColumnName("assign_source").HasColumnType("text");
        builder.Property(x => x.OcrState).HasColumnName("ocr_state").HasColumnType("text").IsRequired();
        builder.Property(x => x.OcrOk).HasColumnName("ocr_ok");
        builder.Property(x => x.OcrData).HasColumnName("ocr_data").HasColumnType("jsonb");
        builder.Property(x => x.OcrMessage).HasColumnName("ocr_message").HasColumnType("text");
        builder.Property(x => x.ErrorCode).HasColumnName("error_code").HasColumnType("text");
        builder.Property(x => x.DecisionInclude).HasColumnName("decision_include");
        builder.Property(x => x.DecisionDocTipo).HasColumnName("decision_doc_tipo").HasColumnType("text");
        builder.Property(x => x.DecisionInstanceId).HasColumnName("decision_instance_id");
        builder.Property(x => x.DecisionReplace).HasColumnName("decision_replace");
        builder.Property(x => x.ConfirmStatus).HasColumnName("confirm_status").HasColumnType("text").IsRequired();
        builder.Property(x => x.ConfirmReasonCode).HasColumnName("confirm_reason_code").HasColumnType("text");
        builder.Property(x => x.AttachmentId).HasColumnName("attachment_id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        // Lo incrementa tr_carga_documentos_files_row_version.
        builder.Property(x => x.RowVersion).HasColumnName("row_version").ValueGeneratedOnAddOrUpdate();

        builder.HasOne<CargaDocumentosBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Cascade);
    }
}

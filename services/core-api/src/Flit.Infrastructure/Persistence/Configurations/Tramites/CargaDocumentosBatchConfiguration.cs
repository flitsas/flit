using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>
/// HU #14997 (Épica #14676) — mapea <c>tramites.carga_documentos_batches</c>. El DDL (217: CHECK, FK, índices, RLS, triggers) lo
/// crea la migración <c>Epica14676_CargaDocumentosLotes</c> por SQL con atributos inline; aquí solo se mapea y la tabla queda
/// <b>excluida de las migraciones</b> (mismo criterio que <c>carga_documentos_ocr_settings</c>), así el snapshot no cambia.
/// </summary>
internal sealed class CargaDocumentosBatchConfiguration : IEntityTypeConfiguration<CargaDocumentosBatch>
{
    public void Configure(EntityTypeBuilder<CargaDocumentosBatch> builder)
    {
        builder.ToTable("carga_documentos_batches", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id).HasName("pk_carga_documentos_batches");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.RequestedByUserId).HasColumnName("requested_by_user_id");
        builder.Property(x => x.RequestedRoleCode).HasColumnName("requested_role_code").HasColumnType("text");
        builder.Property(x => x.Channel).HasColumnName("channel").HasColumnType("text").IsRequired();
        builder.Property(x => x.PrincipalType).HasColumnName("principal_type").HasColumnType("text").IsRequired();
        builder.Property(x => x.PrincipalKey).HasColumnName("principal_key").IsRequired();
        builder.Property(x => x.ConfirmationMode).HasColumnName("confirmation_mode").HasColumnType("text").IsRequired();
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("text");
        builder.Property(x => x.RequestHash).HasColumnName("request_hash").HasColumnType("text");
        builder.Property(x => x.ResultNotifiedAt).HasColumnName("result_notified_at");
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("text").IsRequired().HasDefaultValue(CargaDocumentosTipoLote.Documentos);
        builder.Property(x => x.Origin).HasColumnName("origin").HasColumnType("text").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired();
        builder.Property(x => x.OcrApplied).HasColumnName("ocr_applied");
        builder.Property(x => x.TotalTramites).HasColumnName("total_tramites");
        builder.Property(x => x.FilesCount).HasColumnName("files_count");
        builder.Property(x => x.AnalyzedCount).HasColumnName("analyzed_count");
        builder.Property(x => x.ErrorCount).HasColumnName("error_count");
        builder.Property(x => x.ConfirmedCount).HasColumnName("confirmed_count");
        builder.Property(x => x.DekWrapped).HasColumnName("dek_wrapped").HasColumnType("bytea");
        builder.Property(x => x.LastActivityAt).HasColumnName("last_activity_at");
        builder.Property(x => x.LastClaimedAt).HasColumnName("last_claimed_at");
        builder.Property(x => x.StartedAt).HasColumnName("started_at");
        builder.Property(x => x.ReadyAt).HasColumnName("ready_at");
        builder.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at");
        builder.Property(x => x.FinishedAt).HasColumnName("finished_at");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        builder.Property(x => x.PurgedAt).HasColumnName("purged_at");
        builder.Property(x => x.ErrorCode).HasColumnName("error_code").HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");

        // Lo incrementa el trigger tr_carga_documentos_batches_row_version; EF no lo escribe.
        builder.Property(x => x.RowVersion).HasColumnName("row_version").ValueGeneratedOnAddOrUpdate();

        builder.HasMany(x => x.Tramites).WithOne().HasForeignKey(t => t.BatchId).OnDelete(DeleteBehavior.Cascade);
    }
}

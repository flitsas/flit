using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>HU #14997 — mapea <c>tramites.carga_documentos_audit</c> (append-only; DDL 217; excluida de migraciones EF).</summary>
internal sealed class CargaDocumentosAuditConfiguration : IEntityTypeConfiguration<CargaDocumentosAudit>
{
    public void Configure(EntityTypeBuilder<CargaDocumentosAudit> builder)
    {
        builder.ToTable("carga_documentos_audit", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id).HasName("pk_carga_documentos_audit");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(x => x.Event).HasColumnName("event").HasColumnType("text").IsRequired();
        builder.Property(x => x.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(x => x.Detail).HasColumnName("detail").HasColumnType("jsonb");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");

        // La FK del DDL es RESTRICT (la traza sobrevive al lote); declararla deja a EF insertar primero el lote.
        builder.HasOne<CargaDocumentosBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
    }
}

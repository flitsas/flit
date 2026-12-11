using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>HU #14997 — mapea <c>tramites.carga_documentos_batch_tramites</c> (DDL 217; excluida de migraciones EF).</summary>
internal sealed class CargaDocumentosBatchTramiteConfiguration : IEntityTypeConfiguration<CargaDocumentosBatchTramite>
{
    public void Configure(EntityTypeBuilder<CargaDocumentosBatchTramite> builder)
    {
        builder.ToTable("carga_documentos_batch_tramites", SchemaNames.Tramites, t => t.ExcludeFromMigrations());

        builder.HasKey(x => x.Id).HasName("pk_carga_documentos_batch_tramites");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(x => x.ProcedureInstanceId).HasColumnName("procedure_instance_id").IsRequired();
        builder.Property(x => x.TramiteCode).HasColumnName("tramite_code").HasColumnType("text").IsRequired();
        builder.Property(x => x.Plate).HasColumnName("plate").HasColumnType("text");
        builder.Property(x => x.ProcedureId).HasColumnName("procedure_id").HasColumnType("text").IsRequired();
        builder.Property(x => x.Vin).HasColumnName("vin").HasColumnType("text");
        builder.Property(x => x.RequestedReference).HasColumnName("requested_reference").HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
    }
}

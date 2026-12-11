using Flit.Infrastructure.Persistence.Schemas;
using Flit.Tramites.Domain.Entities.EnvioOtMasivo;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>
/// HU #14910 — <c>tramites.envio_ot_masivo_lotes</c>. CHECK, FK, RLS y triggers viven en SQL
/// (210-HU14910-envio-ot-masivo.sql); aquí se declaran los índices para que el snapshot los refleje.
/// </summary>
internal sealed class EnvioOtMasivoLoteConfiguration : IEntityTypeConfiguration<EnvioOtMasivoLote>
{
    public void Configure(EntityTypeBuilder<EnvioOtMasivoLote> builder)
    {
        builder.ToTable("envio_ot_masivo_lotes", SchemaNames.Tramites, t =>
        {
            t.HasTrigger("tr_envio_ot_masivo_lotes_row_version");
            t.HasTrigger("tr_envio_ot_masivo_lotes_audit");
        });

        builder.HasKey(x => x.Id).HasName("pk_envio_ot_masivo_lotes");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        // NULL si y solo si origen = 'superadmin' (ck_envio_ot_masivo_lotes_tenant_origen).
        builder.Property(x => x.TenantId).HasColumnName("tenant_id");
        builder.Property(x => x.Origen).HasColumnName("origen").HasColumnType("text")
            .HasDefaultValue(EnvioOtMasivoOrigen.Tramites).IsRequired();
        builder.Property(x => x.ScopeTenantId).HasColumnName("scope_tenant_id");
        builder.Property(x => x.Clave).HasColumnName("clave").HasColumnType("text").IsRequired();
        builder.Property(x => x.Destino).HasColumnName("destino").HasColumnType("text").IsRequired();
        builder.Property(x => x.Estado).HasColumnName("estado").HasColumnType("text")
            .HasDefaultValue(EnvioOtMasivoEstado.EnCola).IsRequired();
        builder.Property(x => x.Total).HasColumnName("total").IsRequired();
        builder.Property(x => x.Listos).HasColumnName("listos").IsRequired();
        builder.Property(x => x.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.StartedAt).HasColumnName("started_at");
        builder.Property(x => x.FinishedAt).HasColumnName("finished_at");
        builder.Property(x => x.LastProgressAt).HasColumnName("last_progress_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();

        builder.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.LoteId)
            .HasConstraintName("fk_envio_ot_masivo_items_lotes").OnDelete(DeleteBehavior.Cascade);

        // Idempotencia: la clave (LT-NNNN) es GLOBAL y no se reutiliza.
        builder.HasIndex(x => x.Clave).IsUnique().HasDatabaseName("uq_envio_ot_masivo_lotes_clave");
        builder.HasIndex(x => x.TenantId).HasDatabaseName("ix_envio_ot_masivo_lotes_tenant").HasFilter("tenant_id IS NOT NULL");
        builder.HasIndex(x => x.ScopeTenantId).HasDatabaseName("ix_envio_ot_masivo_lotes_scope_tenant").HasFilter("scope_tenant_id IS NOT NULL");
        builder.HasIndex(x => x.CreatedBy).HasDatabaseName("ix_envio_ot_masivo_lotes_created_by");
        // Cola del worker.
        builder.HasIndex(x => new { x.LastProgressAt, x.CreatedAt }).HasDatabaseName("ix_envio_ot_masivo_lotes_cola")
            .HasFilter("estado IN ('en_cola', 'en_proceso')");
    }
}

internal sealed class EnvioOtMasivoItemConfiguration : IEntityTypeConfiguration<EnvioOtMasivoItem>
{
    public void Configure(EntityTypeBuilder<EnvioOtMasivoItem> builder)
    {
        builder.ToTable("envio_ot_masivo_items", SchemaNames.Tramites, t =>
            t.HasTrigger("tr_envio_ot_masivo_items_row_version"));

        builder.HasKey(x => x.Id).HasName("pk_envio_ot_masivo_items");
        builder.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.LoteId).HasColumnName("lote_id").IsRequired();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id");
        builder.Property(x => x.Linea).HasColumnName("linea").IsRequired();
        builder.Property(x => x.ProcedureInstanceId).HasColumnName("procedure_instance_id").IsRequired();
        builder.Property(x => x.Radicado).HasColumnName("radicado").HasColumnType("text").IsRequired();
        builder.Property(x => x.Resultado).HasColumnName("resultado").HasColumnType("text")
            .HasDefaultValue(EnvioOtMasivoResultado.Pendiente).IsRequired();
        builder.Property(x => x.Codigo).HasColumnName("codigo").HasColumnType("text");
        builder.Property(x => x.Detalle).HasColumnName("detalle").HasColumnType("text");
        builder.Property(x => x.ProcesadoEn).HasColumnName("procesado_en");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(x => x.RowVersion).HasColumnName("row_version").HasDefaultValue(0L).IsConcurrencyToken();

        builder.HasIndex(x => new { x.LoteId, x.Linea }).IsUnique().HasDatabaseName("uq_envio_ot_masivo_items_lote_linea");
        builder.HasIndex(x => new { x.LoteId, x.Resultado }).HasDatabaseName("ix_envio_ot_masivo_items_lote_resultado");
        builder.HasIndex(x => x.TenantId).HasDatabaseName("ix_envio_ot_masivo_items_tenant").HasFilter("tenant_id IS NOT NULL");
        builder.HasIndex(x => x.ProcedureInstanceId).HasDatabaseName("ix_envio_ot_masivo_items_procedure_instance");
    }
}

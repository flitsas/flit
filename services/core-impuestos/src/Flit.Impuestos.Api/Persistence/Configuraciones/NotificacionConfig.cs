using Flit.Impuestos.Api.Modulos.Comun;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>Aviso en pantalla de la compañía (p. ej. «lote terminado», DA-6b) con los usuarios que ya lo leyeron.</summary>
public sealed class Notificacion : IEntidadDeEmpresa
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    /// <summary>Lote del aviso; null en los avisos sin lote (recibos por vencer, G5, M8).</summary>
    public Guid? LiquidacionId { get; set; }

    /// <summary>Texto del aviso sin PII (G5: «12 placas con recibo por vencer · $14,2 M»).</summary>
    public string? Texto { get; set; }

    /// <summary>Referencia del aviso en JSON (G5: ventana, departamentos y conteos; sin placas ni PII).</summary>
    public string? Referencia { get; set; }

    public string Tipo { get; set; } = string.Empty;

    public DateTimeOffset CreadaEn { get; set; }

    public Guid[] LeidaPor { get; set; } = [];
}

/// <summary><c>impuestos.notificaciones</c> (plan §4.1).</summary>
internal sealed class NotificacionConfig : IEntityTypeConfiguration<Notificacion>
{
    public void Configure(EntityTypeBuilder<Notificacion> builder)
    {
        builder.ToTable("notificaciones", t => t.HasComment("Avisos en pantalla de la compañía (DA-6b). Sin PII."));
        builder.HasKey(x => x.Id).HasName("pk_notificaciones");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Tipo).HasMaxLength(32);
        builder.Property(x => x.Texto).HasMaxLength(200).HasComment("@pii:none Texto del aviso.");
        builder.Property(x => x.Referencia).HasColumnType("jsonb").HasComment("@pii:none Referencia del aviso (sin placas ni PII).");
        builder.Property(x => x.LeidaPor).HasColumnType("uuid[]").HasDefaultValueSql("'{}'").ValueGeneratedNever()
            .HasComment("@pii:low Seudónimos (ids de usuario de la plataforma) de quienes leyeron el aviso.");
        builder.HasOne<Liquidacion>().WithMany().HasForeignKey(x => x.LiquidacionId)
            .HasConstraintName("fk_notificaciones_liquidaciones").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.LiquidacionId).HasDatabaseName("ix_notificaciones_liquidacion");
        builder.HasIndex(x => new { x.TenantId, x.CreadaEn }).HasDatabaseName("ix_notificaciones_tenant_creada");
    }
}

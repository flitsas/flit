using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>
/// Catálogo de tarifas y beneficios de una vigencia para el simulador (HU #14959 G1, M9): global (lo administra solo el Super Admin),
/// sin tramos de descuento (D3=c). Guardar lo deja sin validar; el área tributaria lo valida antes de habilitar la proyección.
/// </summary>
public sealed class CatalogoTarifas
{
    public int Anio { get; set; }

    public decimal IpcOptimista { get; set; }

    public decimal IpcBase { get; set; }

    public decimal IpcConservador { get; set; }

    /// <summary>Depreciación anual del avalúo (fracción, p. ej. 0.08).</summary>
    public decimal Depreciacion { get; set; }

    public bool Validado { get; set; }

    public string? ValidadoPor { get; set; }

    public DateTimeOffset? ValidadoEn { get; set; }

    public string ActualizadoPor { get; set; } = string.Empty;

    public DateTimeOffset ActualizadoEn { get; set; }
}

/// <summary>Rango de avalúo con su tarifa por mil (G1).</summary>
public sealed class TarifaVigencia
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public int Anio { get; set; }

    public decimal AvaluoDesde { get; set; }

    public decimal? AvaluoHasta { get; set; }

    public decimal TarifaMilaje { get; set; }

    public string Fuente { get; set; } = string.Empty;
}

/// <summary>Beneficio de la vigencia (p. ej. vehículo eléctrico) con su porcentaje y fuente (G1).</summary>
public sealed class BeneficioVigencia
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public int Anio { get; set; }

    public string Codigo { get; set; } = string.Empty;

    public string Descripcion { get; set; } = string.Empty;

    public decimal Porcentaje { get; set; }

    public string Fuente { get; set; } = string.Empty;
}

internal sealed class CatalogoTarifasConfig : IEntityTypeConfiguration<CatalogoTarifas>
{
    public void Configure(EntityTypeBuilder<CatalogoTarifas> builder)
    {
        builder.ToTable("catalogos_tarifas", t => t.HasComment("Catálogo de tarifas del simulador por vigencia (G1). Global, solo Super Admin. Sin tramos de descuento."));
        builder.HasKey(x => x.Anio).HasName("pk_catalogos_tarifas");
        builder.Property(x => x.Anio).ValueGeneratedNever();
        foreach (var p in new[] { "IpcOptimista", "IpcBase", "IpcConservador", "Depreciacion" })
            builder.Property(p).HasPrecision(9, 6);
        builder.Property(x => x.ValidadoPor).HasMaxLength(200).HasComment(ComentariosPii.NombreUsuarioInterno);
        builder.Property(x => x.ActualizadoPor).HasMaxLength(200).HasComment(ComentariosPii.NombreUsuarioInterno);
    }
}

internal sealed class TarifaVigenciaConfig : IEntityTypeConfiguration<TarifaVigencia>
{
    public void Configure(EntityTypeBuilder<TarifaVigencia> builder)
    {
        builder.ToTable("tarifas_vigencia", t =>
        {
            t.HasComment("Tarifas por rango de avalúo de cada vigencia (G1). Sin tramos de descuento.");
            t.HasCheckConstraint("ck_tarifas_rango", "avaluo_desde >= 0 AND (avaluo_hasta IS NULL OR avaluo_hasta > avaluo_desde)");
            t.HasCheckConstraint("ck_tarifas_milaje", "tarifa_milaje >= 0");
            t.HasCheckConstraint("ck_tarifas_fuente", "length(btrim(fuente)) > 0");
        });
        builder.HasKey(x => x.Id).HasName("pk_tarifas_vigencia");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.AvaluoDesde).HasPrecision(18, 2);
        builder.Property(x => x.AvaluoHasta).HasPrecision(18, 2);
        builder.Property(x => x.TarifaMilaje).HasPrecision(9, 4);
        builder.Property(x => x.Fuente).HasMaxLength(200);
        builder.HasOne<CatalogoTarifas>().WithMany().HasForeignKey(x => x.Anio).HasConstraintName("fk_tarifas_vigencia_catalogo").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.Anio, x.AvaluoDesde }).IsUnique().HasDatabaseName("ux_tarifas_vigencia_desde");
    }
}

internal sealed class BeneficioVigenciaConfig : IEntityTypeConfiguration<BeneficioVigencia>
{
    public void Configure(EntityTypeBuilder<BeneficioVigencia> builder)
    {
        builder.ToTable("beneficios_vigencia", t =>
        {
            t.HasComment("Beneficios tributarios de cada vigencia para el simulador (G1).");
            t.HasCheckConstraint("ck_beneficios_porcentaje", "porcentaje BETWEEN 0 AND 100");
            t.HasCheckConstraint("ck_beneficios_fuente", "length(btrim(fuente)) > 0");
        });
        builder.HasKey(x => x.Id).HasName("pk_beneficios_vigencia");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Codigo).HasMaxLength(40);
        builder.Property(x => x.Descripcion).HasMaxLength(200);
        builder.Property(x => x.Porcentaje).HasPrecision(5, 2);
        builder.Property(x => x.Fuente).HasMaxLength(200);
        builder.HasOne<CatalogoTarifas>().WithMany().HasForeignKey(x => x.Anio).HasConstraintName("fk_beneficios_vigencia_catalogo").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.Anio, x.Codigo }).IsUnique().HasDatabaseName("ux_beneficios_vigencia_codigo");
    }
}

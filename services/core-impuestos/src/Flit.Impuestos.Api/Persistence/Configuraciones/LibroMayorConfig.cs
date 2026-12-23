using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Domain.Libro;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>
/// Obligación del libro mayor tributario (HU #14959 E1, M7; plan D.2): una por compañía, placa y vigencia, con la foto inicial
/// congelada, la última observación con deuda (null = sin dato del portal, nunca 0) y el cierre con su regla y la fuente del valor
/// pagado (D1). La situación temporal no se guarda: se calcula con <see cref="SituacionesObligacion"/>.
/// </summary>
public sealed class ObligacionFiscal : IEntidadDeEmpresa
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    public Guid PlacaCompaniaId { get; set; }

    public int Vigencia { get; set; }

    public string? DepartamentoCodigo { get; set; }

    public string Estado { get; set; } = EstadosObligacion.Abierta;

    /// <summary><c>statusReason.code</c> de un <c>sin_obligacion</c>.</summary>
    public string? EstadoMotivo { get; set; }

    public Guid PrimerIntentoId { get; set; }

    public DateTimeOffset PrimeraObservacion { get; set; }

    public decimal? ImpuestoInicial { get; set; }

    /// <summary>Impuesto pleno (<c>tax</c>) de la última observación que lo trae (G-1): cascada y KPI del reporte gerencial.</summary>
    public decimal? ImpuestoPleno { get; set; }

    public decimal? DescuentoInicial { get; set; }

    /// <summary><c>totalToPay</c> de la primera observación (ya incluye <c>otherCharges</c>).</summary>
    public decimal? TotalInicial { get; set; }

    public decimal? Avaluo { get; set; }

    public Guid UltimoIntentoDeudaId { get; set; }

    public DateTimeOffset UltimaObservacionDeuda { get; set; }

    public decimal? TotalUltimo { get; set; }

    public decimal? DescuentoUltimo { get; set; }

    public decimal? SancionUltima { get; set; }

    public decimal? InteresesUltimos { get; set; }

    /// <summary><c>dueDate</c> de la última observación con deuda (fecha límite del recibo).</summary>
    public DateOnly? VencimientoRecibo { get; set; }

    public Guid? CierreIntentoId { get; set; }

    public DateTimeOffset? CierreDetectadoEn { get; set; }

    public string? CierreRegla { get; set; }

    public decimal? ValorPagado { get; set; }

    public DateOnly? FechaPago { get; set; }

    public string? PagoFuente { get; set; }

    /// <summary>Rastro de reaparición: la última vez que una vigencia cerrada volvió a ABIERTA.</summary>
    public DateTimeOffset? ReabiertaEn { get; set; }

    public int ReabiertaVeces { get; set; }

    /// <summary>
    /// La última observación de la vigencia trae procesos fiscales (<c>fiscalProcesses</c> no vacío, CONTRATO §4.2.1). Una placa con
    /// alguna obligación ABIERTA o NO_LIQUIDABLE así es «Cobro coactivo» en el listado de flota.
    /// </summary>
    public bool ConProcesoFiscal { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }
}

/// <summary>
/// Pago de una obligación (D1): origen PORTAL, MANUAL, IMPORTACION o ANULACION. Solo se agregan filas; una anulación es otra fila
/// con <see cref="AnulaId"/> y la foto del estado previo al pago anulado para restaurarlo.
/// </summary>
public sealed class PagoObligacion : IEntidadDeEmpresa
{
    public const string OrigenAnulacion = "ANULACION";

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    public Guid ObligacionId { get; set; }

    public DateOnly FechaPago { get; set; }

    public decimal Monto { get; set; }

    public string? Referencia { get; set; }

    public string Origen { get; set; } = FuentesPago.Manual;

    public Guid? AnulaId { get; set; }

    public string? RegistradoPor { get; set; }

    public DateTimeOffset RegistradoEn { get; set; }

    // Foto de la obligación antes de este pago (para que la anulación la restaure).
    public string? EstadoAnterior { get; set; }

    public string? ReglaAnterior { get; set; }

    public decimal? ValorAnterior { get; set; }

    public DateOnly? FechaAnterior { get; set; }

    public string? FuenteAnterior { get; set; }
}

/// <summary>Presupuesto anual de impuestos por compañía (D2): lo edita el admin con <c>impuestos.gerencial.presupuesto.editar</c>.</summary>
public sealed class PresupuestoAnual : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public int Anio { get; set; }

    public decimal Monto { get; set; }

    public string ActualizadoPor { get; set; } = string.Empty;

    public DateTimeOffset ActualizadoEn { get; set; }
}

internal sealed class ObligacionFiscalConfig : IEntityTypeConfiguration<ObligacionFiscal>
{
    public void Configure(EntityTypeBuilder<ObligacionFiscal> builder)
    {
        builder.ToTable("obligaciones_fiscales", t =>
        {
            t.HasComment("Libro mayor tributario: una obligación por compañía, placa y vigencia (HU #14959 D.2). Sin PII.");
            t.HasCheckConstraint("ck_oblig_estado", $"estado IN ({Lista(EstadosObligacion.Todos)})");
            t.HasCheckConstraint("ck_oblig_regla", $"cierre_regla IS NULL OR cierre_regla IN ({Lista(ReglasCierre.Todas)})");
            t.HasCheckConstraint("ck_oblig_fuente", $"pago_fuente IS NULL OR pago_fuente IN ({Lista(FuentesPago.Todas)})");
        });
        builder.HasKey(x => x.Id).HasName("pk_obligaciones_fiscales");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.DepartamentoCodigo).HasMaxLength(2);
        builder.Property(x => x.Estado).HasMaxLength(16);
        builder.Property(x => x.EstadoMotivo).HasMaxLength(32);
        builder.Property(x => x.CierreRegla).HasMaxLength(24);
        builder.Property(x => x.PagoFuente).HasMaxLength(12);
        foreach (var monto in new[] { "ImpuestoInicial", "ImpuestoPleno", "DescuentoInicial", "TotalInicial", "Avaluo", "TotalUltimo", "DescuentoUltimo", "SancionUltima", "InteresesUltimos", "ValorPagado" })
            builder.Property(monto).HasPrecision(18, 2);
        builder.Property(x => x.ReabiertaVeces).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.ConProcesoFiscal).HasDefaultValue(false).ValueGeneratedNever()
            .HasComment("@pii:none La última observación de la vigencia trae procesos fiscales (fiscalProcesses no vacío).");
        builder.HasOne<PlacaCompania>().WithMany().HasForeignKey(x => x.PlacaCompaniaId)
            .HasConstraintName("fk_obligaciones_fiscales_placa").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.PlacaCompaniaId, x.Vigencia }).IsUnique().HasDatabaseName("ux_obligacion");
        builder.HasIndex(x => new { x.TenantId, x.Estado, x.Vigencia }).HasDatabaseName("ix_oblig_tenant_estado");
        builder.HasIndex(x => new { x.TenantId, x.DepartamentoCodigo, x.Vigencia }).HasDatabaseName("ix_oblig_tenant_depto");
        builder.HasIndex(x => new { x.TenantId, x.VencimientoRecibo }).HasFilter("estado = 'ABIERTA'").HasDatabaseName("ix_oblig_tenant_vencimiento");
    }

    internal static string Lista(IEnumerable<string> valores) => string.Join(", ", valores.Select(v => $"'{v}'"));
}

internal sealed class PagoObligacionConfig : IEntityTypeConfiguration<PagoObligacion>
{
    public void Configure(EntityTypeBuilder<PagoObligacion> builder)
    {
        builder.ToTable("pagos_obligacion", t =>
        {
            t.HasComment("Pagos de obligaciones (D1). Solo se agregan filas; una anulación es otra fila.");
            t.HasCheckConstraint("ck_pagos_monto", "monto >= 0");
            t.HasCheckConstraint("ck_pagos_origen", "origen IN ('PORTAL', 'MANUAL', 'IMPORTACION', 'ANULACION')");
        });
        builder.HasKey(x => x.Id).HasName("pk_pagos_obligacion");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Monto).HasPrecision(18, 2);
        builder.Property(x => x.Referencia).HasMaxLength(80).HasComment("@pii:none Referencia del pago (PSE o ERP).");
        builder.Property(x => x.Origen).HasMaxLength(12);
        builder.Property(x => x.RegistradoPor).HasMaxLength(200).HasComment(ComentariosPii.NombreUsuarioInterno);
        builder.Property(x => x.EstadoAnterior).HasMaxLength(16);
        builder.Property(x => x.ReglaAnterior).HasMaxLength(24);
        builder.Property(x => x.ValorAnterior).HasPrecision(18, 2);
        builder.Property(x => x.FuenteAnterior).HasMaxLength(12);
        builder.HasOne<ObligacionFiscal>().WithMany().HasForeignKey(x => x.ObligacionId)
            .HasConstraintName("fk_pagos_obligacion_obligacion").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.ObligacionId).HasDatabaseName("ix_pagos_obligacion_obligacion");
        builder.HasIndex(x => new { x.TenantId, x.ObligacionId }).HasDatabaseName("ix_pagos_obligacion_tenant_obligacion");
        // Una anulación apunta a un pago existente y un pago se anula una sola vez. La tabla es append-only (trigger
        // trg_pagos_obligacion_append_only, migración AjustesValidacionEsquema): anular es agregar otra fila.
        builder.HasOne<PagoObligacion>().WithMany().HasForeignKey(x => x.AnulaId)
            .HasConstraintName("fk_pagos_obligacion_anula").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.AnulaId).IsUnique().HasFilter("anula_id IS NOT NULL").HasDatabaseName("uq_pagos_obligacion_anula");
    }
}

internal sealed class PresupuestoAnualConfig : IEntityTypeConfiguration<PresupuestoAnual>
{
    public void Configure(EntityTypeBuilder<PresupuestoAnual> builder)
    {
        builder.ToTable("presupuestos_anuales", t =>
        {
            t.HasComment("Presupuesto anual de impuestos por compañía (D2).");
            t.HasCheckConstraint("ck_presupuesto_monto", "monto > 0");
        });
        builder.HasKey(x => new { x.TenantId, x.Anio }).HasName("pk_presupuestos_anuales");
        builder.Property(x => x.Monto).HasPrecision(18, 2);
        builder.Property(x => x.ActualizadoPor).HasMaxLength(200).HasComment(ComentariosPii.NombreUsuarioInterno);
    }
}

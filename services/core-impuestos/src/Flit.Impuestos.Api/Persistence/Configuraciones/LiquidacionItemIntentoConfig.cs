using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>
/// Una ejecución de un ítem (HU #14959, plan C.0; antes R3 solo guardaba el intento cerrado). Se crea <b>al abrir</b> el intento
/// (<see cref="Abrir"/>: alta del ítem o relanzamiento), con <see cref="Abierto"/> = true mientras sea el intento en curso del ítem.
/// El resultado del proveedor se escribe en el ítem y también aquí (<c>AplicadorResultado</c>); al relanzar, el intento se cierra
/// con la foto final del ítem (<see cref="Cerrar"/>) y desde ahí es inmutable: un trigger de la base rechaza cualquier UPDATE de un
/// intento cerrado y cualquier UPDATE o DELETE de sus vigencias. Mientras está abierto, los datos vivos (estado, error, orígenes)
/// se leen del ítem. <see cref="ResultadoCifrado"/> y <see cref="PropietarioCifrado"/> son PII cifrada (Ley 1581): nunca viajan a la
/// UI; el documento solo se descifra en el servidor para comparar dos ejecuciones (señal «cambio de propietario», B11).
/// </summary>
/// <example>
/// <code>
/// db.Add(LiquidacionItemIntento.Abrir(item, Disparo.Carga, ahora, "Operador")); // numero = item.NumeroIntento, abierto
/// intentoAbierto.Cerrar(item, ahora, "operador@empresa.test");                  // foto final, abierto = false
/// </code>
/// </example>
public sealed class LiquidacionItemIntento : IEntidadDeEmpresa
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid ItemId { get; set; }

    public Guid TenantId { get; set; }

    /// <summary>Número del intento (1..n), igual al <c>numero_intento</c> del ítem mientras está abierto.</summary>
    public int Numero { get; set; }

    public EstadoItem Estado { get; set; }

    public string? ErrorCodigo { get; set; }

    public ClaseError? ErrorClase { get; set; }

    public string? ErrorMensaje { get; set; }

    /// <summary><c>result.error.httpStatus</c> de esta ejecución. Null si no nació de un status HTTP.</summary>
    public int? ErrorHttpStatus { get; set; }

    /// <summary>Texto del portal o detalle técnico redactado de esta ejecución.</summary>
    public string? ErrorDetalle { get; set; }

    public string? CampoFaltante { get; set; }

    /// <summary>Total a pagar del intento; null no es 0 (F2-CF14).</summary>
    public decimal? TotalAPagar { get; set; }

    /// <summary>Cuándo se registró la fila (apertura; al cerrar, el momento del relanzamiento).</summary>
    public DateTimeOffset RegistradoEn { get; set; }

    /// <summary>Nombre de quien relanzó, tal como venía en su token.</summary>
    public string? RelanzadoPor { get; set; }

    public Disparo Disparo { get; set; } = Disparo.Carga;

    public DateTimeOffset IniciadoEn { get; set; }

    public DateTimeOffset? TerminadoEn { get; set; }

    /// <summary>True solo para el intento en curso del ítem (índice único parcial por ítem).</summary>
    public bool Abierto { get; set; }

    public CapaFallo? CapaFallo { get; set; }

    /// <summary><c>con_deuda</c>, <c>paz_y_salvo</c>, <c>sin_obligacion</c> o <c>error</c> (<c>result.status</c>).</summary>
    public string? ResultadoStatus { get; set; }

    /// <summary><c>statusReason.code</c> con <c>sin_obligacion</c>.</summary>
    public string? StatusMotivo { get; set; }

    public bool Parcial { get; set; }

    /// <summary>jsonb <c>[{code, field, period}]</c> de <c>result.warnings</c>, sin el <c>message</c> del portal.</summary>
    public string Warnings { get; set; } = "[]";

    public string? ConsultaApiId { get; set; }

    /// <summary><c>consulta.attempt</c> aplicado (manda el mayor).</summary>
    public int? AttemptApi { get; set; }

    public Guid? ConsultaRuntId { get; set; }

    public byte[]? ResultadoCifrado { get; set; }

    /// <summary>Número de documento del propietario con que se liquidó, cifrado como en el ítem.</summary>
    public byte[]? PropietarioCifrado { get; set; }

    public string? OrigenDireccion { get; set; }

    public string? OrigenCorreo { get; set; }

    public string? OrigenTelefono { get; set; }

    /// <summary>
    /// Contacto de liquidación aplicado (D3). Sin FK a propósito: borrar un contacto no puede tocar un intento cerrado (inmutable);
    /// <see cref="ContactoNombre"/> conserva el nombre con que se aplicó.
    /// </summary>
    public Guid? ContactoId { get; set; }

    public string? ContactoNombre { get; set; }

    public int? UltimoPagoVigencia { get; set; }

    public DateOnly? UltimoPagoFecha { get; set; }

    public decimal? UltimoPagoMonto { get; set; }

    /// <summary><c>clearance.fileId</c>: PDF nativo del portal que acredita estar al día.</summary>
    public string? PazYSalvoArchivoId { get; set; }

    /// <summary><c>result.consultedAt</c>: fecha del snapshot del portal.</summary>
    public DateTimeOffset? ConsultadoEn { get; set; }

    /// <summary>Nombre de quien disparó la ejecución.</summary>
    public string? IniciadoPor { get; set; }

    /// <summary>Abre el intento en curso de <paramref name="item"/> (numero = <c>item.NumeroIntento</c>).</summary>
    public static LiquidacionItemIntento Abrir(LiquidacionItem item, Disparo disparo, DateTimeOffset ahora, string? iniciadoPor)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new LiquidacionItemIntento
        {
            ItemId = item.Id,
            TenantId = item.TenantId,
            Numero = item.NumeroIntento,
            Estado = item.Estado,
            ErrorMensaje = item.ErrorMensaje,
            ErrorHttpStatus = item.ErrorHttpStatus,
            ErrorDetalle = item.ErrorDetalle,
            Disparo = disparo,
            IniciadoEn = ahora,
            RegistradoEn = ahora,
            Abierto = true,
            IniciadoPor = iniciadoPor,
        };
    }

    /// <summary>La foto cerrada del intento en curso de <paramref name="item"/> cuando no había fila abierta (ítems anteriores a M2).</summary>
    public static LiquidacionItemIntento De(LiquidacionItem item, DateTimeOffset ahora, string? relanzadoPor, Disparo disparo = Disparo.Carga)
    {
        ArgumentNullException.ThrowIfNull(item);
        var intento = Abrir(item, disparo, item.CreadoEn ?? item.ActualizadoEn, null);
        intento.Cerrar(item, ahora, relanzadoPor);
        return intento;
    }

    /// <summary>Copia la foto final del ítem (estado, error, resultado, propietario, orígenes) y cierra el intento.</summary>
    public void Cerrar(LiquidacionItem item, DateTimeOffset ahora, string? relanzadoPor)
    {
        ArgumentNullException.ThrowIfNull(item);
        Estado = item.Estado;
        ErrorCodigo = item.ErrorCodigo;
        ErrorClase = item.ErrorClase;
        ErrorMensaje = item.ErrorMensaje;
        ErrorHttpStatus = item.ErrorHttpStatus;
        ErrorDetalle = item.ErrorDetalle;
        CampoFaltante = item.CampoFaltante;
        TotalAPagar = item.TotalAPagar;
        CapaFallo = item.CapaFallo;
        ResultadoStatus ??= item.ResultadoStatus;
        Parcial = item.Parcial;
        ConsultaApiId ??= item.ConsultaApiId;
        ConsultaRuntId ??= item.ConsultaRuntId;
        ResultadoCifrado ??= item.ResultadoCifrado;
        CopiarDatosDelItem(item);
        RegistradoEn = ahora;
        TerminadoEn ??= ahora;
        RelanzadoPor = relanzadoPor;
        Abierto = false;
    }

    /// <summary>Propietario y orígenes de contacto con que el ítem consultó (cambian al consultar el RUNT de este intento).</summary>
    public void CopiarDatosDelItem(LiquidacionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        PropietarioCifrado = item.DocumentoNumeroCifrado;
        OrigenDireccion = item.OrigenDireccion;
        OrigenCorreo = item.OrigenCorreo;
        OrigenTelefono = item.OrigenTelefono;
        ContactoId = item.ContactoId;
        ContactoNombre = item.ContactoNombre;
        ConsultaRuntId = item.ConsultaRuntId ?? ConsultaRuntId;
    }
}

/// <summary><c>impuestos.liquidacion_item_intentos</c> (R3): mismas convenciones que <c>liquidacion_items</c> (empresa, snake_case, CHECK de códigos).</summary>
internal sealed class LiquidacionItemIntentoConfig : IEntityTypeConfiguration<LiquidacionItemIntento>
{
    public void Configure(EntityTypeBuilder<LiquidacionItemIntento> builder)
    {
        builder.ToTable("liquidacion_item_intentos", t =>
        {
            t.HasComment("Ejecuciones de cada ítem (C.0): una fila por intento desde que se abre; cerrada, inmutable. PII cifrada.");
            t.HasCheckConstraint("ck_liquidacion_item_intentos_estado", $"estado IN ({CodigosDeEnum.ListaSql<EstadoItem>()})");
            t.HasCheckConstraint("ck_liquidacion_item_intentos_error_clase", $"error_clase IS NULL OR error_clase IN ({CodigosDeEnum.ListaSql<ClaseError>()})");
            t.HasCheckConstraint("ck_liquidacion_item_intentos_numero", "numero >= 1");
            t.HasCheckConstraint("ck_liquidacion_item_intentos_disparo", $"disparo IN ({CodigosDeEnum.ListaSql<Disparo>()})");
        });
        builder.HasKey(x => x.Id).HasName("pk_liquidacion_item_intentos");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasOne<LiquidacionItem>().WithMany().HasForeignKey(x => x.ItemId)
            .HasConstraintName("fk_liquidacion_item_intentos_liquidacion_items").OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.Estado).HasConversion(CodigosDeEnum.Convertidor<EstadoItem>()).HasMaxLength(32);
        builder.Property(x => x.ErrorCodigo).HasMaxLength(48);
        builder.Property(x => x.ErrorClase).HasConversion(CodigosDeEnum.Convertidor<ClaseError>()).HasMaxLength(16);
        builder.Property(x => x.ErrorMensaje).HasMaxLength(500);
        builder.Property(x => x.ErrorHttpStatus);
        builder.Property(x => x.ErrorDetalle).HasMaxLength(500);
        builder.Property(x => x.CampoFaltante).HasMaxLength(64);
        builder.Property(x => x.TotalAPagar).HasPrecision(18, 2).HasComment("NULL no es 0 (F2-CF14).");
        builder.Property(x => x.RelanzadoPor).HasMaxLength(200).HasComment(ComentariosPii.NombreUsuarioInterno);
        // Índice por item_id (lectura del detalle, más reciente primero) que además impide repetir un número de intento.
        builder.HasIndex(x => new { x.ItemId, x.Numero }).IsUnique().HasDatabaseName("ux_liquidacion_item_intentos_item_numero");
        // HU #14959 (C.0): la ejecución completa.
        builder.Property(x => x.Disparo).HasConversion(CodigosDeEnum.Convertidor<Disparo>()).HasMaxLength(16).HasDefaultValue(Disparo.Carga);
        builder.Property(x => x.IniciadoEn).HasDefaultValueSql("now()");
        builder.Property(x => x.Abierto).HasDefaultValue(false).ValueGeneratedNever()
            .HasComment("True solo para el intento en curso. Un intento cerrado es inmutable (trigger trg_intentos_cerrados_inmutables).");
        builder.Property(x => x.CapaFallo)
            .HasConversion(
                v => v.HasValue ? CodigosDeEnum.Codigo(v.Value) : null,
                c => string.IsNullOrEmpty(c) ? null : CodigosDeEnum.Leer<CapaFallo>(c))
            .HasMaxLength(16);
        builder.Property(x => x.ResultadoStatus).HasMaxLength(16);
        builder.Property(x => x.StatusMotivo).HasMaxLength(32);
        builder.Property(x => x.Parcial).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(x => x.Warnings).HasColumnType("jsonb").HasDefaultValueSql("'[]'").ValueGeneratedNever()
            .HasComment("[{code, field, period}] de result.warnings, sin el message del portal.");
        builder.Property(x => x.ConsultaApiId).HasMaxLength(64);
        builder.HasOne<ConsultaRuntGuardada>().WithMany().HasForeignKey(x => x.ConsultaRuntId)
            .HasConstraintName("fk_liquidacion_item_intentos_consultas_runt").OnDelete(DeleteBehavior.SetNull);
        builder.Property(x => x.ResultadoCifrado).HasComment("@pii:high Cuerpo completo del resultado del intento, cifrado (impuestos.resultado.v1).");
        builder.Property(x => x.PropietarioCifrado).HasComment("@pii:high Documento del propietario con que se liquidó, cifrado (impuestos.pii.v1).");
        builder.Property(x => x.OrigenDireccion).HasMaxLength(16);
        builder.Property(x => x.OrigenCorreo).HasMaxLength(16);
        builder.Property(x => x.OrigenTelefono).HasMaxLength(16);
        builder.Property(x => x.ContactoNombre).HasMaxLength(ContactoLiquidacion.LargoNombre);
        builder.Property(x => x.UltimoPagoMonto).HasPrecision(18, 2);
        builder.Property(x => x.PazYSalvoArchivoId).HasMaxLength(64);
        builder.Property(x => x.IniciadoPor).HasMaxLength(200).HasComment(ComentariosPii.NombreUsuarioInterno);
        builder.HasIndex(x => x.ItemId).IsUnique().HasFilter("abierto").HasDatabaseName("ux_intentos_item_abierto");
        builder.HasIndex(x => new { x.TenantId, x.IniciadoEn }).IsDescending(false, true).HasDatabaseName("ix_intentos_tenant_iniciado");
        builder.HasIndex(x => x.ConsultaRuntId).HasFilter("consulta_runt_id IS NOT NULL").HasDatabaseName("ix_intentos_consulta_runt");
    }
}

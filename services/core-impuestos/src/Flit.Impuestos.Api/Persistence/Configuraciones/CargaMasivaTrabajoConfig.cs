using Flit.Impuestos.Api.Modulos.Comun;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>Archivo de carga masiva que un proceso en segundo plano parte en ítems.</summary>
public sealed class CargaMasivaTrabajo : IEntidadDeEmpresa
{
    public const string Pendiente = "PENDIENTE";
    public const string Procesando = "PROCESANDO";
    public const string Lista = "LISTA";
    public const string Error = "ERROR";

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    public Guid LiquidacionId { get; set; }

    public string Estado { get; set; } = Pendiente;

    public string NombreArchivo { get; set; } = string.Empty;

    /// <summary>Solo trabajos anteriores a M1: el archivo va al almacén (<see cref="ReferenciaArchivo"/>) y esta columna queda null.</summary>
    public byte[]? Contenido { get; set; }

    /// <summary>Referencia del archivo en el almacén de archivos (A3); null cuando ya se borró.</summary>
    public string? ReferenciaArchivo { get; set; }

    /// <summary>Número de la última fila del archivo ya guardada como ítem (A2): la reanudación sigue desde la siguiente.</summary>
    public int UltimaFila { get; set; }

    /// <summary>Cuándo lo reclamó el procesador; un PROCESANDO reclamado hace más de 5 min se vuelve a reclamar.</summary>
    public DateTimeOffset? ReclamadaEn { get; set; }

    /// <summary>Veces que se reclamó.</summary>
    public int Intentos { get; set; }

    /// <summary>Código de error (mapa de <c>x-flit-literales.errores</c>); nunca el nombre de una excepción.</summary>
    public string? CodigoError { get; set; }

    /// <summary>Cuándo quedó LISTA o ERROR (el archivo de un ERROR se borra 7 días después).</summary>
    public DateTimeOffset? TerminadaEn { get; set; }

    public int Procesadas { get; set; }

    public int Total { get; set; }

    public string? Mensaje { get; set; }

    public Guid CreadaPor { get; set; }

    public DateTimeOffset CreadaEn { get; set; }
}

internal sealed class CargaMasivaTrabajoConfig : IEntityTypeConfiguration<CargaMasivaTrabajo>
{
    public void Configure(EntityTypeBuilder<CargaMasivaTrabajo> builder)
    {
        builder.ToTable("cargas_masivas", t =>
        {
            t.HasComment("Archivos de carga masiva procesados por trozos en segundo plano.");
            t.HasCheckConstraint("ck_cargas_masivas_estado", "estado IN ('PENDIENTE', 'PROCESANDO', 'LISTA', 'ERROR')");
        });
        builder.HasKey(x => x.Id).HasName("pk_cargas_masivas");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Estado).HasMaxLength(16);
        builder.Property(x => x.NombreArchivo).HasMaxLength(200);
        builder.Property(x => x.Mensaje).HasMaxLength(500);
        builder.Property(x => x.ReferenciaArchivo).HasMaxLength(64);
        builder.Property(x => x.CodigoError).HasMaxLength(40);
        builder.Property(x => x.UltimaFila).HasDefaultValue(0);
        builder.Property(x => x.Intentos).HasDefaultValue(0);
        builder.HasIndex(x => x.Estado).HasDatabaseName("ix_cargas_masivas_estado");
        builder.HasOne<Liquidacion>().WithMany().HasForeignKey(x => x.LiquidacionId)
            .HasConstraintName("fk_cargas_masivas_liquidaciones").OnDelete(DeleteBehavior.Restrict);
    }
}

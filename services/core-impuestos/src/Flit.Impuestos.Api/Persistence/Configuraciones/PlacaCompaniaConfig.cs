using Flit.Impuestos.Api.Modulos.Comun;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>Una placa de la flota de la compañía. Las liquidaciones son ejecuciones de esta fila, no placas nuevas.</summary>
public sealed class PlacaCompania : IEntidadDeEmpresa
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    /// <summary>Placa normalizada (S16).</summary>
    public string Placa { get; set; } = string.Empty;

    public DateTimeOffset CreadaEn { get; set; }

    // Atributos de flota (HU #14959 E4, M6): datos del vehículo, no personales (enmienda 1 de ADR-0098). Null = sin dato.

    /// <summary>PARTICULAR, PUBLICO, OFICIAL u OTRO.</summary>
    public string? Servicio { get; set; }

    /// <summary>COMBUSTION, HIBRIDO, ELECTRICO u OTRO (normalizada del combustible).</summary>
    public string? Energia { get; set; }

    /// <summary>Combustible tal como lo trae el RUNT.</summary>
    public string? CombustibleRunt { get; set; }

    public string? Clase { get; set; }

    public int? ModeloAnio { get; set; }

    public DateOnly? FechaMatricula { get; set; }

    /// <summary>Departamento donde se liquida la placa (código DANE de <c>department.code</c>).</summary>
    public string? DepartamentoMatricula { get; set; }

    public decimal? AvaluoUltimo { get; set; }

    /// <summary>PORTAL (<c>vehicle.appraisal</c>) o VIGENCIA (avalúo de la vigencia más reciente).</summary>
    public string? AvaluoFuente { get; set; }

    public DateTimeOffset? AtributosActualizadosEn { get; set; }

    /// <summary>Centro de costo opcional de la plantilla de carga.</summary>
    public string? CentroCosto { get; set; }

    /// <summary>False a mano o con <c>sin_obligacion: cancelado_o_trasladado</c>; no cuenta en la cobertura de flota.</summary>
    public bool Activa { get; set; } = true;

    // Marca del libro mayor (E3, M7): la última ejecución proyectada, para no retroceder con un aviso viejo o un attempt menor.

    public Guid? LibroIntentoId { get; set; }

    public int? LibroAttempt { get; set; }

    public DateTimeOffset? LibroObservadoEn { get; set; }
}

internal sealed class PlacaCompaniaConfig : IEntityTypeConfiguration<PlacaCompania>
{
    public void Configure(EntityTypeBuilder<PlacaCompania> builder)
    {
        builder.ToTable("placas_compania", t =>
        {
            t.HasComment("Placa única por compañía. Las liquidaciones son sus ejecuciones.");
            t.HasCheckConstraint("ck_placas_compania_energia", "energia IS NULL OR energia IN ('COMBUSTION', 'HIBRIDO', 'ELECTRICO', 'OTRO')");
            t.HasCheckConstraint("ck_placas_compania_avaluo_fuente", "avaluo_fuente IS NULL OR avaluo_fuente IN ('PORTAL', 'VIGENCIA')");
        });
        builder.HasKey(x => x.Id).HasName("pk_placas_compania");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Placa).HasMaxLength(10).HasComment("@pii:low Placa normalizada (S16).");
        builder.HasIndex(x => new { x.TenantId, x.Placa }).IsUnique().HasDatabaseName("ux_placas_compania_tenant_placa");
        const string Ninguna = "@pii:none Atributo del vehículo, no personal (ADR-0098 enmienda 1).";
        builder.Property(x => x.Servicio).HasMaxLength(12).HasComment(Ninguna);
        builder.Property(x => x.Energia).HasMaxLength(12).HasComment(Ninguna);
        builder.Property(x => x.CombustibleRunt).HasMaxLength(40).HasComment(Ninguna);
        builder.Property(x => x.Clase).HasMaxLength(40).HasComment(Ninguna);
        builder.Property(x => x.ModeloAnio).HasComment(Ninguna);
        builder.Property(x => x.FechaMatricula).HasComment(Ninguna);
        builder.Property(x => x.DepartamentoMatricula).HasMaxLength(2).HasComment(Ninguna);
        builder.Property(x => x.AvaluoUltimo).HasPrecision(18, 2).HasComment("@pii:none Último avalúo conocido; null = sin dato, nunca 0.");
        builder.Property(x => x.AvaluoFuente).HasMaxLength(10).HasComment(Ninguna);
        builder.Property(x => x.CentroCosto).HasMaxLength(60).HasComment("@pii:none Centro de costo de la compañía.");
        builder.Property(x => x.Activa).HasDefaultValue(true).ValueGeneratedNever();
    }
}

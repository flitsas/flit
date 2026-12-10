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
}

internal sealed class PlacaCompaniaConfig : IEntityTypeConfiguration<PlacaCompania>
{
    public void Configure(EntityTypeBuilder<PlacaCompania> builder)
    {
        builder.ToTable("placas_compania", t => t.HasComment("Placa única por compañía. Las liquidaciones son sus ejecuciones."));
        builder.HasKey(x => x.Id).HasName("pk_placas_compania");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Placa).HasMaxLength(10).HasComment("@pii:low Placa normalizada (S16).");
        builder.HasIndex(x => new { x.TenantId, x.Placa }).IsUnique().HasDatabaseName("ux_placas_compania_tenant_placa");
    }
}

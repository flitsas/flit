using Flit.Impuestos.Api.Modulos.Comun;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>
/// Racha de fallas de un departamento para una compañía (épica 15107). Una fila por <c>tenant_id</c> +
/// <c>departamento_codigo</c>. El conteo es de consultas cerradas, no de placas distintas. <see cref="Avisada"/> queda
/// en true al pasar de cuatro a cinco, con la frase y las placas congeladas, hasta que una consulta buena reinicia.
/// </summary>
public sealed class RachaDepartamento : IEntidadDeEmpresa
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    public string DepartamentoCodigo { get; set; } = string.Empty;

    public string? DepartamentoNombre { get; set; }

    public int Conteo { get; set; }

    public bool Avisada { get; set; }

    /// <summary>Placas de las consultas que contaron, una vez cada una, congeladas al avisar.</summary>
    public string[] Placas { get; set; } = [];

    /// <summary>Frase clara de la quinta falla. Sin código, status, URL ni texto crudo del portal.</summary>
    public string? Frase { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }
}

/// <summary><c>impuestos.rachas_departamento</c>.</summary>
internal sealed class RachaDepartamentoConfig : IEntityTypeConfiguration<RachaDepartamento>
{
    public void Configure(EntityTypeBuilder<RachaDepartamento> builder)
    {
        builder.ToTable("rachas_departamento", t => t.HasComment("Racha de fallas del portal por compañía y departamento (épica 15107)."));
        builder.HasKey(x => x.Id).HasName("pk_rachas_departamento");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.DepartamentoCodigo).HasMaxLength(2);
        builder.Property(x => x.DepartamentoNombre).HasMaxLength(80);
        builder.Property(x => x.Conteo).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.Avisada).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(x => x.Placas).HasColumnType("text[]").HasDefaultValueSql("'{}'").ValueGeneratedNever();
        builder.Property(x => x.Frase).HasMaxLength(500);
        builder.HasIndex(x => new { x.TenantId, x.DepartamentoCodigo }).IsUnique().HasDatabaseName("ux_rachas_departamento_tenant_codigo");
    }
}

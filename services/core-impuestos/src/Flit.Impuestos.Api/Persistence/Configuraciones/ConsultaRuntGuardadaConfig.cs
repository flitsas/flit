using Flit.Impuestos.Api.Modulos.Comun;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>
/// Una consulta real al RUNT con resultado <c>Encontrado</c> (ADR-0098): la compañía, la placa, el instante, el día calendario en
/// Colombia y los <c>DatosRunt</c> completos cifrados con <c>impuestos.pii.v1</c>. Solo se agregan filas: no se actualizan ni se
/// borran (excepción E8 de ADR-0098, sin <c>created_by</c>/<c>updated_by</c>/<c>deleted_at</c>). Los ítems que la usaron la
/// enlazan por <see cref="LiquidacionItem.ConsultaRuntId"/>. Nunca sale en DTOs, reportes, exportes, eventos ni logs.
/// </summary>
/// <example>
/// <code>
/// db.Add(new ConsultaRuntGuardada { Placa = "ABC123", ConsultadoEn = ahora, DiaConsulta = diaEnBogota, DatosCifrado = cifrado });
/// </code>
/// </example>
public sealed class ConsultaRuntGuardada : IEntidadDeEmpresa
{
    /// <summary>Formato vigente del JSON cifrado de <see cref="DatosCifrado"/>.</summary>
    public const short FormatoActual = 1;

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    /// <summary>Placa normalizada (S16).</summary>
    public string Placa { get; set; } = string.Empty;

    /// <summary>Instante de la consulta al RUNT.</summary>
    public DateTimeOffset ConsultadoEn { get; set; }

    /// <summary>Día calendario de <see cref="ConsultadoEn"/> en <c>America/Bogota</c>; el CHECK de la base exige que coincidan.</summary>
    public DateOnly DiaConsulta { get; set; }

    /// <summary><c>DatosRunt</c> serializado y cifrado con <c>IProteccionImpuestos.ProtegerPii</c>.</summary>
    public byte[] DatosCifrado { get; set; } = [];

    /// <summary>Versión del formato del JSON cifrado.</summary>
    public short Formato { get; set; } = FormatoActual;
}

/// <summary><c>impuestos.consultas_runt</c> (ADR-0098): mismas convenciones que el resto del esquema (empresa, snake_case, <c>@pii</c>).</summary>
internal sealed class ConsultaRuntGuardadaConfig : IEntityTypeConfiguration<ConsultaRuntGuardada>
{
    public void Configure(EntityTypeBuilder<ConsultaRuntGuardada> builder)
    {
        builder.ToTable("consultas_runt", t =>
        {
            t.HasComment("Consultas al RUNT con resultado, cifradas, una fila por consulta real (ADR-0098). Solo se agregan filas; "
                + "se reutilizan el mismo día en Colombia por compañía y placa. Excepción E8: sin created_by/updated_by/deleted_at.");
            t.HasCheckConstraint("ck_consultas_runt_dia", "dia_consulta = (consultado_en AT TIME ZONE 'America/Bogota')::date");
        });
        builder.HasKey(x => x.Id).HasName("pk_consultas_runt");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Placa).HasMaxLength(10).HasComment("@pii:low Placa normalizada (S16).");
        builder.Property(x => x.ConsultadoEn).HasComment("Instante de la consulta al RUNT.");
        builder.Property(x => x.DiaConsulta).HasComment("Día calendario de consultado_en en America/Bogota (llave del reuso del día).");
        builder.Property(x => x.DatosCifrado).HasComment(
            "@pii:high Datos del RUNT del propietario y el vehículo (documento, nombre, correo, teléfono, dirección y demás), cifrados (impuestos.pii.v1).");
        builder.Property(x => x.Formato).HasDefaultValue(ConsultaRuntGuardada.FormatoActual).ValueGeneratedNever()
            .HasComment("Versión del formato del JSON cifrado.");
        // Búsqueda de la consulta del día: la más reciente de la compañía y la placa.
        builder.HasIndex(x => new { x.TenantId, x.Placa, x.DiaConsulta, x.ConsultadoEn })
            .IsDescending(false, false, false, true)
            .HasDatabaseName("ix_consultas_runt_tenant_placa_dia");
    }
}

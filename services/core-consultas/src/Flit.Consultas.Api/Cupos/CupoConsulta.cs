namespace Flit.Consultas.Api.Cupos;

/// <summary>
/// Cupo de consultas de una empresa para un servicio (Épica #14780, HU #14848). Aditivo: nadie de FLIT 2 lo lee. Sin datos
/// personales. El consumo se descuenta SOLO con <see cref="ContadorCupos"/> (UPDATE atómico), nunca desde este objeto.
/// </summary>
public sealed class CupoConsulta
{
    public Guid TenantId { get; set; }

    public string Servicio { get; set; } = string.Empty;

    public long Total { get; set; }

    public long Consumido { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }
}

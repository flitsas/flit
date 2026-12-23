using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Camaras;

/// <param name="Clave">Lo que quien pregunta use para reconocer la respuesta (el id del comparendo).</param>
public sealed record HechoCamara(Guid Clave, Guid OrganismoTransitoId, DateOnly Fecha, string? Codigo);

/// <summary>
/// DP 2.0 (pieza S3.5): cruza comparendos detectados por cámara con la copia del registro de la ANSV. Lo usa quien evalúa los argumentos.
/// </summary>
/// <remarks>
/// Reglas del contrato: se cruza por NUESTRO organismo, nunca por el nombre que trae la fuente. Ante la duda (organismo sin
/// correspondencia en el registro, copia vieja o ausente) la clave no viene en la respuesta: decir «sin registro» sin estar seguros
/// pondría un hecho falso en un documento legal.
/// </remarks>
public interface IVeredictoCamaras
{
    Task<IReadOnlyDictionary<Guid, VeredictoCamara>> DeAsync(IReadOnlyCollection<HechoCamara> hechos, CancellationToken ct);

    /// <summary>Fecha de corte del registro en uso, para citarla en la carta. Vacío = no hay una copia que se pueda usar.</summary>
    Task<DateOnly?> CorteAsync(CancellationToken ct);
}

/// <summary>PROVISIONAL (base del sprint): sin registro cargado, I y J no se usan. Lo reemplaza la pieza S3.5.</summary>
internal sealed class SinRegistroDeCamaras : IVeredictoCamaras
{
    public Task<IReadOnlyDictionary<Guid, VeredictoCamara>> DeAsync(IReadOnlyCollection<HechoCamara> hechos, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, VeredictoCamara>>(new Dictionary<Guid, VeredictoCamara>());

    public Task<DateOnly?> CorteAsync(CancellationToken ct) => Task.FromResult<DateOnly?>(null);
}

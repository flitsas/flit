namespace Flit.Flotas.Api.Modulos.Contratos;

/// <summary>Un comparendo de una placa de la flota, tal como lo informa el producto Comparendos.</summary>
public sealed record ComparendoDeFlota(
    string Numero, string Placa, DateOnly Fecha, decimal Valor, string Situacion, string? CodigoInfraccion = null, string? Descripcion = null, bool? PendienteSegunFuente = null)
{
    /// <summary>Sigue por pagar. Lo decide Comparendos (<see cref="PendienteSegunFuente"/>); sin ese dato, la situación «Pendiente».</summary>
    public bool EsPendiente => PendienteSegunFuente ?? string.Equals(Situacion, "Pendiente", StringComparison.OrdinalIgnoreCase);

    /// <summary>Pendiente y en cobro coactivo: el riesgo más alto de un comparendo.</summary>
    public bool EnCobroCoactivo => EsPendiente && Situacion.Contains("coactivo", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Comparendos de las placas de la flota. Los conoce core-comparendos: Flotas no lee sus tablas (ADR-0064) y los pide por gRPC (F5).
/// Hasta que el contrato exista (cambio de plataforma que revisa el líder), <see cref="SinComparendos"/> responde vacío y el recobro
/// no tiene filas. Solo se guarda aquí el estado de recobro, por número de comparendo.
/// </summary>
public interface IFuenteDeComparendos
{
    Task<IReadOnlyList<ComparendoDeFlota>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct);
}

internal sealed class SinComparendos : IFuenteDeComparendos
{
    public Task<IReadOnlyList<ComparendoDeFlota>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ComparendoDeFlota>>([]);
}

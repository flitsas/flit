namespace Flit.Flotas.Api.Modulos.Contratos;

/// <summary>Un comparendo de una placa de la flota, tal como lo informa el producto Comparendos.</summary>
public sealed record ComparendoDeFlota(
    string Numero,
    string Placa,
    DateOnly Fecha,
    decimal Valor,
    string Situacion,
    string? CodigoInfraccion = null,
    string? Descripcion = null,
    bool? PendienteSegunFuente = null,
    string? OrganismoTransito = null,
    string ModalidadCobro = "ORDINARIO",
    bool SaldoCero = false,
    DateTimeOffset? ConsultadoEn = null,
    bool Fotodeteccion = false,
    DateOnly? FechaNotificacion = null,
    string? DireccionInfraccion = null)
{
    /// <summary>Sigue por pagar. Lo decide Comparendos (<see cref="PendienteSegunFuente"/>); sin ese dato, la situación «Pendiente».</summary>
    public bool EsPendiente => PendienteSegunFuente ?? string.Equals(Situacion, "Pendiente", StringComparison.OrdinalIgnoreCase);

    /// <summary>Pendiente y en cobro coactivo: el riesgo más alto de un comparendo.</summary>
    public bool EnCobroCoactivo => EsPendiente && Situacion.Contains("coactivo", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Detalle en vivo de un comparendo (PII en vuelo, nunca persistida en core-flotas — Ley 1581).</summary>
public sealed record DetalleComparendoVivo(
    ComparendoDeFlota Comparendo,
    string? TipoDocumentoInfractor,
    string? NumeroDocumentoInfractor,
    string? NombreInfractor,
    string? DireccionInfraccion);

/// <summary>
/// Comparendos de las placas de la flota. Los conoce core-comparendos: Flotas no lee sus tablas (ADR-0064) y los pide por gRPC (F5).
/// Hasta que el contrato exista (cambio de plataforma que revisa el líder), <see cref="SinComparendos"/> responde vacío y el recobro
/// no tiene filas. Solo se guarda aquí el estado de recobro, por número de comparendo.
/// </summary>
public interface IFuenteDeComparendos
{
    Task<IReadOnlyList<ComparendoDeFlota>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct);

    /// <summary>Como <see cref="ParaPlacasAsync"/>, pero dice si la fuente falló (para no confundir «sin comparendos» con «no respondió»).</summary>
    async Task<LecturaDeFuente<ComparendoDeFlota>> LeerAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        new(false, await ParaPlacasAsync(placas, ct).ConfigureAwait(false));

    /// <summary>Consulta en vivo de un comparendo (incluye persona asociada si existe en Comparendos; nunca se guarda en Flotas).</summary>
    Task<DetalleComparendoVivo?> ObtenerDetalleEnVivoAsync(string numero, string placa, CancellationToken ct) =>
        Task.FromResult<DetalleComparendoVivo?>(null);
}

/// <summary>Lo que respondió una fuente de otro producto y si falló al preguntarle.</summary>
public sealed record LecturaDeFuente<T>(bool Fallo, IReadOnlyList<T> Filas);

internal sealed class SinComparendos : IFuenteDeComparendos
{
    public Task<IReadOnlyList<ComparendoDeFlota>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ComparendoDeFlota>>([]);
}

using System.Globalization;
using Flit.Impuestos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Flotas.Api.Modulos.Activos;

/// <summary>Situación del impuesto vehicular de una placa, tal como la informa el producto Impuestos.</summary>
public sealed record ImpuestoDePlaca(
    string Placa,
    string Situacion,
    bool ConDeuda,
    decimal? TotalAPagar,
    string? DepartamentoCodigo = null,
    string? DepartamentoNombre = null,
    DateTimeOffset? ConsultadoEn = null)
{
    /// <summary>En cobro coactivo o embargo: el estado más grave del impuesto.</summary>
    public bool EnCobro => string.Equals(Situacion, "COACTIVO", StringComparison.Ordinal);
}

/// <summary>Un período/vigencia tributaria de una placa (pagada, abierta, coactivo, no liquidable).</summary>
public sealed record PeriodoImpuestoDePlaca(int Vigencia, string Estado, decimal? Valor, bool ConProcesoFiscal, string? DepartamentoCodigo);

/// <summary>
/// Impuesto de las placas de la flota. Lo conoce core-impuestos: Flotas no lee sus tablas (ADR-0064) y lo pide por gRPC (F5). Sin dirección
/// configurada, <see cref="SinImpuestos"/> responde vacío.
/// </summary>
public interface IFuenteDeImpuestos
{
    Task<IReadOnlyList<ImpuestoDePlaca>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct);

    /// <summary>Como <see cref="ParaPlacasAsync"/>, pero dice si la fuente falló (para no confundir «sin dato» con «no respondió»).</summary>
    async Task<Contratos.LecturaDeFuente<ImpuestoDePlaca>> LeerAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        new(false, await ParaPlacasAsync(placas, ct).ConfigureAwait(false));

    Task<IReadOnlyList<PeriodoImpuestoDePlaca>> ObtenerPeriodosPlacaAsync(string placa, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PeriodoImpuestoDePlaca>>([]);
}

internal sealed class SinImpuestos : IFuenteDeImpuestos
{
    public Task<IReadOnlyList<ImpuestoDePlaca>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ImpuestoDePlaca>>([]);
}

/// <summary>
/// Adaptador gRPC de <c>ImpuestosPlacasService.ListarSituacionPorPlacas</c> (F5, ADR-0102): token de servicio con scope <c>platform.impuestos.placas</c>
/// y la empresa en la metadata (la pone el SDK). Si core-impuestos no responde devuelve vacío y deja un aviso con el código; los logs nunca llevan placas.
/// </summary>
internal sealed partial class FuenteImpuestosGrpc(ImpuestosPlacasService.ImpuestosPlacasServiceClient cliente, ILogger<FuenteImpuestosGrpc> log) : IFuenteDeImpuestos
{
    public const string Scope = "platform.impuestos.placas";
    public const string ClaveDireccion = "Flotas:Impuestos:Address";
    public const string ClaveDeadline = "Flotas:Impuestos:DeadlineSegundos";
    public const int DeadlinePorDefectoSegundos = 30;
    public const int PlacasPorLlamada = 500;

    public async Task<IReadOnlyList<ImpuestoDePlaca>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        (await LeerAsync(placas, ct).ConfigureAwait(false)).Filas;

    public async Task<Contratos.LecturaDeFuente<ImpuestoDePlaca>> LeerAsync(IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var resultado = new List<ImpuestoDePlaca>();
        foreach (var lote in placas.Distinct(StringComparer.Ordinal).Chunk(PlacasPorLlamada))
        {
            try
            {
                var request = new ListarSituacionPorPlacasRequest();
                request.Placas.AddRange(lote);
                var r = await cliente.ListarSituacionPorPlacasAsync(request, cancellationToken: ct).ConfigureAwait(false);
                resultado.AddRange(r.Placas.Select(Mapear));
            }
            catch (RpcException ex) when (!ct.IsCancellationRequested)
            {
                Fallo(log, ex.StatusCode);
                return new Contratos.LecturaDeFuente<ImpuestoDePlaca>(true, []);
            }
        }

        return new Contratos.LecturaDeFuente<ImpuestoDePlaca>(false, resultado);
    }

    internal static ImpuestoDePlaca Mapear(SituacionImpuestoPlaca s) => new(
        s.Placa,
        s.Situacion,
        s.ConDeuda,
        decimal.TryParse(s.TotalAPagar, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : null,
        string.IsNullOrWhiteSpace(s.DepartamentoCodigo) ? null : s.DepartamentoCodigo.Trim(),
        string.IsNullOrWhiteSpace(s.DepartamentoNombre) ? null : s.DepartamentoNombre.Trim(),
        DateTimeOffset.TryParse(s.ConsultadoEn, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : null);

    public async Task<IReadOnlyList<PeriodoImpuestoDePlaca>> ObtenerPeriodosPlacaAsync(string placa, CancellationToken ct)
    {
        try
        {
            var r = await cliente.ObtenerPeriodosPorPlacaAsync(new ObtenerPeriodosPorPlacaRequest { Placa = placa }, cancellationToken: ct).ConfigureAwait(false);
            return r.Periodos.Select(p => new PeriodoImpuestoDePlaca(
                p.Vigencia,
                p.Estado,
                decimal.TryParse(p.Valor, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : null,
                p.ConProcesoFiscal,
                string.IsNullOrWhiteSpace(p.DepartamentoCodigo) ? null : p.DepartamentoCodigo.Trim())).ToList();
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            Fallo(log, ex.StatusCode);
            return [];
        }
    }

    [LoggerMessage(EventId = 138003, Level = LogLevel.Warning, Message = "core-impuestos respondió {Codigo} a la consulta por placas; se sigue sin datos de impuesto")]
    private static partial void Fallo(ILogger logger, StatusCode codigo);
}

/// <summary>
/// Señales de otros productos para el riesgo del activo: comparendos pendientes, valor pendiente y cobro coactivo (de Comparendos) e impuesto en mora o
/// en cobro (de Impuestos). Cada fuente apagada aporta ceros.
/// </summary>
internal sealed class SenalesDePlataforma(Contratos.IFuenteDeComparendos comparendos, IFuenteDeImpuestos impuestos) : IFuentesDeSenales
{
    public async Task<IReadOnlyDictionary<string, SenalesDePlaca>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var deComparendos = await comparendos.ParaPlacasAsync(placas, ct).ConfigureAwait(false);
        var deImpuestos = await impuestos.ParaPlacasAsync(placas, ct).ConfigureAwait(false);
        var resultado = new Dictionary<string, SenalesDePlaca>(StringComparer.Ordinal);
        foreach (var g in deComparendos.Where(k => k.EsPendiente).GroupBy(k => k.Placa, StringComparer.Ordinal))
            resultado[g.Key] = new SenalesDePlaca(Pendientes: g.Count(), ValorPendiente: g.Sum(k => k.Valor), EnCobroCoactivo: g.Count(k => k.EnCobroCoactivo));
        foreach (var i in deImpuestos.Where(i => i.ConDeuda || i.EnCobro))
        {
            var actual = resultado.GetValueOrDefault(i.Placa) ?? new SenalesDePlaca();
            resultado[i.Placa] = actual with { ImpuestoMora = i.ConDeuda ? 1 : 0, ImpuestoCobro = i.EnCobro ? 1 : 0 };
        }

        return resultado;
    }
}

/// <summary>Registro del adaptador de Impuestos: con <see cref="FuenteImpuestosGrpc.ClaveDireccion"/> (URL http o https) Flotas pide la situación a core-impuestos; sin ella, <see cref="SinImpuestos"/>.</summary>
internal static class RegistroFuenteImpuestos
{
    public static IServiceCollection AddFuenteImpuestos(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var segundos = configuration.GetValue(FuenteImpuestosGrpc.ClaveDeadline, FuenteImpuestosGrpc.DeadlinePorDefectoSegundos);
        if (segundos <= 0)
            throw new InvalidOperationException($"core-flotas no puede arrancar: {Variable(FuenteImpuestosGrpc.ClaveDeadline)} debe ser mayor que 0 (valor actual: {segundos}).");
        var direccion = configuration[FuenteImpuestosGrpc.ClaveDireccion]?.Trim();
        if (!string.IsNullOrEmpty(direccion))
        {
            if (!Uri.TryCreate(direccion, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new InvalidOperationException($"core-flotas no puede arrancar: {Variable(FuenteImpuestosGrpc.ClaveDireccion)} no es una URL http o https (p. ej. http://core-impuestos:8089).");
            services.AddFlitGrpcClient<ImpuestosPlacasService.ImpuestosPlacasServiceClient>(configuration, uri, FuenteImpuestosGrpc.Scope, o => o.Deadline = TimeSpan.FromSeconds(segundos));
            services.TryAddScoped<IFuenteDeImpuestos, FuenteImpuestosGrpc>();
            services.TryAddScoped<IFuentesDeSenales, SenalesDePlataforma>();
        }

        return services;
    }

    private static string Variable(string clave) => clave.Replace(":", "__", StringComparison.Ordinal);
}

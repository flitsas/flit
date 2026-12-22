using System.Globalization;
using Flit.Comparendos.Grpc.V1;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Flotas.Api.Modulos.Contratos;

/// <summary>
/// Adaptador gRPC de <c>ComparendosService.ListarComparendosPorPlacas</c> (F5, ADR-0064): Flotas pide los comparendos de sus placas a
/// core-comparendos y nunca lee sus tablas. Token de servicio con scope <c>platform.comparendos.placas</c>; la empresa viaja en la metadata
/// (la pone el SDK). Si core-comparendos no responde (o aún no implementa el rpc: UNIMPLEMENTED) devuelve vacío y deja un aviso con el
/// código; los logs nunca llevan placas ni números de comparendo.
/// </summary>
internal sealed partial class FuenteComparendosGrpc(ComparendosPlacasService.ComparendosPlacasServiceClient cliente, ILogger<FuenteComparendosGrpc> log) : IFuenteDeComparendos
{
    public const string Scope = "platform.comparendos.placas";
    public const string ClaveDireccion = "Flotas:Comparendos:Address";
    public const string ClaveDeadline = "Flotas:Comparendos:DeadlineSegundos";
    public const int DeadlinePorDefectoSegundos = 30;
    public const int PlacasPorLlamada = 500;

    public async Task<IReadOnlyList<ComparendoDeFlota>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        (await LeerAsync(placas, ct).ConfigureAwait(false)).Filas;

    public async Task<LecturaDeFuente<ComparendoDeFlota>> LeerAsync(IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var resultado = new List<ComparendoDeFlota>();
        foreach (var lote in placas.Distinct(StringComparer.Ordinal).Chunk(PlacasPorLlamada))
        {
            try
            {
                var request = new ListarComparendosPorPlacasRequest();
                request.Placas.AddRange(lote);
                var r = await cliente.ListarComparendosPorPlacasAsync(request, cancellationToken: ct).ConfigureAwait(false);
                resultado.AddRange(r.Comparendos.Select(Mapear).OfType<ComparendoDeFlota>());
            }
            catch (RpcException ex) when (!ct.IsCancellationRequested)
            {
                Fallo(log, ex.StatusCode);
                return new LecturaDeFuente<ComparendoDeFlota>(true, []);
            }
        }

        return new LecturaDeFuente<ComparendoDeFlota>(false, resultado);
    }

    /// <summary>Un comparendo sin fecha de imposición o sin placa no se puede atribuir a un contrato ni a un conductor: se descarta.</summary>
    internal static ComparendoDeFlota? Mapear(ComparendoPlaca c)
    {
        if (!DateOnly.TryParseExact(c.FechaImposicion, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha) || c.Placa.Length == 0)
            return null;
        var valor = decimal.TryParse(c.Valor, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : 0m;
        var situacion = string.IsNullOrWhiteSpace(c.EstadoJuridico) ? (c.Pendiente ? "Pendiente" : "Cerrado") : c.EstadoJuridico.Trim();
        DateTimeOffset? consultadoEn = DateTimeOffset.TryParse(c.ConsultadoEn, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : null;
        DateOnly? fechaNotif = DateOnly.TryParseExact(c.FechaNotificacion, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fn) ? fn : null;
        return new ComparendoDeFlota(
            c.Numero,
            c.Placa,
            fecha,
            valor,
            situacion,
            string.IsNullOrWhiteSpace(c.CodigoInfraccion) ? null : c.CodigoInfraccion.Trim(),
            string.IsNullOrWhiteSpace(c.DescripcionInfraccion) ? null : c.DescripcionInfraccion.Trim(),
            c.Pendiente,
            string.IsNullOrWhiteSpace(c.OrganismoTransito) ? null : c.OrganismoTransito.Trim(),
            string.IsNullOrWhiteSpace(c.ModalidadCobro) ? "ORDINARIO" : c.ModalidadCobro.Trim(),
            c.SaldoCero || valor == 0m,
            consultadoEn,
            c.Fotodeteccion,
            fechaNotif,
            string.IsNullOrWhiteSpace(c.DireccionInfraccion) ? null : c.DireccionInfraccion.Trim());
    }

    public async Task<DetalleComparendoVivo?> ObtenerDetalleEnVivoAsync(string numero, string placa, CancellationToken ct)
    {
        try
        {
            var r = await cliente.ObtenerDetalleComparendoEnVivoAsync(
                new ObtenerDetalleComparendoEnVivoRequest { Numero = numero, Placa = placa },
                cancellationToken: ct).ConfigureAwait(false);
            if (!r.Encontrado || r.Comparendo is null) return null;
            var mapeado = Mapear(r.Comparendo);
            if (mapeado is null) return null;
            return new DetalleComparendoVivo(
                mapeado,
                string.IsNullOrWhiteSpace(r.TipoDocumentoInfractor) ? null : r.TipoDocumentoInfractor.Trim(),
                string.IsNullOrWhiteSpace(r.NumeroDocumentoInfractor) ? null : r.NumeroDocumentoInfractor.Trim(),
                string.IsNullOrWhiteSpace(r.NombreInfractor) ? null : r.NombreInfractor.Trim(),
                string.IsNullOrWhiteSpace(r.DireccionInfraccion) ? null : r.DireccionInfraccion.Trim());
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            Fallo(log, ex.StatusCode);
            return null;
        }
    }

    [LoggerMessage(EventId = 138002, Level = LogLevel.Warning, Message = "core-comparendos respondió {Codigo} a la consulta por placas; se sigue sin comparendos")]
    private static partial void Fallo(ILogger logger, StatusCode codigo);
}

/// <summary>
/// Registro de los adaptadores de comparendos: con <see cref="FuenteComparendosGrpc.ClaveDireccion"/> (URL http o https) Flotas pide los
/// comparendos a core-comparendos y calcula las señales del riesgo (<see cref="SenalesDePlataforma"/>); sin ella quedan los puertos vacíos (<see cref="SinComparendos"/>).
/// </summary>
internal static class RegistroFuenteComparendos
{
    public static IServiceCollection AddFuenteComparendos(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var segundos = configuration.GetValue(FuenteComparendosGrpc.ClaveDeadline, FuenteComparendosGrpc.DeadlinePorDefectoSegundos);
        if (segundos <= 0)
            throw new InvalidOperationException($"core-flotas no puede arrancar: {Variable(FuenteComparendosGrpc.ClaveDeadline)} debe ser mayor que 0 (valor actual: {segundos}).");
        var direccion = configuration[FuenteComparendosGrpc.ClaveDireccion]?.Trim();
        if (!string.IsNullOrEmpty(direccion))
        {
            if (!Uri.TryCreate(direccion, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new InvalidOperationException($"core-flotas no puede arrancar: {Variable(FuenteComparendosGrpc.ClaveDireccion)} no es una URL http o https (p. ej. http://core-comparendos:8086).");
            services.AddFlitGrpcClient<ComparendosPlacasService.ComparendosPlacasServiceClient>(configuration, uri, FuenteComparendosGrpc.Scope, o => o.Deadline = TimeSpan.FromSeconds(segundos));
            services.TryAddScoped<IFuenteDeComparendos, FuenteComparendosGrpc>();
            services.TryAddScoped<IFuentesDeSenales, SenalesDePlataforma>();
        }

        return services;
    }

    private static string Variable(string clave) => clave.Replace(":", "__", StringComparison.Ordinal);
}

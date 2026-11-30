using System.Globalization;
using Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;
using Flit.Comparendos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;

namespace Flit.Api.Comparendos;

/// <summary>
/// core-api frente a core-comparendos (HU #14762, Feature #14760, ADR-0094). APAGADO por defecto: sin
/// <see cref="AddressKey"/> no se registra ningún cliente gRPC y el endpoint de métricas responde el error controlado de
/// «Comparendos no disponible»; el resto de core-api queda exactamente como antes.
/// </summary>
internal static class ComparendosRemoto
{
    public const string AddressKey = "Comparendos:Remoto:Address";
    public const string DeadlineKey = "Comparendos:Remoto:DeadlineSegundos";

    /// <summary>Scope del token de servicio de <c>svc-tramites</c> (audiencia <c>comparendos</c>).</summary>
    public const string Scope = "platform.comparendos.metricas";

    /// <summary>HU #14778: scope de la administración de NITs y agenda desde la ficha de la compañía (escribir no es leer métricas).</summary>
    public const string AdminScope = "platform.comparendos.admin";

    public const string AdminDeadlineKey = "Comparendos:Remoto:DeadlineAdminSegundos";

    public static IServiceCollection AddComparendosRemoto(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var address = configuration[AddressKey];
        if (string.IsNullOrWhiteSpace(address))
        {
            services.AddScoped<IComparendosMetricsClient, ComparendosNoConfigurado>();
            services.AddScoped<IComparendosNitListingsClient, ComparendosListadosNoConfigurado>();
            services.AddScoped<IComparendosAdminClient, ComparendosAdminNoConfigurado>();
            return services;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
            throw new InvalidOperationException($"{AddressKey} no es una URL (p. ej. http://core-comparendos:8086, el puerto gRPC interno).");

        // Deadline corto: las tarjetas no deben demorar el dashboard; si Comparendos tarda, se degradan.
        var deadline = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue(DeadlineKey, 5)));
        services.AddFlitGrpcClient<ComparendosService.ComparendosServiceClient>(configuration, uri, Scope, o => o.Deadline = deadline);
        services.AddScoped<IComparendosMetricsClient, GrpcComparendosMetricsClient>();
        services.AddScoped<IComparendosNitListingsClient, GrpcComparendosListadosClient>(); // HU #14758: mismo cliente gRPC y scope de las tarjetas

        // HU #14778: administración (escritura) con deadline más holgado: guardar un canal consulta la lista de proveedores en core-consultas.
        var adminDeadline = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue(AdminDeadlineKey, 20)));
        services.AddFlitGrpcClient<ComparendosAdminService.ComparendosAdminServiceClient>(configuration, uri, AdminScope, o => o.Deadline = adminDeadline);
        services.AddScoped<IComparendosAdminClient, GrpcComparendosAdminClient>();
        return services;
    }
}

/// <summary>Sin dirección de core-comparendos: el módulo está activo para la empresa, pero este ambiente no sabe a dónde llamar.</summary>
internal sealed class ComparendosNoConfigurado : IComparendosMetricsClient
{
    public Task<IReadOnlyList<NitComparendosMetrics>> ListByNitAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
        throw new ComparendosUnavailableException($"core-comparendos no está configurado en este ambiente ({ComparendosRemoto.AddressKey}).");
}

/// <summary>
/// Cliente de <c>flit.comparendos.v1.ComparendosService/ListarMetricasPorNit</c> con el token de servicio de <c>svc-tramites</c>
/// (audiencia <c>comparendos</c>, scope <see cref="ComparendosRemoto.Scope"/>) y la empresa en <c>x-flit-tenant-id</c>.
/// </summary>
internal sealed partial class GrpcComparendosMetricsClient(ComparendosService.ComparendosServiceClient client, ILogger<GrpcComparendosMetricsClient> logger)
    : IComparendosMetricsClient
{
    public async Task<IReadOnlyList<NitComparendosMetrics>> ListByNitAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await client.ListarMetricasPorNitAsync(
                new ListarMetricasPorNitRequest(),
                new Metadata { { PlatformServiceCallInterceptor.TenantMetadata, tenantId.ToString() } },
                cancellationToken: cancellationToken).ResponseAsync.ConfigureAwait(false);
            return Map(response);
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            // Sin datos de la empresa ni de la respuesta en el log: solo el estado de la llamada.
            LogRpcFailure(logger, ex.StatusCode);
            throw new ComparendosUnavailableException($"core-comparendos no respondió las métricas ({ex.StatusCode}).", ex);
        }
        catch (FormatException ex)
        {
            LogBadFormat(logger);
            throw new ComparendosUnavailableException("core-comparendos respondió métricas con un formato inesperado.", ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "core-comparendos no entregó las métricas por NIT: {Status}.")]
    private static partial void LogRpcFailure(ILogger logger, StatusCode status);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "core-comparendos respondió métricas con un formato inesperado.")]
    private static partial void LogBadFormat(ILogger logger);

    internal static IReadOnlyList<NitComparendosMetrics> Map(ListarMetricasPorNitResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return [.. response.Nits.Select(n => new NitComparendosMetrics(
            Guid.Parse(n.NitId, CultureInfo.InvariantCulture),
            n.TipoDocumento,
            n.Nit,
            n.RazonSocial,
            ParseDecimal(n.ValorComparendos),
            n.CantidadComparendos,
            ParseDecimal(n.ValorResoluciones),
            n.CantidadResoluciones))];
    }

    private static decimal ParseDecimal(string value) =>
        string.IsNullOrWhiteSpace(value) ? 0m : decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);
}

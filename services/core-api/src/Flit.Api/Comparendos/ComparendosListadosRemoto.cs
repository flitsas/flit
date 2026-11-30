using System.Globalization;
using Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;
using Flit.Comparendos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;

namespace Flit.Api.Comparendos;

/// <summary>Sin dirección de core-comparendos: los listados por NIT responden el mismo error controlado que las tarjetas.</summary>
internal sealed class ComparendosListadosNoConfigurado : IComparendosNitListingsClient
{
    public Task<ComparendosNitPage<NitComparendoItem>> ListComparendosAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilter? filter, CancellationToken cancellationToken = default) =>
        throw new ComparendosUnavailableException($"core-comparendos no está configurado en este ambiente ({ComparendosRemoto.AddressKey}).");

    public Task<ComparendosNitPage<NitResolutionItem>> ListResolutionsAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilter? filter, CancellationToken cancellationToken = default) =>
        throw new ComparendosUnavailableException($"core-comparendos no está configurado en este ambiente ({ComparendosRemoto.AddressKey}).");
}

/// <summary>
/// Cliente de <c>ComparendosService/ListarComparendosPorNit</c> y <c>ListarResolucionesPorNit</c> (HU #14758, ADR-0094): mismo token de
/// servicio y scope que las tarjetas; la empresa en <c>x-flit-tenant-id</c>. <c>NOT_FOUND</c> es «el NIT no existe»; el resto de los fallos,
/// «Comparendos no disponible».
/// </summary>
internal sealed partial class GrpcComparendosListadosClient(ComparendosService.ComparendosServiceClient client, ILogger<GrpcComparendosListadosClient> logger)
    : IComparendosNitListingsClient
{
    public async Task<ComparendosNitPage<NitComparendoItem>> ListComparendosAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilter? filter, CancellationToken cancellationToken = default)
    {
        var response = await CallAsync(
            () => client.ListarComparendosPorNitAsync(
                ToRequest(new ListarComparendosPorNitRequest { NitId = nitId.ToString(), Pagina = page, Tamano = pageSize }, filter), Headers(tenantId), cancellationToken: cancellationToken).ResponseAsync).ConfigureAwait(false);
        return Guard(() => MapComparendos(response));
    }

    public async Task<ComparendosNitPage<NitResolutionItem>> ListResolutionsAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilter? filter, CancellationToken cancellationToken = default)
    {
        var response = await CallAsync(
            () => client.ListarResolucionesPorNitAsync(
                ToRequest(new ListarResolucionesPorNitRequest { NitId = nitId.ToString(), Pagina = page, Tamano = pageSize }, filter), Headers(tenantId), cancellationToken: cancellationToken).ResponseAsync).ConfigureAwait(false);
        return Guard(() => MapResolutions(response));
    }

    private static ListarComparendosPorNitRequest ToRequest(ListarComparendosPorNitRequest request, ComparendosNitFilter? f)
    {
        if (f is null)
            return request;
        (request.Q, request.Desde, request.Hasta) = Texts(f);
        request.Estados.AddRange(f.Statuses ?? []);
        request.Oficinas.AddRange(f.Offices ?? []);
        return request;
    }

    private static ListarResolucionesPorNitRequest ToRequest(ListarResolucionesPorNitRequest request, ComparendosNitFilter? f)
    {
        if (f is null)
            return request;
        (request.Q, request.Desde, request.Hasta) = Texts(f);
        request.Estados.AddRange(f.Statuses ?? []);
        request.Oficinas.AddRange(f.Offices ?? []);
        return request;
    }

    private static (string, string, string) Texts(ComparendosNitFilter f) =>
        (f.Q ?? string.Empty,
         f.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
         f.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty);

    private static ComparendosNitFilterOptions Options(OpcionesFiltroNit? o) =>
        o is null ? ComparendosNitFilterOptions.Empty : new([.. o.Estados], [.. o.Oficinas]);

    private static Metadata Headers(Guid tenantId) => new() { { PlatformServiceCallInterceptor.TenantMetadata, tenantId.ToString() } };

    private async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            throw new ComparendosNitNotFoundException("El NIT no existe para la empresa.", ex);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw new ComparendosInvalidFilterException("core-comparendos rechazó el filtro del listado.", ex);
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            // Sin datos de la empresa ni de la respuesta en el log: solo el estado de la llamada.
            LogRpcFailure(logger, ex.StatusCode);
            throw new ComparendosUnavailableException($"core-comparendos no respondió el listado ({ex.StatusCode}).", ex);
        }
    }

    private T Guard<T>(Func<T> map)
    {
        try
        {
            return map();
        }
        catch (FormatException ex)
        {
            LogBadFormat(logger);
            throw new ComparendosUnavailableException("core-comparendos respondió un listado con un formato inesperado.", ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "core-comparendos no entregó el listado por NIT: {Status}.")]
    private static partial void LogRpcFailure(ILogger logger, StatusCode status);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "core-comparendos respondió un listado por NIT con un formato inesperado.")]
    private static partial void LogBadFormat(ILogger logger);

    internal static ComparendosNitPage<NitComparendoItem> MapComparendos(ListarComparendosPorNitResponse r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new ComparendosNitPage<NitComparendoItem>(
            Header(r.Nit),
            [.. r.Comparendos.Select(c => new NitComparendoItem(
                Guid.Parse(c.Id, CultureInfo.InvariantCulture), c.Numero, NullIfEmpty(c.FechaImposicion), NullIfEmpty(c.Placa), NullIfEmpty(c.CodigoInfraccion),
                NullIfEmpty(c.DescripcionInfraccion), NullIfEmpty(c.OrganismoTransito), NullIfEmpty(c.EstadoJuridico), ParseDecimal(c.Valor)))],
            r.Total, r.Pagina, r.Tamano, Options(r.OpcionesFiltro), ParseDecimal(r.ValorTotal));
    }

    internal static ComparendosNitPage<NitResolutionItem> MapResolutions(ListarResolucionesPorNitResponse r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new ComparendosNitPage<NitResolutionItem>(
            Header(r.Nit),
            [.. r.Resoluciones.Select(x => new NitResolutionItem(
                Guid.Parse(x.Id, CultureInfo.InvariantCulture), x.Numero, NullIfEmpty(x.Fecha), NullIfEmpty(x.Tipo), NullIfEmpty(x.NumeroComparendo),
                NullIfEmpty(x.Secretaria), NullIfEmpty(x.EstadoFuente), string.IsNullOrWhiteSpace(x.Valor) ? null : ParseDecimal(x.Valor)))],
            r.Total, r.Pagina, r.Tamano, Options(r.OpcionesFiltro), ParseDecimal(r.ValorTotal));
    }

    private static ComparendosNitHeader Header(MetricasNitCabecera n) =>
        new(Guid.Parse(n.NitId, CultureInfo.InvariantCulture), n.TipoDocumento, n.Nit, n.RazonSocial);

    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

    private static decimal ParseDecimal(string value) =>
        string.IsNullOrWhiteSpace(value) ? 0m : decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);
}

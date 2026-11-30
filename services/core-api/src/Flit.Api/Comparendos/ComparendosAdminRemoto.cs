using System.Text;
using Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;
using Flit.Comparendos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;

namespace Flit.Api.Comparendos;

/// <summary>Quién hace el cambio en Trámites: su id y su correo viajan a Comparendos para que la auditoría los registre.</summary>
internal sealed record ComparendosActor(Guid Id, string? Email);

/// <summary>Lo que respondió Comparendos: el estado HTTP del dominio y el cuerpo JSON tal cual (vacío si no hay cuerpo).</summary>
internal sealed record ComparendosAdminRespuesta(int Estado, string Json);

/// <summary>
/// Puerto de la administración de Comparendos desde la ficha de la compañía (HU #14778, ADR-0094): NITs monitoreados y agenda de
/// consultas. Replica 1:1 las rutas de Comparendos; cualquier fallo de la llamada (servicio caído, sin configurar, sin permiso,
/// deadline) sale como <see cref="ComparendosUnavailableException"/>. Las pruebas lo reemplazan por un doble.
/// </summary>
internal interface IComparendosAdminClient
{
    Task<ComparendosAdminRespuesta> ListarNitsAsync(Guid tenantId, ComparendosActor actor, string? buscar, bool? activo, CancellationToken ct);

    Task<ComparendosAdminRespuesta> CrearNitAsync(Guid tenantId, ComparendosActor actor, string json, CancellationToken ct);

    Task<ComparendosAdminRespuesta> EditarNitAsync(Guid tenantId, ComparendosActor actor, Guid nitId, string json, CancellationToken ct);

    Task<ComparendosAdminRespuesta> EliminarNitAsync(Guid tenantId, ComparendosActor actor, Guid nitId, CancellationToken ct);

    Task<ComparendosAdminRespuesta> ObtenerConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct);

    Task<ComparendosAdminRespuesta> GuardarCanalConsultaAsync(Guid tenantId, ComparendosActor actor, string canal, string json, CancellationToken ct);

    Task<ComparendosAdminRespuesta> ActivarConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct);

    Task<ComparendosAdminRespuesta> PausarConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct);
}

/// <summary>Sin dirección de core-comparendos: este ambiente no sabe a dónde llamar.</summary>
internal sealed class ComparendosAdminNoConfigurado : IComparendosAdminClient
{
    private static ComparendosUnavailableException Apagado() =>
        new($"core-comparendos no está configurado en este ambiente ({ComparendosRemoto.AddressKey}).");

    public Task<ComparendosAdminRespuesta> ListarNitsAsync(Guid tenantId, ComparendosActor actor, string? buscar, bool? activo, CancellationToken ct) => throw Apagado();

    public Task<ComparendosAdminRespuesta> CrearNitAsync(Guid tenantId, ComparendosActor actor, string json, CancellationToken ct) => throw Apagado();

    public Task<ComparendosAdminRespuesta> EditarNitAsync(Guid tenantId, ComparendosActor actor, Guid nitId, string json, CancellationToken ct) => throw Apagado();

    public Task<ComparendosAdminRespuesta> EliminarNitAsync(Guid tenantId, ComparendosActor actor, Guid nitId, CancellationToken ct) => throw Apagado();

    public Task<ComparendosAdminRespuesta> ObtenerConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) => throw Apagado();

    public Task<ComparendosAdminRespuesta> GuardarCanalConsultaAsync(Guid tenantId, ComparendosActor actor, string canal, string json, CancellationToken ct) => throw Apagado();

    public Task<ComparendosAdminRespuesta> ActivarConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) => throw Apagado();

    public Task<ComparendosAdminRespuesta> PausarConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) => throw Apagado();
}

/// <summary>
/// Cliente de <c>flit.comparendos.v1.ComparendosAdminService</c> con el token de servicio de <c>svc-tramites</c> (audiencia
/// <c>comparendos</c>, scope <see cref="ComparendosRemoto.AdminScope"/>), la empresa en <c>x-flit-tenant-id</c> y el usuario de
/// Trámites en <c>x-flit-actor-id</c> / <c>x-flit-actor-email</c>.
/// </summary>
internal sealed partial class GrpcComparendosAdminClient(ComparendosAdminService.ComparendosAdminServiceClient client, ILogger<GrpcComparendosAdminClient> logger)
    : IComparendosAdminClient
{
    public const string ActorIdMetadata = "x-flit-actor-id";
    public const string ActorEmailMetadata = "x-flit-actor-email";

    public Task<ComparendosAdminRespuesta> ListarNitsAsync(Guid tenantId, ComparendosActor actor, string? buscar, bool? activo, CancellationToken ct)
    {
        var request = new ListarNitsRequest { Buscar = buscar ?? string.Empty };
        if (activo is { } a)
            request.Activo = a;
        return Llamar(tenantId, actor, async (md, token) => { var r = await client.ListarNitsAsync(request, md, cancellationToken: token); return (r.Estado, r.Json); }, ct);
    }

    public Task<ComparendosAdminRespuesta> CrearNitAsync(Guid tenantId, ComparendosActor actor, string json, CancellationToken ct) =>
        Llamar(tenantId, actor, async (md, token) => { var r = await client.CrearNitAsync(new CrearNitRequest { Json = json }, md, cancellationToken: token); return (r.Estado, r.Json); }, ct);

    public Task<ComparendosAdminRespuesta> EditarNitAsync(Guid tenantId, ComparendosActor actor, Guid nitId, string json, CancellationToken ct) =>
        Llamar(tenantId, actor, async (md, token) =>
        {
            var r = await client.EditarNitAsync(new EditarNitRequest { NitId = nitId.ToString(), Json = json }, md, cancellationToken: token);
            return (r.Estado, r.Json);
        }, ct);

    public Task<ComparendosAdminRespuesta> EliminarNitAsync(Guid tenantId, ComparendosActor actor, Guid nitId, CancellationToken ct) =>
        Llamar(tenantId, actor, async (md, token) => { var r = await client.EliminarNitAsync(new EliminarNitRequest { NitId = nitId.ToString() }, md, cancellationToken: token); return (r.Estado, r.Json); }, ct);

    public Task<ComparendosAdminRespuesta> ObtenerConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) =>
        Llamar(tenantId, actor, async (md, token) => { var r = await client.ObtenerConsultasAsync(new ObtenerConsultasRequest(), md, cancellationToken: token); return (r.Estado, r.Json); }, ct);

    public Task<ComparendosAdminRespuesta> GuardarCanalConsultaAsync(Guid tenantId, ComparendosActor actor, string canal, string json, CancellationToken ct) =>
        Llamar(tenantId, actor, async (md, token) =>
        {
            var r = await client.GuardarCanalConsultaAsync(new GuardarCanalConsultaRequest { Canal = canal, Json = json }, md, cancellationToken: token);
            return (r.Estado, r.Json);
        }, ct);

    public Task<ComparendosAdminRespuesta> ActivarConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) =>
        Llamar(tenantId, actor, async (md, token) => { var r = await client.ActivarConsultasAsync(new ActivarConsultasRequest(), md, cancellationToken: token); return (r.Estado, r.Json); }, ct);

    public Task<ComparendosAdminRespuesta> PausarConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) =>
        Llamar(tenantId, actor, async (md, token) => { var r = await client.PausarConsultasAsync(new PausarConsultasRequest(), md, cancellationToken: token); return (r.Estado, r.Json); }, ct);

    internal static Metadata Cabeceras(Guid tenantId, ComparendosActor actor)
    {
        var md = new Metadata
        {
            { PlatformServiceCallInterceptor.TenantMetadata, tenantId.ToString() },
            { ActorIdMetadata, actor.Id.ToString() },
        };
        // La metadata gRPC solo admite ASCII: un correo con tildes se omite y Comparendos audita con el id del usuario.
        if (!string.IsNullOrWhiteSpace(actor.Email) && Encoding.UTF8.GetByteCount(actor.Email) == actor.Email.Length && actor.Email.All(c => c is >= ' ' and <= '~'))
            md.Add(ActorEmailMetadata, actor.Email.Trim());
        return md;
    }

    private async Task<ComparendosAdminRespuesta> Llamar(Guid tenantId, ComparendosActor actor, Func<Metadata, CancellationToken, Task<(int Estado, string Json)>> llamada, CancellationToken ct)
    {
        try
        {
            var (estado, json) = await llamada(Cabeceras(tenantId, actor), ct).ConfigureAwait(false);
            return new ComparendosAdminRespuesta(estado, json);
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            // Sin datos de la empresa ni del cuerpo en el log: solo el estado de la llamada.
            LogRpcFailure(logger, ex.StatusCode);
            throw new ComparendosUnavailableException($"core-comparendos no respondió la administración ({ex.StatusCode}).", ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "core-comparendos no atendió la administración de NITs o agenda: {Status}.")]
    private static partial void LogRpcFailure(ILogger logger, StatusCode status);
}

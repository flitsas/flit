using Flit.Identidad.Grpc.V1;
using Grpc.Core;
using Microsoft.Extensions.Caching.Memory;

namespace Flit.Flotas.Api.Plataforma;

/// <summary>
/// ¿La compañía tiene Flotas activo en la plataforma? Lo responde Identidad (<c>ObtenerProductosHabilitados</c>, regla
/// fail-closed). Si no se puede preguntar, la respuesta es «no»: <see cref="GuardSuscripcion"/> niega la petición (ADR-0074,
/// ADR-0102).
/// </summary>
public interface IProductosHabilitados
{
    Task<bool> FlotasHabilitadoAsync(Guid tenant, CancellationToken ct);

    /// <summary>
    /// Códigos de producto activos de la compañía, o null si no se pudo saber. Flotas lo usa para distinguir «sin comparendos» de «la
    /// compañía no tiene Comparendos» sin preguntarle nada a esos productos.
    /// </summary>
    Task<IReadOnlySet<string>?> ProductosActivosAsync(Guid tenant, CancellationToken ct) => Task.FromResult<IReadOnlySet<string>?>(null);
}

/// <summary>
/// Por gRPC a Identidad, con caché corta por compañía (<see cref="Vigencia"/>). Solo se guarda en caché lo que Identidad
/// respondió; un fallo al preguntar niega esa petición y no queda guardado.
/// </summary>
internal sealed partial class ProductosHabilitadosIdentidad(IdentidadService.IdentidadServiceClient cliente, IMemoryCache cache, ILogger<ProductosHabilitadosIdentidad> logger)
    : IProductosHabilitados
{
    public const string Producto = "flotas";

    /// <summary>Cuánto vale una respuesta de Identidad antes de volver a preguntar: una suspensión se nota en ese plazo.</summary>
    public static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(1);

    public async Task<bool> FlotasHabilitadoAsync(Guid tenant, CancellationToken ct) =>
        await ProductosActivosAsync(tenant, ct).ConfigureAwait(false) is { } productos && productos.Contains(Producto);

    public async Task<IReadOnlySet<string>?> ProductosActivosAsync(Guid tenant, CancellationToken ct)
    {
        if (cache.TryGetValue((nameof(ProductosHabilitadosIdentidad), tenant), out IReadOnlySet<string>? conocidos))
            return conocidos;
        try
        {
            var r = await cliente.ObtenerProductosHabilitadosAsync(new ObtenerProductosHabilitadosRequest(),
                new Metadata { { "x-flit-tenant-id", tenant.ToString() } }, cancellationToken: ct).ConfigureAwait(false);
            IReadOnlySet<string> habilitados = r.Productos.ToHashSet(StringComparer.Ordinal);
            cache.Set((nameof(ProductosHabilitadosIdentidad), tenant), habilitados, Vigencia);
            return habilitados;
        }
        catch (RpcException ex)
        {
            LogNoSePudo(logger, tenant, ex.StatusCode.ToString());
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Token de servicio, red o cualquier otro fallo al preguntar: fail-closed, igual que un RpcException.
            LogNoSePudo(logger, tenant, ex.GetType().Name);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo preguntar a Identidad por los productos de {Tenant} ({Motivo}): Flotas se trata como no habilitado.")]
    private static partial void LogNoSePudo(ILogger logger, Guid tenant, string motivo);
}

/// <summary>
/// Sin Identidad configurada (<c>Flotas:Identidad:Address</c> vacío): ninguna compañía tiene Flotas, salvo
/// <c>Flotas:Identidad:SimularSuscripcionActiva=true</c> explícito (nunca por el nombre del ambiente: los tres corren como
/// Development).
/// </summary>
internal sealed class ProductosSinIdentidad(bool simularActiva) : IProductosHabilitados
{
    public Task<bool> FlotasHabilitadoAsync(Guid tenant, CancellationToken ct) => Task.FromResult(simularActiva);
}

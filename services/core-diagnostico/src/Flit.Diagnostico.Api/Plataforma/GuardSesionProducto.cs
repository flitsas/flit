using System.Globalization;
using System.Security.Claims;
using Flit.Identidad.Grpc.V1;
using Flit.Platform.Sdk.Authentication;
using Flit.Platform.Sdk.Tenancy;
using Grpc.Core;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Diagnostico.Api.Plataforma;

/// <summary>
/// HU #14872 H-01b (ADR-0089): token humano con aud=diagnostico emitido antes de suspender al usuario en Diagnóstico → 401
/// <c>SESSION_INVALID</c>. No usa el corte global de permisos (no afecta Trámites). Los clientes de servicio no pasan por aquí.
/// </summary>
internal sealed partial class GuardSesionProducto(RequestDelegate siguiente, string prefijo, ILogger<GuardSesionProducto> logger)
{
    public const string CodigoSesionInvalida = "SESSION_INVALID";

    public async Task InvokeAsync(
        HttpContext context,
        ICorteSesionProducto cortes,
        IPlatformTenantAccessor tenants)
    {
        if (!context.Request.Path.StartsWithSegments(prefijo, StringComparison.OrdinalIgnoreCase))
        {
            await siguiente(context).ConfigureAwait(false);
            return;
        }

        var user = context.User;
        if (user.Identity?.IsAuthenticated != true || PlatformPrincipal.IsService(user))
        {
            await siguiente(context).ConfigureAwait(false);
            return;
        }

        var empresa = tenants.Current.TenantId;
        if (!Guid.TryParse(user.FindFirstValue("sub"), out var usuarioId) || empresa is not { } tenantId)
        {
            await siguiente(context).ConfigureAwait(false);
            return;
        }

        if (!long.TryParse(user.FindFirstValue("iat"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var iatUnix))
        {
            await siguiente(context).ConfigureAwait(false);
            return;
        }

        var corte = await cortes.CorteUnixSegundosAsync(tenantId, usuarioId, context.RequestAborted).ConfigureAwait(false);
        if (corte is > 0 && iatUnix < corte)
        {
            LogCortada(logger, tenantId, usuarioId);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(
                new { code = CodigoSesionInvalida, error = "Tu acceso a Diagnóstico fue suspendido. Vuelve a iniciar sesión." },
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await siguiente(context).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sesión de Diagnóstico cortada por suspensión de producto (empresa {Empresa}, usuario {Usuario}).")]
    private static partial void LogCortada(ILogger logger, Guid empresa, Guid usuario);
}

/// <summary>Corte de sesión por producto vía Identidad (caché corta por empresa+usuario).</summary>
public interface ICorteSesionProducto
{
    Task<long?> CorteUnixSegundosAsync(Guid tenantId, Guid userId, CancellationToken ct);
}

internal sealed partial class CorteSesionProductoIdentidad(
    IdentidadService.IdentidadServiceClient? cliente,
    IMemoryCache cache,
    ILogger<CorteSesionProductoIdentidad> logger) : ICorteSesionProducto
{
    private static readonly TimeSpan Vigencia = TimeSpan.FromSeconds(30);

    public async Task<long?> CorteUnixSegundosAsync(Guid tenantId, Guid userId, CancellationToken ct)
    {
        if (cliente is null)
            return null;

        var clave = (nameof(CorteSesionProductoIdentidad), tenantId, userId);
        if (cache.TryGetValue(clave, out long? enCache))
            return enCache;

        long? corte = null;
        try
        {
            var r = await cliente.ObtenerCorteSesionProductoAsync(
                new ObtenerCorteSesionProductoRequest { UsuarioId = userId.ToString(), Producto = ProductosHabilitadosIdentidad.Producto },
                new Metadata { { "x-flit-tenant-id", tenantId.ToString() } },
                cancellationToken: ct).ConfigureAwait(false);
            corte = r.CorteUnixSegundos > 0 ? r.CorteUnixSegundos : null;
        }
        // Cualquier falla de Identidad (caída, plazo, método no implementado, token de servicio rechazado o sin respuesta, que
        // Grpc.Net.Client envuelve en RpcException, o la red) deja pasar la petición: el corte por producto no puede tumbar
        // rutas que no dependen de él (p. ej. el 503 IDENTIDAD_NO_DISPONIBLE del backoffice). La cancelación del cliente se propaga.
        catch (Exception ex) when (ex is RpcException or HttpRequestException && !ct.IsCancellationRequested)
        {
            LogIdentidadNoDisponible(logger, ex is RpcException rpc ? rpc.StatusCode.ToString() : ex.GetType().Name);
            return null;
        }

        cache.Set(clave, corte, Vigencia);
        return corte;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo consultar el corte de sesión por producto en Identidad ({Estado}); se permite la petición.")]
    private static partial void LogIdentidadNoDisponible(ILogger logger, string estado);
}

public static class GuardSesionProductoExtensions
{
    public static IServiceCollection AddCorteSesionProductoDiagnostico(this IServiceCollection services, IConfiguration configuration)
    {
        if (configuration[GuardSuscripcionExtensions.IdentidadAddressKey] is { Length: > 0 })
        {
            services.TryAddSingleton<ICorteSesionProducto, CorteSesionProductoIdentidad>();
        }
        else
        {
            services.TryAddSingleton<ICorteSesionProducto, CorteSesionProductoSinIdentidad>();
        }

        return services;
    }

    public static WebApplication UseGuardSesionProducto(this WebApplication app, string prefijo)
    {
        app.UseMiddleware<GuardSesionProducto>(prefijo);
        return app;
    }

    private sealed class CorteSesionProductoSinIdentidad : ICorteSesionProducto
    {
        public Task<long?> CorteUnixSegundosAsync(Guid tenantId, Guid userId, CancellationToken ct) => Task.FromResult<long?>(null);
    }
}
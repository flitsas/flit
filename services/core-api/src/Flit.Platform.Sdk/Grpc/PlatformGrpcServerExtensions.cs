using Grpc.AspNetCore.Server;
using Microsoft.AspNetCore.Routing;

namespace Flit.Platform.Sdk.Grpc;

/// <summary>Servidor gRPC de un servicio de FLIT (HU #13337): errores del §10, salud estándar y reflection solo en DEV.</summary>
public static class PlatformGrpcServerExtensions
{
    public static IGrpcServerBuilder AddFlitGrpcServer(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var grpc = services.AddGrpc(options =>
        {
            options.Interceptors.Add<PlatformErrorInterceptor>();
            // Certificados Kyverum / PDFs por gRPC: el default (~4 MB) omitía adjuntos > 4 MB en el FUR.
            options.MaxReceiveMessageSize = PlatformGrpcLimits.MaxMessageBytes;
            options.MaxSendMessageSize = PlatformGrpcLimits.MaxMessageBytes;
        });
        // Estado en el momento de la consulta (sin esperar al publicador periódico) y un chequeo de vida propio; cada
        // servicio agrega los suyos (base, broker) al mismo builder de health checks.
        services.AddGrpcHealthChecks(options => options.UseHealthChecksCache = false)
            .AddCheck("vivo", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy());
        services.AddGrpcReflection();
        return grpc;
    }

    /// <summary>
    /// Exige token de servicio con <paramref name="scope"/>, audiencia <paramref name="audience"/> y empresa en la
    /// metadata para cada método de <typeparamref name="TService"/> (<see cref="PlatformServiceCallInterceptor"/>).
    /// </summary>
    public static IGrpcServerBuilder RequireServiceToken<TService>(this IGrpcServerBuilder builder, string scope, string audience)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        return builder.AddServiceOptions<TService>(options => options.Interceptors.Add<PlatformServiceCallInterceptor>(scope, audience));
    }

    /// <summary>
    /// Como <see cref="RequireServiceToken{TService}"/>, pero para un servicio global que responde por todas las empresas:
    /// no exige <c>x-flit-tenant-id</c>. Úsese solo con un scope propio, que nadie tenga por defecto.
    /// </summary>
    public static IGrpcServerBuilder RequireServiceTokenSinEmpresa<TService>(this IGrpcServerBuilder builder, string scope, string audience)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        return builder.AddServiceOptions<TService>(options => options.Interceptors.Add<PlatformServiceCallInterceptor>(scope, audience, false));
    }

    /// <summary><c>grpc.health.v1.Health</c> siempre; reflection solo en Development (contrato v1.3 §6.1).</summary>
    public static void MapFlitGrpcPlatform(this IEndpointRouteBuilder endpoints, IHostEnvironment environment, string? requireHost = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(environment);
        var health = endpoints.MapGrpcHealthChecksService();
        if (requireHost is not null)
            health.RequireHost(requireHost);

        if (environment.IsDevelopment())
        {
            var reflection = endpoints.MapGrpcReflectionService();
            if (requireHost is not null)
                reflection.RequireHost(requireHost);
        }
    }
}

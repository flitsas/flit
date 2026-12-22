using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Flit.Api.RateLimiting;

/// <summary>
/// Bug #14912 — policy <c>visor-documento</c> de <c>GET /api/v1/visor-documento/{ticket}/{nombre}</c> (anónimo): ventana fija por
/// IP del cliente (<see cref="VisorDocumentoClientIp"/>: cuenta desde la derecha, no confía en el primer hop falsificable), <c>VisorDocumento:RequestsPerIpPerMinute</c> (120 por defecto: el
/// visor del navegador pide el PDF varias veces —ver, descargar, imprimir, rangos— por cada apertura). 429 sin cuerpo.
/// </summary>
public static class VisorDocumentoRateLimit
{
    public const string PolicyName = "visor-documento";

    private const int DefaultRequestsPerIpPerMinute = 120;

    public static IServiceCollection AddVisorDocumentoRateLimiter(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddRateLimiter(limiterOptions =>
        {
            limiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            limiterOptions.AddPolicy(PolicyName, httpContext =>
            {
                var permitLimit = httpContext.RequestServices.GetRequiredService<IConfiguration>()
                    .GetValue("VisorDocumento:RequestsPerIpPerMinute", DefaultRequestsPerIpPerMinute);

                return RateLimitPartition.GetFixedWindowLimiter(
                    VisorDocumentoClientIp.Resolve(httpContext),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, permitLimit),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    });
            });
        });

        return services;
    }
}

using Flit.Consultas.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Flotas.Api.Modulos.Verificacion;

/// <summary>
/// Registro del cliente de core-consultas: con <see cref="FuenteRuntIntempo.ClaveDireccion"/> (URL http o https) conecta la verificación en el
/// RUNT; sin ella queda <see cref="SinRunt"/> y el endpoint responde 409. Una dirección que no es URL o un deadline que no es positivo impiden arrancar.
/// </summary>
internal static class RegistroFuenteRunt
{
    public static IServiceCollection AddFuenteRunt(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var segundos = configuration.GetValue(FuenteRuntIntempo.ClaveDeadline, FuenteRuntIntempo.DeadlinePorDefectoSegundos);
        if (segundos <= 0)
            throw new InvalidOperationException($"core-flotas no puede arrancar: {Variable(FuenteRuntIntempo.ClaveDeadline)} debe ser mayor que 0 (valor actual: {segundos}).");
        var direccion = configuration[FuenteRuntIntempo.ClaveDireccion]?.Trim();
        if (string.IsNullOrEmpty(direccion))
        {
            services.TryAddSingleton<IFuenteRunt, SinRunt>();
            return services;
        }

        if (!Uri.TryCreate(direccion, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException($"core-flotas no puede arrancar: {Variable(FuenteRuntIntempo.ClaveDireccion)} no es una URL http o https (p. ej. http://core-consultas:8084).");
        services.AddFlitGrpcClient<RuntIntempoService.RuntIntempoServiceClient>(configuration, uri, FuenteRuntIntempo.Scope, o => o.Deadline = TimeSpan.FromSeconds(segundos));
        services.TryAddScoped<IFuenteRunt, FuenteRuntIntempo>();
        return services;
    }

    private static string Variable(string clave) => clave.Replace(":", "__", StringComparison.Ordinal);
}

using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Platform.Sdk.IaConsumo;
using Microsoft.Extensions.Options;

namespace Flit.Comparendos.Api.Modulos.Buzon.Asociacion;

/// <summary>Épica #14915: asociación de correos y lectura del adjunto (HUs #15037, #15039). Dueña: s5-asociacion-adjunto.</summary>
public static class RegistroAsociacion
{
    public const string ClienteHttpLectura = "lectura-respuesta-dp";
    public const string ClaveModelo = "Comparendos:Buzon:Lectura:Modelo";
    public const string ModeloPorDefecto = "claude-haiku-5-5";

    public static IServiceCollection AddAsociacionRespuestas(this IServiceCollection services, IConfiguration configuration, bool simulacion)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.Configure<OpcionesAsociacion>(configuration.GetSection(OpcionesAsociacion.Seccion));
        services.AddScoped<AsociadorRespuesta>();
        services.AddScoped<BuzonCartas>();

        // Segunda vuelta B2: PDF por enlace, con su propio cliente HTTP endurecido (sin proxy, sin redirecciones, IP validada al conectar).
        services.AddSingleton<IResolutorDns, ResolutorDnsSistema>();
        services.AddHttpClient(DescargaPdfEnlace.ClienteHttp, h => h.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(sp => DescargaPdfEnlace.Manejador(sp.GetRequiredService<IResolutorDns>()))
            .RemoveAllLoggers(); // la ruta del enlace puede llevar un token: no va a los logs
        services.AddScoped(sp => new DescargaPdfEnlace(sp.GetRequiredService<IHttpClientFactory>().CreateClient(DescargaPdfEnlace.ClienteHttp), sp.GetRequiredService<IResolutorDns>()));
        services.AddScoped<IAsociadorRespuesta>(sp => sp.GetRequiredService<AsociadorRespuesta>());

        // Lectura del adjunto: el mismo proveedor que el OCR (si hay llave), pero con un registro de consumo SIN textos
        // (el prompt lleva el cuerpo del correo y la respuesta, documentos). Sin llave: simulado en local/DEV; nada fuera.
        var modelo = configuration[ClaveModelo] is { Length: > 0 } m ? m : ModeloPorDefecto;
        if (configuration[$"{OpcionesAnthropic.Seccion}:ApiKey"] is { Length: > 0 })
        {
            services.AddHttpClient(ClienteHttpLectura, h => h.Timeout = TimeSpan.FromMinutes(3));
            services.AddScoped<ILectorRespuestaDp>(sp => new LectorRespuestaDp(
                new ProveedorOcrAnthropic(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient(ClienteHttpLectura),
                    sp.GetRequiredService<IOptions<OpcionesAnthropic>>(),
                    new RegistradorSinTexto(sp.GetService<IIaConsumoRegistrador>())),
                modelo));
        }
        else if (simulacion)
            services.AddSingleton<ILectorRespuestaDp, LectorRespuestaSimulado>();
        else
            services.AddSingleton<ILectorRespuestaDp, LectorRespuestaNoConfigurado>();
        return services;
    }
}

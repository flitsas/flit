using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Buzon.Asociacion;

/// <summary>Épica #14915: asociación de correos y lectura del adjunto. Dueña: s5-asociacion-adjunto.</summary>
public static class RegistroAsociacion
{
    public static IServiceCollection AddAsociacionRespuestas(this IServiceCollection services, IConfiguration configuration, bool simulacion)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _ = simulacion;
        services.AddScoped<IAsociadorRespuesta, AsociadorPendiente>();
        return services;
    }
}

/// <summary>F0: marcador hasta que s5 implemente la asociación. Todo queda sin asociar.</summary>
public sealed class AsociadorPendiente : IAsociadorRespuesta
{
    public Task<ResultadoAsociacion> AsociarAsync(Guid correoId, CancellationToken ct) =>
        Task.FromResult(new ResultadoAsociacion(EstadoCorreoEntrante.SinAsociar, null, null, null, null, "Asociación pendiente de implementar."));
}

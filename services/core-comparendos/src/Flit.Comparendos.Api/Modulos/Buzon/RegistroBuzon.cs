using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Buzon;

/// <summary>Épica #14915: servicios del buzón. Dueña: s3-buzon-correo (lector, clasificador, trabajo de lectura).</summary>
public static class RegistroBuzon
{
    public static IServiceCollection AddBuzon(this IServiceCollection services, IConfiguration configuration, bool simulacion)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _ = simulacion;
        services.AddScoped<IBuzonCorreo, BuzonNoConectado>();
        services.AddScoped<IClasificadorCorreo, ClasificadorPendiente>();
        return services;
    }
}

/// <summary>Sin credenciales: no lee nada y lo dice.</summary>
public sealed class BuzonNoConectado : IBuzonCorreo
{
    public bool Conectado => false;
    public Task<LecturaBuzon> LeerNuevosAsync(string? cursor, CancellationToken ct) => Task.FromResult(new LecturaBuzon([], cursor));
    public Task<byte[]> DescargarAdjuntoAsync(string messageId, string idAdjunto, CancellationToken ct) =>
        throw new InvalidOperationException("El buzón de respuestas no está conectado.");
}

/// <summary>F0: marcador hasta que s3 implemente la clasificación.</summary>
public sealed class ClasificadorPendiente : IClasificadorCorreo
{
    public Task<ClasificacionCorreo> ClasificarAsync(MensajeBuzon mensaje, CancellationToken ct) => Task.FromResult(ClasificacionCorreo.SinClasificar);
}

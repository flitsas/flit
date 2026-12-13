using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Buzon;

/// <summary>
/// Épica #14915: servicios del buzón. Dueña: s3-buzon-correo (lector, clasificador, trabajo de lectura).
/// Con credenciales (Comparendos:Buzon:TenantId/ClientId y ClientSecret o certificado) se lee el buzón real; sin ellas, en
/// simulación se leen las muestras anonimizadas y fuera de simulación el buzón queda «no conectado».
/// </summary>
public static class RegistroBuzon
{
    public const string Seccion = "Comparendos:Buzon";

    public static IServiceCollection AddBuzon(this IServiceCollection services, IConfiguration configuration, bool simulacion)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var opciones = configuration.GetSection(Seccion).Get<OpcionesBuzon>() ?? new OpcionesBuzon();
        services.AddSingleton(opciones);
        services.AddSingleton<TokenGraph>();
        services.AddHttpClient(BuzonGraph.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(60));

        if (opciones.TieneCredenciales)
        {
            services.AddScoped<IBuzonCorreo>(sp => new BuzonGraph(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient(BuzonGraph.HttpClientName),
                sp.GetRequiredService<TokenGraph>(), opciones, sp.GetRequiredService<TimeProvider>()));
        }
        else if (simulacion)
        {
            services.AddSingleton<IBuzonCorreo>(_ => string.IsNullOrWhiteSpace(opciones.CarpetaMuestras)
                ? BuzonSimulado.DesdeMuestrasIncrustadas()
                : BuzonSimulado.DesdeCarpeta(opciones.CarpetaMuestras));
        }
        else
        {
            services.AddScoped<IBuzonCorreo, BuzonNoConectado>();
        }

        services.AddScoped<IClasificadorCorreo>(_ => new ClasificadorReglas(opciones));
        services.AddScoped<IEstadoBuzon, EstadoBuzon>();
        services.AddScoped<Trabajos.IEjecutorTrabajo, LecturaBuzonDp>();
        return services;
    }
}

/// <summary>Configuración del buzón (variables de entorno Comparendos__Buzon__*). Los secretos nunca van al repositorio.</summary>
public sealed class OpcionesBuzon
{
    /// <summary>Directorio (tenant) de la cuenta de correo de FLIT.</summary>
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Certificado PFX en base64 (alternativa al secreto) y su clave.</summary>
    public string? CertificadoBase64 { get; set; }
    public string? CertificadoClave { get; set; }

    /// <summary>Buzón compartido con V1: solo se lee.</summary>
    public string Buzon { get; set; } = "tramitesvehiculos@flitsas.com";

    /// <summary>En la primera lectura (sin cursor) solo se traen los correos de estos últimos días.</summary>
    public int DiasIniciales { get; set; } = 7;

    /// <summary>Páginas (de hasta 50 correos) por lectura; lo que falte sigue en la próxima con el cursor.</summary>
    public int PaginasPorLectura { get; set; } = 10;

    /// <summary>Simulación: carpeta con .eml en vez de las muestras incrustadas.</summary>
    public string? CarpetaMuestras { get; set; }

    /// <summary>Dominios o direcciones cuyo tráfico es ajeno a los DP (V1 de trámites): no se guarda.</summary>
    public List<string> RemitentesRuido { get; set; } = ["flitsas.com"];

    /// <summary>Expresiones (sobre el asunto y el comienzo del cuerpo) del tráfico de trámites de V1: no se guarda.</summary>
    public List<string> AsuntosRuido { get; set; } = [@"\bFT\d-\d{5,}\b"];

    public bool TieneCredenciales =>
        !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId) &&
        (!string.IsNullOrWhiteSpace(ClientSecret) || !string.IsNullOrWhiteSpace(CertificadoBase64));
}

/// <summary>Sin credenciales: no lee nada y lo dice.</summary>
public sealed class BuzonNoConectado : IBuzonCorreo
{
    public bool Conectado => false;
    public Task<LecturaBuzon> LeerNuevosAsync(string? cursor, CancellationToken ct) => Task.FromResult(new LecturaBuzon([], cursor));
    public Task<byte[]> DescargarAdjuntoAsync(string messageId, string idAdjunto, CancellationToken ct) =>
        throw new InvalidOperationException("El buzón de respuestas no está conectado.");
}

/// <summary>Se mantiene por compatibilidad con F0; el registro usa <see cref="ClasificadorReglas"/>.</summary>
public sealed class ClasificadorPendiente : IClasificadorCorreo
{
    public Task<ClasificacionCorreo> ClasificarAsync(MensajeBuzon mensaje, CancellationToken ct) => Task.FromResult(ClasificacionCorreo.SinClasificar);
}

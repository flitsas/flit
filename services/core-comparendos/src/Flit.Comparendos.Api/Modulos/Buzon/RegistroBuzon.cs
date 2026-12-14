using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Buzon;

/// <summary>
/// Épica #14915: servicios del buzón. Dueña: s3-buzon-correo (lector, clasificador, trabajo de lectura).
/// Con credenciales (Comparendos:Buzon:TenantId/ClientId y ClientSecret o certificado) y la dirección (Comparendos:Buzon:Buzon)
/// se lee el buzón real; sin ellas, en simulación se leen las muestras anonimizadas y fuera de simulación el buzón queda
/// «no conectado».
/// HU #15050: el buzón de producción (<see cref="OpcionesBuzon.BuzonProduccion"/>) solo se lee con
/// <c>Comparendos:Buzon:Produccion=true</c> (PDN, sin restricción) o con <c>Comparendos:Buzon:SoloRemitentes</c> no vacía
/// (QA/DEV: solo los correos de esas direcciones; el resto es ruido). Sin ninguna de las dos queda «no conectado» con un
/// aviso en el log. Ver README del servicio.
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

        if (opciones.TieneCredenciales && opciones.EsBuzonProduccionSinPermiso)
        {
            // HU #15050: credenciales válidas, pero el buzón de producción en un ambiente sin la marca: no se lee.
            services.AddScoped<IBuzonCorreo>(sp =>
            {
                RegistroBuzonLog.ProduccionBloqueadoUnaVez(sp.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RegistroBuzon)));
                return new BuzonNoConectado();
            });
        }
        else if (opciones.TieneCredenciales)
        {
            services.AddScoped<IBuzonCorreo>(sp =>
            {
                if (opciones.Produccion && opciones.Restringido)
                    RegistroBuzonLog.ProduccionRestringidaUnaVez(sp.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RegistroBuzon)));
                return new BuzonGraph(sp.GetRequiredService<IHttpClientFactory>().CreateClient(BuzonGraph.HttpClientName),
                    sp.GetRequiredService<TokenGraph>(), opciones, sp.GetRequiredService<TimeProvider>(),
                    new FiltroPrevioBuzon(opciones, sp.GetService<Persistence.ComparendosDb>()));
            });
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

    /// <summary>
    /// Dirección del buzón que se lee (solo lectura). Vacío por defecto: sin dirección no se conecta. PDN:
    /// <see cref="BuzonProduccion"/> (compartido con V1) con <see cref="Produccion"/>=true; DEV/QA: un buzón de pruebas.
    /// </summary>
    public string Buzon { get; set; } = string.Empty;

    /// <summary>El buzón real de respuestas de los organismos (PDN). Nunca se lee desde DEV/QA.</summary>
    public const string BuzonProduccion = "tramitesvehiculos@flitsas.com";

    /// <summary>Marca explícita de producción: lee <see cref="BuzonProduccion"/> sin restricción. Solo en PDN.</summary>
    public bool Produccion { get; set; }

    /// <summary>
    /// QA/DEV (decisión 2026-12-14): direcciones EXACTAS de los probadores. Si trae alguna, solo se procesan los correos de
    /// esas direcciones y todo lo demás es ruido (no se guarda, no se baja, no va a la lectura ni enseña nada); esos remitentes
    /// no caen en el filtro de <see cref="RemitentesRuido"/>. Vacía (PDN): sin restricción.
    /// </summary>
    public List<string> SoloRemitentes { get; set; } = [];

    /// <summary>Hay lista de probadores (modo restringido).</summary>
    public bool Restringido => SoloRemitentes.Any(r => !string.IsNullOrWhiteSpace(r));

    /// <summary>La dirección es una de <see cref="SoloRemitentes"/> (exacta, sin importar mayúsculas).</summary>
    public bool EsRemitentePermitido(string? remitente)
    {
        var r = (remitente ?? string.Empty).Trim().Trim('<', '>');
        return SoloRemitentes.Any(p => !string.IsNullOrWhiteSpace(p) && string.Equals(p.Trim(), r, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>En la primera lectura (sin cursor) solo se traen los correos de estos últimos días.</summary>
    public int DiasIniciales { get; set; } = 7;

    /// <summary>
    /// Ronda 3: cada lectura vuelve a mirar este margen antes de la última fecha leída (correos que llegan con la hora un poco
    /// atrás o que se mueven de una carpeta excluida). Lo repetido lo descarta el Message-ID.
    /// </summary>
    public int SolapeMinutos { get; set; } = 60;

    /// <summary>Ronda 5: espera base entre reintentos ante 429/5xx (se duplica; con Retry-After manda la API, hasta 20 s).</summary>
    public int EsperaReintentoMs { get; set; } = 1000;

    /// <summary>Páginas (de hasta 50 correos) por lectura; lo que falte sigue en la próxima con el cursor.</summary>
    public int PaginasPorLectura { get; set; } = 10;

    /// <summary>Simulación: carpeta con .eml en vez de las muestras incrustadas.</summary>
    public string? CarpetaMuestras { get; set; }

    /// <summary>Dominios o direcciones cuyo tráfico es ajeno a los DP (V1 de trámites): no se guarda.</summary>
    /// <remarks>
    /// Ronda 3: por defecto también la cuenta desde la que Renting manda los avisos a conductores (llega copia a este buzón,
    /// decenas al día). La configuración SUMA a esta lista (no la reemplaza).
    /// </remarks>
    public List<string> RemitentesRuido { get; set; } = ["flitsas.com", "tramitesvehiculos@rentingcolombia.com"];

    /// <summary>Expresiones (sobre el asunto y el comienzo del cuerpo) del tráfico de trámites de V1: no se guarda.</summary>
    /// <remarks>
    /// Ronda 3: también las plantillas de los avisos de fotomulta a conductores, ANCLADAS al comienzo del asunto (una
    /// respuesta de un organismo que mencione «fotomulta» más adelante no cae aquí).
    /// </remarks>
    public List<string> AsuntosRuido { get; set; } =
    [
        @"\bFT\d-\d{5,}\b",
        @"^\s*Informaci[oó]n\s+sobre\s+la\s+fotomulta\b",
        @"^\s*(Primer|Segundo|Tercer|[UÚ]ltimo)\s+aviso\s+(de\s+)?(la\s+)?fotomulta\b",
        @"^\s*Recordatorio\s+(de\s+)?pago\s+(de\s+)?(la\s+)?fotomulta\b",
    ];

    public bool EsBuzonProduccionSinPermiso =>
        !Produccion && !Restringido && string.Equals(Buzon.Trim(), BuzonProduccion, StringComparison.OrdinalIgnoreCase);

    public bool TieneCredenciales =>
        !string.IsNullOrWhiteSpace(Buzon) && !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId) &&
        (!string.IsNullOrWhiteSpace(ClientSecret) || !string.IsNullOrWhiteSpace(CertificadoBase64));
}

internal static partial class RegistroBuzonLog
{
    private static int _avisado;

    private static int _avisadoRestringida;

    /// <summary>JULES: Produccion=true con SoloRemitentes pierde las respuestas reales sin decir nada.</summary>
    public static void ProduccionRestringidaUnaVez(ILogger logger)
    {
        if (Interlocked.Exchange(ref _avisadoRestringida, 1) == 0)
            ProduccionRestringida(logger);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Buzón de respuestas: Comparendos:Buzon:Produccion=true y Comparendos:Buzon:SoloRemitentes están puestos a la vez; solo se procesan los remitentes de la lista y las respuestas reales de los organismos se ignoran. En PDN la lista debe ir vacía.")]
    public static partial void ProduccionRestringida(ILogger logger);

    public static void ProduccionBloqueadoUnaVez(ILogger logger)
    {
        if (Interlocked.Exchange(ref _avisado, 1) == 0)
            ProduccionBloqueado(logger);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Buzón de respuestas: la dirección configurada es la de producción y este ambiente no tiene Comparendos:Buzon:Produccion=true ni Comparendos:Buzon:SoloRemitentes; no se lee. En DEV/QA configure SoloRemitentes con los probadores.")]
    public static partial void ProduccionBloqueado(ILogger logger);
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

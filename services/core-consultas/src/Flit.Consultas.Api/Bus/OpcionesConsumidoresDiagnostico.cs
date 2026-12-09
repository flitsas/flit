using Flit.Platform.Sdk.Messaging;

namespace Flit.Consultas.Api.Bus;

/// <summary>Mensajes que una cola atiende a la vez y los que tiene en vuelo (ADR-0075, D1).</summary>
internal sealed record ColaConsumidor(ushort Concurrencia, ushort Prefetch)
{
    /// <summary>Aplica la concurrencia, el prefetch y los productores permitidos a la suscripción del SDK.</summary>
    public void Aplicar(PlatformConsumerOptions consumidor, IEnumerable<string> productoresPermitidos)
    {
        ArgumentNullException.ThrowIfNull(consumidor);
        ArgumentNullException.ThrowIfNull(productoresPermitidos);
        consumidor.Concurrencia = Concurrencia;
        consumidor.Prefetch = Prefetch;
        foreach (var productor in productoresPermitidos)
            consumidor.ProductoresPermitidos.Add(productor);
    }
}

/// <summary>
/// Configuración de los consumidores de trabajos del diagnóstico (ADR-0075), sección <see cref="Seccion"/>:
/// <list type="bullet">
/// <item><see cref="Lote"/> (cola <c>consultas.diagnostico</c>): Concurrencia 8 / Prefetch 16. <see cref="Express"/> (cola
/// <c>consultas.diagnostico-express</c>): 4 / 8. <see cref="Impuesto"/> (cola <c>consultas.diagnostico-impuesto</c>): 8 / 16, para
/// mandar varias placas al scraper sin esperar a que termine la anterior. <see cref="ImpuestoExpress"/>: 1 / 1. <see cref="Runt"/> (cola
/// <c>consultas.diagnostico-runt</c>, enmienda Q-RUNT): 2 / 4. Concurrencia al
/// menos 1 y no mayor que el prefetch (lo exige el SDK).</item>
/// <item><see cref="ProductoresPermitidos"/>: por defecto y si la lista llega vacía, <c>["diagnostico"]</c> (Q3 = 3a). La
/// configuración puede cambiar quién (las pruebas usan su propio usuario del broker) pero nunca dejarla abierta a cualquiera.</item>
/// <item><see cref="TiempoMaximo"/>: el tope de UNA ejecución (el deadline que hoy pone Diagnóstico a su llamada gRPC, 90 s por
/// defecto); vencido, el resultado es ERROR <c>DeadlineExceeded</c>.</item>
/// </list>
/// Un valor inválido impide arrancar y dice qué variable de entorno corregir.
/// </summary>
/// <example>
/// <code>
/// var opciones = OpcionesConsumidoresDiagnostico.Desde(builder.Configuration);
/// services.AddFlitConsumer&lt;...&gt;(..., o => opciones.Lote.Aplicar(o, opciones.ProductoresPermitidos));
/// </code>
/// </example>
internal sealed class OpcionesConsumidoresDiagnostico
{
    public const string Seccion = "Consultas:Diagnostico";

    public const int TiempoMaximoPorDefectoSegundos = 90;

    /// <summary>El único productor de estos trabajos (usuario del broker de core-diagnostico).</summary>
    public const string ProductorDiagnostico = "diagnostico";

    public TimeSpan TiempoMaximo { get; init; } = TimeSpan.FromSeconds(TiempoMaximoPorDefectoSegundos);

    /// <summary>Tope por fuente. El impuesto espera al portal; el resto sigue en <see cref="TiempoMaximo"/>.</summary>
    public IReadOnlyDictionary<string, TimeSpan> TiempoMaximoPorFuente { get; init; } =
        new Dictionary<string, TimeSpan>(StringComparer.Ordinal) { [FuentesBus.Impuesto] = TimeSpan.FromSeconds(300) };

    public TimeSpan TiempoDe(string fuente) =>
        TiempoMaximoPorFuente.TryGetValue(fuente, out var propio) ? propio : TiempoMaximo;

    public ColaConsumidor Lote { get; init; } = new(8, 16);

    public ColaConsumidor Express { get; init; } = new(4, 8);

    /// <summary>Impuesto en lote: hasta 8 placas a la vez hacia el scraper. Cada una espera su propio resultado.</summary>
    public ColaConsumidor Impuesto { get; init; } = new(8, 16);

    /// <summary>Impuesto en Express: una consulta a la vez, sin esperar detrás de los lotes.</summary>
    public ColaConsumidor ImpuestoExpress { get; init; } = new(1, 1);

    /// <summary>
    /// RUNT de vehículo de los lotes (enmienda Q-RUNT): con <c>LimitadorIntempo</c> en 1, dos espacios bastan para tener siempre un
    /// trabajo listo; más solo retienen conexiones de base.
    /// </summary>
    public ColaConsumidor Runt { get; init; } = new(2, 4);

    public IReadOnlyList<string> ProductoresPermitidos { get; init; } = [ProductorDiagnostico];

    /// <summary>Lee y valida la sección; lanza <see cref="InvalidOperationException"/> si el servicio no debe arrancar.</summary>
    public static OpcionesConsumidoresDiagnostico Desde(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var segundos = configuration.GetValue($"{Seccion}:TiempoMaximoSegundos", TiempoMaximoPorDefectoSegundos);
        if (segundos <= 0)
            throw Invalida("TiempoMaximoSegundos", "debe ser mayor que 0", segundos);

        var productores = configuration.GetSection($"{Seccion}:ProductoresPermitidos").GetChildren()
            .Select(c => c.Value?.Trim())
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => p!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return new OpcionesConsumidoresDiagnostico
        {
            TiempoMaximo = TimeSpan.FromSeconds(segundos),
            TiempoMaximoPorFuente = TiemposPorFuente(configuration),
            Lote = Cola(configuration, "Lote", new ColaConsumidor(8, 16)),
            Express = Cola(configuration, "Express", new ColaConsumidor(4, 8)),
            Impuesto = Cola(configuration, "Impuesto", new ColaConsumidor(8, 16)),
            ImpuestoExpress = Cola(configuration, "ImpuestoExpress", new ColaConsumidor(1, 1)),
            Runt = Cola(configuration, "Runt", new ColaConsumidor(2, 4)),
            ProductoresPermitidos = productores.Count > 0 ? productores : [ProductorDiagnostico],
        };
    }

    private static Dictionary<string, TimeSpan> TiemposPorFuente(IConfiguration configuration)
    {
        var tiempos = new Dictionary<string, TimeSpan>(StringComparer.Ordinal)
        {
            [FuentesBus.Impuesto] = TimeSpan.FromSeconds(300),
        };
        foreach (var hijo in configuration.GetSection($"{Seccion}:TiempoMaximoPorFuente").GetChildren())
        {
            if (!int.TryParse(hijo.Value, out var n) || n <= 0)
                throw Invalida($"TiempoMaximoPorFuente:{hijo.Key}", "debe ser mayor que 0", n);
            tiempos[hijo.Key] = TimeSpan.FromSeconds(n);
        }

        return tiempos;
    }

    private static ColaConsumidor Cola(IConfiguration configuration, string cola, ColaConsumidor porDefecto)
    {
        var concurrencia = configuration.GetValue($"{Seccion}:{cola}:Concurrencia", (int)porDefecto.Concurrencia);
        var prefetch = configuration.GetValue($"{Seccion}:{cola}:Prefetch", (int)porDefecto.Prefetch);
        if (concurrencia is < 1 or > ushort.MaxValue)
            throw Invalida($"{cola}:Concurrencia", "debe estar entre 1 y 65535", concurrencia);
        if (prefetch < concurrencia || prefetch > ushort.MaxValue)
            throw Invalida($"{cola}:Prefetch", $"debe estar entre la concurrencia ({concurrencia}) y 65535", prefetch);
        return new ColaConsumidor((ushort)concurrencia, (ushort)prefetch);
    }

    private static InvalidOperationException Invalida(string clave, string regla, int valor) => new(
        $"core-{ServicioSettings.Codigo} no puede arrancar: {$"{Seccion}:{clave}".Replace(":", "__", StringComparison.Ordinal)} {regla} (valor actual: {valor}).");
}

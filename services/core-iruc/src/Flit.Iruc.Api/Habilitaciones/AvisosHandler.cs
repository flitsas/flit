using System.Net;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Flit.Iruc.Api.Catalogo;
using Flit.Modules.Security.Domain.Auth;
using Flit.Platform.Sdk.Messaging;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Variables de la plantilla de avisos (HU #14852): <c>{{nombre}}</c>. Las desconocidas no se guardan; al armar el correo
/// cada valor se codifica para HTML (el nombre de un cliente nunca inyecta marcado).
/// </summary>
public static partial class VariablesAviso
{
    public static readonly IReadOnlyDictionary<string, string> Muestra = new Dictionary<string, string>
    {
        ["cliente"] = "Cliente Ejemplo SAS",
        ["servicio"] = "Consulta IRUC",
        ["umbral"] = "80",
        ["porcentaje"] = "80",
        ["consumido"] = "80",
        ["cupo"] = "100",
        ["restante"] = "20",
    };

    [GeneratedRegex(@"\{\{\s*([^{}]*?)\s*\}\}")]
    private static partial Regex Marca();

    /// <summary>Las variables usadas que no existen, sin repetir.</summary>
    public static IReadOnlyList<string> Desconocidas(string texto) =>
        [.. Marca().Matches(texto ?? string.Empty).Select(m => m.Groups[1].Value).Where(v => !Muestra.ContainsKey(v)).Distinct()];

    public static string Armar(string texto, IReadOnlyDictionary<string, string> valores, bool codificarHtml) =>
        Marca().Replace(texto ?? string.Empty, m =>
            valores.TryGetValue(m.Groups[1].Value, out var v) ? (codificarHtml ? WebUtility.HtmlEncode(v) : v) : string.Empty);
}

public sealed class GuardarPlantillaSolicitud
{
    public string? Asunto { get; init; }
    public string? Cuerpo { get; init; }
    public IReadOnlyList<string>? Destinatarios { get; init; }
}

public sealed record PlantillaVista(int Umbral, string Asunto, string Cuerpo, IReadOnlyList<string> Destinatarios, IReadOnlyList<string> Variables, bool EsPredeterminada);

public sealed record PrevisualizacionAviso(string Asunto, string Html);

public sealed record ResultadoDespacho(int Enviados, int Fallidos);

/// <summary>
/// Plantilla de avisos y su envío (HUs #14852 y #14854). Los avisos nacen pendientes junto con la consulta
/// (<see cref="ConsultaServicioHandler"/>); aquí se entregan por la outbox hacia core-notificaciones, en segundo plano. Un fallo
/// no toca la consulta del cliente: el aviso sigue pendiente y se reintenta con espera creciente; un envío bueno no se repite.
/// </summary>
public sealed class AvisosHandler(IAvisosRepositorio repositorio, IEmisorAvisos emisor, TimeProvider reloj, ILogger<AvisosHandler> logger, EmailAssetsConfig? assets = null)
{
    public const string Plantilla = "iruc.aviso-cupo";
    /// <summary>Remitente que ve la persona: el de FLIT, no el de Trámites. La dirección sale de la configuración de correo (info@).</summary>
    public const string NombreRemitente = "FLIT";
    private const int MaximoCorreos = 10;

    /// <summary>
    /// Arma el correo con el diseño de FLIT («Correos 2.0»): banner, título, el texto del aviso, la tarjeta con el cupo y el pie.
    /// </summary>
    public static string ArmarHtml(int umbral, string asunto, string cuerpoHtml, string cliente, string servicio, long consumido, long cupo, long restante, string? assetsBaseUrl)
    {
        var titulo = FlitEmailLayout.Titulo(
            umbral == EstadoDeCupo.UmbralAgotada ? "Cupo agotado" : "Cupo por agotarse",
            antetituloHtml: "IRUC · Servicio de consultas"); // texto fijo de FLIT, sin datos del usuario
        var origen = FlitEmailLayout.Parrafo(
            "Este aviso lo envía IRUC, el servicio de consultas de FLIT, porque tu compañía tiene un cupo habilitado. " +
            "Si no esperabas este mensaje, escribe a soporte.",
            centrado: false,
            margen: "16px 0 0");
        var tarjeta = FlitEmailLayout.TarjetaDetalle(
            "Detalle del cupo",
            [
                (FlitEmailLayout.Enc("Compañía"), FlitEmailLayout.Enc(cliente)),
                (FlitEmailLayout.Enc("Servicio"), FlitEmailLayout.Enc(servicio)),
                (FlitEmailLayout.Enc("Consultas usadas"), FlitEmailLayout.Enc($"{consumido} de {cupo}")),
                (FlitEmailLayout.Enc("Consultas que quedan"), FlitEmailLayout.Enc(restante.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            ]);
        var pie = FlitEmailLayout.PieFlit(assetsBaseUrl, FlitEmailLayout.SoporteEstandarHtml, politicaPrivacidad: true);
        return FlitEmailLayout.Documento(assetsBaseUrl, titulo, cuerpoHtml + tarjeta + origen, pie, asunto);
    }

    public static (string Asunto, string Cuerpo) Predeterminada(int umbral) => umbral == EstadoDeCupo.UmbralAgotada
        ? ("Cupo agotado: {{servicio}}", "<p>El cupo de <strong>{{servicio}}</strong> de {{cliente}} se agotó ({{consumido}} de {{cupo}} consultas). Recargue para seguir consultando.</p>")
        : ("Cupo por agotarse: {{servicio}}", "<p>{{cliente}} ha usado el {{porcentaje}} % del cupo de <strong>{{servicio}}</strong> ({{consumido}} de {{cupo}}). Consultas que quedan: {{restante}}.</p>");

    public async Task<ResultadoOperacion<PlantillaVista>> ObtenerAsync(int umbral, CancellationToken ct)
    {
        if (!UmbralValido(umbral))
            return ResultadoOperacion<PlantillaVista>.Falla(EstadoOperacion.Invalido, "umbral", "El umbral debe ser 80 o 100.");
        var p = await repositorio.ObtenerPlantillaAsync(umbral, ct).ConfigureAwait(false);
        if (p is not null)
            return ResultadoOperacion<PlantillaVista>.Ok(new PlantillaVista(umbral, p.Asunto, p.Cuerpo, p.ListaDestinatarios, [.. VariablesAviso.Muestra.Keys], false));
        var (asunto, cuerpo) = Predeterminada(umbral);
        return ResultadoOperacion<PlantillaVista>.Ok(new PlantillaVista(umbral, asunto, cuerpo, [], [.. VariablesAviso.Muestra.Keys], true));
    }

    public async Task<ResultadoOperacion<PlantillaVista>> GuardarAsync(int umbral, GuardarPlantillaSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        if (!UmbralValido(umbral))
            return ResultadoOperacion<PlantillaVista>.Falla(EstadoOperacion.Invalido, "umbral", "El umbral debe ser 80 o 100.");
        var errores = Validar(solicitud);
        if (errores.Count > 0)
            return new ResultadoOperacion<PlantillaVista>(EstadoOperacion.Invalido, default, errores);

        var destinatarios = solicitud.Destinatarios!.Select(d => d.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var p = await repositorio.ObtenerPlantillaAsync(umbral, ct).ConfigureAwait(false);
        if (p is null)
        {
            p = PlantillaAviso.Crear(umbral, solicitud.Asunto!, solicitud.Cuerpo!, destinatarios, usuario, reloj.GetUtcNow());
            repositorio.Agregar(p);
        }
        else
        {
            p.Actualizar(solicitud.Asunto!, solicitud.Cuerpo!, destinatarios, usuario, reloj.GetUtcNow());
        }

        await repositorio.GuardarAsync(ct).ConfigureAwait(false);
        return ResultadoOperacion<PlantillaVista>.Ok(new PlantillaVista(umbral, p.Asunto, p.Cuerpo, p.ListaDestinatarios, [.. VariablesAviso.Muestra.Keys], false));
    }

    /// <summary>Cómo queda el aviso con datos de muestra, sin guardar nada. Rechaza variables desconocidas igual que al guardar.</summary>
    public static ResultadoOperacion<PrevisualizacionAviso> Previsualizar(GuardarPlantillaSolicitud solicitud)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var errores = ValidarTexto(solicitud);
        if (errores.Count > 0)
            return new ResultadoOperacion<PrevisualizacionAviso>(EstadoOperacion.Invalido, default, errores);
        return ResultadoOperacion<PrevisualizacionAviso>.Ok(new PrevisualizacionAviso(
            VariablesAviso.Armar(solicitud.Asunto!, VariablesAviso.Muestra, codificarHtml: false),
            VariablesAviso.Armar(solicitud.Cuerpo!, VariablesAviso.Muestra, codificarHtml: true)));
    }

    /// <summary>
    /// Entrega los avisos pendientes cuyo turno ya llegó. Cada aviso es independiente: si uno falla, los demás siguen.
    /// </summary>
    public async Task<ResultadoDespacho> DespacharPendientesAsync(int maximo, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var pendientes = await repositorio.PendientesAsync(ahora, maximo, ct).ConfigureAwait(false);
        int enviados = 0, fallidos = 0;
        foreach (var aviso in pendientes)
        {
            try
            {
                var correos = await ArmarAsync(aviso, ct).ConfigureAwait(false);
                foreach (var correo in correos)
                    emisor.Enviar(correo);
                aviso.MarcarEnviado(ahora, correos.Count);
                enviados++;
            }
#pragma warning disable CA1031 // Cualquier fallo del envío deja el aviso pendiente; nunca tumba el ciclo ni la consulta.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                aviso.RegistrarFallo(ex.GetType().Name, ahora);
                IrucLog.AvisoNoEntregado(logger, aviso.Id, aviso.Intentos, ex);
                fallidos++;
            }
        }

        if (pendientes.Count > 0)
            await repositorio.GuardarAsync(ct).ConfigureAwait(false);
        return new ResultadoDespacho(enviados, fallidos);
    }

    private async Task<List<CorreoAviso>> ArmarAsync(AvisoCupo aviso, CancellationToken ct)
    {
        var h = await repositorio.ObtenerHabilitacionAsync(aviso.HabilitacionId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("La habilitación del aviso ya no existe.");
        var s = (await repositorio.ObtenerServicioAsync(h.ServicioId, ct).ConfigureAwait(false))
            ?? throw new InvalidOperationException("El servicio del aviso ya no existe.");
        var plantilla = await repositorio.ObtenerPlantillaAsync(aviso.Umbral, ct).ConfigureAwait(false);
        var (asuntoBase, cuerpoBase) = plantilla is null ? Predeterminada(aviso.Umbral) : (plantilla.Asunto, plantilla.Cuerpo);
        var consumido = aviso.Consumido;
        var valores = new Dictionary<string, string>
        {
            ["cliente"] = h.NombreCliente, ["servicio"] = s.Nombre, ["umbral"] = aviso.Umbral.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["porcentaje"] = aviso.Umbral.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["consumido"] = consumido.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["cupo"] = h.CupoTotal.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["restante"] = Math.Max(0, h.CupoTotal - consumido).ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var asunto = VariablesAviso.Armar(asuntoBase, valores, codificarHtml: false);
        var cuerpo = VariablesAviso.Armar(cuerpoBase, valores, codificarHtml: true);
        var html = ArmarHtml(aviso.Umbral, asunto, cuerpo, h.NombreCliente, s.Nombre, consumido, h.CupoTotal, Math.Max(0, h.CupoTotal - consumido), assets?.BaseUrl);

        var destinos = new List<string>(plantilla?.ListaDestinatarios ?? []);
        if (!string.IsNullOrWhiteSpace(h.CorreoAvisos))
            destinos.Add(h.CorreoAvisos);
        var unicos = destinos.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (unicos.Count == 0)
            throw new InvalidOperationException("El aviso no tiene destinatarios.");
        return [.. unicos.Select(email => new CorreoAviso(Plantilla, email, asunto, html, aviso.TenantId))];
    }

    private static bool UmbralValido(int umbral) => umbral is EstadoDeCupo.UmbralPorAgotarse or EstadoDeCupo.UmbralAgotada;

    private static Dictionary<string, string[]> ValidarTexto(GuardarPlantillaSolicitud s)
    {
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(s.Asunto) || s.Asunto.Trim().Length > 200)
            errores["asunto"] = ["El asunto es obligatorio (máximo 200 caracteres)."];
        else if (VariablesAviso.Desconocidas(s.Asunto) is { Count: > 0 } da)
            errores["asunto"] = [$"Variable desconocida: {string.Join(", ", da.Select(v => "{{" + v + "}}"))}."];
        if (string.IsNullOrWhiteSpace(s.Cuerpo) || s.Cuerpo.Trim().Length > 5000)
            errores["cuerpo"] = ["El cuerpo es obligatorio (máximo 5000 caracteres)."];
        else if (VariablesAviso.Desconocidas(s.Cuerpo) is { Count: > 0 } dc)
            errores["cuerpo"] = [$"Variable desconocida: {string.Join(", ", dc.Select(v => "{{" + v + "}}"))}."];
        return errores;
    }

    private static Dictionary<string, string[]> Validar(GuardarPlantillaSolicitud s)
    {
        var errores = ValidarTexto(s);
        if (s.Destinatarios is null or { Count: 0 })
            errores["destinatarios"] = ["Indique al menos un correo de operaciones."];
        else if (s.Destinatarios.Count > MaximoCorreos)
            errores["destinatarios"] = [$"Máximo {MaximoCorreos} correos."];
        else if (s.Destinatarios.Where(d => !CorreoValido(d)).ToList() is { Count: > 0 } malos)
            errores["destinatarios"] = [$"Correo no válido: {string.Join(", ", malos)}."];
        return errores;
    }

    internal static bool CorreoValido(string? correo)
    {
        if (string.IsNullOrWhiteSpace(correo) || correo.Length > 320 || correo.Contains(',', StringComparison.Ordinal))
            return false;
        return MailAddress.TryCreate(correo.Trim(), out var m) && string.Equals(m.Address, correo.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Entrega el aviso a core-notificaciones por la outbox (<c>notificaciones.email.send</c>): el trabajo se confirma con el mismo
/// <c>SaveChanges</c> que marca el aviso como enviado, así no hay envío sin marca ni marca sin envío.
/// </summary>
internal sealed class EmisorAvisosOutbox(IPlatformOutbox outbox) : IEmisorAvisos
{
    public void Enviar(CorreoAviso correo)
    {
        ArgumentNullException.ThrowIfNull(correo);
        outbox.EnqueueJob(
            "notificaciones.email.send", 1, correo.TenantId,
            new TrabajoCorreoAviso(correo.Plantilla, "flit_smtp", new PersonaAviso(correo.Email, correo.Email), correo.Asunto, correo.Html, AvisosHandler.NombreRemitente));
    }
}

/// <summary>URL base de los assets del correo (banner y logo). Se lee de <c>Notifications:EmailAssets:BaseUrl</c>.</summary>
public sealed record EmailAssetsConfig(string? BaseUrl);

/// <summary>Mismo contrato JSON que <c>TrabajoCorreo</c> de core-api (contracts/asyncapi/notificaciones-events.v1.yaml).</summary>
internal sealed record TrabajoCorreoAviso(string Plantilla, string Canal, PersonaAviso Destinatario, string Asunto, string Html, string RemitenteNombre);

internal sealed record PersonaAviso(string Email, string Nombre);

/// <summary>
/// Reintenta los avisos pendientes en segundo plano (HU #14854). Cada vuelta usa su propio alcance. Con
/// <c>Iruc:Avisos:IntervaloSegundos</c> en 0 no corre (por defecto 30).
/// </summary>
internal sealed class DespachadorAvisosServicio(IServiceScopeFactory scopes, IConfiguration configuracion, ILogger<DespachadorAvisosServicio> logger) : BackgroundService
{
    public const string ClaveIntervalo = "Iruc:Avisos:IntervaloSegundos";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var segundos = configuracion.GetValue(ClaveIntervalo, 30);
        if (segundos <= 0)
            return;
        using var reloj = new PeriodicTimer(TimeSpan.FromSeconds(segundos));
        while (await reloj.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AvisosHandler>().DespacharPendientesAsync(50, stoppingToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // El servicio en segundo plano no se cae por un ciclo malo.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                IrucLog.CicloAvisosFallido(logger, ex);
            }
        }
    }
}

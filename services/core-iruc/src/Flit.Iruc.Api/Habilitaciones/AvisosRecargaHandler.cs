using System.Globalization;
using Flit.Modules.Security.Domain.Auth;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>Reglas de los destinatarios del aviso de recarga (HU #15185): de 1 a 10 correos válidos, sin repetir.</summary>
public static class DestinatariosRecarga
{
    public const int Maximo = 10;
    public const string SinDestinatarios = "Elija al menos un destinatario.";

    /// <summary>
    /// Devuelve los correos normalizados y sin repetir, o el motivo del rechazo. El mensaje señala la posición y no el correo:
    /// la respuesta puede quedar registrada.
    /// </summary>
    public static (IReadOnlyList<string> Correos, string? Error) Validar(IReadOnlyList<string?>? destinatarios)
    {
        var correos = new List<string>();
        for (var i = 0; i < (destinatarios?.Count ?? 0); i++)
        {
            if (string.IsNullOrWhiteSpace(destinatarios![i]))
                continue;
            var correo = AvisoRecarga.NormalizarCorreo(destinatarios[i]);
            if (correo is null)
                return ([], $"El destinatario {i + 1} no es un correo válido.");
            if (!correos.Contains(correo, StringComparer.Ordinal))
                correos.Add(correo);
            if (correos.Count > Maximo)
                return ([], $"Máximo {Maximo} destinatarios.");
        }

        return correos.Count == 0 ? ([], SinDestinatarios) : (correos, null);
    }
}

/// <summary>Lo único que lleva el correo de recarga: cliente, servicio y cupo agregado.</summary>
public sealed record DatosAvisoRecarga(string Cliente, string Servicio, long CuposSumados);

public interface IAvisosRecargaRepositorio
{
    Task<IReadOnlyList<AvisoRecarga>> PendientesAsync(DateTimeOffset ahora, int maximo, CancellationToken ct);

    Task<DatosAvisoRecarga?> ObtenerDatosAsync(Guid recargaId, CancellationToken ct);

    Task GuardarAsync(CancellationToken ct);
}

/// <summary>
/// Envío del aviso de recarga (HU #15185). Ruta aparte de los avisos de cupo (<see cref="AvisosHandler"/>): los avisos nacen
/// pendientes junto con la recarga y aquí se entregan por la outbox. Un fallo no toca la recarga; el aviso se reintenta.
/// </summary>
public sealed class AvisosRecargaHandler(
    IAvisosRecargaRepositorio repositorio, IEmisorAvisos emisor, TimeProvider reloj, ILogger<AvisosRecargaHandler> logger, EmailAssetsConfig? assets = null)
{
    public const string Plantilla = "iruc.aviso-recarga";

    public static string Asunto(string servicio) => $"Recarga de cupo: {servicio}";

    public static string ArmarHtml(DatosAvisoRecarga datos, string? assetsBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(datos);
        var cupos = datos.CuposSumados.ToString(CultureInfo.InvariantCulture);
        var titulo = FlitEmailLayout.Titulo("Cupo recargado", antetituloHtml: "IRUC · Servicio de consultas");
        var texto = FlitEmailLayout.Parrafo($"Se recargó el cupo de consultas de <strong>{FlitEmailLayout.Enc(datos.Cliente)}</strong>.");
        var tarjeta = FlitEmailLayout.TarjetaDetalle(
            "Detalle de la recarga",
            [
                (FlitEmailLayout.Enc("Compañía"), FlitEmailLayout.Enc(datos.Cliente)),
                (FlitEmailLayout.Enc("Servicio"), FlitEmailLayout.Enc(datos.Servicio)),
                (FlitEmailLayout.Enc("Consultas agregadas"), FlitEmailLayout.Enc(cupos)),
            ]);
        var origen = FlitEmailLayout.Parrafo(
            "Este aviso lo envía IRUC, el servicio de consultas de FLIT. Si no esperabas este mensaje, escribe a soporte.",
            centrado: false,
            margen: "16px 0 0");
        var pie = FlitEmailLayout.PieFlit(assetsBaseUrl, FlitEmailLayout.SoporteEstandarHtml, politicaPrivacidad: true);
        return FlitEmailLayout.Documento(assetsBaseUrl, titulo, texto + tarjeta + origen, pie, Asunto(datos.Servicio));
    }

    /// <summary>Entrega los avisos cuyo turno ya llegó. Cada aviso es independiente: si uno falla, los demás siguen.</summary>
    public async Task<ResultadoDespacho> DespacharPendientesAsync(int maximo, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var pendientes = await repositorio.PendientesAsync(ahora, maximo, ct).ConfigureAwait(false);
        int enviados = 0, fallidos = 0;
        foreach (var aviso in pendientes)
        {
            try
            {
                var datos = await repositorio.ObtenerDatosAsync(aviso.RecargaId, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("La recarga del aviso ya no existe.");
                emisor.Enviar(new CorreoAviso(Plantilla, aviso.Destinatario, Asunto(datos.Servicio), ArmarHtml(datos, assets?.BaseUrl), aviso.TenantId));
                aviso.MarcarEnviado(ahora);
                enviados++;
            }
#pragma warning disable CA1031 // Cualquier fallo del envío deja el aviso pendiente; nunca tumba el ciclo.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                aviso.RegistrarFallo(ex.GetType().Name, ahora);
                IrucLog.AvisoRecargaNoEntregado(logger, aviso.Id, ex.GetType().Name, aviso.Intentos);
                fallidos++;
            }
        }

        if (pendientes.Count > 0)
            await repositorio.GuardarAsync(ct).ConfigureAwait(false);
        return new ResultadoDespacho(enviados, fallidos);
    }
}

/// <summary>
/// Entrega y reintenta los avisos de recarga en segundo plano. Usa el mismo intervalo que los de cupo
/// (<see cref="DespachadorAvisosServicio.ClaveIntervalo"/>; en 0 no corre).
/// </summary>
internal sealed class DespachadorAvisosRecargaServicio(
    IServiceScopeFactory scopes, IConfiguration configuracion, ILogger<DespachadorAvisosRecargaServicio> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var segundos = configuracion.GetValue(DespachadorAvisosServicio.ClaveIntervalo, 30);
        if (segundos <= 0)
            return;
        using var reloj = new PeriodicTimer(TimeSpan.FromSeconds(segundos));
        while (await reloj.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AvisosRecargaHandler>().DespacharPendientesAsync(50, stoppingToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // El servicio en segundo plano no se cae por un ciclo malo.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                IrucLog.CicloAvisosRecargaFallido(logger, ex.GetType().Name);
            }
        }
    }
}

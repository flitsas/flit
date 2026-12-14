using System.Text.RegularExpressions;
using Flit.Infrastructure.Email;
using Flit.Modules.Security.Domain.Auth;

namespace Flit.Notificaciones.Api.Envio;

/// <summary>
/// Épica #14915 — una cuenta SMTP con la que se puede enviar en vez de la del canal FLIT (p. ej. los derechos de petición
/// desde tramitesvehiculos@flitsas.com). Quien pide el envío la nombra por su <see cref="Clave"/>: nunca manda la
/// dirección ni la credencial. <see cref="Origenes"/> son los servicios que pueden usarla (niega por defecto).
/// </summary>
internal sealed record CuentaDeEnvio(string Clave, EmailSettings Smtp, IReadOnlySet<string> Origenes);

/// <summary>Resultado de resolver la cuenta pedida: la cuenta, o por qué no se puede usar.</summary>
internal enum ResolucionCuenta
{
    Valida,
    Desconocida,
    NoPermitida,
}

/// <summary>
/// Épica #14915 — cuentas de envío permitidas, leídas de <c>Notificaciones:Remitentes:&lt;clave&gt;</c>
/// (<c>Email</c>, <c>Clave</c>, <c>Host</c>, <c>Puerto</c>, <c>Nombre</c>, <c>Origenes:n</c>). Siempre con STARTTLS obligatorio
/// (nunca «Auto»: la credencial no viaja en claro aunque el servidor no anuncie STARTTLS). En el
/// ambiente salen de variables de entorno o del secreto sellado (<c>Notificaciones__Remitentes__tramitesvehiculos__Clave</c>).
/// Una clave que no está aquí no existe: nunca se envía «como cualquiera». La credencial no se expone ni se registra.
/// </summary>
internal sealed partial class CuentasDeEnvio
{
    public const string Seccion = "Notificaciones:Remitentes";

    private readonly Dictionary<string, CuentaDeEnvio> _cuentas;

    public CuentasDeEnvio(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _cuentas = new Dictionary<string, CuentaDeEnvio>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in configuration.GetSection(Seccion).GetChildren())
        {
            if (!ClaveValida(s.Key))
                continue;
            var smtp = new EmailSettings
            {
                Host = s["Host"]?.Trim() ?? string.Empty,
                Port = int.TryParse(s["Puerto"], out var puerto) && puerto > 0 ? puerto : 587,
                UseStartTls = true,
                DefaultSenderEmail = s["Email"]?.Trim() ?? string.Empty,
                DefaultSenderPassword = s["Clave"] ?? string.Empty,
                DefaultSenderName = string.IsNullOrWhiteSpace(s["Nombre"]) ? new EmailSettings().DefaultSenderName : s["Nombre"]!.Trim(),
                CheckCertificateRevocation = !bool.TryParse(s["CheckCertificateRevocation"], out var revocacion) || revocacion,
            };
            var origenes = s.GetSection("Origenes").GetChildren().Select(o => o.Value?.Trim()).Where(o => !string.IsNullOrEmpty(o))
                .Select(o => o!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _cuentas[s.Key] = new CuentaDeEnvio(s.Key, smtp, origenes);
        }
    }

    /// <summary>Claves configuradas (sin credenciales), para diagnóstico.</summary>
    public IReadOnlyCollection<string> Claves => _cuentas.Keys;

    /// <summary>
    /// La cuenta <paramref name="clave"/> si existe y <paramref name="origen"/> (el servicio que llama, sin <c>svc-</c>) puede
    /// usarla. Una cuenta sin <c>Origenes</c> no la puede usar nadie.
    /// </summary>
    public (ResolucionCuenta Resultado, CuentaDeEnvio? Cuenta) Resolver(string clave, string origen)
    {
        if (!ClaveValida(clave) || !_cuentas.TryGetValue(clave.Trim(), out var cuenta))
            return (ResolucionCuenta.Desconocida, null);
        return cuenta.Origenes.Contains(origen) ? (ResolucionCuenta.Valida, cuenta) : (ResolucionCuenta.NoPermitida, null);
    }

    /// <summary>Solo nombres simples (letras, números, guion y guion bajo; hasta 40): nunca una dirección.</summary>
    internal static bool ClaveValida(string? clave) => clave is not null && FormatoClave().IsMatch(clave.Trim());

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex FormatoClave();
}

/// <summary>Envía por una cuenta de envío concreta (separado para poder reemplazarlo en las pruebas).</summary>
internal interface ITransporteDeCuenta
{
    Task<EmailSendResult> SendAsync(CuentaDeEnvio cuenta, EmailMessage message, CancellationToken ct);
}

/// <summary>
/// Canal FLIT en consola (local, sin servidor SMTP): lo pedido por una cuenta tampoco sale; se escribe en el log como todo lo
/// demás, aunque la cuenta tenga un host real configurado (JULES: en local nada sale).
/// </summary>
internal sealed class TransporteConsolaDeCuenta(IEmailSender consola) : ITransporteDeCuenta
{
    public Task<EmailSendResult> SendAsync(CuentaDeEnvio cuenta, EmailMessage message, CancellationToken ct) => consola.SendAsync(message, ct);
}

/// <summary>El mismo transporte SMTP de FLIT (<see cref="SmtpEmailSender"/>), con el host y la cuenta de la cuenta de envío.</summary>
internal sealed class TransporteSmtpDeCuenta(ILogger<SmtpEmailSender> logger) : ITransporteDeCuenta
{
    public Task<EmailSendResult> SendAsync(CuentaDeEnvio cuenta, EmailMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cuenta);
        // El From es siempre el de la cuenta: un SenderEmail que viniera en el mensaje no se respeta aquí.
        return new SmtpEmailSender(cuenta.Smtp, logger).SendAsync(message with { SenderEmail = null }, ct);
    }
}

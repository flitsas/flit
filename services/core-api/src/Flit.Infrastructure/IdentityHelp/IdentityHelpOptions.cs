namespace Flit.Infrastructure.IdentityHelp;

/// <summary>
/// Épica #14777 — configuración del despacho de la solicitud de ayuda de la captura manual de identidad (sección
/// <c>IdentityHelp</c>; env <c>IdentityHelp__*</c>). El PAT y la organización de Azure DevOps NO viven aquí: se reutiliza la
/// configuración de DR. FLIT (<c>DrFlit:AzureDevOps</c> / <c>DR_FLIT_ADO_PAT</c>). Sin PAT, el canal ticket queda pendiente y el correo
/// sale igual.
/// </summary>
public sealed class IdentityHelpOptions
{
    public const string SectionName = "IdentityHelp";

    public const string DefaultSupportEmail = "soporte@flitsas.com";

    /// <summary>
    /// Apagar el despacho en un ambiente sin tocar el código (las solicitudes se siguen guardando y quedan pendientes). Encendido por
    /// defecto, igual que DR. FLIT; se apaga por ambiente con la variable de entorno <c>IdentityHelp__Enabled=false</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Destino del correo a soporte.</summary>
    public string SupportEmail { get; set; } = DefaultSupportEmail;

    /// <summary>
    /// <c>Custom.AffectedModule</c> del Bug. El gateway lo valida contra su allow-list y, si no está, usa su default; el valor
    /// inicial es el módulo de identidad del proyecto de soporte.
    /// </summary>
    public string AffectedModule { get; set; } = "Validación de Identidad";

    /// <summary>Cada cuántos segundos el proceso busca solicitudes pendientes.</summary>
    public int PollSeconds { get; set; } = 20;

    /// <summary>Solicitudes que se atienden por ciclo.</summary>
    public int BatchSize { get; set; } = 10;

    /// <summary>Arrendamiento de una solicitud entre réplicas (segundos); vence solo si el proceso muere.</summary>
    public int LeaseSeconds { get; set; } = 180;

    /// <summary>Espera inicial del reintento (segundos); se duplica por intento hasta <see cref="MaxBackoffMinutes"/>.</summary>
    public int BaseBackoffSeconds { get; set; } = 30;

    /// <summary>Tope de la espera entre reintentos (minutos). Nunca se abandona una solicitud: solo se espacian los intentos.</summary>
    public int MaxBackoffMinutes { get; set; } = 60;

    /// <summary>Espera del reintento tras el intento número <paramref name="attempts"/> (1 = el primero que falló).</summary>
    public TimeSpan Backoff(int attempts)
    {
        var baseSeconds = Math.Max(1, BaseBackoffSeconds);
        var cap = TimeSpan.FromMinutes(Math.Max(1, MaxBackoffMinutes));
        var exponent = Math.Clamp(attempts - 1, 0, 20);
        var seconds = baseSeconds * Math.Pow(2, exponent);
        return seconds >= cap.TotalSeconds ? cap : TimeSpan.FromSeconds(seconds);
    }

    /// <summary>Espera cuando el canal no está configurado (sin PAT): no tiene sentido insistir cada medio minuto.</summary>
    public TimeSpan NotConfiguredBackoff => TimeSpan.FromMinutes(Math.Max(1, MaxBackoffMinutes));
}

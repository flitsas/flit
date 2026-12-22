using System.Net.Mail;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Aviso de una recarga a un destinatario (HU #15184, Feature #15183). Una fila por recarga y correo: es la cola del envío por la
/// outbox, aparte de los avisos de cupo (<see cref="AvisoCupo"/>), que no se tocan. Habeas Data: el correo solo se usa para este
/// aviso y nunca se escribe en logs.
/// </summary>
public sealed class AvisoRecarga
{
    private AvisoRecarga() { }

    public Guid Id { get; private set; }
    public Guid RecargaId { get; private set; }
    public Guid TenantId { get; private set; }
    /// <summary>Correo del destinatario, en minúsculas y sin espacios.</summary>
    public string Destinatario { get; private set; } = string.Empty;
    public EstadoAviso Estado { get; private set; }
    public int Intentos { get; private set; }
    public DateTimeOffset ProximoIntento { get; private set; }
    public string? UltimoError { get; private set; }
    public DateTimeOffset CreadoEn { get; private set; }
    public DateTimeOffset? EnviadoEn { get; private set; }

    /// <summary>Quita espacios y pasa a minúsculas; <c>null</c> si no es un correo válido (máximo 320 caracteres).</summary>
    public static string? NormalizarCorreo(string? correo)
    {
        var limpio = (correo ?? string.Empty).Trim().ToLowerInvariant();
        if (limpio.Length is 0 or > 320 || !MailAddress.TryCreate(limpio, out var dir) || dir.Address != limpio)
            return null;
        return limpio;
    }

    public static AvisoRecarga Crear(Recarga recarga, string destinatario, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(recarga);
        var correo = NormalizarCorreo(destinatario)
            ?? throw new ArgumentException("El destinatario no es un correo válido.", nameof(destinatario));
        return new AvisoRecarga
        {
            Id = Guid.CreateVersion7(), RecargaId = recarga.Id, TenantId = recarga.TenantId, Destinatario = correo,
            Estado = EstadoAviso.Pendiente, ProximoIntento = ahora, CreadoEn = ahora,
        };
    }

    public void MarcarEnviado(DateTimeOffset ahora)
    {
        Estado = EstadoAviso.Enviado;
        EnviadoEn = ahora;
        Intentos++;
        UltimoError = null;
    }

    /// <summary>El envío falló: sigue pendiente y se reintenta con espera creciente (1, 2, 4… minutos, tope 60).</summary>
    public void RegistrarFallo(string motivo, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(motivo);
        Intentos++;
        UltimoError = motivo.Length > 200 ? motivo[..200] : motivo;
        ProximoIntento = ahora.AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(Intentos - 1, 6))));
    }
}

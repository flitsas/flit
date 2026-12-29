using Flit.Comparendos.Api.Modulos.Comparendos;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <param name="ArchivoId">El PDF de la respuesta, ya guardado y de la misma empresa.</param>
public sealed record RespuestaCarta(DateOnly Fecha, string RadicadoOt, Guid ArchivoId, IReadOnlyList<RespuestaRenglon> Renglones);

/// <summary>
/// DP 2.0: lo que el buzón (S3.6) le pide a las cartas (S1.4). El buzón decide de qué carta es un correo; qué pasa con la carta y con sus
/// comparendos se decide aquí. Ninguno de los dos guarda: guarda el que llama.
/// </summary>
public interface IRespuestasCarta
{
    /// <summary>
    /// Registra lo que contestó el organismo para los comparendos indicados; los demás siguen esperando. Llamar dentro de una transacción:
    /// bloquea la carta y sus comparendos hasta que termine.
    /// </summary>
    Task RegistrarAsync(Guid tenantId, Guid cartaId, RespuestaCarta respuesta, Actor actor, CancellationToken ct);

    /// <summary>
    /// Un buzón del organismo rebotó. Nunca lanza porque la carta no esté en un estado que lo admita: devuelve false y no toca nada.
    /// Llamar dentro de una transacción y sin haber cargado antes sus derechos de petición: lo ya cargado no ve lo que cambió otro.
    /// </summary>
    /// <param name="insistenciaId">Vacío = rebotó la carta.</param>
    /// <param name="motivo">Neutro para el cliente: código y explicación, sin nombres de servidores.</param>
    Task<bool> MarcarReboteAsync(Guid tenantId, Guid cartaId, Guid? insistenciaId, string destinatario, string motivo, DateTimeOffset recibidoEn, CancellationToken ct);

    /// <summary>
    /// Un rebote que se le había asociado no era suyo. Si por él había fallado, vuelve a «Enviada» con las fechas que tenía; si alguien ya la
    /// reintentó o la descartó, devuelve false y no toca nada. Mismas condiciones para llamarlo que <see cref="MarcarReboteAsync"/>.
    /// </summary>
    /// <param name="insistenciaId">Vacío = era de la carta.</param>
    /// <param name="correos">Los correos al organismo que volvieron a «Enviado», ya guardados así.</param>
    Task<bool> QuitarReboteAsync(Guid tenantId, Guid cartaId, Guid? insistenciaId, IReadOnlyCollection<Guid> correos, CancellationToken ct);
}

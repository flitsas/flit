using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Máximo de envíos por minuto de cada usuario (HU #15174), en ventana deslizante. Vive en memoria: con varias réplicas el tope
/// es por réplica.
/// </summary>
public sealed class LimiteEnviarAhora(TimeProvider reloj)
{
    public const int Maximo = 6;
    public static readonly TimeSpan Ventana = TimeSpan.FromMinutes(1);

    private readonly Dictionary<(Guid, string), Queue<DateTimeOffset>> _envios = [];
    private readonly Lock _candado = new();

    public bool Intentar(Guid tenantId, string usuario)
    {
        var ahora = reloj.GetUtcNow();
        lock (_candado)
        {
            // Se sueltan los usuarios cuya ventana ya pasó, para que el registro no crezca sin fin.
            foreach (var clave in _envios.Where(e => e.Value.All(t => ahora - t >= Ventana)).Select(e => e.Key).ToList())
                _envios.Remove(clave);
            if (!_envios.TryGetValue((tenantId, usuario), out var cola))
                _envios[(tenantId, usuario)] = cola = new Queue<DateTimeOffset>();
            while (cola.TryPeek(out var viejo) && ahora - viejo >= Ventana)
                cola.Dequeue();
            if (cola.Count >= Maximo)
                return false;
            cola.Enqueue(ahora);
            return true;
        }
    }
}

public sealed record EnvioAhoraVista(bool Enviado, string Mensaje, IReadOnlyList<string> Para, IReadOnlyList<string> Cc, int Total, int Incluidas);

/// <summary><see cref="ExcedeLimite"/> verdadero = 429; si no, <see cref="Resultado"/>.</summary>
public sealed record RespuestaEnviarAhora(bool ExcedeLimite, ResultadoOperacion<EnvioAhoraVista>? Resultado);

/// <summary>
/// «Enviar ahora» (HU #15174): arma el correo igual que el envío programado, con el alcance de quien lo pide, y lo deja en la
/// misma outbox. No toca la programación guardada.
/// </summary>
public sealed class EnviarAhoraHandler(
    IConsultasGuardadasRepositorio consultas, ArmadorCorreoConsulta armador, IEmisorConsultas emisor, LimiteEnviarAhora limite)
{
    public const string Plantilla = "iruc.consulta-ahora";
    public const string SinFilas = "No hay filas. El correo no sale.";
    public const string DemasiadosEnvios = "Has hecho demasiados envíos en un minuto. Espera un momento e intenta de nuevo.";

    public async Task<RespuestaEnviarAhora> EjecutarAsync(Alcance quien, string id, SolicitudMensajeEnvio solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (consulta, falla) = await ProgramacionEnvioHandler.ConsultaPropiaAsync<EnvioAhoraVista>(consultas, quien, id, ct).ConfigureAwait(false);
        if (consulta is null)
            return new RespuestaEnviarAhora(false, falla);

        var errores = new Dictionary<string, string[]>();
        var mensaje = ReglasEnvio.Validar(solicitud, errores);
        if (mensaje is null)
            return Responder(new ResultadoOperacion<EnvioAhoraVista>(EstadoOperacion.Invalido, default, errores));

        if (!limite.Intentar(consulta.TenantId, consulta.Propietario))
            return new RespuestaEnviarAhora(true, null);

        var correo = await armador.ArmarAsync(
            consulta, AlcanceEnvio.De(quien, ProgramacionEnvioHandler.Filtros(consulta)), mensaje.Asunto, mensaje.Cuerpo, ct).ConfigureAwait(false);
        if (correo.Total == 0)
            return Responder(ResultadoOperacion<EnvioAhoraVista>.Ok(new EnvioAhoraVista(false, SinFilas, [], [], 0, 0)));

        emisor.Enviar(new CorreoConsulta(Plantilla, mensaje.Para, mensaje.Cc, correo.Asunto, correo.Html, consulta.TenantId));
        await consultas.GuardarAsync(ct).ConfigureAwait(false); // confirma la outbox
        var texto = $"El correo salió a {string.Join(", ", mensaje.Para)}."
            + (mensaje.Cc.Count > 0 ? $" Copia a {string.Join(", ", mensaje.Cc)}." : string.Empty);
        return Responder(ResultadoOperacion<EnvioAhoraVista>.Ok(
            new EnvioAhoraVista(true, texto, mensaje.Para, mensaje.Cc, correo.Total, correo.Incluidas)));
    }

    private static RespuestaEnviarAhora Responder(ResultadoOperacion<EnvioAhoraVista> r) => new(false, r);
}

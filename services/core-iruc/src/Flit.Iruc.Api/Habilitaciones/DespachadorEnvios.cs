using Flit.Platform.Sdk.Messaging;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>El correo de una consulta. La copia la ve todo el que lo recibe.</summary>
public sealed record CorreoConsulta(string Plantilla, IReadOnlyList<string> Para, IReadOnlyList<string> Cc, string Asunto, string Html, Guid TenantId);

public interface IEmisorConsultas
{
    /// <summary>Deja el correo en la outbox: sale solo si el <c>SaveChanges</c> que lo acompaña se confirma.</summary>
    void Enviar(CorreoConsulta correo);
}

/// <summary>
/// Entrega a core-notificaciones (<c>notificaciones.email.send</c>) un solo mensaje por envío. El contrato del trabajo no tiene
/// campo de copia: el primer «Para» es el destinatario y los demás, con la copia, van como destinatarios adicionales visibles.
/// </summary>
internal sealed class EmisorConsultasOutbox(IPlatformOutbox outbox) : IEmisorConsultas
{
    public void Enviar(CorreoConsulta correo)
    {
        ArgumentNullException.ThrowIfNull(correo);
        var adicionales = correo.Para.Skip(1).Concat(correo.Cc).ToList();
        outbox.EnqueueJob(
            "notificaciones.email.send", 1, correo.TenantId,
            new TrabajoCorreoConsulta(
                correo.Plantilla, "flit_smtp", new PersonaAviso(correo.Para[0], correo.Para[0]), correo.Asunto, correo.Html,
                AvisosHandler.NombreRemitente, adicionales.Count == 0 ? null : adicionales));
    }
}

/// <summary>Mismo contrato JSON que <c>TrabajoCorreo</c> (contracts/asyncapi/notificaciones-events.v1.yaml).</summary>
internal sealed record TrabajoCorreoConsulta(
    string Plantilla, string Canal, PersonaAviso Destinatario, string Asunto, string Html, string RemitenteNombre,
    IReadOnlyList<string>? DestinatariosAdicionales);

/// <summary>Un envío tomado por este proceso, con la programación y la consulta de la que sale.</summary>
public sealed record EnvioTomado(Guid EnvioId, int Intentos, ProgramacionConsulta Programacion, ConsultaGuardada Consulta);

public interface IColaEnvios
{
    /// <summary>
    /// Convierte las programaciones vencidas en envíos pendientes y avanza su próxima ejecución, todo en una transacción y sin
    /// tocar las que otra réplica tenga bloqueadas.
    /// </summary>
    Task<int> MaterializarVencidasAsync(DateTimeOffset ahora, int maximo, CancellationToken ct);

    /// <summary>Toma por <paramref name="arrendamiento"/> el siguiente envío pendiente libre; nulo si no hay.</summary>
    Task<EnvioTomado?> TomarSiguienteAsync(DateTimeOffset ahora, TimeSpan arrendamiento, CancellationToken ct);

    /// <summary>
    /// Aplica <paramref name="cambios"/> y guarda en una sola transacción, solo si el envío sigue siendo de quien lo tomó
    /// (mismo número de intentos y pendiente).
    /// </summary>
    Task<bool> CerrarAsync(Guid envioId, int intentos, Action<EnvioConsulta, ProgramacionConsulta> cambios, CancellationToken ct);
}

public sealed record ResultadoEnvios(int Enviados, int Omitidos, int Fallidos);

/// <summary>
/// Envía las consultas programadas (HU #15173): una sola vez por ejecución, con reintento de espera creciente y sin correo cuando
/// no hay filas. El alcance de datos es el que quedó en la programación; aquí nunca se amplía. No registra datos ni correos.
/// </summary>
public sealed class DespachadorEnviosHandler(
    IColaEnvios cola, ArmadorCorreoConsulta armador, IEmisorConsultas emisor, TimeProvider reloj, ILogger<DespachadorEnviosHandler> logger)
{
    public const string Plantilla = "iruc.consulta-programada";

    public static readonly TimeSpan Arrendamiento = TimeSpan.FromMinutes(5);

    public async Task<ResultadoEnvios> DespacharAsync(int maximo, CancellationToken ct)
    {
        await cola.MaterializarVencidasAsync(reloj.GetUtcNow(), maximo, ct).ConfigureAwait(false);
        int enviados = 0, omitidos = 0, fallidos = 0;
        for (var i = 0; i < maximo; i++)
        {
            if (await cola.TomarSiguienteAsync(reloj.GetUtcNow(), Arrendamiento, ct).ConfigureAwait(false) is not { } tomado)
                break;
            try
            {
                switch (await EnviarAsync(tomado, ct).ConfigureAwait(false))
                {
                    case true: enviados++; break;
                    case false: omitidos++; break;
                    default: break; // Otro proceso se quedó con el envío.
                }
            }
#pragma warning disable CA1031 // Cualquier fallo deja el envío para reintentar; nunca tumba el ciclo ni a los demás.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                // Solo el tipo: el mensaje de una excepción puede traer datos o correos.
                IrucLog.EnvioNoEntregado(logger, tomado.EnvioId, tomado.Intentos, ex.GetType().Name);
                await cola.CerrarAsync(tomado.EnvioId, tomado.Intentos, (e, _) => e.RegistrarFallo(reloj.GetUtcNow()), ct).ConfigureAwait(false);
                fallidos++;
            }
        }

        return new ResultadoEnvios(enviados, omitidos, fallidos);
    }

    /// <returns>Verdadero si salió, falso si se omitió, nulo si el envío ya no era de este proceso.</returns>
    private async Task<bool?> EnviarAsync(EnvioTomado tomado, CancellationToken ct)
    {
        var (programacion, consulta) = (tomado.Programacion, tomado.Consulta);
        if (consulta.TenantId != programacion.TenantId)
            throw new InvalidOperationException("La consulta no es de la compañía de la programación.");

        CorreoDeConsulta? correo = null;
        if (programacion.Activa)
        {
            correo = await armador
                .ArmarAsync(consulta, AlcanceEnvio.De(programacion), programacion.Asunto, programacion.Cuerpo, ct).ConfigureAwait(false);
        }

        if (correo is null || correo.Total == 0)
        {
            if (!await cola.CerrarAsync(tomado.EnvioId, tomado.Intentos, (e, _) => e.MarcarOmitido(), ct).ConfigureAwait(false))
                return null;
            IrucLog.EnvioOmitido(logger, tomado.EnvioId);
            return false;
        }

        var cerrado = await cola.CerrarAsync(tomado.EnvioId, tomado.Intentos, (envio, actual) =>
        {
            emisor.Enviar(new CorreoConsulta(Plantilla, actual.Para, actual.Cc, correo.Asunto, correo.Html, actual.TenantId));
            var ahora = reloj.GetUtcNow();
            envio.MarcarEnviado(ahora);
            actual.RegistrarEnvio(ahora, actual.ProximaEjecucion);
        }, ct).ConfigureAwait(false);
        return cerrado ? true : null;
    }
}

/// <summary>
/// Corre el despachador en segundo plano (HU #15173), cada vuelta con su propio alcance. Con
/// <c>Iruc:Envios:IntervaloSegundos</c> en 0 no corre (por defecto 60).
/// </summary>
internal sealed class DespachadorEnviosServicio(IServiceScopeFactory scopes, IConfiguration configuracion, ILogger<DespachadorEnviosServicio> logger) : BackgroundService
{
    public const string ClaveIntervalo = "Iruc:Envios:IntervaloSegundos";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var segundos = configuracion.GetValue(ClaveIntervalo, 60);
        if (segundos <= 0)
            return;
        using var reloj = new PeriodicTimer(TimeSpan.FromSeconds(segundos));
        while (await reloj.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<DespachadorEnviosHandler>().DespacharAsync(20, stoppingToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // El servicio en segundo plano no se cae por un ciclo malo.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                IrucLog.CicloEnviosFallido(logger, ex.GetType().Name);
            }
        }
    }
}

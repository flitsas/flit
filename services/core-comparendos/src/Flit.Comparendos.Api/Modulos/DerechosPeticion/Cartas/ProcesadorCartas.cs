using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>
/// DP 2.0: la cola de cartas «En preparación». Toma de a una con <c>FOR UPDATE SKIP LOCKED</c> (seguro con varias réplicas), arma su PDF y
/// la despacha. Si la réplica muere a mitad, otra la retoma a los diez minutos; a la cuarta vez se da por fallida, para que una carta que
/// tumba el proceso no lo tumbe para siempre.
/// </summary>
public sealed partial class ProcesadorCartas(IServiceScopeFactory scopes, TimeProvider time, ILogger<ProcesadorCartas> logger) : BackgroundService
{
    public const int MaximoIntentos = 3;
    internal static readonly TimeSpan Concesion = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                while (await ProcesarSiguienteAsync(stoppingToken).ConfigureAwait(false))
                {
                }
            }
            // Si vence el plazo de otro servicio también llega como cancelación, y dejarla salir detiene la API entera.
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogFallo(logger, ex, null);
            }

            await Task.Delay(TimeSpan.FromSeconds(2), time, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>Una carta o, si no hay, una insistencia. Falso = no había ninguna.</summary>
    public async Task<bool> ProcesarSiguienteAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var ahora = time.GetUtcNow();
        var tomadas = await db.Database.SqlQuery<Guid>($"""
            UPDATE comparendos.carta_dp SET tomada_en = {ahora}, intentos = intentos + 1
            WHERE id = (SELECT id FROM comparendos.carta_dp
                        WHERE estado = 'EnPreparacion' AND (tomada_en IS NULL OR tomada_en <= {ahora - Concesion})
                        ORDER BY creado_en LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(ct).ConfigureAwait(false);
        if (tomadas is not [var id])
            return await scope.ServiceProvider.GetRequiredService<InsistenciasCarta>().ProcesarSiguienteAsync(ct).ConfigureAwait(false);
        await ProcesarAsync(scope.ServiceProvider, id, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Arma y despacha una carta que quien llama ya tomó al crearla.</summary>
    public async Task ProcesarAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await ProcesarAsync(scope.ServiceProvider, id, ct).ConfigureAwait(false);
    }

    private async Task ProcesarAsync(IServiceProvider servicios, Guid id, CancellationToken ct)
    {
        var db = servicios.GetRequiredService<ComparendosDb>();
        var envio = servicios.GetRequiredService<EnvioCartas>();
        IReadOnlyList<Guid> correos = [];
        try
        {
            if (await db.CartasDp.AsNoTracking().Where(c => c.Id == id).Select(c => c.Intentos).FirstAsync(ct).ConfigureAwait(false) > MaximoIntentos)
                await envio.FallarAsync(id, "No se pudo preparar el documento después de varios intentos", reintentable: true, ct).ConfigureAwait(false);
            else
                correos = await envio.ArmarAsync(id, ct).ConfigureAwait(false);
        }
        catch (ReglaException ex)
        {
            // La carta ya guardó su texto, sus anexos y su firma: con lo mismo volvería a fallar.
            await envio.FallarAsync(id, ex.Message.TrimEnd('.'), reintentable: false, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogFallo(logger, ex, id);
            await envio.FallarAsync(id, "No se pudo preparar el documento", reintentable: true, ct).ConfigureAwait(false);
        }

        // Ya están guardados: si uno falla aquí, los retoma el ciclo de correos.
        var despachador = servicios.GetRequiredService<DespachadorCorreos>();
        foreach (var correo in correos)
            await despachador.DespacharAsync(correo, ct).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la preparación de una carta de derecho de petición ({Carta}).")]
    private static partial void LogFallo(ILogger logger, Exception ex, Guid? carta);
}

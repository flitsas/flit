using System.Threading.Channels;
using Flit.Flotas.Api.Modulos.Configuracion;
using Flit.Flotas.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Verificacion;

internal sealed record SolicitudVerificacionInicial(Guid Empresa, Guid Actor, IReadOnlyList<string> Placas);

/// <summary>
/// Cola asíncrona de verificación automática al incorporar placas nuevas (§2.3 — elimina la dependencia de botones manuales).
/// Corre en segundo plano con scope propio; si RUNT no está habilitado en el ambiente, descarta silenciosamente sin afectar el alta.
/// </summary>
internal sealed class ColaVerificacionInicial
{
    private readonly Channel<SolicitudVerificacionInicial> _canal = Channel.CreateBounded<SolicitudVerificacionInicial>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });

    public void Encolar(Guid empresa, Guid actor, IReadOnlyList<string> placas)
    {
        if (placas.Count == 0) return;
        _canal.Writer.TryWrite(new SolicitudVerificacionInicial(empresa, actor, placas.Take(200).ToList()));
    }

    public IAsyncEnumerable<SolicitudVerificacionInicial> LeerAsync(CancellationToken ct) => _canal.Reader.ReadAllAsync(ct);
}

internal sealed partial class TrabajadorVerificacionInicial(
    ColaVerificacionInicial cola,
    IServiceProvider servicios,
    TimeProvider reloj,
    ILogger<TrabajadorVerificacionInicial> log) : BackgroundService
{
    public const string ClaveTrabajador = "Flotas:Verificacion:Inicial";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in cola.LeerAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = servicios.CreateAsyncScope();
                var runt = scope.ServiceProvider.GetRequiredService<IFuenteRunt>();
                if (!runt.Disponible) continue;
                var opciones = scope.ServiceProvider.GetRequiredService<DbContextOptions<FlotasDb>>();
                await using var db = new FlotasDb(opciones, new EmpresaDelProceso(item.Empresa));
                var nits = await ConfiguracionNitsEndpoints.ObtenerNitsActivosAsync(db, stoppingToken).ConfigureAwait(false);
                foreach (var lote in item.Placas.Chunk(25))
                {
                    var vehiculos = await db.Vehiculos.Where(v => lote.Contains(v.Placa)).ToDictionaryAsync(v => v.Placa, StringComparer.Ordinal, stoppingToken).ConfigureAwait(false);
                    await ServicioVerificacion.VerificarAsync(runt, lote, vehiculos, reloj.GetUtcNow(), stoppingToken, nits, db, item.Empresa, item.Actor).ConfigureAwait(false);
                    await db.SaveChangesAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                FalloAuto(log, ex);
            }
        }
    }

    [LoggerMessage(EventId = 138025, Level = LogLevel.Warning, Message = "Falló la verificación automática inicial tras alta de placas")]
    private static partial void FalloAuto(ILogger logger, Exception ex);
}

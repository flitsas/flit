using Flit.Impuestos.Api.Modulos.Carga;
using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Backoffice;

/// <summary>Reclama la carga masiva más antigua que sigue pendiente, sin filtro de empresa.</summary>
internal static class ColaCargaMasiva
{
    public static async Task<Guid?> ReclamarAsync(ImpuestosDb db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var conexion = db.Database.GetDbConnection();
        if (conexion.State != System.Data.ConnectionState.Open)
            await conexion.OpenAsync(ct).ConfigureAwait(false);
        await using var comando = conexion.CreateCommand();
        comando.CommandText =
            """
            UPDATE impuestos.cargas_masivas
            SET estado = 'PROCESANDO'
            WHERE id = (
                SELECT id FROM impuestos.cargas_masivas
                WHERE estado = 'PENDIENTE'
                ORDER BY creada_en
                LIMIT 1
                FOR UPDATE SKIP LOCKED)
            RETURNING id
            """;
        var resultado = await comando.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return resultado is Guid id ? id : null;
    }
}

/// <summary>Inserta por trozos las placas de una carga reclamada y libera el crédito del lote.</summary>
public sealed partial class ProcesadorCargaMasiva(
    IServiceScopeFactory scopes, TimeProvider reloj, ILogger<ProcesadorCargaMasiva> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await ProcesarUnaAsync(stoppingToken).ConfigureAwait(false))
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Fallo(log, ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    internal async Task<bool> ProcesarUnaAsync(CancellationToken ct)
    {
        Guid? id;
        await using (var sonda = scopes.CreateAsyncScope())
        {
            var db = sonda.ServiceProvider.GetRequiredService<ImpuestosDb>();
            id = await ColaCargaMasiva.ReclamarAsync(db, ct).ConfigureAwait(false);
        }

        if (id is not Guid trabajoId)
            return false;

        await using var scope = scopes.CreateAsyncScope();
        var contexto = scope.ServiceProvider.GetRequiredService<ImpuestosDb>();
        var trabajo = await contexto.Set<CargaMasivaTrabajo>().IgnoreQueryFilters()
            .SingleOrDefaultAsync(t => t.Id == trabajoId, ct).ConfigureAwait(false);
        if (trabajo is null)
            return false;

        scope.ServiceProvider.GetRequiredService<EmpresaDelTrabajo>().Fijar(trabajo.TenantId);
        try
        {
            var carga = AnalizadorCarga.Analizar(new ArchivoCarga(trabajo.NombreArchivo, trabajo.Contenido));
            var ahora = reloj.GetUtcNow();
            var items = await ServicioHistorialPlaca.MaterializarAsync(
                contexto, trabajo.TenantId, trabajo.LiquidacionId, carga.Placas.Select(p => ((int?)p.Fila, p.Placa)).ToList(),
                manual: false, ahora, ct).ConfigureAwait(false);
            var lote = await contexto.Set<Liquidacion>().SingleAsync(l => l.Id == trabajo.LiquidacionId, ct).ConfigureAwait(false);
            ServicioHistorialPlaca.AplicarContadoresDeAlta(lote, items, ahora);
            trabajo.Procesadas = items.Count;
            trabajo.Estado = CargaMasivaTrabajo.Lista;
            trabajo.Contenido = [];
            trabajo.Mensaje = null;
            if (lote.CPendientes > 0)
                await scope.ServiceProvider.GetRequiredService<DespachadorCredito>().LiberarAsync(trabajo.TenantId, ct).ConfigureAwait(false);
            else
                await contexto.SaveChangesAsync(ct).ConfigureAwait(false);
            Lista(log, trabajo.Id, items.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            trabajo.Estado = CargaMasivaTrabajo.Error;
            trabajo.Mensaje = ex.GetType().Name;
            await contexto.SaveChangesAsync(ct).ConfigureAwait(false);
            Fallo(log, ex.GetType().Name);
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Carga masiva {Trabajo} materializó {Placas} placas.")]
    private static partial void Lista(ILogger logger, Guid trabajo, int placas);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Carga masiva en segundo plano falló ({Tipo}).")]
    private static partial void Fallo(ILogger logger, string tipo);
}

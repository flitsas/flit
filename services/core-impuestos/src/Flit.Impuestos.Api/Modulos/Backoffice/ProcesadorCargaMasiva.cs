using Flit.Impuestos.Api.Infraestructura.Archivos;
using Flit.Impuestos.Api.Modulos.Carga;
using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Backoffice;

/// <summary>
/// Reclama la carga masiva más antigua pendiente, o una PROCESANDO cuyo reclamo venció (el proceso murió a mitad), sin filtro
/// de empresa (A2).
/// </summary>
internal static class ColaCargaMasiva
{
    /// <summary>Un PROCESANDO sin latido por más de este tiempo se vuelve a reclamar y retoma desde su última fila.</summary>
    public static readonly TimeSpan ReclamoVencido = TimeSpan.FromMinutes(5);

    public static async Task<Guid?> ReclamarAsync(ImpuestosDb db, DateTimeOffset ahora, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var vencido = ahora - ReclamoVencido;
        var ids = await db.Database.SqlQuery<Guid>(
            $"""
            UPDATE impuestos.cargas_masivas
            SET estado = 'PROCESANDO', reclamada_en = {ahora}, intentos = intentos + 1
            WHERE id = (
                SELECT id FROM impuestos.cargas_masivas
                WHERE estado = 'PENDIENTE' OR (estado = 'PROCESANDO' AND (reclamada_en IS NULL OR reclamada_en < {vencido}))
                ORDER BY creada_en
                LIMIT 1
                FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(ct).ConfigureAwait(false);
        return ids.Count == 0 ? null : ids[0];
    }
}

/// <summary>
/// Carga en segundo plano las placas de una carga masiva reclamada (A2, A3): una transacción por tanda de
/// <see cref="TamanoTanda"/> placas (ítems, avance y liberación del crédito), así la liquidación empieza mientras se carga el
/// resto. Una tanda repetida no duplica ítems (<c>ux_items_liquidacion_fila</c> y filtro previo por fila). Al terminar recalcula
/// los contadores del lote y borra el archivo del almacén; si falla, el trabajo queda en ERROR con un código del mapa de
/// <see cref="CodigosCarga"/> y el archivo se conserva <see cref="RetencionError"/> para reintentar.
/// </summary>
/// <example>
/// <code>
/// await procesador.ProcesarUnaAsync(ct); // false si no había nada que reclamar
/// await procesador.PurgarArchivosAsync(ct);
/// </code>
/// </example>
public sealed partial class ProcesadorCargaMasiva(
    IServiceScopeFactory scopes, TimeProvider reloj, ILogger<ProcesadorCargaMasiva> log) : BackgroundService
{
    public const int TamanoTanda = 1000;

    public static readonly TimeSpan RetencionError = TimeSpan.FromDays(7);

    private DateTimeOffset _ultimaPurga = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (reloj.GetUtcNow() - _ultimaPurga > TimeSpan.FromMinutes(10))
                {
                    await PurgarArchivosAsync(stoppingToken).ConfigureAwait(false);
                    _ultimaPurga = reloj.GetUtcNow();
                }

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
            id = await ColaCargaMasiva.ReclamarAsync(db, reloj.GetUtcNow(), ct).ConfigureAwait(false);
        }

        if (id is not Guid trabajoId)
            return false;

        CargaMasivaTrabajo? trabajo;
        await using (var lectura = scopes.CreateAsyncScope())
        {
            trabajo = await lectura.ServiceProvider.GetRequiredService<ImpuestosDb>().Set<CargaMasivaTrabajo>().IgnoreQueryFilters()
                .AsNoTracking().SingleOrDefaultAsync(t => t.Id == trabajoId, ct).ConfigureAwait(false);
        }

        if (trabajo is null)
            return false;

        try
        {
            var placas = await LeerPlacasAsync(trabajo, ct).ConfigureAwait(false);
            foreach (var tanda in placas.Where(p => p.Fila > trabajo.UltimaFila).Chunk(TamanoTanda))
                await GuardarTandaAsync(trabajo, tanda, ct).ConfigureAwait(false);
            await TerminarAsync(trabajo, ct).ConfigureAwait(false);
            Lista(log, trabajo.Id, placas.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var codigo = ex is ReglaException regla ? regla.Codigo : CodigosCarga.ErrorInterno;
            await MarcarErrorAsync(trabajo, codigo, ct).ConfigureAwait(false);
            Fallo(log, codigo);
        }

        return true;
    }

    /// <summary>Borra del almacén los archivos de los trabajos en ERROR terminados hace más de <see cref="RetencionError"/> (A3).</summary>
    internal async Task PurgarArchivosAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ImpuestosDb>();
        var almacen = scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>();
        var limite = reloj.GetUtcNow() - RetencionError;
        var vencidos = await db.Set<CargaMasivaTrabajo>().IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.Estado == CargaMasivaTrabajo.Error && t.ReferenciaArchivo != null && t.TerminadaEn != null && t.TerminadaEn < limite)
            .Select(t => new { t.Id, t.ReferenciaArchivo })
            .Take(500).ToListAsync(ct).ConfigureAwait(false);
        foreach (var trabajo in vencidos)
        {
            await almacen.BorrarAsync(trabajo.ReferenciaArchivo!, ct).ConfigureAwait(false);
            // Sin filtro de empresa (recorre todas): el UPDATE va por id, como el reclamo de la cola.
            await db.Database.ExecuteSqlAsync(
                $"UPDATE impuestos.cargas_masivas SET referencia_archivo = NULL, contenido = NULL WHERE id = {trabajo.Id}", ct).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<PlacaCargada>> LeerPlacasAsync(CargaMasivaTrabajo trabajo, CancellationToken ct)
    {
        var contenido = trabajo.Contenido;
        if (contenido is not { Length: > 0 } && trabajo.ReferenciaArchivo is { } referencia)
        {
            await using var scope = scopes.CreateAsyncScope();
            contenido = await scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>().LeerAsync(referencia, ct).ConfigureAwait(false);
        }

        if (contenido is not { Length: > 0 })
            throw new ReglaException(CodigosCarga.ArchivoIlegible, CodigosCarga.Literal(CodigosCarga.ArchivoIlegible));
        return AnalizadorCarga.Analizar(new ArchivoCarga(trabajo.NombreArchivo, contenido)).Placas;
    }

    private async Task GuardarTandaAsync(CargaMasivaTrabajo trabajo, IReadOnlyList<PlacaCargada> tanda, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<EmpresaDelTrabajo>().Fijar(trabajo.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<ImpuestosDb>();
        var despachador = scope.ServiceProvider.GetRequiredService<DespachadorCredito>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await DespachadorCredito.TomarCandadoAsync(db, ct).ConfigureAwait(false);
            var filas = tanda.Select(p => (int?)p.Fila).ToList();
            var yaGuardadas = (await db.Set<LiquidacionItem>().AsNoTracking()
                .Where(i => i.LiquidacionId == trabajo.LiquidacionId && filas.Contains(i.Fila))
                .Select(i => i.Fila).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
            var nuevas = tanda.Where(p => !yaGuardadas.Contains(p.Fila)).Select(p => ((int?)p.Fila, p.Placa)).ToList();
            var ahora = reloj.GetUtcNow();
            if (nuevas.Count > 0)
            {
                var iniciadoPor = await db.Set<Liquidacion>().AsNoTracking().Where(l => l.Id == trabajo.LiquidacionId)
                    .Select(l => l.CreadaPorNombre).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                await ServicioHistorialPlaca.MaterializarAsync(
                    db, trabajo.TenantId, trabajo.LiquidacionId, nuevas, manual: false, ahora, ct, Disparo.Carga, iniciadoPor).ConfigureAwait(false);
            }
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            var procesadas = await db.Set<LiquidacionItem>().CountAsync(i => i.LiquidacionId == trabajo.LiquidacionId, ct).ConfigureAwait(false);
            var ultima = tanda.Max(p => p.Fila);
            await db.Database.ExecuteSqlAsync(
                $"UPDATE impuestos.cargas_masivas SET procesadas = {procesadas}, ultima_fila = {ultima}, reclamada_en = {ahora} WHERE id = {trabajo.Id}",
                ct).ConfigureAwait(false);
            await despachador.LiberarAsync(trabajo.TenantId, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    private async Task TerminarAsync(CargaMasivaTrabajo trabajo, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<EmpresaDelTrabajo>().Fijar(trabajo.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<ImpuestosDb>();
        var almacen = scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>();
        string? referencia = null;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await DespachadorCredito.TomarCandadoAsync(db, ct).ConfigureAwait(false);
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM impuestos.liquidaciones WHERE id = {trabajo.LiquidacionId} FOR UPDATE", ct).ConfigureAwait(false);
            var lote = await db.Set<Liquidacion>().SingleAsync(l => l.Id == trabajo.LiquidacionId, ct).ConfigureAwait(false);
            var estados = await db.Set<LiquidacionItem>().AsNoTracking().Where(i => i.LiquidacionId == lote.Id)
                .Select(i => new EstadoParaContar(i.Estado, i.ResultadoStatus)).ToListAsync(ct).ConfigureAwait(false);
            var ahora = reloj.GetUtcNow();
            lote.TotalItems = estados.Count;
            ContadoresLote.Recalcular(lote, estados, ahora);
            var fila = await db.Set<CargaMasivaTrabajo>().SingleAsync(t => t.Id == trabajo.Id, ct).ConfigureAwait(false);
            fila.Estado = CargaMasivaTrabajo.Lista;
            fila.Procesadas = estados.Count;
            fila.TerminadaEn = ahora;
            fila.CodigoError = null;
            fila.Mensaje = null;
            fila.Contenido = null;
            referencia = fila.ReferenciaArchivo;
            fila.ReferenciaArchivo = null;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
        if (referencia is not null)
            await almacen.BorrarAsync(referencia, ct).ConfigureAwait(false);
    }

    private async Task MarcarErrorAsync(CargaMasivaTrabajo trabajo, string codigo, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ImpuestosDb>();
        var ahora = reloj.GetUtcNow();
        await db.Database.ExecuteSqlAsync(
            $"UPDATE impuestos.cargas_masivas SET estado = 'ERROR', codigo_error = {codigo}, mensaje = NULL, terminada_en = {ahora} WHERE id = {trabajo.Id}",
            ct).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Carga masiva {Trabajo} materializó {Placas} placas.")]
    private static partial void Lista(ILogger logger, Guid trabajo, int placas);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Carga masiva en segundo plano falló ({Codigo}).")]
    private static partial void Fallo(ILogger logger, string codigo);
}

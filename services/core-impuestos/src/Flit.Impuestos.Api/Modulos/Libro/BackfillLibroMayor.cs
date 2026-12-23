using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Libro;

/// <summary>
/// Backfill idempotente del libro mayor (HU #14959 E3, M7; plan F.2): para cada placa sin marca de libro
/// (<c>placas_compania.libro_intento_id IS NULL</c>) reproduce, en orden de tiempo, sus ejecuciones exitosas guardadas (intentos con
/// sus vigencias por <c>intento_numero</c> y, para ítems anteriores a M2 sin intento abierto, el propio ítem) con
/// <see cref="ProyectorLibro"/>. Una transacción por placa y lotes de <see cref="Lote"/> placas por consulta. Correrlo dos veces deja
/// el libro igual: el proyector no retrocede y la conciliación de la misma ejecución no cambia nada. La marca en la base es la de la
/// placa. Logs: solo conteos.
/// </summary>
/// <example>
/// <code>
/// var placas = await scope.ServiceProvider.GetRequiredService&lt;BackfillLibroMayor&gt;().EjecutarAsync(ct);
/// </code>
/// </example>
public sealed partial class BackfillLibroMayor(ImpuestosDb global, AlmacenCredenciales almacen, ILogger<BackfillLibroMayor> log)
{
    /// <summary>Bandera de configuración para correrlo al arrancar (por defecto sí).</summary>
    public const string AlArrancarKey = "Impuestos:Libro:BackfillAlArrancar";

    public const int Lote = 5000;

    public async Task<int> EjecutarAsync(CancellationToken ct)
    {
        var procesadas = 0;
        var desde = Guid.Empty;
        while (true)
        {
            var pendientes = await PendientesAsync(desde, ct).ConfigureAwait(false);
            if (pendientes.Count == 0)
                break;
            foreach (var (tenant, placa) in pendientes)
            {
                if (await ProyectarPlacaAsync(tenant, placa, ct).ConfigureAwait(false))
                    procesadas++;
            }

            desde = pendientes[^1].Placa;
        }

        if (procesadas > 0)
            Hecho(log, procesadas);
        return procesadas;
    }

    private async Task<List<(Guid Tenant, Guid Placa)>> PendientesAsync(Guid desde, CancellationToken ct)
    {
        var filas = new List<(Guid, Guid)>();
        await global.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = global.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = $"""
                SELECT p.tenant_id, p.id FROM impuestos.placas_compania p
                WHERE p.libro_intento_id IS NULL AND p.id > @desde
                  AND EXISTS (SELECT 1 FROM impuestos.liquidacion_items i WHERE i.placa_compania_id = p.id)
                ORDER BY p.id LIMIT {Lote}
                """;
            var parametro = cmd.CreateParameter();
            parametro.ParameterName = "desde";
            parametro.Value = desde;
            cmd.Parameters.Add(parametro);
            await using var lector = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await lector.ReadAsync(ct).ConfigureAwait(false))
                filas.Add((lector.GetGuid(0), lector.GetGuid(1)));
        }
        finally
        {
            await global.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        return filas;
    }

    private async Task<bool> ProyectarPlacaAsync(Guid tenant, Guid placaId, CancellationToken ct)
    {
        await using var db = almacen.ContextoDe(tenant);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var observaciones = await ObservacionesAsync(db, tenant, placaId, ct).ConfigureAwait(false);
            var alguna = false;
            foreach (var obs in observaciones)
                alguna |= await ProyectorLibro.ProyectarAsync(db, obs, ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return alguna;
        }).ConfigureAwait(false);
    }

    /// <summary>Las ejecuciones exitosas guardadas de la placa, en orden de tiempo.</summary>
    internal static async Task<List<ObservacionLibro>> ObservacionesAsync(ImpuestosDb db, Guid tenant, Guid placaId, CancellationToken ct)
    {
        var items = await db.Set<LiquidacionItem>().AsNoTracking().Where(i => i.PlacaCompaniaId == placaId).ToListAsync(ct).ConfigureAwait(false);
        var ids = items.Select(i => i.Id).ToList();
        var intentos = await db.Set<LiquidacionItemIntento>().AsNoTracking().Where(t => ids.Contains(t.ItemId)).ToListAsync(ct).ConfigureAwait(false);
        var periodos = await db.Set<LiquidacionPeriodo>().AsNoTracking().Where(p => ids.Contains(p.ItemId)).ToListAsync(ct).ConfigureAwait(false);
        List<VigenciaObservada> Vigencias(Guid item, int numero) => periodos.Where(p => p.ItemId == item && p.IntentoNumero == numero)
            .Select(p => ProyectorLibro.Vigencia(p.Periodo, p.Avaluo, p.Impuesto, p.Sancion, p.Intereses, p.Descuentos, p.TotalAPagar, p.Vencimiento, p.NoLiquidable))
            .OfType<VigenciaObservada>().ToList();

        var observaciones = new List<ObservacionLibro>();
        foreach (var item in items)
        {
            foreach (var t in intentos.Where(t => t.ItemId == item.Id && t.Estado == EstadoItem.Exitoso))
            {
                var pago = t.UltimoPagoVigencia is { } vp ? new UltimoPagoObservado(vp, t.UltimoPagoFecha, t.UltimoPagoMonto) : null;
                observaciones.Add(new ObservacionLibro(tenant, placaId, t.Id, t.AttemptApi ?? 1, t.ConsultadoEn ?? t.TerminadoEn ?? t.RegistradoEn,
                    t.Parcial ? "partial" : "succeeded", t.ResultadoStatus, t.StatusMotivo, item.DepartamentoCodigo, Vigencias(item.Id, t.Numero), pago));
            }

            if (item.Estado == EstadoItem.Exitoso && !intentos.Any(t => t.ItemId == item.Id && t.Numero == item.NumeroIntento))
            {
                observaciones.Add(new ObservacionLibro(tenant, placaId, item.Id, Math.Max(1, item.AttemptApiMax), item.ActualizadoEn,
                    item.Parcial ? "partial" : "succeeded", item.ResultadoStatus, null, item.DepartamentoCodigo, Vigencias(item.Id, item.NumeroIntento), null));
            }
        }

        return [.. observaciones.OrderBy(o => o.Instante)];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "M7: backfill del libro mayor sobre {Placas} placas.")]
    private static partial void Hecho(ILogger logger, int placas);
}

/// <summary>Corre <see cref="BackfillLibroMayor"/> una vez al arrancar; un fallo se registra y se reintenta en el próximo arranque.</summary>
internal sealed partial class ArranqueBackfillLibro(IServiceScopeFactory scopes, ILogger<ArranqueBackfillLibro> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<BackfillLibroMayor>().EjecutarAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fallo(log, ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "M7: el backfill del libro mayor falló ({Tipo}); se reintenta en el próximo arranque.")]
    private static partial void Fallo(ILogger logger, string tipo);
}

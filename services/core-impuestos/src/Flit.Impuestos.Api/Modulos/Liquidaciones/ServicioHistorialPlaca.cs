using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>
/// Placa única por compañía y la decisión de abrir o no una ejecución automática el mismo día en Colombia.
/// </summary>
public static class ServicioHistorialPlaca
{
    private static readonly TimeSpan DesfaseColombia = TimeSpan.FromHours(-5);

    private static readonly TimeZoneInfo? Zona =
        TimeZoneInfo.TryFindSystemTimeZoneById("America/Bogota", out var zona) ? zona : null;

    public static (DateTimeOffset InicioUtc, DateTimeOffset FinUtc) RangoDelDia(DateTimeOffset ahora)
    {
        var local = Zona is null ? ahora.ToOffset(DesfaseColombia) : TimeZoneInfo.ConvertTime(ahora, Zona);
        var inicioLocal = new DateTimeOffset(local.Year, local.Month, local.Day, 0, 0, 0, local.Offset);
        return (inicioLocal.ToUniversalTime(), inicioLocal.AddDays(1).ToUniversalTime());
    }

    /// <summary>La fecha de <paramref name="ahora"/> en America/Bogota (señales de la placa y regla del mismo día).</summary>
    public static DateOnly FechaColombia(DateTimeOffset ahora)
    {
        var local = Zona is null ? ahora.ToOffset(DesfaseColombia) : TimeZoneInfo.ConvertTime(ahora, Zona);
        return DateOnly.FromDateTime(local.DateTime);
    }

    /// <summary>
    /// Asegura la placa de la compañía y arma los ítems. <paramref name="manual"/> true (express o reproceso de alta) siempre liquida.
    /// Cada ítem nace con su intento 1 abierto (HU #14959, C.0) con <paramref name="disparo"/> y quien lo disparó: es el único punto
    /// que crea ítems (carga por tandas, masiva síncrona e individual).
    /// </summary>
    public static async Task<IReadOnlyList<LiquidacionItem>> MaterializarAsync(
        ImpuestosDb db, Guid empresa, Guid liquidacionId, IReadOnlyList<(int? Fila, string Placa)> placas, bool manual,
        DateTimeOffset ahora, CancellationToken ct, Disparo disparo = Disparo.Carga, string? iniciadoPor = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(placas);
        var normas = placas.Select(p => p.Placa).Distinct(StringComparer.Ordinal).ToList();
        var existentes = await AsegurarPlacasAsync(db, empresa, normas, ahora, ct).ConfigureAwait(false);

        var exitosas = manual ? [] : await ExitosasHoyAsync(db, normas, ahora, ct).ConfigureAwait(false);
        var items = new List<LiquidacionItem>(placas.Count);
        foreach (var (fila, placa) in placas)
        {
            var omitir = !ReglaMismoDia.DebeLiquidar(manual, exitosas.Contains(placa));
            items.Add(new LiquidacionItem
            {
                TenantId = empresa,
                LiquidacionId = liquidacionId,
                Fila = fila,
                Placa = placa,
                PlacaCompaniaId = existentes[placa].Id,
                Estado = omitir ? EstadoItem.Omitida : EstadoItem.Pendiente,
                ErrorMensaje = omitir ? ReglaMismoDia.MensajeOmitida : null,
                ActualizadoEn = ahora,
                CreadoEn = ahora,
            });
        }

        foreach (var trozo in items.Chunk(1000))
        {
            db.AddRange(trozo);
            db.AddRange(trozo.Select(i => LiquidacionItemIntento.Abrir(i, disparo, ahora, iniciadoPor)));
        }

        return items;
    }

    /// <summary>
    /// Alta idempotente de la flota (S1): <c>INSERT … ON CONFLICT (tenant_id, placa) DO NOTHING</c> por tandas de 1000 y luego
    /// la lectura de todas. Dos cargas a la vez con la misma placa nueva no chocan con 23505: la segunda espera a la primera y
    /// enlaza su ítem a la fila que ya quedó.
    /// </summary>
    public static async Task<Dictionary<string, PlacaCompania>> AsegurarPlacasAsync(
        ImpuestosDb db, Guid empresa, IReadOnlyList<string> placas, DateTimeOffset ahora, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(placas);
        var existentes = new Dictionary<string, PlacaCompania>(StringComparer.Ordinal);
        foreach (var trozo in placas.Chunk(1000))
        {
            var ids = trozo.Select(_ => Guid.CreateVersion7()).ToArray();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO impuestos.placas_compania (id, tenant_id, placa, creada_en)
                SELECT n.id, {empresa}, n.placa, {ahora}
                FROM unnest({ids}::uuid[], {trozo}::text[]) AS n(id, placa)
                ON CONFLICT (tenant_id, placa) DO NOTHING
                """, ct).ConfigureAwait(false);
            var filas = await db.Set<PlacaCompania>().Where(p => trozo.Contains(p.Placa)).ToListAsync(ct).ConfigureAwait(false);
            foreach (var fila in filas)
                existentes[fila.Placa] = fila;
        }

        return existentes;
    }

    public static void AplicarContadoresDeAlta(Liquidacion lote, IReadOnlyList<LiquidacionItem> items, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(lote);
        ArgumentNullException.ThrowIfNull(items);
        lote.TotalItems = items.Count;
        lote.CPendientes = items.Count(i => i.Estado == EstadoItem.Pendiente);
        lote.CSinResultado = items.Count(i => i.Estado == EstadoItem.Omitida);
        if (lote.CPendientes == 0 && items.Count > 0)
        {
            lote.Estado = EstadoLote.CompletadoConNovedades;
            lote.TerminadaEn = ahora;
        }
    }

    private static async Task<HashSet<string>> ExitosasHoyAsync(ImpuestosDb db, IReadOnlyList<string> placas, DateTimeOffset ahora, CancellationToken ct)
    {
        var (inicio, fin) = RangoDelDia(ahora);
        var exitosas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var trozo in placas.Chunk(1000))
        {
            var halladas = await db.Set<LiquidacionItem>().AsNoTracking()
                .Where(i => trozo.Contains(i.Placa) && i.Estado == EstadoItem.Exitoso && i.ActualizadoEn >= inicio && i.ActualizadoEn < fin)
                .Select(i => i.Placa)
                .Distinct()
                .ToListAsync(ct).ConfigureAwait(false);
            foreach (var placa in halladas)
                exitosas.Add(placa);
        }

        return exitosas;
    }
}

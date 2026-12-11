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

        var ultimas = manual ? [] : await UltimasDelDiaAsync(db, normas, ahora, ct).ConfigureAwait(false);
        var items = new List<LiquidacionItem>(placas.Count);
        foreach (var (fila, placa) in placas)
        {
            var motivo = ReglaMismoDia.MotivoOmision(manual, ultimas.GetValueOrDefault(placa, UltimaDelDia.Ninguna));
            var omitir = motivo is not null;
            items.Add(new LiquidacionItem
            {
                TenantId = empresa,
                LiquidacionId = liquidacionId,
                Fila = fila,
                Placa = placa,
                PlacaCompaniaId = existentes[placa].Id,
                Estado = omitir ? EstadoItem.Omitida : EstadoItem.Pendiente,
                ErrorMensaje = motivo,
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

    /// <summary>
    /// Por placa, cómo terminó la última liquidación de hoy (America/Bogota) en la compañía: el intento con <c>iniciado_en</c> más
    /// reciente del día que no sea una omisión (índice <c>ix_intentos_tenant_iniciado</c>). El intento abierto se juzga con el estado
    /// vivo del ítem; uno cerrado, con su foto.
    /// </summary>
    private static async Task<Dictionary<string, UltimaDelDia>> UltimasDelDiaAsync(
        ImpuestosDb db, IReadOnlyList<string> placas, DateTimeOffset ahora, CancellationToken ct)
    {
        var (inicio, fin) = RangoDelDia(ahora);
        var ultimas = new Dictionary<string, UltimaDelDia>(StringComparer.Ordinal);
        foreach (var trozo in placas.Chunk(1000))
        {
            var hoy = await (
                    from t in db.Set<LiquidacionItemIntento>().AsNoTracking()
                    join i in db.Set<LiquidacionItem>().AsNoTracking() on t.ItemId equals i.Id
                    where t.IniciadoEn >= inicio && t.IniciadoEn < fin && trozo.Contains(i.Placa)
                    select new
                    {
                        i.Placa,
                        t.IniciadoEn,
                        t.Numero,
                        Estado = t.Abierto ? i.Estado : t.Estado,
                        Resultado = t.Abierto ? i.ResultadoStatus : t.ResultadoStatus,
                    })
                .ToListAsync(ct).ConfigureAwait(false);
            foreach (var g in hoy.Where(x => x.Estado != EstadoItem.Omitida).GroupBy(x => x.Placa, StringComparer.Ordinal))
            {
                var ultima = g.OrderByDescending(x => x.IniciadoEn).ThenByDescending(x => x.Numero).First();
                ultimas[g.Key] = ReglaMismoDia.Clasificar(ultima.Estado, ultima.Resultado);
            }
        }

        return ultimas;
    }
}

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

    /// <summary>
    /// Asegura la placa de la compañía y arma los ítems. <paramref name="manual"/> true (express o reproceso de alta) siempre liquida.
    /// </summary>
    public static async Task<IReadOnlyList<LiquidacionItem>> MaterializarAsync(
        ImpuestosDb db, Guid empresa, Guid liquidacionId, IReadOnlyList<(int? Fila, string Placa)> placas, bool manual,
        DateTimeOffset ahora, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(placas);
        var normas = placas.Select(p => p.Placa).Distinct(StringComparer.Ordinal).ToList();
        var existentes = new Dictionary<string, PlacaCompania>(StringComparer.Ordinal);
        foreach (var trozo in normas.Chunk(1000))
        {
            var filas = await db.Set<PlacaCompania>().Where(p => trozo.Contains(p.Placa)).ToListAsync(ct).ConfigureAwait(false);
            foreach (var fila in filas)
                existentes[fila.Placa] = fila;
        }

        foreach (var placa in normas)
        {
            if (existentes.ContainsKey(placa))
                continue;
            var nueva = new PlacaCompania { TenantId = empresa, Placa = placa, CreadaEn = ahora };
            db.Add(nueva);
            existentes[placa] = nueva;
        }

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
            });
        }

        foreach (var trozo in items.Chunk(1000))
            db.AddRange(trozo);
        return items;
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

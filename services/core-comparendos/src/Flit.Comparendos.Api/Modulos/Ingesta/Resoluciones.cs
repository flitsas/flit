using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Ingesta;

/// <summary>Resoluciones y su valor total de un NIT monitoreado de una empresa (HU #14757, para el dashboard).</summary>
/// <param name="NitConsultado">Documento (sin DV) con que se consultó; null si la resolución no se asoció a una identificación.</param>
public sealed record ResumenResolucionesNit(string? NitConsultado, int Cantidad, decimal ValorTotal);

/// <summary>
/// HU #14757: guarda las resoluciones que trae la fuente (una por empresa y número) y las agrega por NIT. Todo lo que
/// lee o escribe va filtrado por empresa: no hay filtro global en este servicio, el aislamiento es explícito (AC3).
/// </summary>
public static class Resoluciones
{
    /// <summary>
    /// Alta o actualización de las resoluciones de los ítems recién reconciliados, en la misma transacción que los
    /// comparendos. Una resolución ya registrada se actualiza (AC2); lo que la fuente no trae no borra lo que ya se tenía.
    /// </summary>
    /// <param name="comparendos">Comparendo de cada ítem, por número normalizado.</param>
    public static async Task RegistrarAsync(ComparendosDb db, ClaveEmpresa clave, Guid cicloId, DateTimeOffset ahora,
        IReadOnlyDictionary<string, ItemFuente> items, IReadOnlyDictionary<string, Comparendo> comparendos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clave);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(comparendos);

        // Una resolución por número dentro del lote: si dos comparendos la traen, gana el primero.
        var conResolucion = new Dictionary<string, (string NumeroComparendo, ItemFuente Item)>(StringComparer.Ordinal);
        foreach (var (numeroComparendo, item) in items)
        {
            if (Numero(item) is { } n)
                conResolucion.TryAdd(n, (numeroComparendo, item));
        }

        if (conResolucion.Count == 0)
            return;

        var numeros = conResolucion.Keys.ToList();
        var existentes = await db.Resoluciones.Where(r => r.TenantId == clave.TenantId && numeros.Contains(r.Numero))
            .ToDictionaryAsync(r => r.Numero, StringComparer.Ordinal, ct).ConfigureAwait(false);

        foreach (var (numero, (numeroComparendo, item)) in conResolucion)
        {
            comparendos.TryGetValue(numeroComparendo, out var comparendo);
            var nit = clave.Documento ?? comparendo?.NitConsultado;
            if (!existentes.TryGetValue(numero, out var r))
            {
                r = new Resolucion { Id = Guid.CreateVersion7(), TenantId = clave.TenantId, Numero = numero, CreadoEn = ahora };
                db.Resoluciones.Add(r);
            }
            else
            {
                r.ActualizadoEn = ahora;
            }

            r.IdResolucionFuente = Texto(item.IdResolucion, r.IdResolucionFuente, 60);
            r.TipoResolucion = Texto(item.TipoResolucion, r.TipoResolucion, 60);
            r.FechaResolucion = item.FechaResolucion ?? r.FechaResolucion;
            r.ValorTotal = item.ValorTotal ?? r.ValorTotal;
            r.NitConsultado = Texto(nit, r.NitConsultado, 20);
            r.IdentificacionMonitoreadaId = clave.IdentificacionId ?? comparendo?.IdentificacionMonitoreadaId ?? r.IdentificacionMonitoreadaId;
            r.ComparendoId = comparendo?.Id ?? r.ComparendoId;
            r.NumeroComparendo = Texto(item.Numero, r.NumeroComparendo, 60);
            r.EstadoFuente = Texto(item.EstadoFuente, r.EstadoFuente, 120);
            r.Secretaria = Texto(item.Secretaria, r.Secretaria, 250);
            r.Canal = clave.Canal;
            r.UltimoCicloId = cicloId;
            r.UltimaVezVistaEn = ahora;
        }
    }

    /// <summary>
    /// Cantidad y suma del valor total de las resoluciones de la empresa, agrupadas por NIT (para el dashboard, HU #14761).
    /// Con <paramref name="nitConsultado"/> devuelve solo ese NIT. Solo cuenta lo de <paramref name="tenantId"/>.
    /// </summary>
    public static async Task<IReadOnlyList<ResumenResolucionesNit>> ResumenPorNitAsync(this ComparendosDb db, Guid tenantId, string? nitConsultado = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var consulta = db.Resoluciones.AsNoTracking().Where(r => r.TenantId == tenantId);
        if (!string.IsNullOrWhiteSpace(nitConsultado))
        {
            var nit = nitConsultado.Trim();
            consulta = consulta.Where(r => r.NitConsultado == nit);
        }

        var filas = await consulta.GroupBy(r => r.NitConsultado)
            .Select(g => new { Nit = g.Key, Cantidad = g.Count(), Valor = g.Sum(r => r.ValorTotal) ?? 0m })
            .OrderBy(g => g.Nit).ToListAsync(ct).ConfigureAwait(false);
        return [.. filas.Select(f => new ResumenResolucionesNit(f.Nit, f.Cantidad, f.Valor))];
    }

    private static string? Numero(ItemFuente item) => string.IsNullOrWhiteSpace(item.NumeroResolucion) ? null : Cortar(item.NumeroResolucion.Trim(), 60);

    private static string? Texto(string? nuevo, string? actual, int max) => string.IsNullOrWhiteSpace(nuevo) ? actual : Cortar(nuevo.Trim(), max);

    private static string Cortar(string s, int max) => s.Length > max ? s[..max] : s;
}

using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Identificadores;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Ingesta;

/// <summary>Resoluciones y su valor total de un NIT monitoreado de una empresa (HU #14757, para el dashboard).</summary>
/// <param name="NitConsultado">Documento (sin DV) con que se consultó; null si la resolución no se asoció a una identificación.</param>
public sealed record ResumenResolucionesNit(string? NitConsultado, int Cantidad, decimal ValorTotal);

/// <summary>
/// HU #14757: guarda las resoluciones que trae la fuente (una por empresa y número) y las agrega por NIT. Todo lo que
/// lee o escribe va filtrado por empresa: no hay filtro global en este servicio, el aislamiento es explícito (AC3).
/// </summary>
/// <summary>Una resolución confirmada que quedó unida a un comparendo.</summary>
public sealed record ResolucionVinculada(Comparendo Comparendo, string Numero, DateOnly? Fecha);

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
    /// Frente 7: guarda las resoluciones de la consulta de resoluciones (origen «resoluciones»), unidas a su comparendo por
    /// número normalizado dentro de la empresa. Sin comparendo se guardan igual, con <c>ComparendoId</c> nulo. Si la
    /// resolución ya existe (por la consulta SIMIT) se completa sin pisar lo que ya tenía y conserva su origen.
    /// </summary>
    /// <param name="loteComparendos">Los comparendos que el ciclo ya cargó, por número normalizado; los que falten se buscan en la base.</param>
    /// <returns>Los comparendos con resolución confirmada por esta consulta, con el número y la fecha de la resolución.</returns>
    public static async Task<IReadOnlyList<ResolucionVinculada>> RegistrarDeFuenteAsync(ComparendosDb db, ClaveEmpresa clave, Guid cicloId, DateTimeOffset ahora,
        IReadOnlyList<ResolucionFuente> resoluciones, IReadOnlyDictionary<string, Comparendo> loteComparendos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clave);
        ArgumentNullException.ThrowIfNull(resoluciones);
        ArgumentNullException.ThrowIfNull(loteComparendos);

        var porNumero = new Dictionary<string, ResolucionFuente>(StringComparer.Ordinal);
        foreach (var x in resoluciones)
        {
            if (!string.IsNullOrWhiteSpace(x.Numero))
                porNumero.TryAdd(Cortar(x.Numero.Trim(), 60), x);
        }

        if (porNumero.Count == 0)
            return [];

        // Comparendos: primero los del lote; el resto, de la base y solo de esta empresa (el número normalizado es único por empresa).
        var normalizados = porNumero.ToDictionary(kv => kv.Key, kv => NumeroComparendo.Normalizar(kv.Value.NumeroComparendo), StringComparer.Ordinal);
        var faltan = normalizados.Values.OfType<string>().Where(n => !loteComparendos.ContainsKey(n)).Distinct(StringComparer.Ordinal).ToList();
        var deLaBase = faltan.Count == 0
            ? new Dictionary<string, Comparendo>(StringComparer.Ordinal)
            : await db.Comparendos.Where(c => c.TenantId == clave.TenantId && faltan.Contains(c.NumeroNormalizado))
                .ToDictionaryAsync(c => c.NumeroNormalizado, StringComparer.Ordinal, ct).ConfigureAwait(false);

        var numeros = porNumero.Keys.ToList();
        var guardadas = await db.Resoluciones.Where(r => r.TenantId == clave.TenantId && numeros.Contains(r.Numero))
            .ToDictionaryAsync(r => r.Numero, StringComparer.Ordinal, ct).ConfigureAwait(false);
        // Las que la consulta SIMIT agregó en este mismo ciclo todavía no están en la base.
        foreach (var r in db.Resoluciones.Local.Where(r => r.TenantId == clave.TenantId && numeros.Contains(r.Numero)))
            guardadas.TryAdd(r.Numero, r);

        var vinculadas = new List<ResolucionVinculada>();
        foreach (var (numero, x) in porNumero)
        {
            Comparendo? comparendo = null;
            if (normalizados[numero] is { } n)
                comparendo = loteComparendos.TryGetValue(n, out var delLote) ? delLote : deLaBase.GetValueOrDefault(n);

            if (!guardadas.TryGetValue(numero, out var r))
            {
                r = new Resolucion { Id = Guid.CreateVersion7(), TenantId = clave.TenantId, Numero = numero, CreadoEn = ahora, Origen = "resoluciones" };
                db.Resoluciones.Add(r);
                guardadas[numero] = r;
            }
            else
            {
                r.ActualizadoEn = ahora;
            }

            r.FechaResolucion = x.FechaResolucion ?? r.FechaResolucion;
            r.ValorTotal = x.ValorTotal ?? r.ValorTotal;
            r.FechaComparendo = x.FechaComparendo ?? r.FechaComparendo;
            r.Fotodeteccion = x.Fotodeteccion ?? r.Fotodeteccion;
            r.NombreInfractor = Texto(x.NombreInfractor, r.NombreInfractor, 250);
            r.NitConsultado = Texto(clave.Documento ?? comparendo?.NitConsultado, r.NitConsultado, 20);
            r.IdentificacionMonitoreadaId = clave.IdentificacionId ?? comparendo?.IdentificacionMonitoreadaId ?? r.IdentificacionMonitoreadaId;
            r.ComparendoId = comparendo?.Id ?? r.ComparendoId;
            r.NumeroComparendo = Texto(x.NumeroComparendo, r.NumeroComparendo, 60);
            r.EstadoFuente = Texto(x.Estado, r.EstadoFuente, 120);
            r.Secretaria = Texto(x.Secretaria, r.Secretaria, 250);
            r.UltimoCicloId = cicloId;
            r.UltimaVezVistaEn = ahora;
            if (comparendo is not null)
                vinculadas.Add(new ResolucionVinculada(comparendo, r.Numero, r.FechaResolucion));
        }

        return vinculadas;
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

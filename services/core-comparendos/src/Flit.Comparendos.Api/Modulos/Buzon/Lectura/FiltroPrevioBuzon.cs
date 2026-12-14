using Flit.Comparendos.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>Ronda 8 (REX, rendimiento): qué mensajes de una página no necesitan cabeceras ni adjuntos.</summary>
public interface IFiltroPrevioBuzon
{
    /// <summary>Los Message-ID (de los dados) que se pueden leer sin detalle: ruido seguro por remitente/asunto o ya guardados.</summary>
    Task<HashSet<string>> OmitirDetalleAsync(IReadOnlyList<(string MessageId, string Remitente, string Asunto)> encabezados, CancellationToken ct);
}

/// <summary>
/// Ruido seguro por encabezado (<see cref="ClasificadorReglas.EsRuidoPorEncabezado"/>: mismo criterio que la clasificación,
/// conservador) y, si hay base, lo ya guardado (mismo Message-ID que usa la lectura para deduplicar). El ensayo lo usa sin
/// base (solo ruido), para seguir evaluando lo ya guardado.
/// </summary>
public sealed class FiltroPrevioBuzon(OpcionesBuzon opciones, ComparendosDb? db = null) : IFiltroPrevioBuzon
{
    private readonly ClasificadorReglas _clasificador = new(opciones);

    public async Task<HashSet<string>> OmitirDetalleAsync(IReadOnlyList<(string MessageId, string Remitente, string Asunto)> encabezados, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(encabezados);
        var omitir = encabezados.Where(e => _clasificador.EsRuidoPorEncabezado(e.Remitente, e.Asunto)).Select(e => e.MessageId).ToHashSet(StringComparer.Ordinal);
        if (db is null || encabezados.Count == 0)
            return omitir;
        var ids = encabezados.Select(e => Recortar(e.MessageId.Trim())).Distinct(StringComparer.Ordinal).ToList();
        var guardados = await db.CorreosEntrantes.AsNoTracking().Where(c => ids.Contains(c.MessageId)).Select(c => c.MessageId).ToListAsync(ct).ConfigureAwait(false);
        var set = guardados.ToHashSet(StringComparer.Ordinal);
        omitir.UnionWith(encabezados.Where(e => set.Contains(Recortar(e.MessageId.Trim()))).Select(e => e.MessageId));
        return omitir;
    }

    private static string Recortar(string texto) => texto.Length > 998 ? texto[..998] : texto;
}

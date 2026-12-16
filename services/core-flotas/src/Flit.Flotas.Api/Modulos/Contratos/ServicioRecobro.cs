using Flit.Flotas.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Contratos;

/// <summary>Un comparendo con su contrato atribuido (el vigente su fecha) y su estado de recobro.</summary>
public sealed record ComparendoAtribuido(string Numero, string Placa, DateOnly Fecha, decimal Valor, string Situacion, string? Referencia, string Estado, string? Nota);

/// <summary>
/// Atribuye cada comparendo al contrato de su placa vigente el día de la infracción (si hay dos, el de inicio más reciente) y le
/// pone el estado de recobro. Los comparendos vienen de <see cref="IFuenteDeComparendos"/>; los contratos y el recobro son de Flotas.
/// </summary>
internal sealed class ServicioRecobro(FlotasDb db, IFuenteDeComparendos comparendos)
{
    public async Task<List<ComparendoAtribuido>> TodosAsync(CancellationToken ct)
    {
        var placas = await db.Vehiculos.AsNoTracking().Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false);
        var lista = await comparendos.ParaPlacasAsync(placas, ct).ConfigureAwait(false);
        if (lista.Count == 0)
            return [];
        var contratos = (await db.Contratos.AsNoTracking().ToListAsync(ct).ConfigureAwait(false)).ToLookup(c => c.Placa, StringComparer.Ordinal);
        var recobros = await db.Recobros.AsNoTracking().ToDictionaryAsync(r => r.Numero, StringComparer.Ordinal, ct).ConfigureAwait(false);
        return [.. lista.Select(k =>
        {
            var contrato = contratos[k.Placa].Where(c => c.VigenteEl(k.Fecha)).OrderByDescending(c => c.Desde).ThenByDescending(c => c.CreadoEn).FirstOrDefault();
            recobros.TryGetValue(k.Numero, out var r);
            var estado = contrato is null ? EstadosRecobro.SinContrato : r?.Estado ?? EstadosRecobro.PorCobrar;
            return new ComparendoAtribuido(k.Numero, k.Placa, k.Fecha, k.Valor, k.Situacion, contrato?.Referencia, estado, r?.Nota);
        })];
    }
}

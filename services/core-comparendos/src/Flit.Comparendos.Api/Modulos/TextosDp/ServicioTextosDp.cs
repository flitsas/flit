using Flit.Comparendos.Api.Modulos.Camaras;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <summary>El texto aprobado con que sale una carta (pieza S2.5 le agrega el editor).</summary>
internal sealed class ServicioTextosDp(ComparendosDb db) : ITextosDp
{
    public async Task<TextoVigente?> VigenteAsync(Guid tenantId, CancellationToken ct)
    {
        var v = await db.TextosDpVersion.AsNoTracking()
            .Where(x => x.Estado == EstadoTextoDp.Aprobada && (x.TenantId == tenantId || x.TenantId == null))
            .OrderByDescending(x => x.TenantId != null)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return v is null ? null : new TextoVigente(v.Id, v.NumeroVersion, v.TenantId is null, ContenidoTextoJson.Leer(v.Contenido));
    }
}

/// <summary>
/// Qué empresas tienen con qué enviar cartas: las de texto propio aprobado, o todas si el de FLIT lo está. La misma regla de
/// <see cref="ServicioTextosDp.VigenteAsync"/>, leída una vez para las pantallas que listan empresas.
/// </summary>
internal sealed record TextosAprobados(bool DeFlit, IReadOnlySet<Guid> Propios)
{
    public bool Tiene(Guid empresa) => DeFlit || Propios.Contains(empresa);

    public static async Task<TextosAprobados> LeerAsync(ComparendosDb db, CancellationToken ct)
    {
        var duenos = await db.TextosDpVersion.AsNoTracking().Where(x => x.Estado == EstadoTextoDp.Aprobada).Select(x => x.TenantId).Distinct().ToListAsync(ct).ConfigureAwait(false);
        return new(duenos.Contains(null), duenos.OfType<Guid>().ToHashSet());
    }
}

/// <summary>Junta los hechos de cada comparendo, el registro de cámaras y lo que el abogado apagó.</summary>
internal sealed class ServicioArgumentosDp(ComparendosDb db, ITextosDp textos, IVeredictoCamaras camaras) : IArgumentosDp
{
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ArgumentoAplicable>>> DeAsync(Guid tenantId, IReadOnlyCollection<Comparendo> comparendos, DateOnly hoy, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(comparendos);
        var hechos = comparendos.Where(c => c is { EsFotomulta: true, OrganismoTransitoId: not null, FechaImposicion: not null })
            .Select(c => new HechoCamara(c.Id, c.OrganismoTransitoId!.Value, c.FechaImposicion!.Value, c.CodigoInfraccion)).ToList();
        var veredictos = hechos.Count == 0 ? new Dictionary<Guid, VeredictoCamara>() : await camaras.DeAsync(hechos, ct).ConfigureAwait(false);
        var apagados = (await textos.VigenteAsync(tenantId, ct).ConfigureAwait(false))?.Contenido.Argumentos.Where(a => !a.Activo).Select(a => a.Letra).ToHashSet() ?? [];
        var ids = comparendos.Select(c => c.Id).ToList();
        // Un comparendo puede tener varias resoluciones: la más antigua dice si se decidió a tiempo. Si alguna no trae fecha cuenta esa: pudo ser la primera, y no se afirma que salió tarde.
        var resoluciones = (await db.Resoluciones.AsNoTracking().Where(r => r.TenantId == tenantId && r.ComparendoId != null && ids.Contains(r.ComparendoId.Value))
                .Select(r => new { r.ComparendoId, r.Numero, r.FechaResolucion }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(r => r.ComparendoId!.Value).ToDictionary(g => g.Key, g => g.OrderBy(r => r.FechaResolucion is not null).ThenBy(r => r.FechaResolucion).First());
        return comparendos.ToDictionary(c => c.Id, c => (IReadOnlyList<ArgumentoAplicable>)[.. EvaluadorArgumentos.Evaluar(
            new DatosArgumentos(c.FechaImposicion, c.CodigoInfraccion, c.EsFotomulta, resoluciones.GetValueOrDefault(c.Id)?.Numero, resoluciones.GetValueOrDefault(c.Id)?.FechaResolucion, c.NumeroCoactivo, c.FechaCoactivo,
                veredictos.TryGetValue(c.Id, out var v) ? v : null), hoy).Where(a => !apagados.Contains(a.Letra))]);
    }
}

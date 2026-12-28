using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>
/// Los envíos masivos de antes de las cartas (HU #13489), solo para consultarlos. Ahora se envían varios comparendos con
/// <see cref="Cartas.EnvioCartas"/>.
/// </summary>
public static class LotesDpEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/dp/lotes", Listar).RequirePermiso(Permisos.DpEnviarMasivo);
        api.MapGet("/dp/lotes/{id:guid}", Detalle).RequirePermiso(Permisos.DpEnviarMasivo);
    }

    private static async Task<IResult> Listar(UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(null, obligatoria: false);
        return Results.Ok(await db.LotesDp.AsNoTracking().Where(l => tenant == null || l.TenantId == tenant).OrderByDescending(l => l.CreadoEn).Take(50)
            .Select(l => new { l.Id, estado = l.Estado.ToString(), l.Total, l.Enviados, l.Omitidos, l.Fallidos, l.CreadoEn, l.TerminadoEn }).ToListAsync(ct).ConfigureAwait(false));
    }

    private static async Task<IResult> Detalle(Guid id, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var lote = await db.LotesDp.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct).ConfigureAwait(false);
        if (lote is null || (!usuario.EsSuperAdmin && lote.TenantId != usuario.EmpresaId))
            throw ReglaException.NoEncontrado("El lote");
        var items = await (from i in db.LoteDpItems.AsNoTracking()
                           join c in db.Comparendos.AsNoTracking() on i.ComparendoId equals c.Id into cs
                           from c in cs.DefaultIfEmpty()
                           join d in db.DerechosPeticion.AsNoTracking() on i.DerechoPeticionId equals d.Id into ds
                           from d in ds.DefaultIfEmpty()
                           where i.LoteId == id
                           select new { i.ComparendoId, numero = c == null ? null : c.Numero, estado = i.Estado.ToString(), i.Motivo, radicado = d == null ? null : d.Radicado })
            .ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { lote.Id, estado = lote.Estado.ToString(), lote.Total, lote.Enviados, lote.Omitidos, lote.Fallidos, lote.CreadoEn, lote.TerminadoEn, items });
    }
}

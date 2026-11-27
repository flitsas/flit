using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Bandeja;

/// <summary>
/// HU #14758: listado de resoluciones de la empresa (las que guarda la ingesta, HU #14757), filtrado por NIT y paginado.
/// Mismo permiso, empresa de lectura y forma de página que la bandeja de comparendos.
/// </summary>
public static class ResolucionesEndpoints
{
    /// <summary>Tamaños de página del estándar del repo.</summary>
    public static readonly int[] Tamanos = [10, 20, 30, 50];

    /// <summary>Una resolución. <c>Nit</c> es la base sin dígito de verificación (como se guarda y se consulta).</summary>
    public sealed record FilaResolucion(Guid Id, string Numero, DateOnly? FechaResolucion, string? Tipo, decimal? ValorTotal, string? NumeroComparendo,
        Guid? ComparendoId, string? Nit, string? Secretaria, string? EstadoFuente);

    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/comparendos/resoluciones", Listar).RequirePermiso(Permisos.BandejaVer);

    /// <summary>
    /// Bases de NIT que puede ser lo escrito: «900123456», «900.123.456-7» (con el dígito, que debe ser el de la DIAN) o el pegado
    /// «9001234567» (también se acepta como base + dígito si el último es el de la DIAN). Texto que no es un NIT: ninguna.
    /// </summary>
    internal static List<string> BasesDe(string texto)
    {
        var bases = new List<string>();
        if (Nit.Normalizar(texto) is { } normal)
            bases.Add(normal);
        if (Nit.Separar(texto) is { Dv: null } s && s.Base.Length > 1 && Nit.DigitoVerificacion(s.Base[..^1]) == s.Base[^1] - '0')
            bases.Add(s.Base[..^1]);
        return bases;
    }

    /// <summary>
    /// <c>?nit=</c> acepta lo mismo que la bandeja: el id del NIT monitoreado (Guid, lo que manda el dashboard) o el número del NIT,
    /// con o sin dígito de verificación. <c>?empresa=</c> solo para SuperAdmin; <c>?pagina=</c>, <c>?tamano=</c> (10, 20, 30, 50; por defecto 10).
    /// </summary>
    private static async Task<IResult> Listar(HttpRequest request, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        string? S(string k) => request.Query[k].FirstOrDefault() is { Length: > 0 } v ? v.Trim() : null;
        var tenant = usuario.EmpresaLectura(Guid.TryParse(S("empresa"), out var e) ? e : null);
        var pagina = int.TryParse(S("pagina"), out var p) && p > 0 ? p : 1;
        var tamano = int.TryParse(S("tamano"), out var t) && Tamanos.Contains(t) ? t : Tamanos[0];

        var q = db.Resoluciones.AsNoTracking().Where(r => r.TenantId == tenant);
        if (S("nit") is { } nit)
        {
            if (Guid.TryParse(nit, out var idNit))
            {
                // Igual que la tarjeta (ResolucionesPorNitDb): se cuenta por NitConsultado == NumeroBase del NIT vigente de la empresa.
                // Un Guid eliminado, de otra empresa o que no es NIT no resuelve ninguna base: lista vacía.
                var numeroBase = await db.IdentificacionesMonitoreadas.AsNoTracking()
                    .Where(i => i.Id == idNit && i.TenantId == tenant && i.EliminadoEn == null && i.TipoDocumento == TipoDocumento.NIT)
                    .Select(i => i.NumeroBase).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                q = numeroBase is null ? q.Where(_ => false) : q.Where(r => r.NitConsultado == numeroBase);
            }
            else
            {
                var bases = BasesDe(nit);
                q = q.Where(r => r.NitConsultado != null && bases.Contains(r.NitConsultado));
            }
        }

        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var items = await q.OrderByDescending(r => r.FechaResolucion).ThenBy(r => r.Numero).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(r => new FilaResolucion(r.Id, r.Numero, r.FechaResolucion, r.TipoResolucion, r.ValorTotal, r.NumeroComparendo, r.ComparendoId,
                r.NitConsultado, r.Secretaria, r.EstadoFuente))
            .ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new Pagina<FilaResolucion>(items, total, pagina, tamano));
    }
}

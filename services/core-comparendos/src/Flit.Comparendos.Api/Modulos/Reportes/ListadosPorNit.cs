using System.Globalization;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>Un comparendo en el listado de un NIT.</summary>
public sealed record FilaComparendoNit(
    Guid Id, string Numero, DateOnly? FechaImposicion, string? Placa, string? CodigoInfraccion, string? DescripcionInfraccion,
    string? OrganismoTransito, string? EstadoJuridico, decimal Valor);

/// <summary>Una resolución en el listado de un NIT.</summary>
public sealed record FilaResolucionNit(
    Guid Id, string Numero, DateOnly? Fecha, string? Tipo, string? NumeroComparendo, string? Secretaria, string? EstadoFuente, decimal? Valor);

/// <summary>Valores distintos del NIT (sin filtros) para los selectores de estado y oficina.</summary>
public sealed record OpcionesFiltro(IReadOnlyList<string> Estados, IReadOnlyList<string> Oficinas);

/// <summary>Filtros opcionales de un listado por NIT (HU #14758). Todos se combinan con AND; las fechas son inclusivas.</summary>
public sealed record FiltroListadoNit(string? Texto = null, DateOnly? Desde = null, DateOnly? Hasta = null, IReadOnlyList<string>? Estados = null, IReadOnlyList<string>? Oficinas = null)
{
    /// <summary>Carácter de escape de los patrones ILIKE.</summary>
    public const string Escape = "\\";

    /// <summary>Interpreta los textos de la petición; devuelve el mensaje de error si una fecha es inválida o <c>desde</c> es mayor que <c>hasta</c>.</summary>
    public static (FiltroListadoNit? Filtro, string? Error) Interpretar(string? texto, string? desde, string? hasta, IEnumerable<string>? estados, IEnumerable<string>? oficinas)
    {
        if (!Fecha(desde, out var d1) || !Fecha(hasta, out var h1))
            return (null, "Las fechas deben tener el formato yyyy-MM-dd.");
        if (d1 > h1)
            return (null, "La fecha desde no puede ser mayor que la fecha hasta.");
        return (new FiltroListadoNit(Limpio(texto), d1, h1, Lista(estados), Lista(oficinas)), null);
    }

    internal string? PatronTexto => Texto is null
        ? null
        : "%" + Texto.Replace(Escape, Escape + Escape, StringComparison.Ordinal).Replace("%", Escape + "%", StringComparison.Ordinal).Replace("_", Escape + "_", StringComparison.Ordinal) + "%";

    private static List<string>? Lista(IEnumerable<string>? v)
    {
        var l = v?.Select(x => x?.Trim() ?? string.Empty).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        return l is { Count: > 0 } ? l : null;
    }

    private static string? Limpio(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static bool Fecha(string? v, out DateOnly? fecha)
    {
        fecha = null;
        if (string.IsNullOrWhiteSpace(v))
            return true;
        if (!DateOnly.TryParseExact(v.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return false;
        fecha = d;
        return true;
    }
}

/// <summary>Una página de un listado por NIT, con el NIT al que pertenece.</summary>
public sealed record PaginaPorNit<T>(Guid NitId, TipoDocumento TipoDocumento, string Nit, string? RazonSocial, IReadOnlyList<T> Items, int Total, int Pagina, int Tamano, OpcionesFiltro Opciones, decimal ValorTotal = 0m);

/// <summary>
/// Listados por NIT para Trámites (HU #14758, ADR-0094): el detalle detrás de las tarjetas de <see cref="ServicioMetricasPorNit"/>,
/// con exactamente su criterio, de modo que el total del listado es la cantidad de la tarjeta. Comparendos: todos los del NIT salvo
/// los desaparecidos de la fuente. Resoluciones: las de la empresa con <c>NitConsultado</c> igual al número base del NIT vigente
/// (aunque no haya identificación monitoreada detrás). Un NIT eliminado, inexistente o de otra empresa devuelve <c>null</c>.
/// </summary>
public sealed class ServicioListadosPorNit(ComparendosDb db)
{
    /// <summary>Tamaños de página del estándar del repo.</summary>
    public static readonly int[] Tamanos = [10, 20, 30, 50];

    public static int Tamano(int pedido) => Tamanos.Contains(pedido) ? pedido : Tamanos[0];

    private sealed record NitVigente(Guid Id, TipoDocumento TipoDocumento, string NumeroBase, string Numero, string? Titular);

    private async Task<NitVigente?> NitAsync(Guid tenantId, Guid nitId, CancellationToken ct)
    {
        var n = await db.IdentificacionesMonitoreadas.AsNoTracking()
            .Where(i => i.Id == nitId && i.TenantId == tenantId && i.EliminadoEn == null)
            .Select(i => new { i.Id, i.TipoDocumento, i.NumeroBase, i.DigitoVerificacion, i.NombreTitular })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (n is null)
            return null;
        var titular = n.NombreTitular;
        if (string.IsNullOrWhiteSpace(titular))
            titular = (await ServicioMetricasPorNit.NombresDeComparendosAsync(db, tenantId, [n.Id], ct).ConfigureAwait(false)).GetValueOrDefault(n.Id);
        return new NitVigente(n.Id, n.TipoDocumento, n.NumeroBase, ServicioMetricasPorNit.Numero(n.TipoDocumento, n.NumeroBase, n.DigitoVerificacion), titular);
    }

    public async Task<PaginaPorNit<FilaComparendoNit>?> ComparendosAsync(Guid tenantId, Guid nitId, int pagina, int tamano, CancellationToken ct, FiltroListadoNit? filtro = null)
    {
        if (await NitAsync(tenantId, nitId, ct).ConfigureAwait(false) is not { } nit)
            return null;
        pagina = Math.Max(1, pagina);
        tamano = Tamano(tamano);
        var baseQ = db.Comparendos.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IdentificacionMonitoreadaId == nitId && !(!c.Activo && c.MotivoInactivacion == MotivoInactivacion.DesaparecidoFuente))
            .Select(c => new { C = c, Oficina = db.OrganismosTransito.Where(o => o.Id == c.OrganismoTransitoId).Select(o => o.Nombre).FirstOrDefault() ?? c.SecretariaTexto });

        var estados = await baseQ.Where(x => x.C.EstadoFuente != null).Select(x => x.C.EstadoFuente!).Distinct().OrderBy(e => e).ToListAsync(ct).ConfigureAwait(false);
        var oficinas = await baseQ.Where(x => x.Oficina != null).Select(x => x.Oficina!).Distinct().OrderBy(e => e).ToListAsync(ct).ConfigureAwait(false);

        var q = baseQ;
        if (filtro?.PatronTexto is { } patron)
            q = q.Where(x => EF.Functions.ILike(x.C.Numero, patron, FiltroListadoNit.Escape) || (x.C.Placa != null && EF.Functions.ILike(x.C.Placa, patron, FiltroListadoNit.Escape)));
        if (filtro?.Desde is { } desde)
            q = q.Where(x => x.C.FechaImposicion >= desde);
        if (filtro?.Hasta is { } hasta)
            q = q.Where(x => x.C.FechaImposicion <= hasta);
        if (filtro?.Estados is { } sel)
            q = q.Where(x => sel.Contains(x.C.EstadoFuente!));
        if (filtro?.Oficinas is { } selOf)
            q = q.Where(x => selOf.Contains(x.Oficina!));

        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var valorTotal = await q.SumAsync(x => x.C.ValorTotal ?? 0m, ct).ConfigureAwait(false);
        var filas = await q.OrderBy(x => x.C.FechaImposicion == null).ThenByDescending(x => x.C.FechaImposicion).ThenBy(x => x.C.Numero).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(x => new FilaComparendoNit(x.C.Id, x.C.Numero, x.C.FechaImposicion, x.C.Placa, x.C.CodigoInfraccion, x.C.DescripcionInfraccion, x.Oficina, x.C.EstadoFuente, x.C.ValorTotal ?? 0m))
            .ToListAsync(ct).ConfigureAwait(false);
        return new PaginaPorNit<FilaComparendoNit>(nit.Id, nit.TipoDocumento, nit.Numero, nit.Titular, filas, total, pagina, tamano, new OpcionesFiltro(estados, oficinas), valorTotal);
    }

    public async Task<PaginaPorNit<FilaResolucionNit>?> ResolucionesAsync(Guid tenantId, Guid nitId, int pagina, int tamano, CancellationToken ct, FiltroListadoNit? filtro = null)
    {
        if (await NitAsync(tenantId, nitId, ct).ConfigureAwait(false) is not { } nit)
            return null;
        pagina = Math.Max(1, pagina);
        tamano = Tamano(tamano);
        var baseQ = db.Resoluciones.AsNoTracking().Where(r => r.TenantId == tenantId && r.NitConsultado == nit.NumeroBase);

        var estados = await baseQ.Where(r => r.EstadoFuente != null).Select(r => r.EstadoFuente!).Distinct().OrderBy(e => e).ToListAsync(ct).ConfigureAwait(false);
        var oficinas = await baseQ.Where(r => r.Secretaria != null).Select(r => r.Secretaria!).Distinct().OrderBy(e => e).ToListAsync(ct).ConfigureAwait(false);

        var q = baseQ;
        if (filtro?.PatronTexto is { } patron)
            q = q.Where(r => EF.Functions.ILike(r.Numero, patron, FiltroListadoNit.Escape) || (r.NumeroComparendo != null && EF.Functions.ILike(r.NumeroComparendo, patron, FiltroListadoNit.Escape)));
        if (filtro?.Desde is { } desde)
            q = q.Where(r => r.FechaResolucion >= desde);
        if (filtro?.Hasta is { } hasta)
            q = q.Where(r => r.FechaResolucion <= hasta);
        if (filtro?.Estados is { } sel)
            q = q.Where(r => sel.Contains(r.EstadoFuente!));
        if (filtro?.Oficinas is { } selOf)
            q = q.Where(r => selOf.Contains(r.Secretaria!));

        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var valorTotal = await q.SumAsync(r => r.ValorTotal ?? 0m, ct).ConfigureAwait(false);
        var filas = await q.OrderBy(r => r.FechaResolucion == null).ThenByDescending(r => r.FechaResolucion).ThenBy(r => r.Numero).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(r => new FilaResolucionNit(r.Id, r.Numero, r.FechaResolucion, r.TipoResolucion, r.NumeroComparendo, r.Secretaria, r.EstadoFuente, r.ValorTotal))
            .ToListAsync(ct).ConfigureAwait(false);
        return new PaginaPorNit<FilaResolucionNit>(nit.Id, nit.TipoDocumento, nit.Numero, nit.Titular, filas, total, pagina, tamano, new OpcionesFiltro(estados, oficinas), valorTotal);
    }
}

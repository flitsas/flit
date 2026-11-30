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

/// <summary>Una página de un listado por NIT, con el NIT al que pertenece.</summary>
public sealed record PaginaPorNit<T>(Guid NitId, TipoDocumento TipoDocumento, string Nit, string? RazonSocial, IReadOnlyList<T> Items, int Total, int Pagina, int Tamano);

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
            .Where(i => i.Id == nitId && i.TenantId == tenantId && i.EliminadoEn == null && i.TipoDocumento == TipoDocumento.NIT)
            .Select(i => new { i.Id, i.TipoDocumento, i.NumeroBase, i.DigitoVerificacion, i.NombreTitular })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return n is null
            ? null
            : new NitVigente(n.Id, n.TipoDocumento, n.NumeroBase, $"{n.NumeroBase}{(n.DigitoVerificacion is { } dv ? $"-{dv.ToString(CultureInfo.InvariantCulture)}" : string.Empty)}", n.NombreTitular);
    }

    public async Task<PaginaPorNit<FilaComparendoNit>?> ComparendosAsync(Guid tenantId, Guid nitId, int pagina, int tamano, CancellationToken ct)
    {
        if (await NitAsync(tenantId, nitId, ct).ConfigureAwait(false) is not { } nit)
            return null;
        pagina = Math.Max(1, pagina);
        tamano = Tamano(tamano);
        var q = db.Comparendos.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IdentificacionMonitoreadaId == nitId && !(!c.Activo && c.MotivoInactivacion == MotivoInactivacion.DesaparecidoFuente));
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var filas = await q.OrderBy(c => c.FechaImposicion == null).ThenByDescending(c => c.FechaImposicion).ThenBy(c => c.Numero).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(c => new FilaComparendoNit(c.Id, c.Numero, c.FechaImposicion, c.Placa, c.CodigoInfraccion, c.DescripcionInfraccion,
                db.OrganismosTransito.Where(o => o.Id == c.OrganismoTransitoId).Select(o => o.Nombre).FirstOrDefault() ?? c.SecretariaTexto,
                c.EstadoFuente, c.ValorTotal ?? 0m))
            .ToListAsync(ct).ConfigureAwait(false);
        return new PaginaPorNit<FilaComparendoNit>(nit.Id, nit.TipoDocumento, nit.Numero, nit.Titular, filas, total, pagina, tamano);
    }

    public async Task<PaginaPorNit<FilaResolucionNit>?> ResolucionesAsync(Guid tenantId, Guid nitId, int pagina, int tamano, CancellationToken ct)
    {
        if (await NitAsync(tenantId, nitId, ct).ConfigureAwait(false) is not { } nit)
            return null;
        pagina = Math.Max(1, pagina);
        tamano = Tamano(tamano);
        var q = db.Resoluciones.AsNoTracking().Where(r => r.TenantId == tenantId && r.NitConsultado == nit.NumeroBase);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var filas = await q.OrderBy(r => r.FechaResolucion == null).ThenByDescending(r => r.FechaResolucion).ThenBy(r => r.Numero).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(r => new FilaResolucionNit(r.Id, r.Numero, r.FechaResolucion, r.TipoResolucion, r.NumeroComparendo, r.Secretaria, r.EstadoFuente, r.ValorTotal))
            .ToListAsync(ct).ConfigureAwait(false);
        return new PaginaPorNit<FilaResolucionNit>(nit.Id, nit.TipoDocumento, nit.Numero, nit.Titular, filas, total, pagina, tamano);
    }
}

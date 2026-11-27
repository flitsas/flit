using System.Globalization;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>Valor y cantidad de las resoluciones de un NIT.</summary>
public sealed record ResumenResoluciones(decimal Valor, int Cantidad);

/// <summary>
/// Punto de extensión de las resoluciones (HU #14761; el modelo lo crea la HU #14757). Devuelve, por id de NIT monitoreado
/// de la empresa, lo que suman sus resoluciones; un NIT que no aparece cuenta como 0. Mientras el modelo no exista, el
/// registro por defecto es <see cref="SinResoluciones"/>; la HU #14757 reemplaza ese registro y el contrato gRPC no cambia.
/// </summary>
public interface IFuenteResolucionesPorNit
{
    Task<IReadOnlyDictionary<Guid, ResumenResoluciones>> ResumenPorNitAsync(Guid tenantId, CancellationToken ct);
}

/// <summary>Sin modelo de resoluciones todavía: ningún NIT tiene.</summary>
public sealed class SinResoluciones : IFuenteResolucionesPorNit
{
    public Task<IReadOnlyDictionary<Guid, ResumenResoluciones>> ResumenPorNitAsync(Guid tenantId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, ResumenResoluciones>>(new Dictionary<Guid, ResumenResoluciones>());
}

/// <summary>Una fila de las tarjetas del dashboard de Trámites: un NIT monitoreado con sus totales.</summary>
public sealed record FilaMetricasNit(
    Guid NitId, TipoDocumento TipoDocumento, string Nit, string? RazonSocial,
    decimal ValorComparendos, int CantidadComparendos, decimal ValorResoluciones, int CantidadResoluciones);

/// <summary>
/// Métricas por NIT para Trámites (HU #14761, ADR-0094). Regla de FLIT 1: suma y cuenta TODOS los comparendos del NIT
/// (pagados, prescritos, con DP…) salvo los que la fuente ya no trae: «No encontrado en fuente», es decir, inactivos por
/// <see cref="MotivoInactivacion.DesaparecidoFuente"/>. Los inactivados por un operador sí cuentan. Es distinta de la
/// «deuda activa» de <see cref="ServicioReportes.TotalesPorNitAsync"/>, que sigue igual para el dashboard de Comparendos.
/// Sin fila para los comparendos sin NIT ni para los NITs dados de baja (<c>IdentificacionMonitoreada.Activo</c> en falso).
/// </summary>
public sealed class ServicioMetricasPorNit(ComparendosDb db, IFuenteResolucionesPorNit resoluciones)
{
    public async Task<List<FilaMetricasNit>> ListarAsync(Guid tenantId, CancellationToken ct)
    {
        var nits = await db.IdentificacionesMonitoreadas.AsNoTracking()
            .Where(i => i.TenantId == tenantId && i.Activo && i.TipoDocumento == TipoDocumento.NIT)
            .Select(i => new { i.Id, i.TipoDocumento, i.NumeroBase, i.DigitoVerificacion, i.NombreTitular })
            .ToListAsync(ct).ConfigureAwait(false);
        if (nits.Count == 0)
            return [];

        var ids = nits.Select(n => n.Id).ToList();
        var totales = await db.Comparendos.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IdentificacionMonitoreadaId != null && ids.Contains(c.IdentificacionMonitoreadaId.Value)
                && !(!c.Activo && c.MotivoInactivacion == MotivoInactivacion.DesaparecidoFuente))
            .GroupBy(c => c.IdentificacionMonitoreadaId!.Value)
            .Select(g => new { Nit = g.Key, Valor = g.Sum(c => c.ValorTotal ?? 0), Cantidad = g.Count() })
            .ToDictionaryAsync(x => x.Nit, ct).ConfigureAwait(false);
        var deResoluciones = await resoluciones.ResumenPorNitAsync(tenantId, ct).ConfigureAwait(false);

        return [.. nits
            .Select(n =>
            {
                totales.TryGetValue(n.Id, out var t);
                deResoluciones.TryGetValue(n.Id, out var r);
                return new FilaMetricasNit(
                    n.Id, n.TipoDocumento, $"{n.NumeroBase}{(n.DigitoVerificacion is { } dv ? $"-{dv.ToString(CultureInfo.InvariantCulture)}" : string.Empty)}", n.NombreTitular,
                    t?.Valor ?? 0m, t?.Cantidad ?? 0, r?.Valor ?? 0m, r?.Cantidad ?? 0);
            })
            .OrderByDescending(m => m.ValorComparendos).ThenBy(m => m.Nit, StringComparer.Ordinal)];
    }
}

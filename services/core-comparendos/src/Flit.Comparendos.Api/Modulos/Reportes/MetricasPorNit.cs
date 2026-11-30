using System.Globalization;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>Valor y cantidad de las resoluciones de un NIT.</summary>
public sealed record ResumenResoluciones(decimal Valor, int Cantidad);

/// <summary>
/// Punto de extensión de las resoluciones (HU #14761; el modelo lo crea la HU #14757). Devuelve, por id de NIT monitoreado
/// de la empresa, lo que suman sus resoluciones; un NIT que no aparece cuenta como 0. El registro por defecto es
/// <see cref="ResolucionesPorNitDb"/>.
/// </summary>
public interface IFuenteResolucionesPorNit
{
    Task<IReadOnlyDictionary<Guid, ResumenResoluciones>> ResumenPorNitAsync(Guid tenantId, CancellationToken ct);
}

/// <summary>Sin modelo de resoluciones: ningún NIT tiene. Útil como doble en pruebas.</summary>
public sealed class SinResoluciones : IFuenteResolucionesPorNit
{
    public Task<IReadOnlyDictionary<Guid, ResumenResoluciones>> ResumenPorNitAsync(Guid tenantId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, ResumenResoluciones>>(new Dictionary<Guid, ResumenResoluciones>());
}

/// <summary>
/// Fuente real (HU #14757): suma las resoluciones de la empresa y las asigna a cada NIT monitoreado por su número base
/// (sin dígito de verificación). Las resoluciones sin NIT consultado no se asignan a ninguna tarjeta.
/// </summary>
public sealed class ResolucionesPorNitDb(ComparendosDb db) : IFuenteResolucionesPorNit
{
    public async Task<IReadOnlyDictionary<Guid, ResumenResoluciones>> ResumenPorNitAsync(Guid tenantId, CancellationToken ct)
    {
        var resumen = await db.ResumenPorNitAsync(tenantId, null, ct).ConfigureAwait(false);
        var porBase = resumen.Where(r => r.NitConsultado is not null).ToDictionary(r => r.NitConsultado!, r => r);
        var resultado = new Dictionary<Guid, ResumenResoluciones>();
        if (porBase.Count == 0)
            return resultado;

        var nits = await db.IdentificacionesMonitoreadas.AsNoTracking()
            .Where(i => i.TenantId == tenantId && i.EliminadoEn == null)
            .Select(i => new { i.Id, i.NumeroBase }).ToListAsync(ct).ConfigureAwait(false);
        foreach (var n in nits)
            if (porBase.TryGetValue(n.NumeroBase, out var r))
                resultado[n.Id] = new ResumenResoluciones(r.ValorTotal, r.Cantidad);
        return resultado;
    }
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
/// Sin fila para los comparendos sin NIT ni para los NITs eliminados (<c>IdentificacionMonitoreada.EliminadoEn</c>); un NIT solo desactivado conserva su tarjeta.
/// </summary>
public sealed class ServicioMetricasPorNit(ComparendosDb db, IFuenteResolucionesPorNit resoluciones)
{
    /// <summary>Número a mostrar: con dígito de verificación solo si es NIT; otros tipos, el número tal cual.</summary>
    internal static string Numero(TipoDocumento tipo, string numeroBase, short? dv) =>
        tipo == TipoDocumento.NIT && dv is { } d ? $"{numeroBase}-{d.ToString(CultureInfo.InvariantCulture)}" : numeroBase;

    /// <summary>
    /// Solo lectura: para las identificaciones sin razón social registrada, el nombre del infractor/titular del comparendo más
    /// reciente que trajo la consulta. Las resoluciones no guardan nombre, así que no hay otra fuente; sin dato, no hay entrada.
    /// </summary>
    internal static async Task<Dictionary<Guid, string>> NombresDeComparendosAsync(ComparendosDb db, Guid tenantId, IReadOnlyCollection<Guid> nitIds, CancellationToken ct)
    {
        if (nitIds.Count == 0)
            return [];
        var filas = await db.Comparendos.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IdentificacionMonitoreadaId != null && nitIds.Contains(c.IdentificacionMonitoreadaId.Value)
                && c.NombreInfractor != null && c.NombreInfractor.Trim() != "")
            .OrderByDescending(c => c.CreadoEn)
            .Select(c => new { Nit = c.IdentificacionMonitoreadaId!.Value, c.NombreInfractor })
            .ToListAsync(ct).ConfigureAwait(false);
        return filas.GroupBy(f => f.Nit).ToDictionary(g => g.Key, g => g.First().NombreInfractor!.Trim());
    }

    public async Task<List<FilaMetricasNit>> ListarAsync(Guid tenantId, CancellationToken ct)
    {
        var nits = await db.IdentificacionesMonitoreadas.AsNoTracking()
            .Where(i => i.TenantId == tenantId && i.EliminadoEn == null)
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
        var sinNombre = nits.Where(n => string.IsNullOrWhiteSpace(n.NombreTitular)).Select(n => n.Id).ToList();
        var nombres = await NombresDeComparendosAsync(db, tenantId, sinNombre, ct).ConfigureAwait(false);

        return [.. nits
            .Select(n =>
            {
                totales.TryGetValue(n.Id, out var t);
                deResoluciones.TryGetValue(n.Id, out var r);
                return new FilaMetricasNit(
                    n.Id, n.TipoDocumento, Numero(n.TipoDocumento, n.NumeroBase, n.DigitoVerificacion),
                    string.IsNullOrWhiteSpace(n.NombreTitular) ? nombres.GetValueOrDefault(n.Id) : n.NombreTitular,
                    t?.Valor ?? 0m, t?.Cantidad ?? 0, r?.Valor ?? 0m, r?.Cantidad ?? 0);
            })
            .OrderByDescending(m => m.ValorComparendos).ThenBy(m => m.Nit, StringComparer.Ordinal)];
    }
}

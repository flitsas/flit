using Flit.Diagnostico.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Diagnostico.Api.Modulos.Configuracion;

/// <summary>
/// Últimas filas de <c>cambios_contrato</c> (HU #14872 H-03). Solo las ve el SuperAdmin: el resto de la configuración
/// recibe una lista vacía, sin leer la tabla ni preguntar los nombres a Identidad.
/// </summary>
internal static class CambiosContratoLista
{
    public const int Maximo = 20;

    /// <summary>Historial visible: filas reales para el SuperAdmin y lista vacía para cualquier otro rol.</summary>
    public static Task<IReadOnlyList<CambioContratoDto>> VisiblesAsync(
        bool esSuperAdmin, IQueryable<CambioContrato> origen, Guid empresa, IResolutorNombresUsuario nombres, CancellationToken ct) =>
        esSuperAdmin
            ? UltimosAsync(origen, empresa, nombres, ct)
            : Task.FromResult<IReadOnlyList<CambioContratoDto>>([]);

    /// <summary>
    /// <paramref name="origen"/> ya viene acotado a <paramref name="empresa"/>: la compañía pasa <c>db.Set&lt;CambioContrato&gt;()</c>
    /// (filtro global por empresa del token) y el backoffice su lectura entre empresas (<c>DeLaEmpresa</c>), que es el único
    /// módulo que puede saltarse el filtro (HU #13728, <c>IgnoreQueryFiltersSoloEnBackofficeTests</c>).
    /// </summary>
    public static async Task<IReadOnlyList<CambioContratoDto>> UltimosAsync(
        IQueryable<CambioContrato> origen, Guid empresa, IResolutorNombresUsuario nombres, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(origen);
        ArgumentNullException.ThrowIfNull(nombres);
        var filas = await origen
            .AsNoTracking()
            .Where(c => c.TenantId == empresa)
            .OrderByDescending(c => c.Fecha)
            .Take(Maximo)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var etiquetas = await nombres.ResolverAsync(empresa, filas.Select(c => c.UsuarioId), ct).ConfigureAwait(false);
        return filas.Select(c => new CambioContratoDto(
            c.Campo,
            c.ValorAnterior,
            c.ValorNuevo,
            c.Fecha,
            etiquetas.GetValueOrDefault(c.UsuarioId, ResolutorNombresUsuario.NoDisponible))).ToList();
    }
}
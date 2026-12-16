using Flit.Diagnostico.Api.Persistence;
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
        bool esSuperAdmin, DiagnosticoDb db, Guid empresa, IResolutorNombresUsuario nombres, CancellationToken ct) =>
        esSuperAdmin
            ? UltimosAsync(db, empresa, nombres, ct)
            : Task.FromResult<IReadOnlyList<CambioContratoDto>>([]);

    public static async Task<IReadOnlyList<CambioContratoDto>> UltimosAsync(
        DiagnosticoDb db, Guid empresa, IResolutorNombresUsuario nombres, CancellationToken ct)
    {
        var filas = await db.Set<CambioContrato>()
            .IgnoreQueryFilters()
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
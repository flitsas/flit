using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Seguimiento;

/// <summary>
/// Consola de Seguimiento y Costos de consultas (Oleada 2B): consolida el consumo real de consultas externas,
/// revalidaciones RUNT y eventos de auditoría de Flotas con estimación de costos por integración.
/// </summary>
internal static class SeguimientoEndpoints
{
    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/admin/seguimiento/resumen", ResumenAsync).RequirePermiso(Permisos.FlotaVer).WithName("SeguimientoConsultasResumen");

    private static async Task<IResult> ResumenAsync(FlotasDb db, TimeProvider reloj, int? dias, CancellationToken ct)
    {
        var ventana = Math.Clamp(dias ?? 30, 1, 90);
        var hoy = FlotaEndpoints.Hoy(reloj);
        var desdeFecha = hoy.AddDays(-ventana);
        var desdeUtc = reloj.GetUtcNow().AddDays(-ventana);

        var consumos = await db.ConsumosExternos.AsNoTracking()
            .Where(c => c.Dia >= desdeFecha)
            .OrderByDescending(c => c.Dia)
            .ToListAsync(ct).ConfigureAwait(false);

        var consultasComparendos = await db.ConsultasExternas.AsNoTracking()
            .CountAsync(c => c.ConsultadoEn >= desdeUtc, ct).ConfigureAwait(false);
        var consultasImpuestos = await db.ConsultasImpuestoExternas.AsNoTracking()
            .CountAsync(c => c.ConsultadoEn >= desdeUtc, ct).ConfigureAwait(false);
        var revalidacionesRunt = await db.Auditoria.AsNoTracking()
            .CountAsync(a => a.Accion == "flota.vehiculo.revalidado" && a.Fecha >= desdeUtc, ct).ConfigureAwait(false);
        var consultasEnVivo = await db.Auditoria.AsNoTracking()
            .CountAsync(a => a.Accion == "flota.comparendo.detalle_vivo" && a.Fecha >= desdeUtc, ct).ConfigureAwait(false);

        var totalExternas = consumos.Sum(c => c.Consultas);
        var porIntegracion = new[]
        {
            new { integracion = "RUNT (Revalidaciones)", consultas = revalidacionesRunt, costoEstimadoCop = revalidacionesRunt * 650m },
            new { integracion = "SIMIT / Comparendos (Solo Flotas)", consultas = consultasComparendos, costoEstimadoCop = consultasComparendos * 450m },
            new { integracion = "Impuesto Vehicular (Solo Flotas)", consultas = consultasImpuestos, costoEstimadoCop = consultasImpuestos * 1300m },
            new { integracion = "Comparendos (Detalle en vivo)", consultas = consultasEnVivo, costoEstimadoCop = 0m },
        };

        var serieDiaria = consumos
            .GroupBy(c => c.Dia)
            .Select(g => new { dia = g.Key.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), consultas = g.Sum(x => x.Consultas) })
            .OrderBy(x => x.dia)
            .ToList();

        return Results.Ok(new
        {
            ventanaDias = ventana,
            totalConsultasExternas = totalExternas,
            costoTotalEstimadoCop = porIntegracion.Sum(x => x.costoEstimadoCop),
            porIntegracion,
            serieDiaria,
        });
    }
}

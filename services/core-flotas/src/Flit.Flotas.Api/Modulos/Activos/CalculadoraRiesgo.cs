using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Activos;

/// <summary>Un activo de la flota con su riesgo de hoy.</summary>
public sealed record ActivoConRiesgo(
    Guid Id,
    string Placa,
    string? Marca,
    string? Linea,
    string Estado,
    DateOnly? Soat,
    DateOnly? Rtm,
    Nivel Nivel,
    IReadOnlyList<Motivo> Motivos,
    int Pendientes,
    decimal ValorPendiente,
    int ImpuestoMora,
    int Siniestros12,
    string? Contrato,
    bool EsPropio = true);

/// <summary>
/// Reúne lo propio de Flotas (documentos, estado, siniestros de 12 meses) con las señales de otros productos
/// (<see cref="IFuentesDeSenales"/>) y aplica <see cref="RiesgoActivo"/>. Todo bajo el filtro por empresa de <see cref="FlotasDb"/>.
/// </summary>
internal sealed class CalculadoraRiesgo(FlotasDb db, IFuentesDeSenales fuentes)
{
    public async Task<List<ActivoConRiesgo>> TodosAsync(DateOnly hoy, string? placa, CancellationToken ct)
    {
        var vehiculos = db.Vehiculos.AsNoTracking();
        if (placa is not null)
            vehiculos = vehiculos.Where(v => v.Placa == placa);
        var filas = await vehiculos.Select(v => new
        {
            v.Id, v.Placa, v.Marca, v.Linea, v.EstadoActivo, v.SoatVence, v.RtmVence, v.DocumentosResultado,
        }).ToListAsync(ct).ConfigureAwait(false);

        var desde = hoy.AddDays(-365);
        var graves = TiposSiniestro.Graves;
        var siniestros = await db.Siniestros.AsNoTracking().Where(s => s.Ocurrido >= desde && (placa == null || s.Placa == placa))
            .GroupBy(s => s.Placa)
            .Select(g => new { Placa = g.Key, Total = g.Count(), Graves = g.Count(x => graves.Contains(x.Tipo)) })
            .ToDictionaryAsync(x => x.Placa, StringComparer.Ordinal, ct).ConfigureAwait(false);
        var usaContratos = await db.Contratos.AsNoTracking().AnyAsync(ct).ConfigureAwait(false);
        var vigentes = usaContratos
            ? (await db.Contratos.AsNoTracking().Where(c => c.Desde <= hoy && (c.Hasta == null || c.Hasta >= hoy) && (placa == null || c.Placa == placa)).ToListAsync(ct).ConfigureAwait(false))
                .GroupBy(c => c.Placa, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Desde).First().Referencia, StringComparer.Ordinal)
            : [];
        var senales = await fuentes.ParaPlacasAsync([.. filas.Select(f => f.Placa)], ct).ConfigureAwait(false);

        return [.. filas.Select(f =>
        {
            siniestros.TryGetValue(f.Placa, out var s);
            senales.TryGetValue(f.Placa, out var x);
            x ??= new SenalesDePlaca();
            var (nivel, motivos) = RiesgoActivo.Calcular(new DatosRiesgo(
                f.EstadoActivo, f.DocumentosResultado == "otro_propietario", f.SoatVence, f.RtmVence, hoy,
                x.Pendientes, x.EnCobroCoactivo, x.ImpuestoMora, x.ImpuestoCobro,
                s?.Total ?? 0, s?.Graves ?? 0, usaContratos, vigentes.ContainsKey(f.Placa)));
            vigentes.TryGetValue(f.Placa, out var contrato);
            return new ActivoConRiesgo(f.Id, f.Placa, f.Marca, f.Linea, f.EstadoActivo, f.SoatVence, f.RtmVence, nivel, motivos,
                x.Pendientes, x.ValorPendiente, x.ImpuestoMora, s?.Total ?? 0, contrato, f.DocumentosResultado != "otro_propietario");
        })];
    }
}

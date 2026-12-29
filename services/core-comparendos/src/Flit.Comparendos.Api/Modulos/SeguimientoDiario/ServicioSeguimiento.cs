using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Calendario;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plazos;
using Flit.Comparendos.Domain.Textos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>
/// Seguimiento diario de una empresa (épica #15278): qué pasó con sus consultas y sus comparendos en un periodo. Solo lee lo que
/// Comparendos ya registra; no consulta ninguna fuente. TODAS las lecturas se acotan por la empresa que resolvió el endpoint: el
/// servicio no tiene un filtro automático por empresa. Muestra fuentes y errores técnicos, así que solo lo usa el SuperAdmin (R3).
/// </summary>
public sealed partial class ServicioSeguimiento(ComparendosDb db, CalendarioService calendario, Reloj reloj)
{
    /// <summary>Cuántos días hábiles hacia adelante se avisan los descuentos.</summary>
    public const int DiasDescuento = 2;

    private static readonly TipoEventoTimeline[] Inactivaciones = [TipoEventoTimeline.InactivadoDesaparicion, TipoEventoTimeline.InactivadoOperador];
    private static readonly TipoEventoTimeline[] DeEstado = [.. Inactivaciones, TipoEventoTimeline.Reactivado];

    public async Task<PeriodoSeguimiento> PeriodoAsync(string? desde, DateOnly? hasta, CancellationToken ct) =>
        PeriodoSeguimiento.Resolver(desde, hasta, reloj.Ahora, await calendario.ActualAsync(ct).ConfigureAwait(false));

    public async Task<DatosSeguimiento> CalcularAsync(Guid empresa, PeriodoSeguimiento periodo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(periodo);
        var nombre = await db.ConfiguracionesEmpresa.AsNoTracking().Where(e => e.TenantId == empresa).Select(e => new { e.EmpresaNombre }).FirstOrDefaultAsync(ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La empresa");
        var habiles = await calendario.ActualAsync(ct).ConfigureAwait(false);

        var (consultas, rondas) = await ConsultasAsync(empresa, periodo, habiles, ct).ConfigureAwait(false);
        var (entraron, salieron) = await MovimientosAsync(empresa, periodo, ct).ConfigureAwait(false);
        return new DatosSeguimiento(
            new EmpresaSeguimiento(empresa, nombre.EmpresaNombre is { Length: > 0 } n ? TextoSeguimiento.Empresa(n) : "la empresa"),
            periodo,
            consultas,
            rondas,
            await ActivosEn(empresa, periodo.Desde).CountAsync(ct).ConfigureAwait(false),
            await ActivosEn(empresa, periodo.Hasta).CountAsync(ct).ConfigureAwait(false),
            entraron,
            salieron,
            await DescuentosAsync(empresa, periodo, habiles, ct).ConfigureAwait(false),
            periodo.HastaAhora ? await EnRevisionAsync(empresa, ct).ConfigureAwait(false) : 0);
    }

    /// <summary>
    /// Los activos en un momento dado, con la línea de tiempo: existían y no tienen una inactivación sin una reactivación posterior.
    /// No se usa <c>inactivado_en</c>: se borra al reactivar y no dice cómo estaba antes.
    /// </summary>
    internal IQueryable<Comparendo> ActivosEn(Guid empresa, DateTimeOffset momento) =>
        db.Comparendos.AsNoTracking().Where(c => c.TenantId == empresa && c.CreadoEn < momento
            && !db.Timeline.Any(e => e.ComparendoId == c.Id && Inactivaciones.Contains(e.Tipo) && e.OcurridoEn < momento
                && !db.Timeline.Any(r => r.ComparendoId == c.Id && r.Tipo == TipoEventoTimeline.Reactivado && r.OcurridoEn > e.OcurridoEn && r.OcurridoEn < momento)));

    private async Task<(List<MovimientoSeguimiento> Entraron, List<MovimientoSeguimiento> Salieron)> MovimientosAsync(Guid empresa, PeriodoSeguimiento p, CancellationToken ct)
    {
        var eventos = await db.Timeline.AsNoTracking()
            .Where(e => e.TenantId == empresa && DeEstado.Contains(e.Tipo) && e.OcurridoEn >= p.Desde && e.OcurridoEn < p.Hasta)
            .Select(e => new EventoDeEstado(e.ComparendoId, e.Tipo, e.OcurridoEn)).ToListAsync(ct).ConfigureAwait(false);
        eventos.AddRange(await db.Comparendos.AsNoTracking()
            .Where(c => c.TenantId == empresa && c.CreadoEn >= p.Desde && c.CreadoEn < p.Hasta)
            .Select(c => new EventoDeEstado(c.Id, null, c.CreadoEn)).ToListAsync(ct).ConfigureAwait(false));
        if (eventos.Count == 0)
            return ([], []);

        var ids = eventos.Select(e => e.Comparendo).Distinct().ToList();
        var antes = (await ActivosEn(empresa, p.Desde).Where(c => ids.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        var (entraron, salieron) = MovimientosDeEstado.Calcular(eventos, antes);
        var fichas = await FichasAsync(db.Comparendos.AsNoTracking().Where(c => c.TenantId == empresa && ids.Contains(c.Id)), ct).ConfigureAwait(false);

        List<MovimientoSeguimiento> Filas(List<EventoDeEstado> lista) => lista
            .OrderByDescending(e => e.En).ThenBy(e => fichas[e.Comparendo].Placa, StringComparer.Ordinal)
            .Select(e =>
            {
                var c = fichas[e.Comparendo];
                return new MovimientoSeguimiento(c.Id, c.Placa, c.Numero, c.Organismo, c.Valor, e.En, Motivo(e.Tipo, c.Ingreso), e.Tipo == TipoEventoTimeline.InactivadoOperador);
            }).ToList();
        return (Filas(entraron), Filas(salieron));
    }

    private static string Motivo(TipoEventoTimeline? tipo, TipoIngreso ingreso) => tipo switch
    {
        TipoEventoTimeline.Reactivado => "Volvió a aparecer en las fuentes",
        TipoEventoTimeline.InactivadoDesaparicion => "Ya no aparece en las fuentes",
        TipoEventoTimeline.InactivadoOperador => "Lo inactivó un usuario",
        _ => ingreso is TipoIngreso.Ocr ? "Registrado desde un documento" : ingreso is TipoIngreso.ManualV1 ? "Registrado por un usuario" : "Nuevo en las fuentes",
    };

    private sealed record Ficha(Guid Id, string? Placa, string Numero, string Organismo, decimal? Valor, TipoIngreso Ingreso, FechasLegales Fechas);

    private async Task<Dictionary<Guid, Ficha>> FichasAsync(IQueryable<Comparendo> comparendos, CancellationToken ct)
    {
        var filas = await (from c in comparendos
                           join o in db.OrganismosTransito.AsNoTracking() on c.OrganismoTransitoId equals o.Id into os
                           from o in os.DefaultIfEmpty()
                           select new { Comparendo = c, Municipio = o!.Municipio, Organismo = o!.Nombre }).ToListAsync(ct).ConfigureAwait(false);
        return filas.ToDictionary(f => f.Comparendo.Id, f => new Ficha(f.Comparendo.Id, f.Comparendo.Placa, f.Comparendo.Numero,
            NombreLugar.De(Primero(f.Comparendo.SecretariaTexto, f.Municipio, f.Organismo)), f.Comparendo.ValorTotal, f.Comparendo.TipoIngreso, Plazos.Fechas(f.Comparendo)));
    }

    private static string? Primero(params string?[] textos) => textos.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

    /// <summary>Descuentos que vencen el último día del periodo o en los 2 días hábiles siguientes, de comparendos activos y sin pagar.</summary>
    private async Task<List<DescuentoSeguimiento>> DescuentosAsync(Guid empresa, PeriodoSeguimiento p, CalendarioHabil habiles, CancellationToken ct)
    {
        var dia = p.Dia;
        var limite = habiles.SumarHabiles(dia, DiasDescuento);
        var motor = new MotorDePlazos(habiles);
        var fichas = await FichasAsync(ActivosEn(empresa, p.Hasta).Where(c => !c.Pagado
            && ((c.FechaFinDescuento50 >= dia && c.FechaFinDescuento50 <= limite) || (c.FechaFinDescuento25 >= dia && c.FechaFinDescuento25 <= limite))), ct).ConfigureAwait(false);
        return fichas.Values.Select(c => (Ficha: c, Situacion: motor.Evaluar(c.Fechas, dia)))
            .Where(x => x.Situacion.DescuentoVigente != Descuento.Ninguno && x.Situacion.FinDescuentoVigente is { } fin && fin <= limite)
            .Select(x => new DescuentoSeguimiento(x.Ficha.Id, x.Ficha.Placa, x.Ficha.Numero, x.Ficha.Organismo, x.Ficha.Valor, (int)x.Situacion.DescuentoVigente, x.Situacion.FinDescuentoVigente!.Value))
            .OrderBy(x => x.Vence).ThenByDescending(x => x.Porcentaje).ThenBy(x => x.Placa, StringComparer.Ordinal).ThenBy(x => x.Numero, StringComparer.Ordinal).ToList();
    }

    /// <summary>Los que una revisión abierta mantiene activos porque faltaron muchos a la vez (la misma regla del Log de migración).</summary>
    private async Task<int> EnRevisionAsync(Guid empresa, CancellationToken ct)
    {
        var listas = await db.LogMigracion.AsNoTracking()
            .Where(l => l.TenantId == empresa && l.ComparendosEnRevisionPorAusencia != null
                && db.ConfiguracionConsultaCanales.Any(c => c.TenantId == l.TenantId && c.Canal == l.Canal && c.RevisionProveedor == l.RevisionProveedor))
            .Select(l => l.ComparendosEnRevisionPorAusencia!).ToListAsync(ct).ConfigureAwait(false);
        return listas.SelectMany(l => l).Distinct().Count();
    }
}

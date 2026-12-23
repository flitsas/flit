using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>
/// Reportes › Gestión y › Derechos de petición del gerente (Epic #14971, HU #14981). Gestión usa lo pendiente del alcance
/// (<see cref="Pendientes"/>: sin periodo, a hoy; con periodo, lo impuesto en él), igual que <see cref="OperacionAsync"/>.
/// DP usa el periodo de <see cref="DpAsync"/>. Todo se agrupa en SQL.
/// </summary>
public sealed partial class ServicioReportes
{
    /// <summary>Tramos de la edad al radicar: días desde la infracción hasta la radicación del DP.</summary>
    public static readonly (string Tramo, int Desde, int Hasta)[] TramosEdad =
        [("Menos de 3 meses", 0, 89), ("De 3 a 6 meses", 90, 179), ("De 6 a 12 meses", 180, 364), ("Más de un año", 365, int.MaxValue)];

    private async Task<OperacionGerente> CalcularOperacionGerenteAsync(Alcance a, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        var pendientes = Pendientes(a);

        // Las diez infracciones que más valor pendiente suman (las «más frecuentes» de Gestión siguen por cantidad).
        var codigos = await pendientes.Where(c => c.CodigoInfraccion != null).GroupBy(c => c.CodigoInfraccion!)
            .Select(g => new { Codigo = g.Key, N = g.Count(), V = g.Sum(c => c.ValorTotal ?? 0), Descripcion = g.Max(c => c.DescripcionInfraccion) })
            .OrderByDescending(x => x.V).ThenByDescending(x => x.N).ThenBy(x => x.Codigo).Take(10).ToListAsync(ct).ConfigureAwait(false);
        var claves = codigos.Select(c => c.Codigo).ToList();
        var catalogo = await db.InfraccionesCatalogo.AsNoTracking().Where(i => claves.Contains(i.Codigo))
            .ToDictionaryAsync(i => i.Codigo, i => i.Descripcion, ct).ConfigureAwait(false);
        var costosas = codigos.Select(c => new InfraccionFrecuente(c.Codigo, catalogo.GetValueOrDefault(c.Codigo) ?? c.Descripcion ?? c.Codigo, c.N, c.V)).ToList();

        // Concentración por valor: qué parte del valor de lo que tiene placa suma el 10 % de las placas que más deben (0–1).
        // Un vehículo es (empresa, placa): con «todas las empresas» no se mezclan (REX).
        var placas = await pendientes.Where(c => c.Placa != null).GroupBy(c => new { c.TenantId, c.Placa }).Select(g => g.Sum(c => c.ValorTotal ?? 0))
            .ToListAsync(ct).ConfigureAwait(false);
        var total = placas.Sum();
        decimal? concentracion = total == 0 ? null
            : Math.Round(placas.OrderByDescending(v => v).Take((int)Math.Ceiling(placas.Count * 0.1)).Sum() / total, 4);

        // Sin fecha de notificación: el mismo criterio que estadoLegal=SinNotificar de la bandeja (sin fecha límite de gestión).
        var sin = await pendientes.Where(c => c.FechaLimiteGestion == null).GroupBy(_ => 1).Select(g => new { N = g.Count(), V = g.Sum(c => c.ValorTotal ?? 0) })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);

        // Hora × día: lunes a domingo por franjas de 3 horas (hora de Colombia, como llega de la fuente); sin hora o sin fecha va aparte.
        var celdas = await pendientes.Where(c => c.FechaImposicion != null && c.HoraImposicion != null)
            .GroupBy(c => new { Dia = c.FechaImposicion!.Value.DayOfWeek, Franja = c.HoraImposicion!.Value.Hour / 3 })
            .Select(g => new { g.Key.Dia, g.Key.Franja, N = g.Count() }).ToListAsync(ct).ConfigureAwait(false);
        var sinHora = await pendientes.CountAsync(c => c.FechaImposicion == null || c.HoraImposicion == null, ct).ConfigureAwait(false);
        var matriz = Enumerable.Range(0, 7).Select(fila => (IReadOnlyList<int>)Enumerable.Range(0, 8)
            .Select(franja => celdas.Where(x => ((int)x.Dia + 6) % 7 == fila && x.Franja == franja).Sum(x => x.N)).ToList()).ToList();

        return new OperacionGerente(costosas, concentracion, new Cifra(sin?.N ?? 0, sin?.V ?? 0), new HoraDia(matriz, sinHora));
    }

    private async Task<DpGerente> CalcularDpGerenteAsync(Alcance a, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);

        // En término: respondidos en el periodo (el corte de favorables y desfavorables de /reportes/dp) con la respuesta en
        // o antes de la fecha límite del organismo. Sin fecha límite no cuenta como a tiempo.
        // Frente 2: el «por confirmar» no es una respuesta del organismo (no entra en tiempos ni en «a tiempo»).
        // Una respuesta sin fondo tampoco: el derecho de petición sigue enviado.
        var enviados = Enviados(db, Dps(a));
        var respondidos = await enviados.Where(d => d.Dp.Estado == EstadoDp.Respondido && d.Dp.RespuestaSentido != SentidoRespuestaOt.FavorablePorConfirmar
                && d.Dp.RespuestaFecha >= a.Desde && d.Dp.RespuestaFecha <= a.Hasta)
            .GroupBy(d => d.Dp.OrganismoTransitoId)
            .Select(g => new { Organismo = g.Key, N = g.Count(), ATiempo = g.Count(d => d.Limite != null && d.Dp.RespuestaFecha <= d.Limite) })
            .ToListAsync(ct).ConfigureAwait(false);
        var porOrganismo = respondidos.OrderByDescending(r => r.N).ThenBy(r => r.Organismo)
            .Select(r => new TerminoOrganismo(r.Organismo.ToString(), r.N, r.ATiempo)).ToList();

        // Tipologías: los DP radicados en el periodo, por cuánto valor (al radicar) y cómo les fue.
        var radicados = enviados.Where(d => d.Radicado >= a.Desde && d.Radicado <= a.Hasta);
        var porTipologia = await radicados.GroupBy(d => d.Dp.TipologiaId)
            .Select(g => new
            {
                Tipologia = g.Key,
                N = g.Count(),
                V = g.Sum(d => d.Dp.ValorAlRadicar ?? 0),
                Fav = g.Count(d => d.Dp.Estado == EstadoDp.Respondido && d.Dp.RespuestaSentido == SentidoRespuestaOt.Favorable),
                Desf = g.Count(d => d.Dp.Estado == EstadoDp.Respondido && d.Dp.RespuestaSentido == SentidoRespuestaOt.Desfavorable),
            }).ToListAsync(ct).ConfigureAwait(false);
        var ids = porTipologia.Select(t => t.Tipologia).ToList();
        var tipologias = await db.Tipologias.AsNoTracking().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => new { t.Codigo, t.Nombre }, ct).ConfigureAwait(false);
        var alegadas = porTipologia.Select(t =>
            {
                // DP 2.0: sin tipología es una carta con argumentos.
                var tipologia = t.Tipologia is { } id ? tipologias.GetValueOrDefault(id) : null;
                var nombre = t.Tipologia is null ? DerechosPeticion.EtiquetasDp.CartaConArgumentos : tipologia?.Nombre ?? "Tipología sin nombre";
                return new TipologiaAlegada(tipologia?.Codigo ?? string.Empty, nombre, t.N, t.V, t.Fav, t.Desf, TasaFila(t.Fav, t.Desf));
            })
            .OrderByDescending(t => t.Enviados).ThenByDescending(t => t.Valor).ThenBy(t => t.Codigo, StringComparer.Ordinal).ToList();

        // Edad al radicar: días desde la infracción, de los radicados en el periodo que tienen fecha de imposición.
        var edades = await (from d in radicados
                            join c in db.Comparendos.AsNoTracking() on d.Dp.ComparendoId equals c.Id
                            where c.FechaImposicion != null
                            select d.Radicado!.Value.DayNumber - c.FechaImposicion!.Value.DayNumber)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Promedio = g.Average(x => (double)x),
                T0 = g.Count(x => x < 90),
                T1 = g.Count(x => x >= 90 && x < 180),
                T2 = g.Count(x => x >= 180 && x < 365),
                T3 = g.Count(x => x >= 365),
            }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var tramos = new[] { edades?.T0 ?? 0, edades?.T1 ?? 0, edades?.T2 ?? 0, edades?.T3 ?? 0 }
            .Select((n, i) => new TramoEdad(TramosEdad[i].Tramo, n)).ToList();

        return new DpGerente(respondidos.Sum(r => r.N), respondidos.Sum(r => r.ATiempo), porOrganismo, alegadas,
            new EdadRadicar(edades is null ? null : Math.Round((decimal)edades.Promedio, 1), tramos));
    }
}

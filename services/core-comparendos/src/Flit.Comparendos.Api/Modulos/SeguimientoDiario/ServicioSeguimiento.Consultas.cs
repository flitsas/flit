using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Calendario;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>Las consultas del periodo: las que corrieron, con sus fallas, y las programadas que no corrieron o todavía no tocan.</summary>
public sealed partial class ServicioSeguimiento
{
    /// <summary>Cuánto se espera después de la hora programada antes de decir que una consulta no corrió.</summary>
    public static readonly TimeSpan Margen = TimeSpan.FromMinutes(15);

    /// <summary>Una consulta que lleva más de esto «en curso» se quedó a medias.</summary>
    private static readonly TimeSpan MaximoEnCurso = TimeSpan.FromHours(2);

    /// <summary>Hasta dónde se busca hacia atrás desde cuándo viene una falla.</summary>
    private const int DiasDeHistoria = 60;

    /// <summary>Quién falló: un municipio, una consulta del SIMIT o la consulta de municipios completa.</summary>
    private sealed record Quien(string Nombre, bool EsMunicipio, bool EsSimit);

    private sealed record FallaDeRonda(Quien Quien, string Motivo, string? Tecnico);

    private sealed record Ronda(Guid Ciclo, CanalIngesta Canal, DateTimeOffset Cuando, bool Manual, EstadoRonda Estado, int Comparendos, bool SinClaves, IReadOnlyList<string> Municipios, IReadOnlyList<FallaDeRonda> Fallas);

    private static bool EsSimit(CanalIngesta canal) => canal is CanalIngesta.SimitNit or CanalIngesta.SimitPlaca;

    private static string NombreFuente(CanalIngesta canal) => canal switch
    {
        CanalIngesta.SimitNit => "SIMIT por NIT",
        CanalIngesta.SimitPlaca => "SIMIT por placa",
        CanalIngesta.MunicipalNit => "Municipios por NIT",
        _ => "Municipios por placa",
    };

    private static Quien Toda(CanalIngesta canal) => EsSimit(canal)
        ? new Quien($"el {NombreFuente(canal)}", EsMunicipio: false, EsSimit: true)
        : new Quien("la consulta de municipios", EsMunicipio: false, EsSimit: false);

    private async Task<(ConsultasSeguimiento, List<RondaSeguimiento>)> ConsultasAsync(Guid empresa, PeriodoSeguimiento p, CalendarioHabil habiles, CancellationToken ct)
    {
        var hoy = ColombiaTime.DayOf(reloj.Ahora);
        var municipios = await db.MunicipiosFuente.AsNoTracking().ToDictionaryAsync(m => m.CodigoFuente, m => m.Nombre, ct).ConfigureAwait(false);
        var rondas = await RondasAsync(empresa, null, p.Desde, p.Hasta, municipios, ct).ConfigureAwait(false);
        var filas = new List<RondaSeguimiento>();

        // Desde cuándo falla cada uno. Si ya venía fallando en su primera consulta del periodo, se busca hacia atrás, solo en esa fuente.
        var historia = new Dictionary<CanalIngesta, List<Ronda>>();
        async Task<List<Ronda>> HistoriaAsync(CanalIngesta canal) =>
            historia.TryGetValue(canal, out var h) ? h : historia[canal] = await RondasAsync(empresa, canal, p.Desde.AddDays(-DiasDeHistoria), p.Desde, municipios, ct).ConfigureAwait(false);
        var rachas = new Dictionary<(CanalIngesta, Quien), (DateTimeOffset Desde, string Motivo)>();
        var vistos = new HashSet<(CanalIngesta, Quien)>();
        var recuperadas = new List<FallaSeguimiento>();
        foreach (var r in rondas.Where(r => r.Estado != EstadoRonda.EnCurso))
        {
            foreach (var f in r.Fallas)
            {
                var clave = (r.Canal, f.Quien);
                if (rachas.TryGetValue(clave, out var racha))
                    rachas[clave] = (racha.Desde, f.Motivo);
                else
                    rachas[clave] = (vistos.Contains(clave) ? r.Cuando : InicioDeRacha(await HistoriaAsync(r.Canal).ConfigureAwait(false), r, f.Quien), f.Motivo);
            }

            foreach (var quien in Consultados(r).Where(q => r.Fallas.All(f => f.Quien != q)))
            {
                if (rachas.Remove((r.Canal, quien), out var racha))
                    recuperadas.Add(new FallaSeguimiento(quien.Nombre, quien.EsMunicipio, quien.EsSimit, racha.Desde, racha.Motivo, Vigente: false));
                vistos.Add((r.Canal, quien));
            }

            filas.Add(new RondaSeguimiento(r.Cuando, NombreFuente(r.Canal), r.Estado, r.Manual, Detalle(r, f => rachas[(r.Canal, f.Quien)].Desde, hoy),
                string.Join('\n', r.Fallas.Select(f => f.Tecnico).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct()) is { Length: > 0 } t ? t : null, r.Ciclo));
        }

        filas.AddRange(rondas.Where(r => r.Estado == EstadoRonda.EnCurso)
            .Select(r => new RondaSeguimiento(r.Cuando, NombreFuente(r.Canal), r.Estado, r.Manual, p.HastaAhora ? "Está corriendo en este momento." : "Seguía corriendo al cierre del día.", null, r.Ciclo)));
        var (sinCorrer, hayProgramadas) = await ProgramadasSinCorrerAsync(empresa, p, habiles, ct).ConfigureAwait(false);
        filas.AddRange(sinCorrer);

        var terminadas = rondas.Where(r => r.Estado != EstadoRonda.EnCurso).ToList();
        // Un municipio se consulta por NIT y a veces también por placa: se nombra una vez, con su falla más antigua. Si volvió a fallar o
        // sigue fallando por el otro lado, no se dice que se recuperó.
        var vigentes = rachas.Select(r => new FallaSeguimiento(r.Key.Item2.Nombre, r.Key.Item2.EsMunicipio, r.Key.Item2.EsSimit, r.Value.Desde, r.Value.Motivo, Vigente: true))
            .GroupBy(f => f.Fuente).Select(g => g.MinBy(f => f.Desde)!).OrderBy(f => f.Desde).ThenBy(f => f.Fuente, StringComparer.Ordinal).ToList();
        var yaBien = recuperadas.Where(f => vigentes.All(v => v.Fuente != f.Fuente))
            .GroupBy(f => f.Fuente).Select(g => g.MaxBy(f => f.Desde)!).OrderBy(f => f.Desde).ThenBy(f => f.Fuente, StringComparer.Ordinal);
        var pendientes = sinCorrer.Where(f => f.Estado == EstadoRonda.Pendiente).ToList();
        return (new ConsultasSeguimiento(
            terminadas.Count,
            terminadas.Count(r => r.Estado == EstadoRonda.Bien),
            pendientes.Count,
            sinCorrer.Count - pendientes.Count,
            terminadas.SelectMany(r => r.Municipios).Distinct(StringComparer.Ordinal).Count(),
            terminadas.Any(r => EsSimit(r.Canal) && !r.SinClaves),
            terminadas.Any(r => ColombiaTime.DayOf(r.Cuando) == p.Dia),
            hayProgramadas,
            pendientes.Count > 0 ? pendientes.Min(f => f.Cuando) : null,
            [.. vigentes, .. yaBien],
            rondas.Count - terminadas.Count),
            [.. filas.OrderByDescending(f => f.Cuando).ThenBy(f => f.Fuente, StringComparer.Ordinal)]);
    }

    /// <summary>Lo que se consultó en una ronda y, por lo tanto, puede haber fallado o respondido.</summary>
    private static IEnumerable<Quien> Consultados(Ronda r) =>
        [Toda(r.Canal), .. r.Municipios.Select(m => new Quien(m, EsMunicipio: true, EsSimit: false))];

    /// <summary>
    /// La primera consulta seguida en la que <paramref name="quien"/> ya fallaba, contando hacia atrás desde <paramref name="ronda"/>. Una en la
    /// que no se supo nada de él (no respondió ningún municipio) no corta la cuenta: tampoco se había recuperado.
    /// </summary>
    private static DateTimeOffset InicioDeRacha(List<Ronda> historia, Ronda ronda, Quien quien)
    {
        var desde = ronda.Cuando;
        foreach (var r in historia.Where(r => r.Estado != EstadoRonda.EnCurso).OrderByDescending(r => r.Cuando))
        {
            if (r.Fallas.Any(f => f.Quien == quien))
                desde = r.Cuando;
            else if (Consultados(r).Contains(quien))
                break;
        }

        return desde;
    }

    private static string Detalle(Ronda r, Func<FallaDeRonda, DateTimeOffset> desde, DateOnly hoy)
    {
        if (r.SinClaves)
            return "No había NIT ni placas para consultar.";
        if (r.Fallas.Count == 0)
            return r.Comparendos == 0 ? "Sin comparendos" : r.Comparendos == 1 ? "1 comparendo" : $"{r.Comparendos} comparendos";

        var frases = new List<string>();
        foreach (var g in r.Fallas.GroupBy(f => (f.Motivo, Desde: desde(f))))
        {
            var cuando = g.Key.Desde == r.Cuando ? "desde esta consulta" : $"desde {TextoSeguimiento.Cuando(g.Key.Desde, hoy)}";
            var nombres = g.Where(f => f.Quien.EsMunicipio).Select(f => f.Quien.Nombre).ToList();
            frases.Add(nombres.Count == 0
                ? TextoSeguimiento.Punto($"{TextoSeguimiento.Mayuscula(g.Key.Motivo)}. Falla {cuando}")
                : TextoSeguimiento.Punto($"{TextoSeguimiento.Unir(nombres)}: {g.Key.Motivo}. {(nombres.Count > 1 ? "Fallan" : "Falla")} {cuando}"));
        }

        var otros = r.Municipios.Count - r.Fallas.Count(f => f.Quien.EsMunicipio);
        if (otros > 0 && otros < r.Municipios.Count)
            frases.Add(otros == 1 ? "El otro municipio respondió bien." : $"Los otros {otros} municipios respondieron bien.");
        return string.Join(' ', frases);
    }

    /// <summary>Cuándo terminó una consulta. A la que se quedó a medias se le da por terminada al pasar el máximo.</summary>
    private static DateTimeOffset Fin(CicloIngesta c) => c.FinEn ?? (c.Resultado == ResultadoCiclo.EnCurso ? c.InicioEn + MaximoEnCurso : c.InicioEn);

    /// <summary>
    /// Las consultas de la empresa que terminaron en el rango y las que seguían corriendo al final de él, de la más antigua a la más
    /// reciente. Se ubican por su final para que la que corre a la hora del corte no se pierda: sale «en curso» en ese seguimiento y con
    /// su resultado en el siguiente. Se cuenta en la base: una consulta de SIMIT por placa deja una fila por placa.
    /// </summary>
    private async Task<List<Ronda>> RondasAsync(Guid empresa, CanalIngesta? canal, DateTimeOffset desde, DateTimeOffset hasta, Dictionary<string, string> municipios, CancellationToken ct)
    {
        // Un día hacia atrás alcanza de sobra para las que ya venían corriendo.
        var cercanas = desde.AddDays(-1);
        var cabezas = (await db.CiclosIngesta.AsNoTracking().Where(c => c.TenantIdManual == empresa && (canal == null || c.Canal == canal) && c.InicioEn >= cercanas && c.InicioEn < hasta)
            .OrderBy(c => c.InicioEn).ToListAsync(ct).ConfigureAwait(false)).Where(c => Fin(c) > desde).ToList();
        var ids = cabezas.Select(c => c.Id).ToList();
        var logs = (await db.LogMigracion.AsNoTracking().Where(l => l.TenantId == empresa && ids.Contains(l.CicloId))
            .GroupBy(l => new { l.CicloId, l.MunicipioCodigo })
            .Select(g => new
            {
                g.Key.CicloId, g.Key.MunicipioCodigo, Total = g.Count(), Mal = g.Count(l => l.Resultado != ResultadoCiclo.Exitoso),
                Comparendos = g.Sum(l => l.CantidadObtenidas), Mensaje = g.Max(l => l.MensajeError),
            }).ToListAsync(ct).ConfigureAwait(false)).ToLookup(l => l.CicloId);
        // El motivo de la falla solo está en la llamada a la fuente. Los ciclos son de esta empresa, así que sus llamadas también.
        var errores = (await db.ConsultasFuente.AsNoTracking().Where(f => ids.Contains(f.CicloId) && f.Resultado == ResultadoConsulta.Error)
            .GroupBy(f => new { f.CicloId, f.MunicipioCodigo, f.TipoError, f.MensajeError })
            .Select(g => new { g.Key.CicloId, g.Key.MunicipioCodigo, g.Key.TipoError, g.Key.MensajeError, N = g.Count() })
            .ToListAsync(ct).ConfigureAwait(false)).ToLookup(f => (f.CicloId, f.MunicipioCodigo));

        string Nombre(string codigo) => municipios.GetValueOrDefault(codigo) is { Length: > 0 } n ? n : Domain.Textos.NombreLugar.De(codigo);

        var rondas = new List<Ronda>();
        foreach (var c in cabezas)
        {
            if (Fin(c) > hasta)
            {
                rondas.Add(new Ronda(c.Id, c.Canal, c.InicioEn, c.Disparo == Disparo.Manual, EstadoRonda.EnCurso, 0, false, [], []));
                continue;
            }

            var delCiclo = logs[c.Id].ToList();
            var fallas = new List<FallaDeRonda>();
            var incompletos = new HashSet<string>(StringComparer.Ordinal);
            foreach (var l in delCiclo.Where(l => l.Mal > 0))
            {
                var error = errores[(c.Id, l.MunicipioCodigo)].OrderByDescending(e => e.N).FirstOrDefault();
                // Si a una parte de la consulta no le respondió ningún municipio, todos quedan incompletos sin haber fallado ellos: no se
                // cuentan como falla ni como que respondieron bien.
                if (l.MunicipioCodigo is { } incompleto && error is null && errores[(c.Id, null)].Any())
                {
                    incompletos.Add(incompleto);
                    continue;
                }

                var quien = l.MunicipioCodigo is { } m ? new Quien(Nombre(m), EsMunicipio: true, EsSimit: false) : Toda(c.Canal);
                var tecnico = error?.MensajeError ?? l.Mensaje;
                var motivo = MotivosDeFallo.EnPalabras(error?.TipoError, tecnico, quien.EsMunicipio);
                if (EsSimit(c.Canal) && l.Mal < l.Total)
                    motivo += $" en {l.Mal} de {l.Total} {(c.Canal == CanalIngesta.SimitPlaca ? "placas" : "NIT")}";
                fallas.Add(new FallaDeRonda(quien, motivo, tecnico));
            }

            // La consulta terminó mal y ninguna fila dice por qué: se detuvo antes de repartir los comparendos.
            if (fallas.Count == 0 && c.Resultado != ResultadoCiclo.Exitoso)
                fallas.Add(new FallaDeRonda(Toda(c.Canal), c.Resultado == ResultadoCiclo.EnCurso ? "la consulta no terminó" : "la consulta se detuvo por un error", c.MensajeError));

            rondas.Add(new Ronda(c.Id, c.Canal, c.InicioEn, c.Disparo == Disparo.Manual,
                fallas.Count == 0 ? EstadoRonda.Bien : c.Resultado is ResultadoCiclo.Fallido or ResultadoCiclo.EnCurso ? EstadoRonda.NoRespondio : EstadoRonda.ConFallas,
                delCiclo.Sum(l => l.Comparendos), c.ClavesTotal == 0 && c.Resultado == ResultadoCiclo.Exitoso,
                delCiclo.Where(l => l.MunicipioCodigo is { } m && !incompletos.Contains(m)).Select(l => Nombre(l.MunicipioCodigo!)).Order(StringComparer.Ordinal).ToList(), fallas));
        }

        return rondas;
    }

    /// <summary>
    /// Las horas programadas del periodo que no tienen su consulta. Solo se miran las posteriores al último cambio de la configuración:
    /// antes de eso el horario podía ser otro y se inventarían faltas. Una hora pertenece al seguimiento en el que se le acaba la espera:
    /// la que en el corte anterior quedó «pendiente» se resuelve en este.
    /// </summary>
    private async Task<(List<RondaSeguimiento> SinCorrer, bool HayProgramadas)> ProgramadasSinCorrerAsync(Guid empresa, PeriodoSeguimiento p, CalendarioHabil habiles, CancellationToken ct)
    {
        var canales = await (from c in db.ConfiguracionConsultaCanales.AsNoTracking()
                             join e in db.ConfiguracionesConsultas.AsNoTracking() on c.TenantId equals e.TenantId
                             where c.TenantId == empresa && c.Encendido && c.Proveedor != string.Empty && e.Estado == EstadoConfiguracionConsultas.Activa
                             select new { Canal = c, EmpresaDesde = e.ActualizadoEn ?? e.CreadoEn }).ToListAsync(ct).ConfigureAwait(false);
        // Un envío programado corta a su hora: lo que arrancó después todavía no cuenta, ni como corrida ni como falta.
        var ahora = p.HastaAhora ? p.Hasta : reloj.Ahora;
        var primera = p.Desde - Margen;
        var arranques = (await db.CiclosIngesta.AsNoTracking().Where(c => c.TenantIdManual == empresa && c.Disparo != Disparo.Manual && c.InicioEn >= primera && c.InicioEn < p.Hasta)
            .Select(c => new { c.Canal, c.InicioEn }).ToListAsync(ct).ConfigureAwait(false)).ToLookup(c => c.Canal, c => c.InicioEn);
        var filas = new List<RondaSeguimiento>();
        foreach (var x in canales)
        {
            var agenda = x.Canal.Agenda();
            var horas = agenda.Disparos().Order().ToList();
            var vigenteDesde = new[] { x.Canal.ActualizadoEn ?? x.Canal.CreadoEn, x.EmpresaDesde }.Max();
            for (var dia = ColombiaTime.DayOf(vigenteDesde > primera ? vigenteDesde : primera); dia <= p.Dia; dia = dia.AddDays(1))
            {
                if (agenda.SoloDiasHabiles && !habiles.EsHabil(dia))
                    continue;
                for (var i = 0; i < horas.Count; i++)
                {
                    var toca = PeriodoSeguimiento.En(dia, horas[i]);
                    if (toca < vigenteDesde || toca <= primera)
                        continue;
                    // Una que arrancó tarde cuenta para su hora mientras no haya llegado la siguiente.
                    var siguiente = i + 1 < horas.Count ? PeriodoSeguimiento.En(dia, horas[i + 1]) : PeriodoSeguimiento.En(dia.AddDays(1), TimeOnly.MinValue);
                    if (arranques[x.Canal.Canal].Any(r => r >= toca && r < siguiente))
                        continue;
                    var pendiente = ahora < toca + Margen;
                    filas.Add(new RondaSeguimiento(toca, NombreFuente(x.Canal.Canal), pendiente ? EstadoRonda.Pendiente : EstadoRonda.NoCorrio, Manual: false,
                        pendiente ? "Todavía no le toca." : "Estaba programada y no se ejecutó.", null, null));
                }
            }
        }

        return (filas, canales.Count > 0);
    }
}

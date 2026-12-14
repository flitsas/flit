using System.Globalization;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>
/// Reportes › Resumen del gerente (Epic #14971, HU #14976): hallazgos, composición de la cartera y serie por fecha de
/// infracción. Lo pendiente es «a hoy» (activo y sin pagar, lo de la bandeja con <c>pagado=false</c>), sin el periodo, como
/// la deuda del Resumen; solo la tendencia y la serie miran el periodo (por <c>hasta</c>). Cada cifra con enlace a la bandeja
/// sale de <see cref="FrenteAsync"/> o se prueba contra la bandeja con los mismos parámetros.
/// </summary>
public sealed partial class ServicioReportes
{
    /// <summary>Tendencia: alerta si el mes cambia al menos esto contra el promedio de los tres anteriores…</summary>
    public const decimal UmbralTendencia = 0.20m;

    /// <summary>…y el mes tiene al menos estos comparendos (con pocos, un 20 % es ruido).</summary>
    public const int MinimoTendencia = 30;

    /// <summary>Concentración: con menos vehículos el «10 %» no dice nada.</summary>
    public const int MinimoVehiculosConcentracion = 10;

    // El servicio corre con globalización invariante (no hay es-CO): miles con punto, decimales con coma y meses en español a mano.
    private static readonly NumberFormatInfo Co = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = ",", NumberGroupSizes = [3] };

    private static readonly string[] Meses = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    private const string DestinoBandeja = "bandeja";

    private static EnlaceReporte ABandeja(params (string Clave, string Valor)[] query) =>
        new(DestinoBandeja, "/bandeja", query.ToDictionary(q => q.Clave, q => q.Valor));

    private static EnlaceReporte APestana(string pestana) => new("reportes", $"/reportes/{pestana}", new Dictionary<string, string>());

    /// <summary>Cantidad con separador de miles de Colombia: 1310 → «1.310».</summary>
    public static string Cantidad(int n) => n.ToString("N0", Co);

    /// <summary>
    /// Pesos abreviados, la misma regla que <c>pesosCorto</c> del frontend (lib/reportes.ts): bajo un millón, completo
    /// («$ 880.000»); desde ahí, «$ 126,2 M» y «$ 3,9 mil M», subiendo de escala cuando el redondeo llega a 1.000.
    /// </summary>
    public static string Pesos(decimal valor)
    {
        static decimal R(decimal x) => Math.Round(x, 1, MidpointRounding.AwayFromZero);
        static string F(decimal x) => x.ToString("0.#", Co);
        var a = Math.Abs(valor);
        if (a < 1_000_000m)
            return $"$ {Math.Round(valor, 0, MidpointRounding.AwayFromZero).ToString("N0", Co)}";
        if (a >= 1_000_000_000m || R(a / 1_000_000m) >= 1000)
            return $"$ {F(R(valor / 1_000_000_000m))} mil M";
        return $"$ {F(R(valor / 1_000_000m))} M";
    }

    private static string Mes(DateOnly mes) => Meses[mes.Month - 1];

    private static string MesAnio(DateOnly mes) => $"{Mes(mes)} de {mes.Year}";

    private static decimal? Parte(int n, int total) => total == 0 ? null : Math.Round((decimal)n / total, 4);

    private static decimal Porcentaje(decimal parte, decimal total) => Math.Round(parte / total * 100, 0, MidpointRounding.AwayFromZero);

    /// <summary>La última consulta exitosa a las fuentes de la empresa (o de todas, para el SuperAdmin con «todas»).</summary>
    public async Task<DateTimeOffset?> DatosAlAsync(Guid? tenant, CancellationToken ct) =>
        await db.LogMigracion.AsNoTracking().Where(l => (tenant == null || l.TenantId == tenant) && l.Resultado == ResultadoCiclo.Exitoso && l.FinEn != null)
            .MaxAsync(l => l.FinEn, ct).ConfigureAwait(false);

    private async Task<CarteraGerente> CalcularCarteraAsync(Alcance a, ConsultaBandeja bandeja, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(bandeja);
        var h = await bandeja.HoyAsync(ct).ConfigureAwait(false);
        var pendientes = await FrenteAsync(bandeja, a, new FiltrosBandeja { Pagado = false }, h, ct).ConfigureAwait(false);

        async Task<ParteCartera> ParteAsync(FiltrosBandeja f, EnlaceReporte enlace, bool deLosPendientes = true)
        {
            var m = await FrenteAsync(bandeja, a, f, h, ct).ConfigureAwait(false);
            return new ParteCartera(m.Cantidad, m.Valor, deLosPendientes ? Parte(m.Cantidad, pendientes.Cantidad) : null, enlace);
        }

        var camara = await ParteAsync(new FiltrosBandeja { Pagado = false, Fotomulta = true }, ABandeja(("pagado", "false"), ("fotomulta", "true"))).ConfigureAwait(false);
        var evitables = await ParteAsync(new FiltrosBandeja { Pagado = false, CodigoInfraccion = [CodigoSoat, CodigoTecnicoMecanica] },
            ABandeja(("pagado", "false"), ("codigoInfraccion", $"{CodigoSoat},{CodigoTecnicoMecanica}"))).ConfigureAwait(false);
        // Cobro coactivo: la MISMA cifra que la tarjeta que ya existía en Dinero e Inicio y que el hallazgo (cobroCoactivo=true,
        // sin pagado; decisión de la coordinadora tras REX). Como cuenta también lo pagado, no es parte de los pendientes: sin porcentaje.
        var coactivo = await ParteAsync(new FiltrosBandeja { CobroCoactivo = true }, ABandeja(("cobroCoactivo", "true")), deLosPendientes: false).ConfigureAwait(false);

        // «Por vehículo con pendientes»: el valor de lo que tiene placa entre las placas distintas (lo que no tiene placa no es de ningún vehículo).
        var conPlaca = Pendientes(SinPeriodo(a.Tenant, a.Nit)).Where(c => c.Placa != null);
        // Un vehículo es (empresa, placa): con «todas las empresas», la misma placa en dos empresas son dos (REX).
        var vehiculos = await conPlaca.Select(c => new { c.TenantId, c.Placa }).Distinct().CountAsync(ct).ConfigureAwait(false);
        var valorConPlaca = await conPlaca.SumAsync(c => c.ValorTotal ?? 0, ct).ConfigureAwait(false);
        return new CarteraGerente(pendientes.Cantidad, vehiculos, camara, evitables, coactivo,
            vehiculos == 0 ? null : Math.Round(valorConPlaca / vehiculos, 0, MidpointRounding.AwayFromZero),
            await DatosAlAsync(a.Tenant, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// Valor por mes de lo que caduca o prescribe en [<paramref name="desde"/>, <paramref name="hasta"/>), cada comparendo una
    /// sola vez por mes (UNION por id y mes), agrupado en SQL.
    /// </summary>
    private static async Task<List<(int Year, int Month, decimal V)>> ValorPlazosPorMesAsync(IQueryable<Persistence.Modelo.Comparendo> pendientes, DateOnly desde, DateOnly hasta,
        CancellationToken ct)
    {
        var caducan = pendientes.Where(c => c.FechaCaducidad >= desde && c.FechaCaducidad < hasta)
            .Select(c => new { c.Id, c.FechaCaducidad!.Value.Year, c.FechaCaducidad!.Value.Month, V = c.ValorTotal ?? 0 });
        var prescriben = pendientes.Where(c => c.FechaPrescripcion >= desde && c.FechaPrescripcion < hasta)
            .Select(c => new { c.Id, c.FechaPrescripcion!.Value.Year, c.FechaPrescripcion!.Value.Month, V = c.ValorTotal ?? 0 });
        var filas = await caducan.Union(prescriben).GroupBy(x => new { x.Year, x.Month }).Select(g => new { g.Key.Year, g.Key.Month, V = g.Sum(x => x.V) })
            .ToListAsync(ct).ConfigureAwait(false);
        return filas.Select(f => (f.Year, f.Month, f.V)).ToList();
    }

    /// <summary>Comparendos impuestos por mes (todos: también lo pagado o inactivado), agrupado en SQL.</summary>
    private async Task<List<MesInfraccion>> MesesInfraccionAsync(Alcance a, DateOnly primerMes, int meses, CancellationToken ct)
    {
        var fin = primerMes.AddMonths(meses);
        var filas = await Comparendos(a).Where(c => c.FechaImposicion >= primerMes && c.FechaImposicion < fin)
            .GroupBy(c => new { c.FechaImposicion!.Value.Year, c.FechaImposicion!.Value.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, N = g.Count(), V = g.Sum(c => c.ValorTotal ?? 0) })
            .ToListAsync(ct).ConfigureAwait(false);
        return Enumerable.Range(0, meses).Select(i => primerMes.AddMonths(i)).Select(m =>
        {
            var f = filas.FirstOrDefault(x => x.Year == m.Year && x.Month == m.Month);
            return new MesInfraccion(m.ToString("yyyy-MM", CultureInfo.InvariantCulture), f?.N ?? 0, f?.V ?? 0);
        }).ToList();
    }

    private async Task<IReadOnlyList<MesInfraccion>> CalcularSerieInfraccionAsync(Alcance a, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        var ultimo = new DateOnly(a.Hasta.Year, a.Hasta.Month, 1);
        return await MesesInfraccionAsync(a, ultimo.AddMonths(-11), 12, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Hallazgo>> CalcularHallazgosAsync(Alcance a, ConsultaBandeja bandeja, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(bandeja);
        var h = await bandeja.HoyAsync(ct).ConfigureAwait(false);
        var hoy = h.Dia;
        var riesgo = new List<Hallazgo>();
        var resto = new List<Hallazgo>();

        // 1. Cobro coactivo: la misma cifra que la tarjeta del Inicio (frentes.cobroCoactivo).
        var coactivo = await FrenteAsync(bandeja, a, new FiltrosBandeja { CobroCoactivo = true }, h, ct).ConfigureAwait(false);
        if (coactivo.Cantidad > 0)
        {
            riesgo.Add(new Hallazgo("cobroCoactivo", "alerta", coactivo.Cantidad, "cantidad",
                coactivo.Cantidad == 1 ? "comparendo está en cobro coactivo" : "comparendos están en cobro coactivo",
                $"{Pesos(coactivo.Valor)} con riesgo de embargo.", coactivo.Valor, ABandeja(("cobroCoactivo", "true"))));
        }

        // 2. Plazos del próximo mes: lo pendiente que caduca o prescribe en el mes siguiente (el calendario legal de Gestión).
        var pendientes = Pendientes(SinPeriodo(a.Tenant, a.Nit));
        var proximo = new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(1);
        var finProximo = proximo.AddMonths(1);
        // La cifra es caducan + prescriben, la suma que muestra el calendario de Gestión al que lleva el enlace; el valor
        // cuenta cada comparendo una vez, aunque caduque y prescriba en el mismo mes (REX).
        var nc = await pendientes.CountAsync(c => c.FechaCaducidad >= proximo && c.FechaCaducidad < finProximo, ct).ConfigureAwait(false);
        var np = await pendientes.CountAsync(c => c.FechaPrescripcion >= proximo && c.FechaPrescripcion < finProximo, ct).ConfigureAwait(false);
        if (nc + np > 0)
        {
            var valor = (await ValorPlazosPorMesAsync(pendientes, proximo, finProximo, ct).ConfigureAwait(false)).Sum(x => x.V);
            var partes = new List<string>();
            if (nc > 0)
                partes.Add($"{Cantidad(nc)} {(nc == 1 ? "caduca" : "caducan")}");
            if (np > 0)
                partes.Add($"{Cantidad(np)} {(np == 1 ? "prescribe" : "prescriben")}");
            riesgo.Add(new Hallazgo("plazosProximoMes", "alerta", nc + np, "cantidad",
                $"{(nc + np == 1 ? "cumple" : "cumplen")} plazo legal en {MesAnio(proximo)}",
                $"{string.Join(" y ", partes)} · {Pesos(valor)}. Ahí se puede pedir que no se {(nc + np == 1 ? "cobre" : "cobren")}.",
                valor, APestana("gestion")));
        }

        // 3. Autoridad principal: el organismo con más deuda activa (sin DP favorable) sobre el total, como el dinero por organismo.
        var grupos = await GruposDeudaAsync(a, hoy, ct).ConfigureAwait(false);
        var deuda = grupos.Sum(g => g.V);
        if (deuda > 0 && grupos.Where(g => g.Organismo != null).OrderByDescending(g => g.V).ThenByDescending(g => g.N).FirstOrDefault() is { } mayor)
        {
            // El nombre del catálogo tal cual, como en el resto de la app (bandeja, Gestión, organismos). Decisión de la
            // coordinadora: NombrePropio no sirve con los nombres reales (abreviados y con mayúsculas mezcladas).
            var nombre = await db.OrganismosTransito.AsNoTracking().Where(o => o.Id == mayor.Organismo).Select(o => o.Nombre)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? "un solo organismo";
            resto.Add(new Hallazgo("autoridadPrincipal", "info", Porcentaje(mayor.V, deuda), "porcentaje", $"de la deuda está ante {nombre}",
                $"{Pesos(mayor.V)} en {Cantidad(mayor.N)} {(mayor.N == 1 ? "comparendo" : "comparendos")}.", mayor.V,
                ABandeja(("organismos", mayor.Organismo!.Value.ToString()), ("pagado", "false"), ("sinDpFavorable", "true"))));
        }

        // 4. Concentración: qué parte del valor pendiente tiene el 10 % de los vehículos que más deben (por valor, no por cantidad).
        var placas = await pendientes.Where(c => c.Placa != null).GroupBy(c => new { c.TenantId, c.Placa })
            .Select(g => new { N = g.Count(), V = g.Sum(c => c.ValorTotal ?? 0) }).ToListAsync(ct).ConfigureAwait(false);
        var totalPlacas = placas.Sum(p => p.V);
        if (placas.Count >= MinimoVehiculosConcentracion && totalPlacas > 0)
        {
            var decil = (int)Math.Ceiling(placas.Count * 0.1);
            var top = placas.OrderByDescending(p => p.V).Take(decil).Sum(p => p.V);
            var repetidos = placas.Count(p => p.N >= 3);
            var detalle = $"{Pesos(top)} en {Cantidad(decil)} {(decil == 1 ? "vehículo" : "vehículos")}."
                + (repetidos == 0 ? string.Empty : $" {Cantidad(repetidos)} {(repetidos == 1 ? "vehículo tiene" : "vehículos tienen")} tres o más pendientes.");
            resto.Add(new Hallazgo("concentracion", "info", Porcentaje(top, totalPlacas), "porcentaje", "de la deuda está en el 10 % de los vehículos",
                detalle, top, APestana("vehiculos")));
        }

        // 5. Evitables: SOAT y técnico-mecánica vencidos entre lo pendiente (lo mismo que «Lo que se pudo evitar»).
        var evitables = await FrenteAsync(bandeja, a, new FiltrosBandeja { Pagado = false, CodigoInfraccion = [CodigoSoat, CodigoTecnicoMecanica] }, h, ct).ConfigureAwait(false);
        if (evitables.Cantidad > 0)
        {
            resto.Add(new Hallazgo("evitables", "info", evitables.Cantidad, "cantidad",
                evitables.Cantidad == 1 ? "comparendo se podía evitar" : "comparendos se podían evitar",
                $"SOAT y técnico-mecánica vencidos: {Pesos(evitables.Valor)}.", evitables.Valor,
                ABandeja(("pagado", "false"), ("codigoInfraccion", $"{CodigoSoat},{CodigoTecnicoMecanica}"))));
        }

        // 6. Tendencia: el último mes cerrado (a la fecha final del periodo, sin pasar de hoy) contra el promedio de los tres anteriores.
        if (Tendencia(a, hoy, await MesesInfraccionAsync(a, MesCerrado(a, hoy).AddMonths(-3), 4, ct).ConfigureAwait(false)) is { } tendencia)
            resto.Add(tendencia);

        return riesgo.Concat(resto.OrderByDescending(x => x.Valor ?? decimal.MinValue)).Take(6).ToList();
    }

    /// <summary>El último mes cerrado a la fecha final del periodo (sin pasar de hoy): con hasta = 30-nov es noviembre; con 11-dic, también.</summary>
    public static DateOnly MesCerrado(Alcance a, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(a);
        var corte = (a.Hasta < hoy ? a.Hasta : hoy).AddDays(1);
        return new DateOnly(corte.Year, corte.Month, 1).AddMonths(-1);
    }

    /// <summary>Hallazgo de tendencia con los 4 meses (3 anteriores y el cerrado), o null si no pasa el umbral o el mínimo.</summary>
    private static Hallazgo? Tendencia(Alcance a, DateOnly hoy, List<MesInfraccion> meses)
    {
        var mes = meses[3];
        var promedio = meses.Take(3).Average(m => (decimal)m.Cantidad);
        if (mes.Cantidad < MinimoTendencia || promedio == 0)
            return null;
        var cambio = (mes.Cantidad - promedio) / promedio;
        if (Math.Abs(cambio) < UmbralTendencia)
            return null;
        var cerrado = MesCerrado(a, hoy);
        var anteriores = Enumerable.Range(1, 3).Select(i => Mes(cerrado.AddMonths(-4 + i))).ToList();
        var sube = cambio > 0;
        return new Hallazgo("tendencia", sube ? "alerta" : "info", Math.Round(cambio * 100, 0, MidpointRounding.AwayFromZero), "porcentaje",
            $"{(sube ? "más" : "menos")} infracciones en {Mes(cerrado)}",
            $"{Cantidad(mes.Cantidad)} frente a un promedio de {Cantidad((int)Math.Round(promedio, 0, MidpointRounding.AwayFromZero))} en {anteriores[0]}, {anteriores[1]} y {anteriores[2]}.",
            mes.Valor,
            ABandeja(("imposicionDesde", cerrado.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                ("imposicionHasta", cerrado.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("activos", "todos")));
    }
}

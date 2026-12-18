using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Monitores;

/// <summary>
/// Monitores de la flota (Fase 3): Resumen, SOAT, Revisión técnico-mecánica, Comparendos e Impuesto vehicular. Los dos primeros de documentos salen de la base de
/// Flotas; los de comparendos e impuesto, de los pilares (apagados por defecto) y muestran las placas con mayor exposición. Sin «Top» por secretaría o departamento:
/// Comparendos e Impuestos no se los informan a Flotas.
/// </summary>
internal static class MonitoresEndpoints
{
    private const int PlacasPorMonitor = 25;
    private const int MesesAdelante = 6;

    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/flota/monitores", MonitoresAsync).RequirePermiso(Permisos.FlotaVer).WithName("MonitoresFlota");

    public sealed record Distribucion(int Vencidos, int Hasta7, int Hasta30, int Hasta60, int Mas60, int SinFecha);

    public sealed record PorMes(string Mes, int Vencen);

    public sealed record MonitorDocumento(Distribucion Distribucion, IReadOnlyList<PorMes> Meses, IReadOnlyList<PlacaVence> Proximas);

    public sealed record PlacaVence(string Placa, string? Vence, int? Dias);

    public sealed record PlacaComparendos(string Placa, int Pendientes, decimal Valor, int Coactivo);

    public sealed record PlacaImpuesto(string Placa, string? Situacion, decimal? Total);

    public sealed record MonitorComparendos(string Estado, int PlacasConPendientes, decimal Valor, int Coactivo, IReadOnlyList<PlacaComparendos> Placas);

    public sealed record MonitorImpuesto(string Estado, int PlacasConDeuda, decimal Total, int Coactivo, IReadOnlyList<PlacaImpuesto> Placas);

    internal static Distribucion Distribuir(IEnumerable<DateOnly?> fechas, DateOnly hoy)
    {
        int venc = 0, h7 = 0, h30 = 0, h60 = 0, mas = 0, sin = 0;
        foreach (var f in fechas)
        {
            if (f is not { } fecha)
            {
                sin++;
                continue;
            }

            var d = fecha.DayNumber - hoy.DayNumber;
            if (d < 0) venc++;
            else if (d <= 7) h7++;
            else if (d <= 30) h30++;
            else if (d <= 60) h60++;
            else mas++;
        }

        return new Distribucion(venc, h7, h30, h60, mas, sin);
    }

    internal static IReadOnlyList<PorMes> Meses(IEnumerable<DateOnly?> fechas, DateOnly hoy)
    {
        var inicio = new DateOnly(hoy.Year, hoy.Month, 1);
        var cuenta = fechas.OfType<DateOnly>().Where(f => f >= hoy).GroupBy(f => (f.Year * 12) + f.Month).ToDictionary(g => g.Key, g => g.Count());
        return Enumerable.Range(0, MesesAdelante).Select(i =>
        {
            var m = inicio.AddMonths(i);
            return new PorMes($"{m.Year:0000}-{m.Month:00}", cuenta.GetValueOrDefault((m.Year * 12) + m.Month));
        }).ToList();
    }

    private static MonitorDocumento Documento(IReadOnlyList<(string Placa, DateOnly? Vence)> filas, DateOnly hoy)
    {
        var fechas = filas.Select(f => f.Vence).ToList();
        var proximas = filas.Where(f => f.Vence is not null).OrderBy(f => f.Vence).Take(PlacasPorMonitor)
            .Select(f => new PlacaVence(f.Placa, f.Vence!.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), f.Vence.Value.DayNumber - hoy.DayNumber)).ToList();
        return new MonitorDocumento(Distribuir(fechas, hoy), Meses(fechas, hoy), proximas);
    }

    private static async Task<IResult> MonitoresAsync(FlotasDb db, ServicioPilares pilares, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var tope = pilares.TopeExposicion;
        var vehiculos = await db.Vehiculos.AsNoTracking().OrderBy(v => v.Placa).Take(tope + 1).Select(v => new { v.Placa, v.SoatVence, v.RtmVence }).ToListAsync(ct).ConfigureAwait(false);
        var truncada = vehiculos.Count > tope;
        if (truncada)
            vehiculos.RemoveAt(vehiculos.Count - 1);

        var soat = Documento(vehiculos.Select(v => (v.Placa, v.SoatVence)).ToList(), hoy);
        var rtm = Documento(vehiculos.Select(v => (v.Placa, v.RtmVence)).ToList(), hoy);
        var sinAmbos = vehiculos.Count(v => v.SoatVence is null && v.RtmVence is null);
        var alDia = vehiculos.Count(v => v.SoatVence >= hoy && v.RtmVence >= hoy);

        MonitorComparendos? comparendos = null;
        MonitorImpuesto? impuesto = null;
        if (pilares.Habilitado && vehiculos.Count > 0)
        {
            var datos = await pilares.ParaFlotaAsync(usuario.EmpresaPropia(), vehiculos.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false);
            var c = datos.Where(d => d.Value.Comparendos.Estado == EstadoPilar.Ok && d.Value.Comparendos.Pendientes > 0).OrderByDescending(d => d.Value.Comparendos.Valor).ToList();
            comparendos = new MonitorComparendos(
                Resumir(datos.Values.Select(v => v.Comparendos.Estado)), c.Count, c.Sum(d => d.Value.Comparendos.Valor), c.Sum(d => d.Value.Comparendos.Coactivo),
                c.Take(PlacasPorMonitor).Select(d => new PlacaComparendos(d.Key, d.Value.Comparendos.Pendientes, d.Value.Comparendos.Valor, d.Value.Comparendos.Coactivo)).ToList());
            var i = datos.Where(d => d.Value.Impuesto.ConDeuda || d.Value.Impuesto.Situacion == "COACTIVO").OrderByDescending(d => d.Value.Impuesto.Total ?? 0m).ToList();
            impuesto = new MonitorImpuesto(
                Resumir(datos.Values.Select(v => v.Impuesto.Estado)), i.Count, i.Sum(d => d.Value.Impuesto.Total ?? 0m), i.Count(d => d.Value.Impuesto.Situacion == "COACTIVO"),
                i.Take(PlacasPorMonitor).Select(d => new PlacaImpuesto(d.Key, d.Value.Impuesto.Situacion, d.Value.Impuesto.Total)).ToList());
        }

        return Results.Ok(new
        {
            hoy = hoy.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            evaluadas = vehiculos.Count,
            truncada,
            pilares = pilares.Habilitado,
            resumen = new { vehiculos = vehiculos.Count, alDia, sinFechas = sinAmbos, soatVencidos = soat.Distribucion.Vencidos, rtmVencidos = rtm.Distribucion.Vencidos },
            soat,
            rtm,
            comparendos,
            impuesto,
        });
    }

    private static string Resumir(IEnumerable<string> estados)
    {
        var lista = estados.Distinct(StringComparer.Ordinal).ToList();
        if (lista.Contains(EstadoPilar.Ok, StringComparer.Ordinal) || lista.Contains(EstadoPilar.SinDato, StringComparer.Ordinal))
            return EstadoPilar.Ok;
        return lista.Count == 1 ? lista[0] : lista.Contains(EstadoPilar.NoDisponible, StringComparer.Ordinal) ? EstadoPilar.NoDisponible : EstadoPilar.SinProducto;
    }
}

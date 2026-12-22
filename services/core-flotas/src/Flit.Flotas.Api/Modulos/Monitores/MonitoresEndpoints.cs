using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Monitores;

/// <summary>
/// Monitores de la flota (Gerencial, Flota 360°, Seguros/SOAT, RTM, Impuestos y Multas):
/// 12 meses de calendario operacional, badges de alerta por frente, matriz "¿Cuánto debo y por qué?"
/// y distribuciones detalladas para los 6 lentes de monitoreo.
/// </summary>
internal static class MonitoresEndpoints
{
    private const int PlacasPorMonitor = 25;
    private const int MesesAdelante = 12;

    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/flota/monitores", MonitoresAsync).RequirePermiso(Permisos.FlotaVer).WithName("MonitoresFlota");

    public sealed record Distribucion(int Vencidos, int Hasta7, int Hasta30, int Hasta60, int Mas60, int SinFecha, int NoAplicaAun = 0);

    public sealed record PorMes(string Mes, int Vencen);

    public sealed record MesCalendario(string Mes, int Soat, int Rtm, int Total, bool EsPico);

    public sealed record MonitorDocumento(Distribucion Distribucion, IReadOnlyList<PorMes> Meses, IReadOnlyList<PlacaVence> Proximas);

    public sealed record PlacaVence(string Placa, string? Vence, int? Dias);

    public sealed record PlacaComparendos(string Placa, int Pendientes, decimal Valor, int Coactivo);

    public sealed record PlacaImpuesto(string Placa, string? Situacion, decimal? Total);

    public sealed record MonitorComparendos(string Estado, int PlacasConPendientes, decimal Valor, int Coactivo, IReadOnlyList<PlacaComparendos> Placas);

    public sealed record MonitorImpuesto(string Estado, int PlacasConDeuda, decimal Total, int Coactivo, IReadOnlyList<PlacaImpuesto> Placas);

    public sealed record FilaMatrizDeuda(string Frente, string Area, string Concepto, string Detalle, int Placas, decimal? Valor, string Severidad);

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

    private static MonitorDocumento DocumentoRtm(IReadOnlyList<(string Placa, DateOnly? Vence, DatosTecnicosRunt? Tec)> filas, DateOnly hoy)
    {
        int venc = 0, h7 = 0, h30 = 0, h60 = 0, mas = 0, sin = 0, noAplica = 0;
        foreach (var (_, f, tec) in filas)
        {
            if (f is not { } fecha)
            {
                var est = Vencimientos.EstadoRtm(null, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
                if (est.Clave == ClaveVencimiento.NoAplicaAun) noAplica++;
                else sin++;
                continue;
            }

            var d = fecha.DayNumber - hoy.DayNumber;
            if (d < 0) venc++;
            else if (d <= 7) h7++;
            else if (d <= 30) h30++;
            else if (d <= 60) h60++;
            else mas++;
        }

        var fechas = filas.Select(f => f.Vence).ToList();
        var proximas = filas.Where(f => f.Vence is not null).OrderBy(f => f.Vence).Take(PlacasPorMonitor)
            .Select(f => new PlacaVence(f.Placa, f.Vence!.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), f.Vence.Value.DayNumber - hoy.DayNumber)).ToList();
        return new MonitorDocumento(new Distribucion(venc, h7, h30, h60, mas, sin, noAplica), Meses(fechas, hoy), proximas);
    }

    private static async Task<IResult> MonitoresAsync(FlotasDb db, ServicioPilares pilares, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var tope = pilares.TopeExposicion;
        var vehiculos = await db.Vehiculos.AsNoTracking().OrderBy(v => v.Placa).Take(tope + 1)
            .Select(v => new { v.Placa, v.SoatVence, v.RtmVence, v.ValorActivo, v.EstadoActivo, v.DocumentosResultado })
            .ToListAsync(ct).ConfigureAwait(false);
        var truncada = vehiculos.Count > tope;
        if (truncada)
            vehiculos.RemoveAt(vehiculos.Count - 1);

        var tecnicos = await FlotaEndpoints.CargarTecnicosRuntAsync(db, vehiculos.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false);
        var soat = Documento(vehiculos.Select(v => (v.Placa, v.SoatVence)).ToList(), hoy);
        var rtm = DocumentoRtm(vehiculos.Select(v => (v.Placa, v.RtmVence, tecnicos.GetValueOrDefault(v.Placa))).ToList(), hoy);
        var sinAmbos = vehiculos.Count(v => v.SoatVence is null && v.RtmVence is null && Vencimientos.EstadoRtm(null, hoy, tecnicos.GetValueOrDefault(v.Placa)?.FechaMatricula, tecnicos.GetValueOrDefault(v.Placa)?.TipoServicio, tecnicos.GetValueOrDefault(v.Placa)?.ClaseVehiculo).Clave != ClaveVencimiento.NoAplicaAun);
        var alDia = vehiculos.Count(v =>
        {
            var tec = tecnicos.GetValueOrDefault(v.Placa);
            var rtmOk = v.RtmVence >= hoy || Vencimientos.EstadoRtm(v.RtmVence, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo).Clave == ClaveVencimiento.NoAplicaAun;
            return v.SoatVence >= hoy && rtmOk;
        });
        var sinConciliar = vehiculos.Count(v => v.DocumentosResultado == "otro_propietario" || v.EstadoActivo == EstadosActivo.PorAclarar);
        var valorActivos = vehiculos.Sum(v => v.ValorActivo ?? 0m);

        var limite30 = hoy.AddDays(Vencimientos.AvisoDias);
        var calendarioBase = soat.Meses.Zip(rtm.Meses, (s, r) => (s.Mes, Soat: s.Vencen, Rtm: r.Vencen, Total: s.Vencen + r.Vencen)).ToList();
        var topPicos = calendarioBase.Where(m => m.Total > 0).OrderByDescending(m => m.Total).Take(2).Select(m => m.Mes).ToHashSet(StringComparer.Ordinal);
        var calendario12m = calendarioBase.Select(m => new MesCalendario(m.Mes, m.Soat, m.Rtm, m.Total, topPicos.Contains(m.Mes))).ToList();
        var mesPico = calendario12m.Where(m => m.Total > 0).OrderByDescending(m => m.Total).FirstOrDefault();

        MonitorComparendos? comparendos = null;
        MonitorImpuesto? impuesto = null;
        object? impuestoDistribucion = null;
        object? multasDistribucion = null;
        int totalComparendosPendientes = 0;
        int placasCoactivoComparendos = 0;
        decimal deudaComparendos = 0m;
        decimal deudaImpuestos = 0m;
        var bloqueadasPorPilar = new HashSet<string>(StringComparer.Ordinal);
        var preventivasPorPilar = new HashSet<string>(StringComparer.Ordinal);

        if (pilares.Habilitado && vehiculos.Count > 0)
        {
            var datos = await pilares.ParaFlotaAsync(usuario.EmpresaPropia(), vehiculos.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false);
            var c = datos.Where(d => d.Value.Comparendos.Estado == EstadoPilar.Ok && d.Value.Comparendos.Pendientes > 0).OrderByDescending(d => d.Value.Comparendos.Valor).ToList();
            totalComparendosPendientes = c.Sum(d => d.Value.Comparendos.Pendientes);
            placasCoactivoComparendos = c.Count(d => d.Value.Comparendos.Coactivo > 0);
            deudaComparendos = c.Sum(d => d.Value.Comparendos.Valor);
            comparendos = new MonitorComparendos(
                Resumir(datos.Values.Select(v => v.Comparendos.Estado)), c.Count, deudaComparendos, c.Sum(d => d.Value.Comparendos.Coactivo),
                c.Take(PlacasPorMonitor).Select(d => new PlacaComparendos(d.Key, d.Value.Comparendos.Pendientes, d.Value.Comparendos.Valor, d.Value.Comparendos.Coactivo)).ToList());

            var i = datos.Where(d => d.Value.Impuesto.ConDeuda || d.Value.Impuesto.Situacion == "COACTIVO").OrderByDescending(d => d.Value.Impuesto.Total ?? 0m).ToList();
            deudaImpuestos = i.Sum(d => d.Value.Impuesto.Total ?? 0m);
            impuesto = new MonitorImpuesto(
                Resumir(datos.Values.Select(v => v.Impuesto.Estado)), i.Count, deudaImpuestos, i.Count(d => d.Value.Impuesto.Situacion == "COACTIVO"),
                i.Take(PlacasPorMonitor).Select(d => new PlacaImpuesto(d.Key, d.Value.Impuesto.Situacion, d.Value.Impuesto.Total)).ToList());

            int impAlDia = 0, impDeuda = 0, impCoactivo = 0, impNoAplica = 0, impSinCob = 0, impSinCons = 0;
            int mulSin = 0, mulOrd = 0, mulCoac = 0;
            foreach (var (placa, p) in datos)
            {
                if (p.Comparendos.Coactivo > 0 || p.Impuesto.Situacion == "COACTIVO")
                    bloqueadasPorPilar.Add(placa);
                else if (p.Comparendos.Pendientes > 0 || p.Impuesto.ConDeuda)
                    preventivasPorPilar.Add(placa);

                if (p.Comparendos.Estado == EstadoPilar.Ok)
                {
                    if (p.Comparendos.Coactivo > 0) mulCoac++;
                    else if (p.Comparendos.Pendientes > 0) mulOrd++;
                    else mulSin++;
                }

                if (p.Impuesto.Estado == EstadoPilar.SinDato) impSinCons++;
                else if (p.Impuesto.Estado == EstadoPilar.Ok)
                {
                    switch (p.Impuesto.Situacion)
                    {
                        case "COACTIVO": impCoactivo++; break;
                        case "AL_DIA": impAlDia++; break;
                        case "NO_APLICA": impNoAplica++; break;
                        case "SIN_COBERTURA": impSinCob++; break;
                        default:
                            if (p.Impuesto.ConDeuda) impDeuda++;
                            else impSinCons++;
                            break;
                    }
                }
            }

            impuestoDistribucion = new { alDia = impAlDia, conDeuda = impDeuda, coactivo = impCoactivo, noAplica = impNoAplica, sinCobertura = impSinCob, sinConsultar = impSinCons };
            multasDistribucion = new { sinMultas = mulSin, ordinarios = mulOrd, coactivo = mulCoac };
        }

        int bloqueados = 0, preventivos = 0;
        foreach (var v in vehiculos)
        {
            var docVencido = (v.SoatVence is not null && v.SoatVence < hoy) || (v.RtmVence is not null && v.RtmVence < hoy);
            var docProximo = (v.SoatVence is not null && v.SoatVence <= limite30) || (v.RtmVence is not null && v.RtmVence <= limite30);
            var noConc = v.DocumentosResultado == "otro_propietario" || v.EstadoActivo == EstadosActivo.PorAclarar;
            if (docVencido || noConc || bloqueadasPorPilar.Contains(v.Placa)) bloqueados++;
            else if (docProximo || preventivasPorPilar.Contains(v.Placa)) preventivos++;
        }

        var matrizDeuda = new List<FilaMatrizDeuda>
        {
            new("multas", "Multas", "Comparendos en cobro coactivo", "Riesgo de embargo y medidas cautelares", placasCoactivoComparendos, null, placasCoactivoComparendos > 0 ? "danger" : "success"),
            new("multas", "Multas", "Comparendos pendientes activos", "Cartera SIMIT pendiente por pagar o recobrar", comparendos?.PlacasConPendientes ?? 0, deudaComparendos, (comparendos?.PlacasConPendientes ?? 0) > 0 ? "warning" : "success"),
            new("impuestos", "Impuestos", "Impuesto vehicular en mora / coactivo", "Vigencias con deuda o cobro coactivo", impuesto?.PlacasConDeuda ?? 0, deudaImpuestos, (impuesto?.PlacasConDeuda ?? 0) > 0 ? "danger" : "success"),
            new("soat", "Seguros", "SOAT vencidos y próximos ≤ 7 días", "Pólizas sin vigencia o en ventana crítica", soat.Distribucion.Vencidos + soat.Distribucion.Hasta7, null, soat.Distribucion.Vencidos > 0 ? "danger" : soat.Distribucion.Hasta7 > 0 ? "warning" : "success"),
            new("rtm", "RTM", "RTM vencidas y próximas ≤ 7 días", "Riesgo de comparendo C35 e inmovilización", rtm.Distribucion.Vencidos + rtm.Distribucion.Hasta7, null, rtm.Distribucion.Vencidos > 0 ? "danger" : rtm.Distribucion.Hasta7 > 0 ? "warning" : "success"),
            new("activos", "Activos", "Activos que no figuran a nombre de la empresa", "Vehículos sin conciliar o por aclarar", sinConciliar, null, sinConciliar > 0 ? "warning" : "success"),
        };

        return Results.Ok(new
        {
            hoy = hoy.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            evaluadas = vehiculos.Count,
            truncada,
            pilares = pilares.Habilitado,
            resumen = new { vehiculos = vehiculos.Count, alDia, sinFechas = sinAmbos, soatVencidos = soat.Distribucion.Vencidos, rtmVencidos = rtm.Distribucion.Vencidos },
            alertasPorFrente = new
            {
                bloqueados,
                soat = soat.Distribucion.Vencidos + soat.Distribucion.Hasta7 + soat.Distribucion.Hasta30,
                rtm = rtm.Distribucion.Vencidos + rtm.Distribucion.Hasta7 + rtm.Distribucion.Hasta30,
                impuestos = impuesto?.Estado == EstadoPilar.Ok ? impuesto.PlacasConDeuda : 0,
                multas = comparendos?.Estado == EstadoPilar.Ok ? totalComparendosPendientes : 0,
            },
            resumenAmpliado = new
            {
                bloqueados,
                preventivos,
                alDia,
                sinConciliar,
                deudaTotal = deudaComparendos + deudaImpuestos,
                deudaComparendos,
                deudaImpuestos,
                valorActivos,
                mesPico,
            },
            calendario12m,
            matrizDeuda,
            impuestoDistribucion,
            multasDistribucion,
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

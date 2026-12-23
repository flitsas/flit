using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Modulos.Reportes;
using static Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial.InformeFormato;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;

public sealed record Indicador(string Etiqueta, string Valor, string Nota, bool Alerta = false);

public sealed record LineaHallazgo(string Cifra, string Titulo, string Detalle, bool Alerta);

/// <summary>Una columna de la serie mensual: <c>Medida</c> es la cantidad, <c>Destacada</c> el último mes.</summary>
public sealed record ColumnaMes(string Mes, int Medida, bool Destacada);

/// <summary>Una barra horizontal: <c>Proporcion</c> en 0–1 sobre la mayor.</summary>
public sealed record Barra(string Etiqueta, decimal Proporcion, string Texto);

/// <summary>Un mes del calendario legal. <c>Valor</c>: lo que caduca más lo que prescribe ese mes (null sin el módulo de reportes).</summary>
public sealed record MesLegal(string Mes, int Caducan, int Prescriben, decimal Proporcion, decimal? Valor = null);

public sealed record TablaInforme(IReadOnlyList<string> Encabezados, IReadOnlyList<float> Anchos, IReadOnlyList<IReadOnlyList<string>> Filas, int PrimeraNumerica = 1);

/// <summary>Cada sección del informe: título, una lectura en una frase y la frase que va cuando no hay datos.</summary>
public sealed record InformeGerencialContenido(
    string Empresa,
    string Alcance,
    string Generado,
    bool Renting,
    string Frase,
    IReadOnlyList<Indicador> Indicadores,
    IReadOnlyList<LineaHallazgo> Hallazgos,
    IReadOnlyList<ColumnaMes> Serie,
    string LecturaSerie,
    IReadOnlyList<Barra> Organismos,
    string LecturaOrganismos,
    IReadOnlyList<MesLegal> Calendario,
    string LecturaCalendario,
    TablaInforme Juridica,
    string LecturaJuridica,
    TablaInforme Tipologias,
    TablaInforme Placas,
    TablaInforme Infracciones)
{
    /// <summary>DP 2.0: el membrete propio de la empresa. Vacío = el de FLIT o el de Renting.</summary>
    public MembretePdf? Membrete { get; init; }
}

/// <summary>
/// Redacta el informe a partir de <see cref="InformeGerencialDatos"/>: función pura, sin base de datos (se prueba sin Postgres).
/// No recalcula cifras: cada número sale tal cual del record de la pantalla. Plural correcto y estados vacíos con frase.
/// </summary>
public static class InformeGerencialConstructor
{
    public const string SinHallazgos = "No hay nada que destacar: ninguna cifra cruzó los umbrales de alerta.";
    public const string SinSerie = "No hay infracciones en los últimos doce meses.";
    public const string SinOrganismos = "No hay deuda pendiente ante ningún organismo de tránsito.";
    public const string SinCalendario = "Ningún comparendo caduca ni prescribe en los próximos seis meses.";
    public const string SinJuridica = "No se enviaron derechos de petición en el periodo.";
    public const string SinTipologias = "Ningún derecho de petición del periodo tiene tipología registrada.";
    public const string SinPlacas = "Ningún vehículo tiene comparendos pendientes.";
    public const string SinInfracciones = "No hay infracciones pendientes.";

    /// <summary>Contrato (S1, #14981): las tipologías son el cohorte de DP radicados en el periodo; sus respuestas son de ese cohorte.</summary>
    public const string LecturaTipologias = "Derechos de petición radicados en el periodo, por tipología alegada. Los favorables son de esos mismos derechos de petición, aunque la respuesta haya llegado después.";

    public const int TopeOrganismos = 6;
    public const int TopeFilas = 10;

    public static InformeGerencialContenido Construir(InformeGerencialDatos d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var alcance = $"{d.Empresa}{(d.Nit is { Length: > 0 } nit ? $" · {nit}" : "")} · {Periodo(d.Desde, d.Hasta)}";

        return new InformeGerencialContenido(
            d.Empresa,
            alcance,
            FechaColombiaTexto(d.Generado),
            d.Conjunto == Domain.Modelo.ConjuntoPlantillas.Renting,
            Frase(d),
            Indicadores(d),
            d.Hallazgos.Take(6).Select(LineaDe).ToList(),
            Serie(d.Serie),
            LecturaSerie(d),
            Organismos(d.Dinero),
            "A hoy: deuda pendiente por organismo de tránsito, los que más suman.",
            Calendario(d.Operacion.Calendario),
            LecturaCalendario(d.Operacion.Calendario),
            Juridica(d.Dp, d.DpGerente),
            LecturaJuridica(d.Dp, d.DpGerente),
            Tipologias(d.DpGerente),
            Placas(d.Vehiculos),
            Infracciones(d.OperacionGerente));
    }

    private static string FechaColombiaTexto(DateTimeOffset t) => Seguimiento.FechaColombia.FechaHora(t);

    // ── Portada ────────────────────────────────────────────────────────────

    internal static string Frase(InformeGerencialDatos d)
    {
        // La cartera es «a hoy» (activo y sin pagar, como la bandeja con pagado=false) y no mira el periodo; la deuda es la de la
        // tarjeta «Deuda sin pagar». No se mezcla con Operacion.Resumen, que con fechas cuenta lo impuesto en el periodo.
        var c = d.Cartera;
        var partes = new List<string>
        {
            c.Pendientes == 0
                ? $"A hoy, {d.Empresa} no tiene comparendos pendientes."
                : $"A hoy, {d.Empresa} tiene {Plural(c.Pendientes, "comparendo pendiente", "comparendos pendientes")} en {Plural(c.Vehiculos, "vehículo", "vehículos")}, con una deuda sin pagar de {Pesos(d.Kpis.DeudaActivaTotal)}.",
        };
        if (d.Serie.Count > 0 && d.Serie[^1] is { Cantidad: > 0 } ultimo)
            partes.Add($"En {MesLargo(ultimo.Periodo)} {(ultimo.Cantidad == 1 ? "ocurrió 1 infracción" : $"ocurrieron {Miles(ultimo.Cantidad)} infracciones")}.");
        if (d.Kpis.TasaExitoDp is { } tasa)
            partes.Add($"En el periodo, el {Tasa(tasa)} de los derechos de petición respondidos salió favorable"
                + (d.Kpis.DpPorConfirmar > 0 ? $" (además, {Plural(d.Kpis.DpPorConfirmar, "favorable por confirmar", "favorables por confirmar")})." : "."));
        return string.Join(" ", partes);
    }

    internal static IReadOnlyList<Indicador> Indicadores(InformeGerencialDatos d)
    {
        var c = d.Cartera;
        var r = d.Operacion.Resumen;
        return
        [
            new("Deuda sin pagar", Pesos(d.Kpis.DeudaActivaTotal), $"{Pesos(d.Dinero.Exigible.Valor)} se puede cobrar"),
            new("Promedio por vehículo", Pesos(c.PromedioPorVehiculo), "por vehículo con pendientes"),
            new("En cobro coactivo", Miles(c.Coactivo.Cantidad), $"{Pesos(c.Coactivo.Valor)} con riesgo de embargo", c.Coactivo.Cantidad > 0),
            // Frente 2: solo lo confirmado; lo por confirmar va en la nota.
            new("Ahorro en el periodo", Pesos(d.Kpis.AhorroAcumulado), d.Kpis.AhorroPorConfirmar > 0
                ? $"Además, {Pesos(d.Kpis.AhorroPorConfirmar)} por confirmar"
                : "valor al radicar de los favorables, incluye intereses"),
            new("Nuevos en 30 días", Miles(r.Nuevos30), $"{Plural(r.Resueltos30, "resuelto", "resueltos")} en 30 días"),
            new("Detectados por cámara", Tasa(c.Camara.Porcentaje), Plural(c.Camara.Cantidad, "comparendo", "comparendos")),
            new("Evitables", Miles(c.Evitables.Cantidad), $"{Pesos(c.Evitables.Valor)} · SOAT y técnico-mecánica", c.Evitables.Cantidad > 0),
            new("Vehículos reincidentes", Miles(d.Operacion.Vehiculos.ConTresOMas), "con tres o más pendientes"),
        ];
    }

    internal static LineaHallazgo LineaDe(Hallazgo h)
    {
        var cifra = h.Unidad == "porcentaje" ? Porcentaje(h.Cifra, conSigno: h.Tipo == "tendencia") : Miles(h.Cifra);
        return new LineaHallazgo(cifra, h.Titulo, h.Detalle, h.Gravedad == "alerta");
    }

    // ── Cómo evoluciona ────────────────────────────────────────────────────

    private static List<ColumnaMes> Serie(IReadOnlyList<MesInfraccion> serie) =>
        serie.All(m => m.Cantidad == 0) ? [] : serie.Select((m, i) => new ColumnaMes(MesCorto(m.Periodo), m.Cantidad, i == serie.Count - 1)).ToList();

    private static string LecturaSerie(InformeGerencialDatos d)
    {
        // Si hay hallazgo de tendencia se usa su frase: es la misma de la pantalla.
        if (d.Hallazgos.FirstOrDefault(h => h.Tipo == "tendencia") is { } t)
            return $"{LineaDe(t).Cifra} {t.Titulo}. {t.Detalle}";
        return "Infracciones por el mes en que ocurrieron, incluidas las ya pagadas o resueltas.";
    }

    private static List<Barra> Organismos(Dinero dinero)
    {
        var top = dinero.Organismos.Where(o => o.Valor > 0).OrderByDescending(o => o.Valor).Take(TopeOrganismos).ToList();
        if (top.Count == 0)
            return [];
        var max = top[0].Valor;
        return top.Select(o => new Barra(Formato.NombrePropio(o.Nombre) ?? o.Nombre, o.Valor / max,
            $"{Pesos(o.Valor)} · {Plural(o.Cantidad, "comparendo", "comparendos")}")).ToList();
    }

    private static List<MesLegal> Calendario(IReadOnlyList<MesCalendario> meses)
    {
        if (meses.All(m => m.Caducan + m.Prescriben == 0))
            return [];
        var max = (decimal)meses.Max(m => m.Caducan + m.Prescriben);
        return meses.Select(m => new MesLegal(MesCorto(m.Periodo), m.Caducan, m.Prescriben, (m.Caducan + m.Prescriben) / max, m.Valor)).ToList();
    }

    private static string LecturaCalendario(IReadOnlyList<MesCalendario> meses)
    {
        var total = meses.Sum(m => m.Caducan + m.Prescriben);
        if (total == 0)
            return SinCalendario;
        // El valor solo se dice si viene (con el módulo de reportes siempre viene; sin él, todos null).
        var valor = meses.Any(m => m.Valor is not null) ? $" por {Pesos(meses.Sum(m => m.Valor ?? 0))}" : "";
        return $"{Plural(total, "comparendo caduca o prescribe", "comparendos caducan o prescriben")} en los próximos seis meses{valor}: ahí se puede pedir que no se cobren.";
    }

    // ── Gestión jurídica y tablas ──────────────────────────────────────────

    private static TablaInforme Juridica(ReporteDp dp, DpGerente g)
    {
        var termino = g.PorOrganismo.ToDictionary(t => t.Clave, StringComparer.Ordinal);
        var filas = dp.PorOrganismo.Where(f => f.Enviados > 0).Take(TopeFilas).Select(f => (IReadOnlyList<string>)
        [
            Formato.NombrePropio(f.Nombre) ?? f.Nombre,
            Miles(f.Enviados),
            Miles(f.Favorables),
            Tasa(f.TasaExito),
            termino.TryGetValue(f.Clave, out var t) && t.Respondidos > 0 ? $"{Miles(t.ATiempo)} de {Miles(t.Respondidos)}" : "—",
            f.DiasPromedio is { } dias ? Miles(dias) : "—",
        ]).ToList();
        return new(["Organismo", "Enviados", "Favorables", "Tasa", "En término", "Días"], [3.2f, 1f, 1.1f, 0.9f, 1.2f, 0.8f], filas);
    }

    private static string LecturaJuridica(ReporteDp dp, DpGerente g)
    {
        if (dp.Enviados == 0)
            return SinJuridica;
        var partes = new List<string> { $"En el periodo: {Plural(dp.Enviados, "derecho de petición enviado", "derechos de petición enviados")}{(dp.Cartas > 0 && dp.Cartas < dp.Enviados ? $" en {Plural(dp.Cartas, "carta", "cartas")}" : "")}, con una tasa de éxito de {Tasa(dp.TasaExito)}." };
        if (g.Respondidos > 0)
            partes.Add($"{Miles(g.ATiempo)} de {Plural(g.Respondidos, "respondido", "respondidos")} {(g.ATiempo == 1 ? "llegó" : "llegaron")} en término.");
        if (g.Edad.PromedioDias is { } dias)
            partes.Add($"En promedio se radican {EdadTexto(dias)} después de la infracción.");
        return string.Join(" ", partes);
    }

    internal static string EdadTexto(decimal dias) =>
        dias >= 60 ? Plural((int)Math.Round(dias / 30.4m, MidpointRounding.AwayFromZero), "mes", "meses") : Plural((int)Math.Round(dias, MidpointRounding.AwayFromZero), "día", "días");

    private static TablaInforme Tipologias(DpGerente g) =>
        new(["Tipología", "Enviados", "Valor", "Favorables", "Éxito"], [3.4f, 1f, 1.2f, 1.1f, 0.9f],
            g.Tipologias.Take(TopeFilas).Select(t => (IReadOnlyList<string>)[$"{t.Nombre} ({t.Codigo})", Miles(t.Enviados), Pesos(t.Valor), Miles(t.Favorables), Tasa(t.TasaExito)]).ToList());

    private static TablaInforme Placas(VehiculosGerente v) =>
        new(["Placa", "Pendientes", "Organismos", "Valor"], [1.6f, 1.2f, 1.2f, 1.4f],
            v.Placas.Take(TopeFilas).Select(p => (IReadOnlyList<string>)[p.Placa, Miles(p.Cantidad), Miles(p.Organismos), Pesos(p.Valor)]).ToList());

    private static TablaInforme Infracciones(OperacionGerente o) =>
        new(["Infracción", "Comparendos", "Valor"], [4.4f, 1.1f, 1.2f],
            o.InfraccionesCostosas.Take(TopeFilas).Select(i => (IReadOnlyList<string>)[string.IsNullOrWhiteSpace(i.Descripcion) ? i.Codigo : $"{i.Codigo} · {i.Descripcion}", Miles(i.Cantidad), Pesos(i.Valor)]).ToList());
}

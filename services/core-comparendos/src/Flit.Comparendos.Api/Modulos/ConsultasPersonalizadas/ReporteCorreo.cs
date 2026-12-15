using System.Globalization;
using System.Net;
using System.Text;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Cell = Flit.Comparendos.Api.Infraestructura.Excel.TabularWorkbookWriter.Cell;
using F = Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas.ComparendoQueryFieldCatalog;

namespace Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;

/// <summary>
/// Las piezas del reporte por correo que se calculan en el servidor con las filas del momento: la tabla del correo y el
/// «Texto sugerido». Reglas fijas, sin IA: mayor valor, placa repetida, cambios de estado y una frase de cierre.
/// </summary>
public static class ReporteCorreo
{
    /// <summary>La tabla del correo es una muestra: el correo con todas las filas no se lee, y todas van siempre en el Excel adjunto.</summary>
    public const int MaxFilasEnCorreo = 10;

    /// <summary>
    /// En el correo del reporte POR CORTE (el de «nuevos o con cambio desde el último envío») la columna de la etapa se llama «Cambio
    /// de estado» y dice QUÉ cambió («Pago registrado el 15 dic 2026», «Etapa: Multa desde el 8 oct 2026», «Nuevo»), porque una fila
    /// entra al reporte por cualquiera de esos tres motivos. En cualquier otra consulta, en el Excel y en la pantalla sigue siendo
    /// «Etapa en SIMIT» con la etapa.
    /// </summary>
    internal const string ColumnaCambio = "etapaSimit";

    /// <summary>Los encabezados del correo son los de la épica (distintos a los del Excel); si alguno no cabe se parte en dos líneas.</summary>
    private static readonly Dictionary<string, string> EncabezadoCorreo = new(StringComparer.Ordinal)
    {
        ["placa"] = "Placa", ["municipio"] = "Ciudad / OT", ["numero"] = "Número", ["fechaImposicion"] = "Fecha del comparendo", ["fechaIngreso"] = "Fecha sistema",
        ["valorTotal"] = "Valor a pagar", ["pagado"] = "Estado de pago", ["ventanaDescuento"] = "Beneficio", ["esFotomulta"] = "Tipo",
    };

    /// <summary>
    /// Lo que dice la celda en el correo, con las palabras de la épica: Beneficio «Descuento 50 %», «Descuento 25 %» o «Sin beneficio»
    /// (pagado, o ventana cerrada); Tipo «Fotomulta» o «Comparendo físico». El espacio antes de «%» es duro para que no se parta.
    /// </summary>
    internal static string TextoCorreo(string columna, ComparendoQueryRow f, bool porCorte) => columna switch
    {
        // Solo en el reporte por corte la columna dice QUÉ cambió; en cualquier otra consulta sigue siendo la etapa.
        ColumnaCambio when porCorte && f.UltimoCambio is { Length: > 0 } cambio => cambio,
        "pagado" => f.Pagado ? "Pagado" : "Pendiente",
        "esFotomulta" => f.EsFotomulta ? "Fotomulta" : "Comparendo físico",
        "ventanaDescuento" => f.Pagado ? "Sin beneficio" : f.VentanaDescuento switch
        {
            "Descuento50" => "Descuento 50\u00a0%",
            "Descuento25" => "Descuento 25\u00a0%",
            _ => "Sin beneficio",
        },
        _ => TextoDeCelda(columna, f),
    };

    private static readonly string[] Meses = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

    private static readonly HashSet<string> Dinero = new(StringComparer.Ordinal) { "valorCapital", "valorAdicional", "valorTotal", "pagoValor" };

    private static string FechaCorta(DateOnly d) => $"{d.Day} {Meses[d.Month - 1]}";

    /// <summary>«8 oct 2026»: cabe en una celda de correo donde «8 de octubre de 2026» obliga a partir la tabla.</summary>
    internal static string FechaConAnio(DateOnly d) => $"{FechaCorta(d)} {d.Year}";

    // ── La tabla ──────────────────────────────────────────────────────────────────────────────

    /// <summary>El texto de una celda, como se lee en el correo (pesos con punto, fechas largas, Sí/No).</summary>
    internal static string TextoDeCelda(string columna, ComparendoQueryRow fila) =>
        EnvioConsultasProgramadas.Columnas[columna].Celda(fila) switch
        {
            Cell.Str s => s.Value,
            Cell.Num n when Dinero.Contains(columna) => Formato.Pesos((decimal)n.Value) ?? string.Empty,
            Cell.Num n => n.Value.ToString("0.##", CultureInfo.InvariantCulture),
            Cell.Fecha f => FechaConAnio(f.Value),
            Cell.FechaHora f => FechaConAnio(f.Value),
            _ => string.Empty,
        };

    /// <summary>Columnas cortas que no se parten (la placa, el valor, sí/no): partirlas las vuelve ilegibles.</summary>
    private static readonly HashSet<string> SinPartir = new(StringComparer.Ordinal) { "placa", "valorTotal", "valorCapital", "valorAdicional", "pagoValor", "pagado", "esFotomulta", "activo" };

    /// <summary>
    /// «#» más las columnas de la consulta, con los estilos del kit en línea (los correos no cargan hojas de estilo). Tiene que
    /// CABER en el correo (~540–580 px de contenido): letra de 12 px, relleno corto, encabezados que se parten en dos líneas y
    /// el número del comparendo, que es largo, en letra menor y partible solo si no queda otra.
    /// </summary>
    public static string Tabla(IReadOnlyList<string> columnas, IReadOnlyList<ComparendoQueryRow> filas, int total, bool porCorte)
    {
        var sb = new StringBuilder();
        // El contenedor desplaza solo la tabla si el correo es más angosto (celular): el título y el resto no se mueven.
        sb.Append("<div style=\"overflow-x:auto\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"border-collapse:collapse;width:100%;table-layout:auto;font-size:12px;line-height:1.35;color:#162744\">");
        sb.Append("<thead><tr>");
        Th(sb, "#", false, false);
        foreach (var c in columnas)
            Th(sb, c == ColumnaCambio && porCorte ? "Cambio de estado" : EncabezadoCorreo.GetValueOrDefault(c) ?? EnvioConsultasProgramadas.Columnas[c].Encabezado, Dinero.Contains(c), false);
        sb.Append("</tr></thead><tbody>");
        var n = 0;
        foreach (var f in filas.Take(MaxFilasEnCorreo))
        {
            n++;
            sb.Append("<tr>");
            Td(sb, n.ToString(CultureInfo.InvariantCulture), false, null);
            foreach (var c in columnas)
                Td(sb, TextoCorreo(c, f, porCorte), Dinero.Contains(c), c);
            sb.Append("</tr>");
        }

        sb.Append("</tbody></table></div>");
        if (total > MaxFilasEnCorreo)
        {
            sb.Append("<p style=\"font-size:12px;color:#546b7d\">Y ").Append(EnvioConsultasProgramadas.Miles(total - MaxFilasEnCorreo)).Append(" más, en el Excel adjunto.</p>");
        }

        return sb.ToString();
    }

    private static void Th(StringBuilder sb, string texto, bool derecha, bool sinPartir) =>
        sb.Append("<th align=\"").Append(derecha ? "right" : "left").Append("\" valign=\"bottom\" style=\"background:#a9c9fc;color:#162744;padding:3px 3px;font-size:11px;font-weight:600;line-height:1.25")
            .Append(sinPartir ? ";white-space:nowrap" : string.Empty).Append("\">")
            .Append(WebUtility.HtmlEncode(texto)).Append("</th>");

    private static void Td(StringBuilder sb, string texto, bool derecha, string? columna)
    {
        var estilo = "border-bottom:1px solid #a9c9fc;padding:3px 3px;vertical-align:top";
        if (columna is not null && SinPartir.Contains(columna))
            estilo += ";white-space:nowrap";
        else if (columna == "numero")
            estilo += ";font-size:11px;min-width:52px;overflow-wrap:anywhere;word-break:break-all";
        sb.Append("<td align=\"").Append(derecha ? "right" : "left").Append("\" style=\"").Append(estilo).Append("\">").Append(WebUtility.HtmlEncode(texto)).Append("</td>");
    }

    // ── Texto sugerido ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Saludo, la tabla donde va <c>{{tabla}}</c> y <c>{{analisis}}</c>. El análisis NO se escribe aquí: es una variable que se
    /// calcula en cada envío (y en la vista previa) con las filas de ese momento. Si se guardara ya escrito, cada correo
    /// saldría con las cifras de cuando el cliente pidió el texto.
    /// </summary>
    public static (string Asunto, string Cuerpo) TextoSugerido() =>
        ("Reporte de comparendos — {{empresa}}",
            "Hola,\n\nEstos son los comparendos que quedaron en la cuenta de {{empresa}}.\n\n{{tabla}}\n\n{{analisis}}");

    internal static string Analisis(IReadOnlyList<ComparendoQueryRow> filas, int total)
    {
        if (filas.Count == 0)
            return "Análisis. No hay comparendos nuevos ni con cambio de estado en este periodo.";

        var frases = new List<string> { $"{(total == 1 ? "Es" : "Son")} {EnvioConsultasProgramadas.Cantidad(total)}{(filas.All(f => f.ValorTotal is null) ? string.Empty : $" por un total de {Formato.Pesos(filas.Sum(f => f.ValorTotal ?? 0m))}")}." };

        // Mayor valor.
        if (filas.Where(f => f.ValorTotal is > 0).OrderByDescending(f => f.ValorTotal).ThenBy(f => f.Numero, StringComparer.Ordinal).FirstOrDefault() is { } mayor)
            frases.Add($"El de mayor valor es {Nombre(mayor)} ({Formato.Pesos(mayor.ValorTotal)}).");

        // Placa repetida.
        var repetidas = filas.Where(f => !string.IsNullOrWhiteSpace(f.Placa)).GroupBy(f => f.Placa!, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(3).ToList();
        frases.AddRange(repetidas.Select(g => $"La placa {g.Key} aparece en {g.Count()} comparendos."));

        // Cambios de estado: comparendos que ya existían (entraron antes del cambio).
        var cambios = filas.Where(f => f.FechaCambioEstado is { } cambio && f.FechaIngreso < cambio && f.EtapaSimit is not null)
            .OrderByDescending(f => f.FechaCambioEstado).ThenBy(f => f.Numero, StringComparer.Ordinal).ToList();
        frases.AddRange(cambios.Take(3).Select(f => $"{Nombre(f)} ya existía y su estado cambió el {FechaCorta(f.FechaCambioEstado!.Value)}."));
        if (cambios.Count > 3)
            frases.Add($"Otros {cambios.Count - 3} también cambiaron de estado.");

        // Cierre.
        // La frase de cierre es la de la épica, siempre la misma.
        frases.Add("Actúe primero sobre lo pendiente de pago que todavía tiene descuento.");
        return "Análisis. " + string.Join(' ', frases);
    }

    /// <summary>La placa si la hay (es lo que la gestora reconoce); si no, el número.</summary>
    private static string Nombre(ComparendoQueryRow f) => string.IsNullOrWhiteSpace(f.Placa) ? f.Numero : f.Placa;
}

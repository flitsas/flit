using System.Collections.Concurrent;
using System.Globalization;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Modulos.Verificacion;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Flotas.Api.Modulos.Reportes;

public sealed record ResumenConstancia(int Vehiculos, int Vencidos, int PorVencer, int SinFechas);

/// <summary>Una fila de la constancia: lo que Flotas sabe de la placa a la fecha de corte. Comparendos e impuesto son null si los pilares están apagados.</summary>
public sealed record LineaConstancia(string Placa, string SoatVence, string SoatEstado, string RtmVence, string RtmEstado, string? Comparendos, string? Impuesto);

/// <summary>
/// Generador documental oficial de FLIT Flotas homologado a ADR-0030 (FlitDocumentTheme + FlitLetterhead + FlitRoundedCells + TabularReportPdfGenerator):
/// - Tamaño Carta (PageSizes.Letter), márgenes de 2,54 cm.
/// - Membretes vectoriales oficiales (membrete-hoja-header.svg, membrete-hoja-footer.svg, portada-logo.svg, portada-divider.svg).
/// - Paleta oficial FLIT: PrimaryBlue #557EFF, DarkNavy #162744, Muted #59677D, ValueBg #F4F7FC, Track #EEF1F6, Hairline #DFE5ED.
/// - Tipografía embebida Poppins Regular, Medium y Bold.
/// </summary>
internal static class Constancias
{
    public const string PrimaryBlue = "#557EFF";
    public const string DarkNavy = "#162744";
    public const string Muted = "#59677D";
    public const string Track = "#EEF1F6";
    public const string Hairline = "#DFE5ED";
    public const string ValueBg = "#F4F7FC";
    public const string DangerInk = "#C10000";
    public const string WarningInk = "#BD3A00";
    public const string SuccessInk = "#4F7121";

    public const float MarginCm = 2.54f;
    private const float FooterTextFromBottom = 30f;
    private const string FontRegular = "Poppins";
    private const string FontMedium = "Poppins Medium";

    private const string Aviso =
        "Documento informativo generado por FLIT Flotas con la información registrada a la fecha de corte. No reemplaza los certificados oficiales.";

    private static readonly Lock _cerrojo = new();
    private static bool _listo;
    private static readonly ConcurrentDictionary<string, string> _svgCache = new(StringComparer.Ordinal);

    private static void Preparar()
    {
        lock (_cerrojo)
        {
            if (_listo)
                return;
            QuestPDF.Settings.License = LicenseType.Community;
            var ensamblado = typeof(Constancias).Assembly;
            foreach (var nombre in ensamblado.GetManifestResourceNames().Where(n => n.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)))
            {
                using var flujo = ensamblado.GetManifestResourceStream(nombre)!;
                QuestPDF.Drawing.FontManager.RegisterFont(flujo);
            }

            _listo = true;
        }
    }

    private static string SvgAsset(string fileName) => _svgCache.GetOrAdd(fileName, static fn =>
    {
        var asm = typeof(Constancias).Assembly;
        var resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("." + fn, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Recurso SVG de marca FLIT no encontrado: {fn}");
        using var stream = asm.GetManifestResourceStream(resName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    private static Color Hex(string hex) => Color.FromHex(hex);

    /// <summary>Armazón oficial FLIT (idéntico a TabularReportPdfGenerator.ConfigurePage + FlitLetterhead).</summary>
    private static void ConfigureFlitPage(
        PageDescriptor page,
        bool landscape,
        string kicker,
        string title,
        string subtitle,
        string docLabel)
    {
        page.Size(landscape ? PageSizes.Letter.Landscape() : PageSizes.Letter);
        page.Margin(0);
        page.DefaultTextStyle(t => t.FontSize(8.5f).FontFamily(FontRegular).FontColor(Hex(DarkNavy)));

        page.Header().Column(col =>
        {
            if (landscape)
                col.Item().Height(MarginCm, Unit.Centimetre).AlignTop().AlignCenter().Svg(SvgAsset("membrete-hoja-header.svg")).FitArea();
            else
                col.Item().Height(MarginCm, Unit.Centimetre).AlignTop().Svg(SvgAsset("membrete-hoja-header.svg"));

            col.Item().PaddingHorizontal(MarginCm, Unit.Centimetre).Column(block =>
            {
                block.Item().Text(kicker).FontSize(8.5f).FontColor(Hex(Muted));
                block.Item().Text(title).Bold().FontSize(15).FontColor(Hex(DarkNavy));
                block.Item().Text(subtitle).FontSize(8.5f).FontColor(Hex(Muted));
                block.Item().PaddingTop(4).LineHorizontal(0.75f).LineColor(Hex(Hairline));
            });
        });

        page.Footer().Layers(layers =>
        {
            if (landscape)
                layers.PrimaryLayer().Height(MarginCm, Unit.Centimetre).AlignBottom().AlignCenter().Svg(SvgAsset("membrete-hoja-footer.svg")).FitArea();
            else
                layers.PrimaryLayer().Height(MarginCm, Unit.Centimetre).AlignBottom().Svg(SvgAsset("membrete-hoja-footer.svg"));

            layers.Layer().AlignBottom().PaddingBottom(FooterTextFromBottom)
                .PaddingHorizontal(MarginCm, Unit.Centimetre).Row(row =>
                {
                    row.RelativeItem().AlignLeft().Text(Aviso).FontSize(6.5f).FontColor(Hex(Muted));
                    row.ConstantItem(220).AlignRight().Text(txt =>
                    {
                        txt.DefaultTextStyle(t => t.FontSize(7.5f).FontColor(Hex(Muted)));
                        txt.Span("Generado por FLIT · ");
                        txt.Span(docLabel).FontFamily(FontMedium).FontColor(Hex(PrimaryBlue));
                        txt.Span(" · Pág. ");
                        txt.CurrentPageNumber();
                        txt.Span("/");
                        txt.TotalPages();
                    });
                });
        });
    }

    /// <summary>Celda redondeada vectorial de marca FLIT (espejo exacto de FlitRoundedCells).</summary>
    private static void RoundedCell(IContainer container, string fill, bool tl, bool tr, bool br, bool bl, int vbHeight, Action<IContainer> content)
    {
        const int rMax = 7;
        var r = Math.Min(rMax, vbHeight / 2);
        int rtl = tl ? r : 0, rtr = tr ? r : 0, rbr = br ? r : 0, rbl = bl ? r : 0;
        var d = $"M {rtl} 0 H {100 - rtr} "
            + (tr ? $"Q 100 0 100 {rtr} " : "L 100 0 ")
            + $"V {vbHeight - rbr} "
            + (br ? $"Q 100 {vbHeight} {100 - rbr} {vbHeight} " : $"L 100 {vbHeight} ")
            + $"H {rbl} "
            + (bl ? $"Q 0 {vbHeight} 0 {vbHeight - rbl} " : $"L 0 {vbHeight} ")
            + $"V {rtl} "
            + (tl ? $"Q 0 0 {rtl} 0 " : "L 0 0 ")
            + "Z";
        var svg = $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"{vbHeight}\" viewBox=\"0 0 100 {vbHeight}\"><path d=\"{d}\" fill=\"{fill}\"/></svg>";
        container.Layers(layers =>
        {
            layers.PrimaryLayer().Svg(svg);
            content(layers.Layer());
        });
    }

    private static void TarjetaParRedondeada(IContainer container, string etiqueta, string valor) =>
        container.Column(col =>
        {
            RoundedCell(col.Item(), PrimaryBlue, true, true, false, false, 11, c =>
                c.AlignMiddle().PaddingHorizontal(8).Text(etiqueta).Bold().FontSize(7.5f).FontColor(Colors.White));
            RoundedCell(col.Item(), ValueBg, false, false, true, true, 14, c =>
                c.AlignMiddle().PaddingHorizontal(8).Text(string.IsNullOrWhiteSpace(valor) ? "-" : valor).FontFamily(FontMedium).FontSize(8.5f).FontColor(Hex(DarkNavy)));
        });

    private static void Th(TableDescriptor table, string label, bool alignRight = false)
    {
        var cell = table.Cell().Background(Hex(PrimaryBlue)).Border(0.5f).BorderColor(Hex(PrimaryBlue)).PaddingVertical(4).PaddingHorizontal(5);
        if (alignRight) cell = cell.AlignRight();
        cell.Text(label).FontSize(7.5f).Bold().FontColor(Colors.White);
    }

    private static void Td(TableDescriptor table, string? value, bool bold = false, bool alignRight = false, string? colorHex = null)
    {
        var cell = table.Cell().Background(Hex("#FFFFFF")).BorderBottom(0.5f).BorderColor(Hex(Hairline)).PaddingVertical(4).PaddingHorizontal(5);
        if (alignRight) cell = cell.AlignRight();
        var span = cell.Text(string.IsNullOrWhiteSpace(value) ? "-" : value).FontSize(8f).FontColor(Hex(colorHex ?? DarkNavy));
        if (bold) span.Bold();
    }

    // ── 1. CONSTANCIA CONSOLIDADA DE FLOTA (Carta Horizontal con Membrete Oficial FLIT) ──────────────────────────────────
    public static byte[] Flota(string empresa, DateTime corte, ResumenConstancia r, int total, IReadOnlyList<LineaConstancia> filas, bool conPilares)
    {
        Preparar();
        return Document.Create(doc => doc.Page(p =>
        {
            ConfigureFlitPage(
                p,
                landscape: true,
                kicker: "FLIT FLOTAS · ESTADO DOCUMENTAL Y OBLIGACIONES",
                title: "Constancia Consolidada de Flota",
                subtitle: $"{empresa} · Corte: {corte:yyyy-MM-dd HH:mm} (hora de Colombia)",
                docLabel: "CONSTANCIA FLOTA");

            p.Content().PaddingHorizontal(MarginCm, Unit.Centimetre).PaddingVertical(8).Column(c =>
            {
                c.Spacing(10);
                c.Item().Row(row =>
                {
                    row.Spacing(8);
                    row.RelativeItem().Element(b => TarjetaParRedondeada(b, "VEHÍCULOS EVALUADOS", r.Vehiculos.ToString("N0", CultureInfo.InvariantCulture)));
                    row.RelativeItem().Element(b => TarjetaParRedondeada(b, "CON VENCIDOS", r.Vencidos.ToString("N0", CultureInfo.InvariantCulture)));
                    row.RelativeItem().Element(b => TarjetaParRedondeada(b, "POR VENCER (≤ 30D)", r.PorVencer.ToString("N0", CultureInfo.InvariantCulture)));
                    row.RelativeItem().Element(b => TarjetaParRedondeada(b, "SIN FECHAS", r.SinFechas.ToString("N0", CultureInfo.InvariantCulture)));
                });

                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(66);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(2);
                        if (conPilares)
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        }
                    });
                    t.Header(_ =>
                    {
                        Th(t, "PLACA");
                        Th(t, "SOAT");
                        Th(t, "TÉCNICO-MECÁNICA");
                        if (conPilares)
                        {
                            Th(t, "COMPARENDOS");
                            Th(t, "IMPUESTO VEHICULAR");
                        }
                    });
                    foreach (var f in filas)
                    {
                        Td(t, f.Placa, bold: true);
                        Td(t, $"{f.SoatEstado}{(f.SoatVence.Length > 0 ? " · " + f.SoatVence : string.Empty)}");
                        Td(t, $"{f.RtmEstado}{(f.RtmVence.Length > 0 ? " · " + f.RtmVence : string.Empty)}");
                        if (conPilares)
                        {
                            Td(t, f.Comparendos);
                            Td(t, f.Impuesto);
                        }
                    }
                });
                if (total > filas.Count)
                    c.Item().Text($"Mostrando las primeras {filas.Count:N0} de {total:N0} placas; filtra la vista para un corte más acotado.").Italic().FontSize(7.5f).FontColor(Hex(Muted));
            });
        })).GeneratePdf();
    }

    // ── 2. CONSTANCIA INDIVIDUAL DE PLACA (Carta Vertical con Logo FLIT 2.0 + Celdas Redondeadas) ───────────────────────
    public static byte[] Placa(string empresa, DateTime corte, LineaConstancia l, int? diasSoat, int? diasRtm, string fuente, string? verificado, PilaresDePlaca? pilares)
    {
        Preparar();
        return Document.Create(doc => doc.Page(p =>
        {
            ConfigureFlitPage(
                p,
                landscape: false,
                kicker: "FLIT FLOTAS · CERTIFICADO INFORMATIVO VEHICULAR",
                title: $"Constancia de Estado · Placa {l.Placa}",
                subtitle: $"{empresa} · Corte: {corte:yyyy-MM-dd HH:mm} (hora de Colombia)",
                docLabel: $"CONSTANCIA {l.Placa}");

            p.Content().PaddingHorizontal(MarginCm, Unit.Centimetre).PaddingVertical(10).Column(c =>
            {
                c.Spacing(10);
                c.Item().AlignCenter().Width(155).Svg(SvgAsset("portada-logo.svg"));
                c.Item().AlignCenter().Width(280).Svg(SvgAsset("portada-divider.svg"));

                c.Item().Row(row =>
                {
                    row.Spacing(10);
                    row.RelativeItem().Element(b => TarjetaParRedondeada(
                        b,
                        "SEGURO OBLIGATORIO (SOAT)",
                        $"{l.SoatEstado}{(l.SoatVence.Length > 0 ? " · vence " + l.SoatVence : string.Empty)}{(diasSoat is { } d1 ? $" ({Dias(d1)})" : string.Empty)}"));
                    row.RelativeItem().Element(b => TarjetaParRedondeada(
                        b,
                        "REVISIÓN TÉCNICO-MECÁNICA (RTM)",
                        $"{l.RtmEstado}{(l.RtmVence.Length > 0 ? " · vence " + l.RtmVence : string.Empty)}{(diasRtm is { } d2 ? $" ({Dias(d2)})" : string.Empty)}"));
                });

                c.Item().Element(b => TarjetaParRedondeada(b, "FUENTE Y TRAZABILIDAD DE CONSULTA", $"{fuente}{(verificado is null ? string.Empty : " · " + verificado)}"));

                if (l.Comparendos is not null)
                {
                    var cp = pilares?.Comparendos;
                    var ip = pilares?.Impuesto;
                    c.Item().Row(row =>
                    {
                        row.Spacing(10);
                        row.RelativeItem().Element(b => TarjetaParRedondeada(
                            b,
                            "COMPARENDOS / MULTAS",
                            cp is { Estado: EstadoPilar.Ok } ? (cp.Pendientes == 0 ? "Sin pendientes ($0)" : $"{cp.Pendientes} pendientes · ${Math.Round(cp.Valor):N0} COP · {cp.Coactivo} coactivo") : (l.Comparendos ?? "-")));
                        row.RelativeItem().Element(b => TarjetaParRedondeada(
                            b,
                            "IMPUESTO VEHICULAR",
                            ip is { Estado: EstadoPilar.Ok } ? $"{ip.Situacion}{(ip.ConDeuda && ip.Total is { } tot ? $" · ${Math.Round(tot):N0} COP" : string.Empty)}" : (l.Impuesto ?? "-")));
                    });
                }
            });
        })).GeneratePdf();
    }

    private static string Dias(int d) => d < 0 ? $"vencido hace {-d} días" : d == 0 ? "vence hoy" : $"faltan {d} días";

    // ── 3. REPORTE ANUAL PESV (Carta Vertical con Membrete Oficial FLIT) ────────────────────────────────────────────────
    public sealed record PasoReportePesv(int Numero, string Fase, string Nombre, string Estado, string? Evidencia, string? Responsable);

    public static byte[] ReportePesv(
        string empresa, int anio, DateTime corte, string nivel, string? cargoLider, int vehiculos, int conductores,
        int cumplidos, int aplicables, int metasAlcanzadas, int totalMetas, int actividadesEjecutadas, int totalActividades,
        int hallazgosCerrados, int totalHallazgos, IReadOnlyList<PasoReportePesv> pasos)
    {
        Preparar();
        return Document.Create(doc => doc.Page(p =>
        {
            ConfigureFlitPage(
                p,
                landscape: false,
                kicker: "FLIT FLOTAS · PLAN ESTRATÉGICO DE SEGURIDAD VIAL (RES. 40595 DE 2022)",
                title: $"Reporte Ejecutivo PESV {anio}",
                subtitle: $"{empresa} · Nivel {nivel}{(string.IsNullOrWhiteSpace(cargoLider) ? string.Empty : $" · Líder: {cargoLider}")} · Corte: {corte:yyyy-MM-dd HH:mm}",
                docLabel: $"PESV {anio}");

            p.Content().PaddingHorizontal(MarginCm, Unit.Centimetre).PaddingVertical(8).Column(c =>
            {
                c.Spacing(10);
                c.Item().Row(row =>
                {
                    row.Spacing(8);
                    row.RelativeItem().Element(b => TarjetaParRedondeada(b, "FLOTA / CONDUCTORES", $"{vehiculos:N0} veh. · {conductores:N0} cond."));
                    row.RelativeItem().Element(b => TarjetaParRedondeada(b, "24 PASOS PHVA", $"{cumplidos} / {aplicables} cumplidos"));
                    row.RelativeItem().Element(b => TarjetaParRedondeada(b, "PLAN ANUAL Y METAS", $"Plan {actividadesEjecutadas}/{totalActividades} · Metas {metasAlcanzadas}/{totalMetas}"));
                    row.RelativeItem().Element(b => TarjetaParRedondeada(b, "HALLAZGOS", $"{hallazgosCerrados}/{totalHallazgos} cerrados"));
                });

                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(28);
                        cols.ConstantColumn(58);
                        cols.RelativeColumn(2.2f);
                        cols.ConstantColumn(68);
                        cols.RelativeColumn(2.4f);
                    });
                    t.Header(_ =>
                    {
                        Th(t, "N.º");
                        Th(t, "FASE");
                        Th(t, "PASO NORMATIVO");
                        Th(t, "ESTADO");
                        Th(t, "EVIDENCIA / RESPONSABLE");
                    });
                    foreach (var s in pasos)
                    {
                        Td(t, s.Numero.ToString(CultureInfo.InvariantCulture), bold: true);
                        Td(t, s.Fase);
                        Td(t, s.Nombre);
                        Td(t, s.Estado, bold: true, colorHex: s.Estado == "cumplido" ? SuccessInk : s.Estado == "pendiente" ? WarningInk : DarkNavy);
                        var ev = string.IsNullOrWhiteSpace(s.Evidencia) ? "Sin evidencia registrada" : s.Evidencia;
                        if (!string.IsNullOrWhiteSpace(s.Responsable)) ev += $" ({s.Responsable})";
                        Td(t, ev);
                    }
                });
            });
        })).GeneratePdf();
    }

    // ── 4. FICHA EJECUTIVA INTEGRAL 360° (Carta Vertical con Membrete, Logo FLIT 2.0 y Secciones Redondeadas) ───────────
    public static byte[] FichaEjecutiva360(
        string empresa, DateTime corte, string placa, string vehiculo, string vin, string estadoInventario, string origenDatos,
        string soat, string rtm, string nivelRiesgo, IReadOnlyList<string> motivosRiesgo, decimal costo12m, int siniestros12m,
        int mantenimientos12m, int? kilometraje, int? kmMes, string? comparendos, string? impuesto) =>
        FichaEjecutiva360Completa(new DatosFichaEjecutiva360(
            empresa, corte, placa, vehiculo, vin, true, estadoInventario, origenDatos, soat, rtm, nivelRiesgo, motivosRiesgo,
            costo12m, siniestros12m, mantenimientos12m, kilometraje, kmMes, comparendos, impuesto, null, null, [], [], [], [], []));

    public sealed record DatosFichaEjecutiva360(
        string Empresa,
        DateTime Corte,
        string Placa,
        string Vehiculo,
        string Vin,
        bool EsActivoPropio,
        string EstadoInventario,
        string OrigenDatos,
        string Soat,
        string Rtm,
        string NivelRiesgo,
        IReadOnlyList<string> MotivosRiesgo,
        decimal Costo12m,
        int Siniestros12m,
        int Mantenimientos12m,
        int? Kilometraje,
        int? KmMes,
        string? ComparendosResumen,
        string? ImpuestoResumen,
        DatosTecnicosRunt? Tecnicos,
        InspeccionRequest? Inspeccion,
        IReadOnlyList<PeriodoImpuestoDePlaca> PeriodosImpuesto,
        IReadOnlyList<ComparendoDeFlota> Multas,
        IReadOnlyList<ResenaRequest> Resenas,
        IReadOnlyList<DatoManualRequest> DatosManuales,
        IReadOnlyList<(string Etiqueta, string? Descripcion, byte[]? Bytes)> Fotos);

    public static byte[] FichaEjecutiva360Completa(DatosFichaEjecutiva360 d)
    {
        Preparar();
        return Document.Create(doc => doc.Page(p =>
        {
            ConfigureFlitPage(
                p,
                landscape: false,
                kicker: "FLIT FLOTAS · DOCUMENTO EJECUTIVO DE PRESENTACIÓN VEHICULAR",
                title: $"Ficha Integral 360° · Placa {d.Placa}",
                subtitle: $"{d.Empresa} · {(d.EsActivoPropio ? "Activo propio validado" : "Vehículo administrado en flota")} · Corte: {d.Corte:yyyy-MM-dd HH:mm}",
                docLabel: $"FICHA 360° {d.Placa}");

            p.Content().PaddingHorizontal(MarginCm, Unit.Centimetre).PaddingVertical(8).Column(c =>
            {
                c.Spacing(9);

                // Encabezado de marca con logo FLIT Versión 2.0 + síntesis ejecutiva
                c.Item().Background(Hex(ValueBg)).Border(0.75f).BorderColor(Hex(Hairline)).Padding(8).Row(row =>
                {
                    row.ConstantItem(120).AlignMiddle().Svg(SvgAsset("portada-logo.svg"));
                    row.RelativeItem().PaddingLeft(12).Column(col =>
                    {
                        col.Item().Text($"{d.Placa} · {d.Vehiculo}").Bold().FontSize(12).FontColor(Hex(PrimaryBlue));
                        col.Item().Text($"VIN / Chasis: {d.Vin} · Estado inventario: {d.EstadoInventario}").FontSize(8).FontColor(Hex(DarkNavy));
                        col.Item().Text($"Origen documental: {d.OrigenDatos} · Nivel de riesgo: {d.NivelRiesgo.ToUpperInvariant()}").FontSize(7.5f).FontColor(Hex(Muted));
                    });
                });

                // Sección 1: Ficha Técnica RUNT en tarjetas redondeadas FLIT
                TituloSeccion(c, "1. Identificación, Propiedad y Ficha Técnica RUNT");
                var tec = d.Tecnicos;
                c.Item().Row(r =>
                {
                    r.Spacing(6);
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "MODELO / CLASE", $"{tec?.Modelo ?? "-"} · {tec?.ClaseVehiculo ?? "-"}"));
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "SERVICIO / COMBUSTIBLE", $"{tec?.TipoServicio ?? "-"} · {tec?.Combustible ?? "-"}"));
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "CILINDRAJE / COLOR", $"{tec?.Cilindraje ?? "-"} · {tec?.Color ?? "-"}"));
                });
                c.Item().Row(r =>
                {
                    r.Spacing(6);
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "ORGANISMO DE TRÁNSITO", tec?.OrganismoTransito ?? "-"));
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "FECHA DE MATRÍCULA", tec?.FechaMatricula?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-"));
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "PRENDAS / GRAVÁMENES / BLINDAJE", $"Prendas: {tec?.Prendas ?? "No"} · Grav: {tec?.TieneGravamenes ?? "No"} · Blindaje: {tec?.Blindado ?? "No"}"));
                });

                // Sección 2: Inspección Técnica (Estado General, Frenos y Neumáticos)
                TituloSeccion(c, "2. Estado Técnico, Frenos y Neumáticos");
                if (d.Inspeccion is null)
                {
                    c.Item().Text("Sin inspección técnica manual registrada a la fecha de corte.").FontSize(8).FontColor(Hex(Muted));
                }
                else
                {
                    c.Item().Row(r =>
                    {
                        r.Spacing(6);
                        r.RelativeItem().Element(b => TarjetaParRedondeada(b, "ESTADO TÉCNICO GENERAL", d.Inspeccion.EstadoGeneral.ToUpperInvariant()));
                        r.RelativeItem().Element(b => TarjetaParRedondeada(b, "FRENOS", $"{d.Inspeccion.Frenos}{(string.IsNullOrWhiteSpace(d.Inspeccion.FrenosNota) ? string.Empty : $" · {d.Inspeccion.FrenosNota}")}"));
                        r.RelativeItem().Element(b => TarjetaParRedondeada(b, "NEUMÁTICOS", $"{d.Inspeccion.Neumaticos}{(string.IsNullOrWhiteSpace(d.Inspeccion.NeumaticosNota) ? string.Empty : $" · {d.Inspeccion.NeumaticosNota}")}"));
                    });
                    if (!string.IsNullOrWhiteSpace(d.Inspeccion.Observaciones))
                        c.Item().Text($"Observaciones técnicas: {d.Inspeccion.Observaciones}").FontSize(8).FontColor(Hex(DarkNavy));
                }

                // Sección 3: Cumplimiento Documental, Impuestos y Multas
                TituloSeccion(c, "3. Documentos Obligatorios, Impuestos por Período y Multas");
                c.Item().Row(r =>
                {
                    r.Spacing(6);
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "SEGURO OBLIGATORIO (SOAT)", d.Soat));
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "TÉCNICO-MECÁNICA (RTM)", d.Rtm));
                });
                c.Item().Row(r =>
                {
                    r.Spacing(6);
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "SITUACIÓN TRIBUTARIA", d.ImpuestoResumen ?? "No disponible"));
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "CARTERA DE MULTAS", d.ComparendosResumen ?? "No disponible"));
                });

                if (d.PeriodosImpuesto.Count > 0)
                {
                    c.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cols => { cols.ConstantColumn(64); cols.RelativeColumn(); cols.RelativeColumn(); cols.ConstantColumn(95); });
                        t.Header(_ => { Th(t, "VIGENCIA"); Th(t, "ESTADO TRIBUTARIO"); Th(t, "PROCESO FISCAL"); Th(t, "VALOR", alignRight: true); });
                        foreach (var per in d.PeriodosImpuesto.Take(8))
                        {
                            Td(t, per.Vigencia.ToString(CultureInfo.InvariantCulture), bold: true);
                            Td(t, per.Estado, bold: true, colorHex: per.Estado is "PAGADA" or "SIN_OBLIGACION" ? SuccessInk : per.ConProcesoFiscal ? DangerInk : WarningInk);
                            Td(t, per.ConProcesoFiscal ? "Cobro coactivo" : "Sin proceso");
                            Td(t, per.Valor is > 0 ? $"${Math.Round(per.Valor.Value):N0}" : "$0", alignRight: true);
                        }
                    });
                }

                if (d.Multas.Count > 0)
                {
                    c.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cols => { cols.ConstantColumn(88); cols.ConstantColumn(64); cols.RelativeColumn(); cols.ConstantColumn(78); cols.ConstantColumn(78); });
                        t.Header(_ => { Th(t, "COMPARENDO"); Th(t, "FECHA"); Th(t, "SECRETARÍA / INFRACCIÓN"); Th(t, "MODALIDAD"); Th(t, "VALOR", alignRight: true); });
                        foreach (var m in d.Multas.Take(8))
                        {
                            Td(t, m.Numero, bold: true);
                            Td(t, m.Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                            Td(t, $"{m.OrganismoTransito ?? "-"} · {m.CodigoInfraccion ?? "-"}");
                            Td(t, m.SaldoCero ? "Saldo $0" : m.ModalidadCobro, colorHex: m.EnCobroCoactivo ? DangerInk : m.SaldoCero ? SuccessInk : DarkNavy);
                            Td(t, $"${Math.Round(m.Valor):N0}", alignRight: true, bold: true);
                        }
                    });
                }

                // Sección 4: Riesgos, Siniestralidad, Mantenimiento y Uso
                TituloSeccion(c, "4. Riesgos, Hoja de Vida, Siniestralidad y Mantenimiento (12 meses)");
                c.Item().Row(r =>
                {
                    r.Spacing(6);
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "COSTO CONOCIDO 12M", $"${Math.Round(d.Costo12m):N0} COP"));
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "SINIESTROS / MANTENIMIENTOS", $"{d.Siniestros12m} siniestros · {d.Mantenimientos12m} mant."));
                    r.RelativeItem().Element(b => TarjetaParRedondeada(b, "ODÓMETRO Y USO", $"{(d.Kilometraje is not null ? $"{d.Kilometraje:N0} km" : "Sin lectura")}{(d.KmMes is not null ? $" · {d.KmMes:N0} km/mes" : string.Empty)}"));
                });
                if (d.MotivosRiesgo.Count > 0)
                    c.Item().Text("Alertas activas en el vehículo: " + string.Join(" · ", d.MotivosRiesgo)).FontSize(8).FontColor(Hex(DangerInk));

                // Sección 5: Fotografías, Concesionarios/Reseñas y Datos Manuales con Justificación
                if (d.Fotos.Count > 0)
                {
                    TituloSeccion(c, $"5. Registro Fotográfico del Vehículo ({d.Fotos.Count})");
                    var conImagen = d.Fotos.Where(f => f.Bytes is { Length: > 0 }).Take(2).ToList();
                    if (conImagen.Count > 0)
                    {
                        c.Item().Row(r =>
                        {
                            r.Spacing(8);
                            foreach (var f in conImagen)
                            {
                                r.RelativeItem().Background(Hex(ValueBg)).Border(0.5f).BorderColor(Hex(Hairline)).Padding(5).Column(col =>
                                {
                                    col.Item().MaxHeight(105).AlignCenter().Image(f.Bytes!);
                                    col.Item().PaddingTop(3).Text($"{f.Etiqueta.ToUpperInvariant()}{(string.IsNullOrWhiteSpace(f.Descripcion) ? string.Empty : $" · {f.Descripcion}")}")
                                        .FontSize(7.5f).Bold().FontColor(Hex(PrimaryBlue));
                                });
                            }
                        });
                    }
                    else
                    {
                        c.Item().Text("Vistas registradas: " + string.Join(", ", d.Fotos.Select(f => $"{f.Etiqueta}{(string.IsNullOrWhiteSpace(f.Descripcion) ? string.Empty : $" ({f.Descripcion})")}")));
                    }
                }

                if (d.Resenas.Count > 0)
                {
                    TituloSeccion(c, "Concesionarios, Reseñas y Observaciones");
                    foreach (var r in d.Resenas.Take(5))
                        c.Item().Text($"• {(string.IsNullOrWhiteSpace(r.Concesionario) ? string.Empty : $"[{r.Concesionario}] ")}{r.Titulo}: {r.Observacion}").FontSize(8);
                }

                if (d.DatosManuales.Count > 0)
                {
                    TituloSeccion(c, "Información Manual Incorporada (Diferenciación Automático vs. Manual)");
                    c.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cols => { cols.ConstantColumn(62); cols.ConstantColumn(110); cols.ConstantColumn(110); cols.RelativeColumn(); });
                        t.Header(_ => { Th(t, "ORIGEN"); Th(t, "CAMPO"); Th(t, "VALOR"); Th(t, "JUSTIFICACIÓN AUDITADA"); });
                        foreach (var dm in d.DatosManuales)
                        {
                            Td(t, "MANUAL", bold: true, colorHex: WarningInk);
                            Td(t, dm.Campo, bold: true);
                            Td(t, dm.Valor);
                            Td(t, dm.Justificacion);
                        }
                    });
                }
            });
        })).GeneratePdf();
    }

    private static void TituloSeccion(ColumnDescriptor c, string texto) =>
        c.Item().PaddingTop(3).Row(r =>
        {
            r.ConstantItem(3).Height(12).Background(Hex(PrimaryBlue));
            r.RelativeItem().PaddingLeft(6).Text(texto).Bold().FontSize(10).FontColor(Hex(DarkNavy));
        });
}

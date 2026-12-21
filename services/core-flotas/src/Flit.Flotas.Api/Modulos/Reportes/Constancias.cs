using Flit.Flotas.Api.Modulos.Pilares;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Flotas.Api.Modulos.Reportes;

public sealed record ResumenConstancia(int Vehiculos, int Vencidos, int PorVencer, int SinFechas);

/// <summary>Una fila de la constancia: lo que Flotas sabe de la placa a la fecha de corte. Comparendos e impuesto son null si los pilares están apagados.</summary>
public sealed record LineaConstancia(string Placa, string SoatVence, string SoatEstado, string RtmVence, string RtmEstado, string? Comparendos, string? Impuesto);

/// <summary>Constancias en PDF (Fase 2). Solo informan; cada dato lleva su fecha de corte y de dónde sale.</summary>
internal static class Constancias
{
    private const string Aviso =
        "Constancia informativa generada por FLIT Flotas con la información disponible a la fecha de corte. Los vencimientos los aporta la empresa o se " +
        "verifican en el RUNT; comparendos e impuesto vehicular los informan los productos Comparendos e Impuestos de FLIT. No reemplaza los certificados oficiales.";

    private static readonly Lock _cerrojo = new();
    private static bool _listo;

    /// <summary>Licencia Community y fuentes incrustadas, una sola vez.</summary>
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

    private const string Fuente = "Poppins";

    public static byte[] Flota(string empresa, DateTime corte, ResumenConstancia r, int total, IReadOnlyList<LineaConstancia> filas, bool conPilares)
    {
        Preparar();
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape());
            p.Margin(28);
            p.DefaultTextStyle(t => t.FontFamily(Fuente).FontSize(8));
            p.Header().Column(c =>
            {
                c.Item().Text("Constancia de flota").FontSize(18).Bold().FontColor("#0b3d6e");
                c.Item().Text($"{empresa} · Corte: {corte:yyyy-MM-dd HH:mm} (hora de Colombia)").FontColor(Colors.Grey.Darken1);
            });
            p.Content().PaddingVertical(8).Column(c =>
            {
                c.Spacing(8);
                c.Item().Text($"Vehículos: {r.Vehiculos:N0} · Con documentos vencidos: {r.Vencidos:N0} · Por vencer: {r.PorVencer:N0} · Sin fechas: {r.SinFechas:N0}").Bold();
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(60);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(2);
                        if (conPilares)
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        }
                    });
                    t.Header(h =>
                    {
                        h.Cell().Element(Cab).Text("Placa");
                        h.Cell().Element(Cab).Text("SOAT");
                        h.Cell().Element(Cab).Text("Revisión técnico-mecánica");
                        if (conPilares)
                        {
                            h.Cell().Element(Cab).Text("Comparendos");
                            h.Cell().Element(Cab).Text("Impuesto vehicular");
                        }
                    });
                    foreach (var f in filas)
                    {
                        t.Cell().Element(Celda).Text(f.Placa).Bold();
                        t.Cell().Element(Celda).Text($"{f.SoatEstado}{(f.SoatVence.Length > 0 ? " · " + f.SoatVence : string.Empty)}");
                        t.Cell().Element(Celda).Text($"{f.RtmEstado}{(f.RtmVence.Length > 0 ? " · " + f.RtmVence : string.Empty)}");
                        if (conPilares)
                        {
                            t.Cell().Element(Celda).Text(f.Comparendos ?? string.Empty);
                            t.Cell().Element(Celda).Text(f.Impuesto ?? string.Empty);
                        }
                    }
                });
                if (total > filas.Count)
                    c.Item().Text($"Se muestran las primeras {filas.Count:N0} de {total:N0} placas; filtra la vista para una constancia más acotada.").Italic();
            });
            p.Footer().Column(c =>
            {
                c.Item().Text(Aviso).FontSize(7).FontColor(Colors.Grey.Darken1);
                c.Item().AlignRight().Text(x => { x.Span("Página "); x.CurrentPageNumber(); x.Span(" de "); x.TotalPages(); });
            });
        })).GeneratePdf();
    }

    public static byte[] Placa(string empresa, DateTime corte, LineaConstancia l, int? diasSoat, int? diasRtm, string fuente, string? verificado, PilaresDePlaca? pilares)
    {
        Preparar();
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4);
            p.Margin(36);
            p.DefaultTextStyle(t => t.FontFamily(Fuente).FontSize(10));
            p.Header().Column(c =>
            {
                c.Item().Text($"Constancia de la placa {l.Placa}").FontSize(20).Bold().FontColor("#0b3d6e");
                c.Item().Text($"{empresa} · Corte: {corte:yyyy-MM-dd HH:mm} (hora de Colombia)").FontColor(Colors.Grey.Darken1);
            });
            p.Content().PaddingVertical(14).Column(c =>
            {
                c.Spacing(10);
                c.Item().Element(b => Bloque(b, "SOAT", $"{l.SoatEstado}{(l.SoatVence.Length > 0 ? " · vence " + l.SoatVence : string.Empty)}{(diasSoat is { } d1 ? $" ({Dias(d1)})" : string.Empty)}"));
                c.Item().Element(b => Bloque(b, "Revisión técnico-mecánica", $"{l.RtmEstado}{(l.RtmVence.Length > 0 ? " · vence " + l.RtmVence : string.Empty)}{(diasRtm is { } d2 ? $" ({Dias(d2)})" : string.Empty)}"));
                c.Item().Element(b => Bloque(b, "Fuente de las fechas", $"{fuente}{(verificado is null ? string.Empty : " · " + verificado)}"));
                if (l.Comparendos is not null)
                {
                    var cp = pilares?.Comparendos;
                    c.Item().Element(b => Bloque(b, "Comparendos", cp is { Estado: EstadoPilar.Ok } ? (cp.Pendientes == 0 ? "Sin pendientes" : $"{cp.Pendientes} pendientes por {cp.Valor:C0} COP · {cp.Coactivo} en cobro coactivo") : l.Comparendos));
                    var ip = pilares?.Impuesto;
                    c.Item().Element(b => Bloque(b, "Impuesto vehicular", ip is { Estado: EstadoPilar.Ok } ? $"{ip.Situacion}{(ip.ConDeuda && ip.Total is { } t ? $" · {t:C0} COP por pagar" : string.Empty)}" : l.Impuesto ?? string.Empty));
                }
            });
            p.Footer().Text(Aviso).FontSize(7).FontColor(Colors.Grey.Darken1);
        })).GeneratePdf();
    }

    private static string Dias(int d) => d < 0 ? $"vencido hace {-d} días" : d == 0 ? "vence hoy" : $"faltan {d} días";

    public sealed record PasoReportePesv(int Numero, string Fase, string Nombre, string Estado, string? Evidencia, string? Responsable);

    public static byte[] ReportePesv(
        string empresa, int anio, DateTime corte, string nivel, string? cargoLider, int vehiculos, int conductores,
        int cumplidos, int aplicables, int metasAlcanzadas, int totalMetas, int actividadesEjecutadas, int totalActividades,
        int hallazgosCerrados, int totalHallazgos, IReadOnlyList<PasoReportePesv> pasos)
    {
        Preparar();
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4);
            p.Margin(30);
            p.DefaultTextStyle(t => t.FontFamily(Fuente).FontSize(8.5f));
            p.Header().Column(c =>
            {
                c.Item().Text($"Borrador Reporte Anual PESV {anio}").FontSize(18).Bold().FontColor("#0b3d6e");
                c.Item().Text($"{empresa} · Resolución 40595 de 2022 · Corte: {corte:yyyy-MM-dd HH:mm} (hora de Colombia)").FontColor(Colors.Grey.Darken1);
            });
            p.Content().PaddingVertical(10).Column(c =>
            {
                c.Spacing(10);
                c.Item().Text($"Nivel PESV: {nivel} · Vehículos: {vehiculos:N0} · Conductores: {conductores:N0}{(string.IsNullOrWhiteSpace(cargoLider) ? string.Empty : $" · Líder: {cargoLider}")}").Bold();
                c.Item().Text($"Avance: {cumplidos} de {aplicables} pasos cumplidos · Metas alcanzadas: {metasAlcanzadas}/{totalMetas} · Plan anual ejecutado: {actividadesEjecutadas}/{totalActividades} · Hallazgos cerrados: {hallazgosCerrados}/{totalHallazgos}");
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(28);
                        cols.ConstantColumn(60);
                        cols.RelativeColumn(2.2f);
                        cols.ConstantColumn(66);
                        cols.RelativeColumn(2.5f);
                    });
                    t.Header(h =>
                    {
                        h.Cell().Element(Cab).Text("N.º");
                        h.Cell().Element(Cab).Text("Fase");
                        h.Cell().Element(Cab).Text("Paso");
                        h.Cell().Element(Cab).Text("Estado");
                        h.Cell().Element(Cab).Text("Evidencia / Responsable");
                    });
                    foreach (var s in pasos)
                    {
                        t.Cell().Element(Celda).Text(s.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture)).Bold();
                        t.Cell().Element(Celda).Text(s.Fase);
                        t.Cell().Element(Celda).Text(s.Nombre);
                        t.Cell().Element(Celda).Text(s.Estado);
                        var ev = string.IsNullOrWhiteSpace(s.Evidencia) ? "Sin evidencia registrada" : s.Evidencia;
                        if (!string.IsNullOrWhiteSpace(s.Responsable)) ev += $" ({s.Responsable})";
                        t.Cell().Element(Celda).Text(ev);
                    }
                });
            });
            p.Footer().Column(c =>
            {
                c.Item().Text("Documento borrador generado por FLIT Flotas para soporte de auditoría interna y seguimiento PESV (Resolución 40595 de 2022).").FontSize(7).FontColor(Colors.Grey.Darken1);
                c.Item().AlignRight().Text(x => { x.Span("Página "); x.CurrentPageNumber(); x.Span(" de "); x.TotalPages(); });
            });
        })).GeneratePdf();
    }

    /// <summary>Ficha Ejecutiva 360° de un vehículo en PDF (Oleada 1 — Plan Maestro).</summary>
    public static byte[] FichaEjecutiva360(
        string empresa,
        DateTime corte,
        string placa,
        string vehiculo,
        string vin,
        string estadoInventario,
        string origenDatos,
        string soat,
        string rtm,
        string nivelRiesgo,
        IReadOnlyList<string> motivosRiesgo,
        decimal costo12m,
        int siniestros12m,
        int mantenimientos12m,
        int? kilometraje,
        int? kmMes,
        string? comparendos,
        string? impuesto)
    {
        Preparar();
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4);
            p.Margin(36);
            p.DefaultTextStyle(t => t.FontFamily(Fuente).FontSize(9));
            p.Header().Column(c =>
            {
                c.Item().Text($"Ficha Ejecutiva 360° · {placa}").FontSize(18).Bold().FontColor("#0b3d6e");
                c.Item().Text($"{empresa} · Corte: {corte:yyyy-MM-dd HH:mm} (hora de Colombia)").FontSize(8).FontColor(Colors.Grey.Darken1);
            });
            p.Content().PaddingVertical(12).Column(c =>
            {
                c.Spacing(10);
                Bloque(c.Item(), "Identificación y activo", $"{vehiculo} · VIN: {vin}");
                Bloque(c.Item(), "Propiedad e inventario", $"{estadoInventario} · Origen documental: {origenDatos}");
                Bloque(c.Item(), "Documentos obligatorios", $"SOAT: {soat} · RTM: {rtm}");
                if (!string.IsNullOrWhiteSpace(comparendos) || !string.IsNullOrWhiteSpace(impuesto))
                    Bloque(c.Item(), "Obligaciones externas", $"Comparendos: {comparendos ?? "No disponible"} · Impuesto: {impuesto ?? "No disponible"}");
                Bloque(c.Item(), "Nivel de riesgo actual", $"{nivelRiesgo.ToUpperInvariant()}{(motivosRiesgo.Count > 0 ? " · " + string.Join(" · ", motivosRiesgo) : " · Sin alertas activas")}");
                Bloque(c.Item(), "Hoja de vida y costos (12 meses)", $"Costo conocido: ${Math.Round(costo12m):N0} · Siniestros: {siniestros12m} · Mantenimientos: {mantenimientos12m}");
                Bloque(c.Item(), "Odómetro y uso", $"{(kilometraje is not null ? $"{kilometraje:N0} km" : "Sin lectura")}{(kmMes is not null ? $" · Promedio {kmMes:N0} km/mes" : string.Empty)}");
            });
            p.Footer().Column(c =>
            {
                c.Item().Text(Aviso).FontSize(7).FontColor(Colors.Grey.Darken1);
                c.Item().AlignRight().Text(x => { x.Span("Página "); x.CurrentPageNumber(); x.Span(" de "); x.TotalPages(); });
            });
        })).GeneratePdf();
    }

    private static void Bloque(IContainer c, string titulo, string valor) =>
        c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingBottom(6).Column(col =>
        {
            col.Item().Text(titulo).FontSize(9).FontColor(Colors.Grey.Darken1);
            col.Item().Text(valor).Bold();
        });

    private static IContainer Cab(IContainer c) => c.Background(Colors.Grey.Lighten3).Padding(4).DefaultTextStyle(t => t.Bold());

    private static IContainer Celda(IContainer c) => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4);
}

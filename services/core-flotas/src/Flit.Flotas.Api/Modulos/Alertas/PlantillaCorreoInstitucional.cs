using System.Globalization;
using System.Net;
using System.Text;

namespace Flit.Flotas.Api.Modulos.Alertas;

public sealed record ResumenCorreoInstitucional(
    string Empresa,
    DateOnly Corte,
    int TotalVehiculos,
    int VehiculosAlDia,
    int VehiculosBloqueados,
    decimal TotalPorPagar,
    string UrlBaseMonitores);

public sealed record FilaPendienteCorreo(
    string Frente,
    string Placa,
    string Estado,
    string Detalle,
    int? DiasMora,
    decimal? Valor,
    string? UltimaConsulta);

/// <summary>
/// Plantilla HTML institucional de FLIT Flotas para correos de pendientes y reporte mensual día 7 (Oleada 1 — Entregable 1.5).
/// Incluye cabecera corporativa, KPIs ejecutivos, tabla agrupada por frente y enlaces profundos a /monitores?vista=...
/// </summary>
public static class PlantillaCorreoInstitucional
{
    public static string Renderizar(ResumenCorreoInstitucional r, IReadOnlyList<FilaPendienteCorreo> filas)
    {
        var pct = r.TotalVehiculos > 0 ? (int)Math.Round(r.VehiculosAlDia * 100.0 / r.TotalVehiculos) : 0;
        var baseUrl = r.UrlBaseMonitores.TrimEnd('/');
        var sb = new StringBuilder(4096);
        sb.Append("<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\"/><title>Resumen de Flota — FLIT</title></head>");
        sb.Append("<body style=\"margin:0;padding:24px;background:#f4f6f9;font-family:Poppins,Segoe UI,Arial,sans-serif;color:#111827;\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:720px;margin:0 auto;background:#ffffff;border-radius:16px;overflow:hidden;border:1px solid #e5e7eb;\">");

        // Cabecera
        sb.Append("<tr><td style=\"background:#0b3d6e;padding:24px 28px;color:#ffffff;\">");
        sb.Append("<div style=\"font-size:12px;letter-spacing:0.08em;text-transform:uppercase;opacity:0.85;\">FLIT · Flotas</div>");
        sb.Append($"<h1 style=\"margin:6px 0 4px;font-size:20px;font-weight:700;\">Resumen ejecutivo de pendientes</h1>");
        sb.Append($"<div style=\"font-size:13px;opacity:0.9;\">{Enc(r.Empresa)} · Corte {r.Corte:yyyy-MM-dd}</div>");
        sb.Append("</td></tr>");

        // KPIs
        sb.Append("<tr><td style=\"padding:20px 28px;\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"8\" cellpadding=\"0\"><tr>");
        CeldaKpi(sb, "Cumplimiento al día", $"{pct}%", $"{r.VehiculosAlDia:N0} de {r.TotalVehiculos:N0} vehículos", "#15803d");
        CeldaKpi(sb, "Vehículos bloqueados", r.VehiculosBloqueados.ToString("N0", CultureInfo.InvariantCulture), "Requieren atención prioritaria", r.VehiculosBloqueados > 0 ? "#b91c1c" : "#15803d");
        CeldaKpi(sb, "Total por pagar", Pesos(r.TotalPorPagar), "Multas e impuestos activos", r.TotalPorPagar > 0 ? "#b45309" : "#111827");
        sb.Append("</tr></table>");

        // Tabla de pendientes
        if (filas.Count == 0)
        {
            sb.Append("<div style=\"margin-top:16px;padding:16px;border-radius:12px;background:#ecfdf5;border:1px solid #a7f3d0;color:#065f46;font-size:13px;\">");
            sb.Append("Toda tu flota se encuentra al día a la fecha de corte. No hay obligaciones críticas pendientes.");
            sb.Append("</div>");
        }
        else
        {
            sb.Append("<h2 style=\"margin:20px 0 10px;font-size:15px;color:#0b3d6e;\">Detalle de pendientes por frente</h2>");
            sb.Append("<table width=\"100%\" cellspacing=\"0\" cellpadding=\"8\" style=\"border-collapse:collapse;font-size:12px;\">");
            sb.Append("<thead><tr style=\"background:#f9fafb;border-bottom:2px solid #e5e7eb;text-align:left;color:#4b5563;\">");
            sb.Append("<th>Frente</th><th>Placa</th><th>Estado</th><th>Detalle</th><th style=\"text-align:right;\">Valor</th>");
            sb.Append("</tr></thead><tbody>");
            foreach (var f in filas.Take(100))
            {
                var color = f.DiasMora is > 0 || f.Estado.Contains("vencid", StringComparison.OrdinalIgnoreCase) || f.Estado.Contains("coactivo", StringComparison.OrdinalIgnoreCase)
                    ? "#b91c1c"
                    : "#b45309";
                sb.Append("<tr style=\"border-bottom:1px solid #f3f4f6;\">");
                sb.Append($"<td style=\"font-weight:600;\">{Enc(f.Frente)}</td>");
                sb.Append($"<td style=\"font-family:monospace;font-weight:700;\">{Enc(f.Placa)}</td>");
                sb.Append($"<td style=\"color:{color};font-weight:600;\">{Enc(f.Estado)}</td>");
                sb.Append($"<td>{Enc(f.Detalle)}{(f.DiasMora is > 0 ? $" · {f.DiasMora} d mora" : string.Empty)}</td>");
                sb.Append($"<td style=\"text-align:right;font-variant-numeric:tabular-nums;\">{(f.Valor is > 0 ? Pesos(f.Valor.Value) : "—")}</td>");
                sb.Append("</tr>");
            }

            sb.Append("</tbody></table>");
            if (filas.Count > 100)
                sb.Append($"<p style=\"font-size:11px;color:#6b7280;\">Mostrando los primeros 100 de {filas.Count:N0} registros. Consulta la consola para ver el listado completo.</p>");
        }

        // Accesos directos
        sb.Append("<div style=\"margin-top:22px;\">");
        Boton(sb, "Abrir tablero Gerencial", $"{baseUrl}/monitores");
        Boton(sb, "Seguros (SOAT)", $"{baseUrl}/monitores?vista=soat");
        Boton(sb, "RTM", $"{baseUrl}/monitores?vista=rtm");
        Boton(sb, "Impuestos", $"{baseUrl}/monitores?vista=impuestos");
        Boton(sb, "Multas", $"{baseUrl}/monitores?vista=multas");
        sb.Append("</div>");
        sb.Append("</td></tr>");

        // Pie
        sb.Append("<tr><td style=\"background:#f9fafb;padding:16px 28px;font-size:11px;color:#6b7280;border-top:1px solid #e5e7eb;\">");
        sb.Append("Mensaje informativo generado automáticamente por FLIT Flotas. Los datos reflejan la última verificación registrada en plataforma.");
        sb.Append("</td></tr></table></body></html>");
        return sb.ToString();
    }

    private static void CeldaKpi(StringBuilder sb, string etiqueta, string cifra, string pie, string color)
    {
        sb.Append("<td width=\"33%\" style=\"background:#f9fafb;border:1px solid #e5e7eb;border-radius:12px;padding:12px;vertical-align:top;\">");
        sb.Append($"<div style=\"font-size:11px;color:#6b7280;\">{Enc(etiqueta)}</div>");
        sb.Append($"<div style=\"font-size:20px;font-weight:700;color:{color};margin:4px 0;\">{Enc(cifra)}</div>");
        sb.Append($"<div style=\"font-size:11px;color:#4b5563;\">{Enc(pie)}</div>");
        sb.Append("</td>");
    }

    private static void Boton(StringBuilder sb, string texto, string href) =>
        sb.Append($"<a href=\"{Enc(href)}\" style=\"display:inline-block;margin:0 8px 8px 0;padding:8px 14px;border-radius:8px;background:#0b3d6e;color:#ffffff;text-decoration:none;font-size:12px;font-weight:600;\">{Enc(texto)}</a>");

    private static string Pesos(decimal valor) =>
        string.Concat("$", Math.Round(valor).ToString("N0", CultureInfo.GetCultureInfo("es-CO")));

    private static string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
}

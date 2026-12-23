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
    string UrlBaseMonitores,
    string? AssetsBaseUrl = null);

public sealed record FilaPendienteCorreo(
    string Frente,
    string Placa,
    string Estado,
    string Detalle,
    int? DiasMora,
    decimal? Valor,
    string? UltimaConsulta);

/// <summary>
/// Layout oficial «Correos 2.0» de FLIT aplicado a Flotas (espejo 1-a-1 de FlitEmailLayout en core-api):
/// - Contenedor de 600 px con tabla fantasma MSO para Outlook de escritorio.
/// - Banner superior oficial flit-banner-correo.png y pie con flit-logo-firma.png + soporte@flitsas.com + política de privacidad.
/// - Paleta oficial FLIT: Ink #162744, Accent #557EFF, Turquesa #00DBD5, Muted #59677D, CardBorder #E3E9F5, RowBorder #EEF2F8.
/// </summary>
public static class PlantillaCorreoInstitucional
{
    public const string Ink = "#162744";
    public const string Muted = "#59677D";
    public const string Accent = "#557EFF";
    public const string ButtonFrom = "#00DBD5";
    public const string CardBorder = "#E3E9F5";
    public const string CardRowBorder = "#EEF2F8";
    public const string Danger = "#C10000";
    public const string Warning = "#BD3A00";
    public const string Success = "#4F7121";
    public const string SupportEmail = "soporte@flitsas.com";
    public const string PrivacyPolicyUrl = "https://flitsas.com.co/privacy-policy/";
    private const string FontStack = "'Poppins',Arial,Helvetica,sans-serif";

    public static string ResolverAssetsBaseUrl(string? assetsBaseUrl, string? urlBaseFrontend)
    {
        if (!string.IsNullOrWhiteSpace(assetsBaseUrl))
            return assetsBaseUrl.Trim().TrimEnd('/');
        var baseFe = string.IsNullOrWhiteSpace(urlBaseFrontend) ? "http://localhost:3000" : urlBaseFrontend.Trim().TrimEnd('/');
        return $"{baseFe}/email-assets";
    }

    public static string EnvolverCorreos20(string? assetsBaseUrl, string? urlBaseFrontend, string antetitulo, string titulo, string cuerpoHtml, string documentTitle)
    {
        var assets = ResolverAssetsBaseUrl(assetsBaseUrl, urlBaseFrontend);
        var bannerUrl = $"{assets}/flit-banner-correo.png";
        var logoUrl = $"{assets}/flit-logo-firma.png";

        var sb = new StringBuilder(6144);
        sb.Append("<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\"/>");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"/>");
        sb.Append("<meta name=\"color-scheme\" content=\"light\"/><meta name=\"supported-color-schemes\" content=\"light\"/>");
        sb.Append("<title>").Append(Enc(documentTitle)).Append("</title></head>");
        sb.Append("<body style=\"margin:0;padding:0;background:#ffffff;\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"#ffffff\" style=\"background:#ffffff;\"><tr><td align=\"center\" style=\"padding:0;\">");
        sb.Append("<!--[if mso]><table role=\"presentation\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"><tr><td><![endif]-->");
        sb.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;max-width:600px;margin:0 auto;background:#ffffff;font-family:{FontStack};color:{Ink};\">");

        // Banner oficial Correos 2.0
        sb.Append($"<tr><td style=\"padding:0;\"><img src=\"{EncAttr(bannerUrl)}\" alt=\"FLIT Versión 2.0\" width=\"600\" style=\"display:block;width:100%;max-width:600px;height:auto;border:0;\"/></td></tr>");

        // Título oficial en #557EFF mayúsculas
        sb.Append("<tr><td style=\"padding:28px 24px 12px;text-align:center;\">");
        sb.Append($"<p style=\"margin:0 0 6px;font-size:12px;font-weight:700;letter-spacing:0.08em;text-transform:uppercase;color:{Muted};\">{Enc(antetitulo)}</p>");
        sb.Append($"<h1 style=\"margin:0;font-size:22px;line-height:1.3;font-weight:700;letter-spacing:0.01em;text-transform:uppercase;color:{Accent};\">{Enc(titulo)}</h1>");
        sb.Append("</td></tr>");

        // Cuerpo
        sb.Append($"<tr><td style=\"padding:8px 24px 8px;font-size:14px;line-height:1.6;color:{Ink};\">{cuerpoHtml}</td></tr>");

        // Pie oficial Correos 2.0 con firma FLIT, divisor #557EFF, soporte y política de privacidad
        sb.Append($"<tr><td style=\"padding:20px 24px 8px;text-align:center;\"><img src=\"{EncAttr(logoUrl)}\" alt=\"FLIT\" width=\"120\" style=\"display:inline-block;width:120px;max-width:120px;height:auto;border:0;\"/></td></tr>");
        sb.Append("<tr><td style=\"padding:8px 24px 28px;\">");
        sb.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"><tr><td style=\"border-top:1px solid {Accent};font-size:0;line-height:0;height:1px;\">&nbsp;</td></tr></table>");
        sb.Append($"<p style=\"margin:14px 0 10px;font-size:12px;line-height:1.55;color:{Muted};text-align:center;\">Si tienes alguna pregunta o necesitas ayuda, no dudes en ponerte en contacto con nosotros. Puedes hacerlo a través de <strong style=\"color:{Ink};\">{Enc(SupportEmail)}</strong> o nuestro <strong style=\"color:{Ink};\">chat online</strong>.</p>");
        sb.Append($"<p style=\"margin:0;text-align:center;\"><a href=\"{EncAttr(PrivacyPolicyUrl)}\" target=\"_blank\" style=\"color:{Accent};font-size:12px;font-weight:600;text-decoration:none;\">POLÍTICA DE PRIVACIDAD</a></p>");
        sb.Append("</td></tr></table>");
        sb.Append("<!--[if mso]></td></tr></table><![endif]-->");
        sb.Append("</td></tr></table></body></html>");
        return sb.ToString();
    }

    public static string BotonBulletproof(string texto, string url) =>
        "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" align=\"center\" style=\"margin:8px auto 16px;\"><tr>"
        + $"<td align=\"center\" bgcolor=\"{Accent}\" style=\"border-radius:24px;background-color:{Accent};background-image:linear-gradient(90deg,{ButtonFrom} 0%,{Accent} 100%);mso-padding-alt:14px 28px;\">"
        + $"<a href=\"{EncAttr(url)}\" target=\"_blank\" style=\"display:inline-block;padding:14px 28px;font-family:{FontStack};font-size:14px;line-height:1.2;font-weight:700;color:#ffffff;text-decoration:none;border-radius:24px;\">{Enc(texto)}</a>"
        + "</td></tr></table>";

    public static string Renderizar(ResumenCorreoInstitucional r, IReadOnlyList<FilaPendienteCorreo> filas)
    {
        var pct = r.TotalVehiculos > 0 ? (int)Math.Round(r.VehiculosAlDia * 100.0 / r.TotalVehiculos) : 0;
        var baseUrl = (string.IsNullOrWhiteSpace(r.UrlBaseMonitores) ? "https://flotas.flitsas.com" : r.UrlBaseMonitores).Trim().TrimEnd('/');

        var cuerpo = new StringBuilder(4096);
        cuerpo.Append($"<p style=\"margin:0 0 16px;text-align:center;\">Estimados señores <strong style=\"color:{Accent};\">{Enc(r.Empresa)}</strong>,<br/>presentamos el corte consolidado de obligaciones vehiculares al <strong>{r.Corte:yyyy-MM-dd}</strong>.</p>");

        // Tarjeta oficial de KPIs (estilo FlitEmailLayout.TarjetaDetalle)
        cuerpo.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:4px 0 20px;border:1px solid {CardBorder};border-radius:12px;border-collapse:separate;box-shadow:0 4px 14px rgba(22,39,68,0.10);background:#ffffff;\">");
        cuerpo.Append("<tr><td style=\"padding:14px 16px;\">");
        cuerpo.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"6\" cellpadding=\"0\"><tr>");
        CeldaKpi(cuerpo, "Cumplimiento al día", $"{pct}%", $"{r.VehiculosAlDia:N0} de {r.TotalVehiculos:N0} veh.", Success);
        CeldaKpi(cuerpo, "Vehículos bloqueados", r.VehiculosBloqueados.ToString("N0", CultureInfo.InvariantCulture), "Atención prioritaria", r.VehiculosBloqueados > 0 ? Danger : Success);
        CeldaKpi(cuerpo, "Total por pagar", Pesos(r.TotalPorPagar), "Multas e impuestos", r.TotalPorPagar > 0 ? Warning : Ink);
        cuerpo.Append("</tr></table></td></tr></table>");

        if (filas.Count == 0)
        {
            cuerpo.Append($"<div style=\"margin:16px 0;padding:16px;border-radius:9px;background:#F3F9EB;border:1px solid #8CC63F;color:{Success};font-size:13px;text-align:center;font-weight:600;\">");
            cuerpo.Append("Toda tu flota se encuentra al día a la fecha de corte. No se registran obligaciones críticas pendientes.");
            cuerpo.Append("</div>");
        }
        else
        {
            cuerpo.Append($"<p style=\"margin:16px 0 8px;font-size:14px;font-weight:700;color:{Ink};\">Detalle de pendientes por frente ({filas.Count:N0})</p>");
            cuerpo.Append($"<table width=\"100%\" cellspacing=\"0\" cellpadding=\"7\" style=\"border-collapse:collapse;font-size:12px;border:1px solid {CardBorder};border-radius:9px;\">");
            cuerpo.Append($"<thead><tr style=\"background:{Accent};color:#ffffff;text-align:left;\">");
            cuerpo.Append("<th>Frente</th><th>Placa</th><th>Estado</th><th>Detalle</th><th style=\"text-align:right;\">Valor</th>");
            cuerpo.Append("</tr></thead><tbody>");
            foreach (var f in filas.Take(100))
            {
                var color = f.DiasMora is > 0 || f.Estado.Contains("vencid", StringComparison.OrdinalIgnoreCase) || f.Estado.Contains("coactivo", StringComparison.OrdinalIgnoreCase)
                    ? Danger
                    : Warning;
                cuerpo.Append($"<tr style=\"border-bottom:1px solid {CardRowBorder};\">");
                cuerpo.Append($"<td style=\"font-weight:600;color:{Ink};\">{Enc(f.Frente)}</td>");
                cuerpo.Append($"<td style=\"font-family:monospace;font-weight:700;color:{Ink};\">{Enc(f.Placa)}</td>");
                cuerpo.Append($"<td style=\"color:{color};font-weight:700;\">{Enc(f.Estado)}</td>");
                cuerpo.Append($"<td style=\"color:{Muted};\">{Enc(f.Detalle)}{(f.DiasMora is > 0 ? $" · {f.DiasMora} d mora" : string.Empty)}</td>");
                cuerpo.Append($"<td style=\"text-align:right;font-weight:600;color:{Ink};\">{(f.Valor is > 0 ? Pesos(f.Valor.Value) : "—")}</td>");
                cuerpo.Append("</tr>");
            }

            cuerpo.Append("</tbody></table>");
            if (filas.Count > 100)
                cuerpo.Append($"<p style=\"margin:8px 0 0;font-size:11px;color:{Muted};\">Mostrando los primeros 100 de {filas.Count:N0} registros. Consulta la consola web para el listado completo.</p>");
        }

        cuerpo.Append(BotonBulletproof("ABRIR CONSOLA DE MONITORES FLIT", $"{baseUrl}/monitores"));

        cuerpo.Append($"<p style=\"margin:8px 0 0;text-align:center;font-size:12px;color:{Muted};\">Accesos directos: ");
        cuerpo.Append($"<a href=\"{EncAttr($"{baseUrl}/monitores?vista=soat")}\" style=\"color:{Accent};font-weight:600;\">Seguros</a> · ");
        cuerpo.Append($"<a href=\"{EncAttr($"{baseUrl}/monitores?vista=rtm")}\" style=\"color:{Accent};font-weight:600;\">RTM</a> · ");
        cuerpo.Append($"<a href=\"{EncAttr($"{baseUrl}/monitores?vista=impuestos")}\" style=\"color:{Accent};font-weight:600;\">Impuestos</a> · ");
        cuerpo.Append($"<a href=\"{EncAttr($"{baseUrl}/monitores?vista=multas")}\" style=\"color:{Accent};font-weight:600;\">Multas</a></p>");

        return EnvolverCorreos20(
            r.AssetsBaseUrl,
            baseUrl,
            "FLIT FLOTAS · REPORTE EJECUTIVO",
            "RESUMEN DE OBLIGACIONES Y CUMPLIMIENTO",
            cuerpo.ToString(),
            $"Resumen de Flota — {r.Empresa}");
    }

    private static void CeldaKpi(StringBuilder sb, string etiqueta, string cifra, string pie, string color)
    {
        sb.Append($"<td width=\"33%\" style=\"background:#F4F7FC;border:1px solid {CardBorder};border-radius:9px;padding:10px;vertical-align:top;text-align:center;\">");
        sb.Append($"<div style=\"font-size:11px;color:{Muted};\">{Enc(etiqueta)}</div>");
        sb.Append($"<div style=\"font-size:18px;font-weight:700;color:{color};margin:4px 0;\">{Enc(cifra)}</div>");
        sb.Append($"<div style=\"font-size:11px;color:{Ink};\">{Enc(pie)}</div>");
        sb.Append("</td>");
    }

    internal static string Pesos(decimal valor) =>
        string.Concat("$", Math.Round(valor).ToString("N0", CultureInfo.GetCultureInfo("es-CO")));

    internal static string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

    internal static string EncAttr(string? s) =>
        WebUtility.HtmlEncode(s ?? string.Empty).Replace("\"", "&quot;", StringComparison.Ordinal);
}

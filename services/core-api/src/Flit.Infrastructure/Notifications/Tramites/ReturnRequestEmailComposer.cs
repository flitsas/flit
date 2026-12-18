using System.Net;
using System.Text;
using Flit.Modules.Security.Domain.Auth;

namespace Flit.Infrastructure.Notifications.Tramites;

/// <summary>
/// Datos de <c>tramites.devolucion-solicitada</c> (HU #15122). El destinatario es el buzón de
/// operaciones, no un cliente de una compañía: el correo sale siempre con el diseño FLIT.
/// </summary>
public sealed record ReturnRequestEmailModel(
    string Radicado,
    string Placa,
    string EstadoOrigen,
    string Solicitante,
    string Observaciones,
    string? Enlace = null);

/// <summary>
/// Composer de <c>tramites.devolucion-solicitada</c> sobre <see cref="FlitEmailLayout"/> (Correos 2.0).
/// </summary>
public static class ReturnRequestEmailComposer
{
    public static (string Subject, string Html) Compose(ReturnRequestEmailModel model, string? assetsBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(model);
        var assets = string.IsNullOrWhiteSpace(assetsBaseUrl)
            ? NotificationEmailAssetsOptions.LocalFallbackBaseUrl
            : assetsBaseUrl;
        var subject = $"Solicitud de devolución de estado — Trámite {model.Radicado}";

        var filas = new List<(string Etiqueta, string Valor)>
        {
            ("Radicado", FlitEmailLayout.Enc(model.Radicado)),
            ("Placa", FlitEmailLayout.Enc(string.IsNullOrWhiteSpace(model.Placa) ? "—" : model.Placa.ToUpperInvariant())),
            ("Estado actual", FlitEmailLayout.Enc(EstadoLegible(model.EstadoOrigen))),
            ("Solicitado por", FlitEmailLayout.Enc(model.Solicitante)),
        };

        var cuerpo = new StringBuilder();
        cuerpo.Append(FlitEmailLayout.Parrafo(
            "Se registró una solicitud para devolver el estado de un trámite. La decisión la toma un Super Admin en FLIT.",
            margen: "0 0 20px"));
        cuerpo.Append(TablaDatos(filas));
        cuerpo.Append(BloqueObservaciones(model.Observaciones));
        if (!string.IsNullOrWhiteSpace(model.Enlace))
            cuerpo.Append(FlitEmailLayout.Boton("Ver el trámite", model.Enlace));

        var html = FlitEmailLayout.Documento(
            assets,
            FlitEmailLayout.Titulo("Solicitud de devolución de estado"),
            cuerpo.ToString(),
            FlitEmailLayout.PieFlit(assets, FlitEmailLayout.SoporteEstandarHtml, politicaPrivacidad: true),
            subject);
        return (subject, html);
    }

    /// <summary>Muestra del banco de pruebas. Sin datos de personas reales.</summary>
    public static (string Subject, string Html) ComposeSample(string? assetsBaseUrl) =>
        Compose(
            new ReturnRequestEmailModel(
                "FT1-0000012",
                "ABC123",
                "aprobado",
                "Organismo de ejemplo",
                "El organismo pide devolver este trámite. Observación de ejemplo.",
                EnlaceDelTramite(
                    "http://localhost:3000",
                    Guid.Parse("22222222-2222-4222-8222-222222222222"),
                    Guid.Parse("11111111-1111-4111-8111-111111111111"))),
            assetsBaseUrl);

    /// <summary>
    /// Enlace a la ficha del trámite. Con organismo, abre la bandeja que ya reconoce
    /// <c>?procedureId=</c>. Sin organismo, abre el listado del super admin por instancia.
    /// </summary>
    public static string EnlaceDelTramite(string? publicBaseUrl, Guid procedureId, Guid? transitOfficeId)
    {
        var baseUrl = "http://localhost:3000";
        if (!string.IsNullOrWhiteSpace(publicBaseUrl)
            && Uri.TryCreate(publicBaseUrl.Trim().TrimEnd('/'), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && !string.IsNullOrEmpty(uri.Host))
        {
            baseUrl = publicBaseUrl.Trim().TrimEnd('/');
        }

        var proc = Uri.EscapeDataString(procedureId.ToString("D"));
        if (transitOfficeId is { } office && office != Guid.Empty)
        {
            var officeId = Uri.EscapeDataString(office.ToString("D"));
            return $"{baseUrl}/admin/transit-offices/{officeId}/client-procedures?procedureId={proc}";
        }

        return $"{baseUrl}/tramites?instanceId={proc}";
    }

    /// <summary>
    /// Datos cortos en dos columnas (etiqueta | valor). La observación no entra aquí: en la celda
    /// en negrita de la tarjeta estándar se ve cortada y pesada.
    /// </summary>
    private static string TablaDatos(List<(string Etiqueta, string Valor)> filas)
    {
        var sb = new StringBuilder(1024);
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:4px 0 16px;border:1px solid ")
            .Append(FlitEmailLayout.CardBorder)
            .Append(";border-radius:12px;border-collapse:separate;background:#ffffff;\">");
        for (var i = 0; i < filas.Count; i++)
        {
            var borde = i == filas.Count - 1 ? "none" : $"1px solid {FlitEmailLayout.CardRowBorder}";
            sb.Append("<tr>");
            sb.Append("<td width=\"148\" valign=\"middle\" style=\"width:148px;padding:12px 16px;border-bottom:")
                .Append(borde)
                .Append(";font-size:13px;line-height:1.4;color:")
                .Append(FlitEmailLayout.Muted)
                .Append(";\">")
                .Append(FlitEmailLayout.Enc(filas[i].Etiqueta))
                .Append("</td>");
            sb.Append("<td valign=\"middle\" style=\"padding:12px 16px;border-bottom:")
                .Append(borde)
                .Append(";font-size:15px;line-height:1.4;font-weight:600;color:")
                .Append(FlitEmailLayout.Ink)
                .Append(";word-break:break-word;\">")
                .Append(filas[i].Valor)
                .Append("</td></tr>");
        }
        sb.Append("</table>");
        return sb.ToString();
    }

    private static string BloqueObservaciones(string? observaciones)
    {
        var texto = string.IsNullOrWhiteSpace(observaciones) ? "—" : EncMultiline(observaciones);
        return "<p style=\"margin:0 0 4px;text-align:left;font-size:12px;line-height:1.4;color:"
            + FlitEmailLayout.Muted + ";\">Observaciones del organismo</p>"
            + "<p style=\"margin:0 0 8px;text-align:left;font-size:15px;line-height:1.55;font-weight:400;color:"
            + FlitEmailLayout.Ink + ";\">" + texto + "</p>";
    }

    private static string EstadoLegible(string origin) => origin switch
    {
        "aprobado" => "Aprobado",
        "asignado" => "Asignado",
        _ => origin,
    };

    private static string EncMultiline(string? value) =>
        WebUtility.HtmlEncode(value ?? string.Empty)
            .Replace("\r\n", "<br/>", StringComparison.Ordinal)
            .Replace("\n", "<br/>", StringComparison.Ordinal);
}

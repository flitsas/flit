using System.Globalization;
using System.Net;
using System.Text;
using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.ProcedureMessages;

namespace Flit.Infrastructure.ProcedureMessages;

/// <summary>
/// Datos ya resueltos para componer el correo de notificación del muro de mensajes
/// (Épica #14775, HU 2.2, ADR-0091).
/// </summary>
public sealed record ProcedureMessageEmailContext(
    Guid ProcedureInstanceId,
    Guid TenantId,
    string ReferenceNumber,
    string? Plate,
    string? Vin,
    Guid? TransitOfficeId,
    string? TransitOfficeName,
    string AuthorSide,
    string AuthorDisplayName,
    string RecipientSide,
    string MessageBody,
    DateTimeOffset PublishedAtUtc);

/// <summary>
/// Compositor de la plantilla <c>tramites.muro-mensaje</c> (Épica #14775, HU 2.2).
/// Construye asunto, enlace profundo según rol destinatario y cuerpo HTML seguro
/// (todo texto de usuario codificado con <see cref="WebUtility.HtmlEncode"/>).
/// </summary>
public static class ProcedureMessageEmailComposer
{
    /// <summary>Literal estable que coincide con <c>NotificationTemplateCatalog</c>.</summary>
    public const string TemplateId = "tramites.muro-mensaje";

    // Cultura invariante: formato numérico seguro en contenedores con globalización invariante.
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string BuildDeepLink(
        string publicBaseUrl,
        string recipientSide,
        Guid procedureInstanceId,
        Guid tenantId,
        Guid? transitOfficeId)
    {
        var baseUrl = string.IsNullOrWhiteSpace(publicBaseUrl)
            ? "http://localhost:3000"
            : publicBaseUrl.Trim().TrimEnd('/');

        if (string.Equals(recipientSide, ProcedureMessageAuthorSide.Ot, StringComparison.Ordinal)
            && transitOfficeId.HasValue
            && transitOfficeId.Value != Guid.Empty)
        {
            return $"{baseUrl}/admin/transit-offices/{transitOfficeId.Value:D}/client-procedures?procedureId={procedureInstanceId:D}";
        }

        return $"{baseUrl}/tramites?instanceId={procedureInstanceId:D}&t={tenantId:D}";
    }

    public static (string Subject, string HtmlBody) Compose(
        ProcedureMessageEmailContext context,
        string publicBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(context);

        var radicado = string.IsNullOrWhiteSpace(context.ReferenceNumber)
            ? context.ProcedureInstanceId.ToString("D")
            : context.ReferenceNumber.Trim();

        var subject = $"[FLIT] Nuevo mensaje en el trámite {radicado}";

        var colombiaTime = ColombiaTime.From(context.PublishedAtUtc);
        var formattedDate = $"{colombiaTime.ToString("dd/MM/yyyy HH:mm", Invariant)} (hora Colombia)";
        var authorRoleLabel = string.Equals(context.AuthorSide, ProcedureMessageAuthorSide.SuperAdmin, StringComparison.Ordinal)
            ? "Super Administrador FLIT"
            : "Organismo de Tránsito";

        var vehicleSummary = BuildVehicleSummary(context.Plate, context.Vin);
        var deepLink = BuildDeepLink(
            publicBaseUrl,
            context.RecipientSide,
            context.ProcedureInstanceId,
            context.TenantId,
            context.TransitOfficeId);

        var safeRadicado = WebUtility.HtmlEncode(radicado);
        var safeAuthorName = WebUtility.HtmlEncode(context.AuthorDisplayName);
        var safeAuthorRole = WebUtility.HtmlEncode(authorRoleLabel);
        var safeOffice = WebUtility.HtmlEncode(context.TransitOfficeName ?? "Organismo de Tránsito");
        var safeVehicle = WebUtility.HtmlEncode(vehicleSummary);
        var safeDate = WebUtility.HtmlEncode(formattedDate);
        var safeBody = WebUtility.HtmlEncode(context.MessageBody).Replace("\n", "<br/>", StringComparison.Ordinal);
        var safeLink = WebUtility.HtmlEncode(deepLink);

        var sb = new StringBuilder(1400);
        sb.Append("<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\" /></head>");
        sb.Append("<body style=\"margin:0;padding:24px;background-color:#F4F7FB;font-family:Arial,Helvetica,sans-serif;color:#162744;\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:620px;margin:0 auto;background:#FFFFFF;border:1px solid #DFE5ED;border-radius:14px;overflow:hidden;\">");
        sb.Append("<tr><td style=\"background:#162744;padding:18px 24px;color:#FFFFFF;\">");
        sb.Append("<div style=\"font-size:12px;letter-spacing:0.06em;text-transform:uppercase;color:#8CC63F;font-weight:700;\">FLIT · Muro de mensajes por trámite</div>");
        sb.Append("<div style=\"font-size:18px;font-weight:700;margin-top:4px;\">Nuevo mensaje en el trámite ");
        sb.Append(safeRadicado);
        sb.Append("</div></td></tr>");

        sb.Append("<tr><td style=\"padding:24px;\">");
        sb.Append("<p style=\"margin:0 0 14px;font-size:14px;line-height:1.5;color:#2E3A4D;\">Se ha publicado un nuevo mensaje en el muro del trámite:</p>");

        sb.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"6\" style=\"background:#F7FAFF;border:1px solid #DFE5ED;border-radius:10px;font-size:13px;margin-bottom:16px;\">");
        AppendMetaRow(sb, "Radicado", safeRadicado);
        AppendMetaRow(sb, "Vehículo", safeVehicle);
        AppendMetaRow(sb, "Organismo", safeOffice);
        AppendMetaRow(sb, "Enviado por", $"{safeAuthorName} ({safeAuthorRole})");
        AppendMetaRow(sb, "Fecha", safeDate);
        sb.Append("</table>");

        sb.Append("<div style=\"background:#EEF5FF;border-left:4px solid #557EFF;border-radius:8px;padding:14px 16px;font-size:14px;line-height:1.55;color:#162744;margin-bottom:20px;\">");
        sb.Append(safeBody);
        sb.Append("</div>");

        sb.Append("<div style=\"text-align:center;margin:20px 0 8px;\">");
        sb.Append("<a href=\"");
        sb.Append(safeLink);
        sb.Append("\" style=\"display:inline-block;background:#557EFF;color:#FFFFFF;text-decoration:none;font-weight:700;font-size:14px;padding:12px 22px;border-radius:10px;\">Ver trámite en FLIT</a>");
        sb.Append("</div>");

        sb.Append("<p style=\"margin:16px 0 0;font-size:12px;color:#5A6678;\">Este correo es informativo y se envía a los destinatarios configurados para el muro de mensajes de FLIT. No respondas directamente a este mensaje; utiliza el muro del trámite en la plataforma.</p>");
        sb.Append("</td></tr></table></body></html>");

        return (subject, sb.ToString());
    }

    private static void AppendMetaRow(StringBuilder sb, string label, string encodedValue)
    {
        sb.Append("<tr><td style=\"width:120px;font-weight:700;color:#475467;vertical-align:top;\">");
        sb.Append(label);
        sb.Append(":</td><td style=\"color:#162744;\">");
        sb.Append(encodedValue);
        sb.Append("</td></tr>");
    }

    private static string BuildVehicleSummary(string? plate, string? vin)
    {
        var p = string.IsNullOrWhiteSpace(plate) ? null : plate.Trim().ToUpperInvariant();
        var v = string.IsNullOrWhiteSpace(vin) ? null : vin.Trim().ToUpperInvariant();
        return (p, v) switch
        {
            (not null, not null) => $"Placa {p} · VIN {v}",
            (not null, null) => $"Placa {p}",
            (null, not null) => $"VIN {v}",
            _ => "Sin placa/VIN registrado",
        };
    }
}

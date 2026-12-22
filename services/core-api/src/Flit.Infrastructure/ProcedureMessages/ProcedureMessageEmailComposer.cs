using System.Globalization;
using System.Net;
using System.Text;
using Flit.Modules.Security.Domain.Auth;
using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.ProcedureMessages;

namespace Flit.Infrastructure.ProcedureMessages;

/// <summary>
/// Datos ya resueltos para componer el correo de notificación del muro de mensajes
/// (Épica #14775, HU 2.2, ADR-0091). HU #15075/#15080: <c>Thread</c> (lista blanca de
/// <see cref="ProcedureMessageThread"/>) y <c>AuthorEntityName</c> (empresa u organismo del autor).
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
    DateTimeOffset PublishedAtUtc,
    string Thread,
    string? AuthorEntityName = null);

/// <summary>
/// Compositor de la plantilla <c>tramites.muro-mensaje</c> (Épica #14775, HU 2.2; HU #15075/#15080).
/// Construye asunto, enlace profundo según lado destinatario e hilo (contrato-api §5) y cuerpo HTML seguro
/// (todo valor interpolado codificado con <see cref="WebUtility.HtmlEncode"/>; asunto sin CR/LF, SP-15).
/// <para>
/// Con <see cref="EmailTheme.Flit"/> sale la plantilla FLIT de siempre (OT y Super Admin; también el gestor
/// sin marca). Con un tema de marca (solo el lado gestor, D-marca) se envuelve con <see cref="BrandedEmailChrome"/>.
/// Sin base de enlace válida el correo sale sin botón: nunca se cae a <c>localhost</c> (SP-14/H-9; los tres
/// ambientes corren como Development, así que el entorno no sirve de guarda). Lado GESTOR: solo https (CR-2);
/// OT y Super Admin: http o https, como siempre.
/// </para>
/// </summary>
public static class ProcedureMessageEmailComposer
{
    /// <summary>Literal estable que coincide con <c>NotificationTemplateCatalog</c>.</summary>
    public const string TemplateId = "tramites.muro-mensaje";

    /// <summary>Etiqueta visible de la plataforma como autor (spec-ui D-4).</summary>
    public const string PlatformAuthorLabel = "Plataforma";

    // Cultura invariante: formato numérico seguro en contenedores con globalización invariante.
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>
    /// Enlace profundo por lado destinatario e hilo (contrato-api §5). <c>null</c> si la base no es una URL
    /// absoluta válida para el lado: https para GESTOR (CR-2), http/https para OT y Super Admin.
    /// Un hilo fuera de la lista blanca no se interpola.
    /// </summary>
    public static string? BuildDeepLink(
        string? linkBaseUrl,
        string recipientSide,
        string thread,
        Guid procedureInstanceId,
        Guid tenantId,
        Guid? transitOfficeId)
    {
        var baseUrl = NormalizeLinkBase(
            linkBaseUrl,
            requireHttps: string.Equals(recipientSide, ProcedureMessageAuthorSide.Gestor, StringComparison.Ordinal));
        if (baseUrl is null)
            return null;

        var hilo = ProcedureMessageThread.IsValid(thread) ? Uri.EscapeDataString(thread) : null;
        var procId = Uri.EscapeDataString(procedureInstanceId.ToString("D"));
        var tenant = Uri.EscapeDataString(tenantId.ToString("D"));

        return recipientSide switch
        {
            ProcedureMessageAuthorSide.Ot when transitOfficeId is { } officeId && officeId != Guid.Empty =>
                $"{baseUrl}/admin/transit-offices/{Uri.EscapeDataString(officeId.ToString("D"))}/client-procedures?procedureId={procId}{(hilo is null ? string.Empty : "&hilo=" + hilo)}",
            ProcedureMessageAuthorSide.Ot or ProcedureMessageAuthorSide.SuperAdmin =>
                $"{baseUrl}/tramites?instanceId={procId}&t={tenant}{(hilo is null ? string.Empty : "&hilo=" + hilo)}",
            ProcedureMessageAuthorSide.Gestor =>
                $"{baseUrl}/tramites/{procId}{(hilo is null ? string.Empty : "?hilo=" + hilo)}",
            _ => throw new InvalidOperationException("Lado destinatario desconocido para el enlace del muro."),
        };
    }

    /// <summary>Base absoluta sin barra final (https; también http si <paramref name="requireHttps"/> es falso), o <c>null</c>.</summary>
    internal static string? NormalizeLinkBase(string? linkBaseUrl, bool requireHttps = false)
    {
        if (string.IsNullOrWhiteSpace(linkBaseUrl))
            return null;

        var trimmed = linkBaseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && (requireHttps || uri.Scheme != Uri.UriSchemeHttp))
            || string.IsNullOrEmpty(uri.Host))
        {
            return null;
        }

        return trimmed;
    }

    /// <summary>
    /// Entidad visible del autor (SP-13): switch exhaustivo; GESTOR ⇒ empresa, OT ⇒ organismo,
    /// SUPER_ADMIN ⇒ «Plataforma». Un lado desconocido lanza.
    /// </summary>
    internal static string AuthorEntityLabel(ProcedureMessageEmailContext context) => context.AuthorSide switch
    {
        ProcedureMessageAuthorSide.Gestor => NonEmpty(context.AuthorEntityName) ?? "Empresa",
        ProcedureMessageAuthorSide.Ot => NonEmpty(context.AuthorEntityName) ?? NonEmpty(context.TransitOfficeName) ?? "Organismo de Tránsito",
        ProcedureMessageAuthorSide.SuperAdmin => PlatformAuthorLabel,
        _ => throw new InvalidOperationException("Lado del autor desconocido en el correo del muro."),
    };

    public static (string Subject, string HtmlBody) Compose(
        ProcedureMessageEmailContext context,
        string? linkBaseUrl,
        EmailTheme theme)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(theme);

        var radicado = NonEmpty(StripControl(context.ReferenceNumber)) ?? context.ProcedureInstanceId.ToString("D");
        var brandName = theme.IsBrand ? NonEmpty(StripControl(theme.PlatformName)) ?? "FLIT" : "FLIT";
        var subject = StripControl($"[{brandName}] Nuevo mensaje en el trámite {radicado}");

        var colombiaTime = ColombiaTime.From(context.PublishedAtUtc);
        var formattedDate = $"{colombiaTime.ToString("dd/MM/yyyy HH:mm", Invariant)} (hora Colombia)";
        var authorEntity = StripControl(AuthorEntityLabel(context));
        var authorName = StripControl(context.AuthorDisplayName);

        var deepLink = BuildDeepLink(
            linkBaseUrl,
            context.RecipientSide,
            context.Thread,
            context.ProcedureInstanceId,
            context.TenantId,
            context.TransitOfficeId);

        var safe = new SafeValues(
            Radicado: WebUtility.HtmlEncode(radicado),
            // D-autor / CR-3: «Nombre · Entidad» para todos los lados.
            Author: $"{WebUtility.HtmlEncode(authorName)} · {WebUtility.HtmlEncode(authorEntity)}",
            Office: WebUtility.HtmlEncode(NonEmpty(StripControl(context.TransitOfficeName)) ?? "Organismo de Tránsito"),
            Vehicle: WebUtility.HtmlEncode(BuildVehicleSummary(context.Plate, context.Vin)),
            Date: WebUtility.HtmlEncode(formattedDate),
            Body: WebUtility.HtmlEncode(context.MessageBody).Replace("\n", "<br/>", StringComparison.Ordinal),
            Link: deepLink is null ? null : WebUtility.HtmlEncode(deepLink));

        var html = theme.IsBrand
            ? ComposeBrand(theme, radicado, safe)
            : ComposeFlit(safe);

        return (subject, html);
    }

    private sealed record SafeValues(
        string Radicado, string Author, string Office, string Vehicle, string Date, string Body, string? Link);

    private static string ComposeFlit(SafeValues safe)
    {
        var sb = new StringBuilder(1400);
        sb.Append("<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\" /></head>");
        sb.Append("<body style=\"margin:0;padding:24px;background-color:#F4F7FB;font-family:Arial,Helvetica,sans-serif;color:#162744;\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:620px;margin:0 auto;background:#FFFFFF;border:1px solid #DFE5ED;border-radius:14px;overflow:hidden;\">");
        sb.Append("<tr><td style=\"background:#162744;padding:18px 24px;color:#FFFFFF;\">");
        sb.Append("<div style=\"font-size:12px;letter-spacing:0.06em;text-transform:uppercase;color:#8CC63F;font-weight:700;\">FLIT · Muro de mensajes por trámite</div>");
        sb.Append("<div style=\"font-size:18px;font-weight:700;margin-top:4px;\">Nuevo mensaje en el trámite ");
        sb.Append(safe.Radicado);
        sb.Append("</div></td></tr>");

        sb.Append("<tr><td style=\"padding:24px;\">");
        sb.Append("<p style=\"margin:0 0 14px;font-size:14px;line-height:1.5;color:#2E3A4D;\">Se ha publicado un nuevo mensaje en el muro del trámite:</p>");

        AppendMetaTable(sb, safe);
        AppendBody(sb, safe, "#557EFF");

        if (safe.Link is not null)
        {
            sb.Append("<div style=\"text-align:center;margin:20px 0 8px;\">");
            sb.Append("<a href=\"");
            sb.Append(safe.Link);
            sb.Append("\" style=\"display:inline-block;background:#557EFF;color:#FFFFFF;text-decoration:none;font-weight:700;font-size:14px;padding:12px 22px;border-radius:10px;\">Ver trámite en FLIT</a>");
            sb.Append("</div>");
        }

        sb.Append("<p style=\"margin:16px 0 0;font-size:12px;color:#5A6678;\">Este correo es informativo y se envía a los destinatarios configurados para el muro de mensajes de FLIT. No respondas directamente a este mensaje; utiliza el muro del trámite en la plataforma.</p>");
        sb.Append("</td></tr></table></body></html>");
        return sb.ToString();
    }

    private static string ComposeBrand(EmailTheme theme, string radicado, SafeValues safe)
    {
        var primary = IsHexColor(theme.Primary) ? theme.Primary : EmailTheme.Flit.Primary;
        var onPrimary = IsHexColor(theme.OnPrimary) ? theme.OnPrimary : EmailTheme.Flit.OnPrimary;
        var safeBrand = WebUtility.HtmlEncode(NonEmpty(StripControl(theme.PlatformName)) ?? "FLIT");

        var sb = new StringBuilder(1200);
        sb.Append("<div style=\"text-align:left;\">");
        sb.Append("<p style=\"margin:0 0 14px;font-size:14px;line-height:1.5;color:#2E3A4D;\">Se ha publicado un nuevo mensaje en el muro del trámite:</p>");
        AppendMetaTable(sb, safe);
        AppendBody(sb, safe, primary);
        sb.Append("</div>");

        if (safe.Link is not null)
        {
            sb.Append("<div style=\"text-align:center;margin:20px 0 8px;\">");
            sb.Append("<a href=\"");
            sb.Append(safe.Link);
            sb.Append("\" style=\"display:inline-block;background:");
            sb.Append(primary);
            sb.Append(";color:");
            sb.Append(onPrimary);
            sb.Append(";text-decoration:none;font-weight:700;font-size:14px;padding:12px 22px;border-radius:10px;\">Ver trámite en ");
            sb.Append(safeBrand);
            sb.Append("</a></div>");
        }

        sb.Append("<p style=\"margin:16px 0 0;font-size:12px;color:#5A6678;\">Este correo es informativo. No respondas directamente a este mensaje; utiliza el muro del trámite en ");
        sb.Append(safeBrand);
        sb.Append(".</p>");

        return BrandedEmailChrome.Wrap(theme, $"Nuevo mensaje en el trámite {radicado}", sb.ToString());
    }

    private static void AppendMetaTable(StringBuilder sb, SafeValues safe)
    {
        sb.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"6\" style=\"background:#F7FAFF;border:1px solid #DFE5ED;border-radius:10px;font-size:13px;margin-bottom:16px;\">");
        AppendMetaRow(sb, "Radicado", safe.Radicado);
        AppendMetaRow(sb, "Vehículo", safe.Vehicle);
        AppendMetaRow(sb, "Organismo", safe.Office);
        AppendMetaRow(sb, "Enviado por", safe.Author);
        AppendMetaRow(sb, "Fecha", safe.Date);
        sb.Append("</table>");
    }

    private static void AppendBody(StringBuilder sb, SafeValues safe, string accent)
    {
        sb.Append("<div style=\"background:#EEF5FF;border-left:4px solid ");
        sb.Append(accent);
        sb.Append(";border-radius:8px;padding:14px 16px;font-size:14px;line-height:1.55;color:#162744;margin-bottom:20px;\">");
        sb.Append(safe.Body);
        sb.Append("</div>");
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
        var p = NonEmpty(StripControl(plate))?.ToUpperInvariant();
        var v = NonEmpty(StripControl(vin))?.ToUpperInvariant();
        return (p, v) switch
        {
            (not null, not null) => $"Placa {p} · VIN {v}",
            (not null, null) => $"Placa {p}",
            (null, not null) => $"VIN {v}",
            _ => "Sin placa/VIN registrado",
        };
    }

    /// <summary>Reemplaza CR, LF y demás caracteres de control por un espacio y recorta (SP-15).</summary>
    internal static string StripControl(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
            sb.Append(char.IsControl(c) ? ' ' : c);
        return sb.ToString().Trim();
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsHexColor(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}

using System.Globalization;
using System.Net;
using System.Text;
using Flit.DrFlit.Application.SupportCases;
using Flit.Modules.Security.Domain.Auth;
using Flit.Queries.Domain.Time;

namespace Flit.Infrastructure.IdentityHelp;

/// <summary>
/// Épica #14777 — arma el correo a soporte y el cuerpo del ticket de la solicitud de ayuda del cliente. Todo valor del cliente va
/// codificado. Lleva la novedad y el contexto (paso, trámite, id de validación, intento, nombre y correo del cliente para
/// contactarlo) y NUNCA el número de documento, imágenes ni el token del enlace: esos datos ni siquiera llegan a este tipo.
/// </summary>
internal static class IdentityHelpComposer
{
    /// <summary>Id estable de la plantilla del correo a soporte (a mano, como el resto; no está en el catálogo de plantillas editables).</summary>
    public const string TemplateId = "identidad.solicitud-ayuda";

    /// <summary>Origen del ticket: prefijo del título del Bug.</summary>
    public const string TicketOrigin = "[ Validación de identidad ]";

    /// <summary>Cultura invariante a propósito: formato numérico dd/MM/yyyy HH:mm (Colombia, UTC-5 fijo).</summary>
    private static readonly CultureInfo Formato = CultureInfo.InvariantCulture;

    /// <summary>
    /// Marcador único de la solicitud, en el TÍTULO del Bug (el PAT no puede crear tags): permite hallar el Bug por WIQL y no crear un
    /// segundo si el primero se creó pero no se alcanzó a guardar su id. Sin guiones, para que sea un solo token de búsqueda.
    /// </summary>
    public static string TicketMarker(Guid requestId) => $"[ref ayuda {requestId:N}]";

    /// <summary>Marcador de un envío dentro de su comentario: permite omitirlo si un reintento lo encuentra ya publicado.</summary>
    public static string EntryMarker(Guid entryId) => $"[ref entrada {entryId:N}]";

    /// <summary>Consecutivo del trámite o, sin trámite (prevalidación), el id de la validación.</summary>
    public static string Reference(HelpDispatchContext ctx) =>
        !string.IsNullOrWhiteSpace(ctx.ProcedureReference) ? ctx.ProcedureReference!.Trim() : ctx.Header.ValidationId.ToString();

    public static string Subject(HelpDispatchContext ctx) =>
        $"Solicitud de ayuda en validación de identidad · {Reference(ctx)}";

    /// <summary>Etiqueta legible del paso (lista cerrada); null/desconocido → «No informado».</summary>
    public static string PasoLabel(string? paso) => paso switch
    {
        "datos" => "Datos",
        "rostro" => "Foto del rostro",
        "anverso" => "Documento (anverso)",
        "reverso" => "Documento (reverso)",
        "firma" => "Firma",
        "enviando" => "Envío de la captura",
        "terminal" => "Pantalla final",
        _ => "No informado",
    };

    public static string FormatDate(DateTimeOffset value) =>
        ColombiaTime.From(value).ToString("dd/MM/yyyy HH:mm", Formato);

    /// <summary>Correo a soporte por UN envío del cliente.</summary>
    public static (string Subject, string Html) ComposeEmail(HelpDispatchContext ctx, HelpDispatchEntry entry, string assetsBaseUrl)
    {
        var subject = Subject(ctx);
        var cuerpo =
            FlitEmailLayout.Parrafo(
                "Un cliente pidió ayuda durante su validación de identidad. Contáctalo para ayudarlo a completarla.",
                centrado: false, margen: "0 0 12px")
            + FlitEmailLayout.TarjetaDetalle("Novedad reportada", [("Descripción", MultilineHtml(entry.Novedad))])
            + FlitEmailLayout.TarjetaDetalle("Contexto",
            [
                ("Paso", Enc(PasoLabel(entry.Paso))),
                ("Fecha", Enc(FormatDate(entry.CreatedAt))),
                ("Trámite", Enc(Reference(ctx))),
                ("Id de la validación", Enc(ctx.Header.ValidationId.ToString())),
                ("Intento", Enc(ctx.Attempt.ToString(Formato))),
                ("Parte", Enc(string.IsNullOrWhiteSpace(ctx.PartyRole) ? "No aplica" : ctx.PartyRole!)),
                ("Compañía", Enc(string.IsNullOrWhiteSpace(ctx.CompanyName) ? "No informada" : ctx.CompanyName)),
            ])
            + FlitEmailLayout.TarjetaDetalle("Cliente (para contactarlo)",
            [
                ("Nombre", Enc(ctx.ClientName)),
                ("Correo", string.IsNullOrWhiteSpace(ctx.ClientEmail)
                    ? "No disponible"
                    : $"<a href=\"mailto:{EncAttr(ctx.ClientEmail)}\">{Enc(ctx.ClientEmail)}</a>"),
            ]);

        var html = FlitEmailLayout.Documento(
            assetsBaseUrl,
            FlitEmailLayout.Titulo("Solicitud de ayuda en validación de identidad", "Aviso para soporte"),
            cuerpo,
            FlitEmailLayout.PieFlit(assetsBaseUrl, null, politicaPrivacidad: false),
            documentTitle: subject);
        return (subject, html);
    }

    /// <summary>Ticket del primer envío: acumula TODAS las novedades pendientes (los reenvíos que llegaron antes de crearlo).</summary>
    public static DrFlitSupportTicket ComposeTicket(
        HelpDispatchContext ctx, IReadOnlyList<HelpDispatchEntry> entries, DrFlitDeployEnvironment environment,
        string affectedModule, DateTimeOffset now)
    {
        var detail = new StringBuilder();
        foreach (var e in entries)
        {
            detail.Append('[').Append(FormatDate(e.CreatedAt)).Append("] Paso: ").Append(PasoLabel(e.Paso)).Append('\n')
                .Append(e.Novedad.Trim()).Append("\n\n");
        }

        detail.Append("Trámite: ").Append(Reference(ctx)).Append('\n')
            .Append("Id de la validación: ").Append(ctx.Header.ValidationId).Append('\n')
            .Append("Intento: ").Append(ctx.Attempt.ToString(Formato));
        if (!string.IsNullOrWhiteSpace(ctx.PartyRole))
            detail.Append('\n').Append("Parte: ").Append(ctx.PartyRole);

        return new DrFlitSupportTicket(
            Title: $"{Subject(ctx)} {TicketMarker(ctx.Header.Id)}",
            RequesterName: ctx.ClientName,
            RequesterEmail: ctx.ClientEmail,
            RequesterPhone: null,
            Company: string.IsNullOrWhiteSpace(ctx.CompanyName) ? "No informada" : ctx.CompanyName,
            Detail: detail.ToString().TrimEnd(),
            ExpectedResult: "Contactar al cliente y ayudarlo a completar su validación de identidad.",
            Frequency: DrFlitCaseFrequency.UnaVez,
            Priority: DrFlitCasePriority.Media,
            Environment: environment,
            AffectedModule: affectedModule,
            ReportedAt: now,
            OriginPrefix: TicketOrigin,
            OriginDescription: "Solicitud de ayuda del cliente en la captura de identidad");
    }

    /// <summary>Comentario HTML para un reenvío: la nueva novedad y el paso, con fecha.</summary>
    public static string ComposeComment(HelpDispatchEntry entry) =>
        $"<p><strong>Nueva solicitud de ayuda del cliente</strong> ({Enc(FormatDate(entry.CreatedAt))})</p>"
        + $"<p>Paso: {Enc(PasoLabel(entry.Paso))}</p><p>{MultilineHtml(entry.Novedad)}</p><p>{EntryMarker(entry.Id)}</p>";

    private static string MultilineHtml(string value) =>
        Enc(value.Trim()).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "<br/>", StringComparison.Ordinal);

    private static string Enc(string value) => WebUtility.HtmlEncode(value);

    private static string EncAttr(string value) => WebUtility.HtmlEncode(value);
}

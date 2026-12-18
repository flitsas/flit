using System.Net;
using Flit.Modules.Security.Domain.Auth;

namespace Flit.Infrastructure.MandatarioIdentidadAvisos;

/// <summary>
/// Correo «tu validación de identidad vence» al mandatario (HU #14790), id estable <see cref="TemplateId"/>. Sobre el layout
/// base de los correos FLIT (<see cref="FlitEmailLayout"/>: tarjeta centrada, Poppins, tinta #162744). Es un AVISO: no lleva
/// enlace ni botón (el mandatario pide que le amplíen el rango; no se revalida desde el correo) y solo trae su nombre y la
/// fecha de vencimiento: ni documento ni correo.
/// </summary>
internal static class MandatarioIdentidadAvisoEmailComposer
{
    /// <summary>Mismo literal que <c>NotificationTemplateCatalog.TemplateIds.IdentidadAvisoVencimientoMandatario</c> (a mano, regla AC3).</summary>
    public const string TemplateId = "identidad.aviso-vencimiento-mandatario";

    public static (string Subject, string Html) Compose(
        string nombre, DateOnly finDeRango, int diasRestantes, string assetsBaseUrl, EmailTheme? theme = null)
    {
        var subject = MandatarioIdentidadAvisoPolicy.Asunto(finDeRango, diasRestantes);
        var cuenta = MandatarioIdentidadAvisoPolicy.Cuenta(diasRestantes);
        var fecha = MandatarioIdentidadAvisoPolicy.Fecha(finDeRango);
        var ink = FlitEmailLayout.Ink;

        var titulo = diasRestantes == 0 ? "Tu validación de identidad vence hoy" : "Tu validación de identidad vence pronto";
        var primera = diasRestantes == 0
            ? $"Tu validación de identidad <strong style=\"color:{ink};\">vence hoy, {Enc(fecha)}</strong>, porque hoy termina tu rango de vigencia como mandatario."
            : $"Tu validación de identidad vence el <strong style=\"color:{ink};\">{Enc(fecha)}</strong>, porque ese día termina tu rango de vigencia como mandatario.";

        var cuerpo =
            FlitEmailLayout.Parrafo(FlitEmailLayout.Saludo("Hola", Enc(nombre?.Trim() ?? string.Empty), ","), margen: "0 0 12px")
            + FlitEmailLayout.Parrafo(primera, margen: "0 0 12px")
            + FlitEmailLayout.TarjetaDetalle(null, [("Vence el", Enc(fecha)), ("Tiempo restante", Enc(cuenta))])
            + FlitEmailLayout.Parrafo(
                "Para seguir firmando como mandatario, pide que amplíen tu rango de vigencia antes de esa fecha. "
                + "Desde el día siguiente tu validación de identidad quedará vencida y no podrás firmar.",
                margen: "0 0 12px");

        // El envío real es siempre de la plataforma (tema FLIT); el tema de marca solo lo usa la vista previa del catálogo.
        if (theme is { IsBrand: true })
            return (subject, BrandedEmailChrome.Wrap(theme, titulo, cuerpo));

        var ayuda = $"¿Necesitas ayuda? Escríbenos a <a href=\"mailto:{FlitEmailLayout.SupportEmail}\" style=\"color:{FlitEmailLayout.Accent};font-weight:600;\">{Enc(FlitEmailLayout.SupportEmail)}</a>.";
        var html = FlitEmailLayout.Documento(
            assetsBaseUrl,
            FlitEmailLayout.Titulo(titulo, "Aviso de vencimiento"),
            cuerpo,
            FlitEmailLayout.PieFlit(assetsBaseUrl, ayuda, politicaPrivacidad: false),
            documentTitle: subject);
        return (subject, html);
    }

    private static string Enc(string value) => WebUtility.HtmlEncode(value);
}

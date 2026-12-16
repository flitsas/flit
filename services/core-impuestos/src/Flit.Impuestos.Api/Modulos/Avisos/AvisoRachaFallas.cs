using System.Text.Encodings.Web;
using System.Text.Unicode;
using Flit.Platform.Sdk.Messaging;

namespace Flit.Impuestos.Api.Modulos.Avisos;

/// <summary>
/// Un correo a soporte técnico cuando un departamento suma cinco fallas seguidas (épica 15107). El mismo trabajo de outbox
/// que <see cref="AvisoLoteTerminado"/> (<c>notificaciones.email.send</c>, canal <c>flit_smtp</c>), a
/// <c>Impuestos:Avisos:CorreoSoporteTecnico</c>. No usa <c>correos_aviso</c>. El cuerpo es la frase clara y las placas;
/// sin código, status, URL ni frase del portal.
/// </summary>
public static class AvisoRachaFallas
{
    public const string ClaveCorreo = "Impuestos:Avisos:CorreoSoporteTecnico";
    public const string Plantilla = "impuestos.racha.fallas";

    private static readonly HtmlEncoder Codificador = HtmlEncoder.Create(UnicodeRanges.All);

    public static string Asunto(string departamento) => $"{departamento} sumó cinco fallas seguidas";

    public static string Html(string frase, IReadOnlyList<string> placas)
    {
        var lista = string.Join(", ", placas.Select(p => Codificador.Encode(p)));
        return $"<p>{Codificador.Encode(frase)}</p><p>Placas: {lista}.</p>";
    }

    /// <summary>Encola el correo si la clave tiene dirección. No guarda: lo hace la transacción de quien llama.</summary>
    public static bool Encolar(IPlatformOutbox outbox, IConfiguration configuracion, Guid empresa, string departamento, string frase, IReadOnlyList<string> placas)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(configuracion);
        var correo = configuracion[ClaveCorreo];
        if (string.IsNullOrWhiteSpace(correo))
            return false;
        var destino = correo.Trim();
        outbox.EnqueueJob(AvisoLoteTerminado.TipoTrabajo, 1, empresa, new
        {
            plantilla = Plantilla,
            canal = AvisoLoteTerminado.Canal,
            destinatario = new { email = destino, nombre = destino },
            asunto = Asunto(departamento),
            html = Html(frase, placas),
        });
        return true;
    }
}

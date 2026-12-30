using System.Net.Mail;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Correo;

/// <summary>
/// Épica #14915 — el derecho de petición al organismo sale DESDE la cuenta de envío <c>Comparendos:Dp:RemitenteClave</c>
/// (en los ambientes, «tramitesvehiculos»: su dirección y credencial viven solo en Notificaciones) y con «responder a» el
/// correo de respuesta de la empresa o, si no tiene uno válido, <c>Comparendos:Dp:ResponderA</c> (por defecto
/// tramitesvehiculos@flitsas.com), para que la respuesta llegue al buzón que lee FLIT.
/// Solo el DP y su insistencia (<see cref="EsDelDp"/>) por el canal FLIT: el canal API de la empresa (Renting) y el resto de
/// correos salen como siempre. Sin <c>RemitenteClave</c> (vacía por defecto) sale por la cuenta de siempre, así que
/// desplegar antes de configurar la cuenta no rompe el envío.
/// </summary>
public static class RemitenteDp
{
    public const string ClaveConfiguracion = "Comparendos:Dp:RemitenteClave";
    public const string ResponderAConfiguracion = "Comparendos:Dp:ResponderA";
    public const string ResponderAPorDefecto = "tramitesvehiculos@flitsas.com";

    /// <summary>Le escribe al organismo por un derecho de petición: la carta o su insistencia (DP 2.0).</summary>
    public static bool EsDelDp(TipoComunicacion tipo) => tipo is TipoComunicacion.DpOt or TipoComunicacion.InsistenciaDpOt;

    /// <summary>
    /// Remitente y «responder a» para un correo; ambos null si no es un DP por el canal FLIT. Un <c>ResponderA</c> configurado
    /// vacío apaga el «responder a».
    /// </summary>
    public static (string? RemitenteClave, string? ResponderA) Para(TipoComunicacion tipo, CanalCorreo canal, string? correoRespuestaEmpresa, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!EsDelDp(tipo) || canal != CanalCorreo.FlitSmtp)
            return (null, null);

        var clave = configuration[ClaveConfiguracion]?.Trim();
        return (string.IsNullOrEmpty(clave) ? null : clave, CorreoDeRespuesta(correoRespuestaEmpresa, configuration));
    }

    /// <summary>
    /// Épica #14915: el correo de respuesta que se escribe en el DP. El de la empresa si es válido; si no, el de
    /// <c>Comparendos:Dp:ResponderA</c> (por defecto tramitesvehiculos@flitsas.com). Null solo si ese valor se dejó vacío.
    /// </summary>
    public static string? CorreoDeRespuesta(string? correoRespuestaEmpresa, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var porDefecto = configuration[ResponderAConfiguracion] is { } configurado ? configurado.Trim() : ResponderAPorDefecto;
        return UnaDireccion(correoRespuestaEmpresa) ?? UnaDireccion(porDefecto);
    }

    /// <summary>
    /// El organismo contesta al buzón que lee FLIT. Falso = a uno de la empresa, y FLIT no se entera de si contestó: no puede afirmar por su
    /// cuenta que no lo hizo.
    /// </summary>
    /// <param name="correoRespuesta">El que dice la carta, o el que diría hoy.</param>
    public static bool ContestaAFlit(string? correoRespuesta, CanalCorreo canal, IConfiguration configuration) =>
        canal == CanalCorreo.FlitSmtp && CorreoDeRespuesta(null, configuration) is { } buzon && string.Equals(correoRespuesta?.Trim(), buzon, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// La dirección si es UNA sola y válida; si no, null. Notificaciones rechaza un «responder a» inválido, y un dato mal
    /// escrito en la empresa no debe dejar el DP sin enviar: se usa el de por defecto.
    /// </summary>
    internal static string? UnaDireccion(string? valor)
    {
        var v = valor?.Trim();
        // Más estricta que la de Notificaciones (MimeKit): solo ASCII visible y sin comillas, para no mandar nunca algo que allá
        // se rechace (el DP quedaría fallido en vez de usar el de por defecto).
        if (string.IsNullOrEmpty(v) || v.Any(ch => ch is < '!' or > '~' or ',' or ';' or '"' or '<' or '>' or '(' or ')' or '\\'))
            return null;
        return MailAddress.TryCreate(v, out var direccion) && string.Equals(direccion.Address, v, StringComparison.OrdinalIgnoreCase) ? direccion.Address : null;
    }
}

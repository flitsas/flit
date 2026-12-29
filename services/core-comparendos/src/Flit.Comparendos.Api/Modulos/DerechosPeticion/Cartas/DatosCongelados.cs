using System.Text.Json;
using System.Text.Json.Serialization;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>Quién pide y quién firma, tal como salió (<c>peticionario_snapshot</c> de la carta). La firma va por su archivo, que nunca se borra.</summary>
internal sealed record PeticionarioCongelado(
    string Nombre, string Documento, string? RepresentanteNombre, string? RepresentanteDocumento, string? RepresentanteCargo, string CorreoRespuesta, string? Direccion, string? Ciudad, Guid? FirmaArchivoId);

/// <summary>
/// Lo demás que afirma la carta (<c>datos_documento</c>). Se guarda al crearla: el PDF se arma después, en segundo plano, y tiene que decir
/// lo que vio quien la envió aunque el comparendo cambie. El reintento y la insistencia lo leen de aquí.
/// </summary>
/// <param name="Fecha">La que lleva escrita la carta.</param>
internal sealed record DatosDocumentoCarta(DateOnly Fecha, DestinatarioCarta Destinatario, TipoFlota? Flota, IReadOnlyList<RenglonCarta> Renglones);

/// <summary>
/// Lo que afirma una insistencia (<c>datos_documento</c>). Quién firma, el texto, el membrete y los anexos son los de hoy; lo que dice de la
/// petición es lo de la carta que ya salió.
/// </summary>
/// <param name="Carta">La carta sobre la que se insiste, con solo los comparendos de la insistencia y el destinatario de hoy.</param>
/// <param name="Fecha">La que lleva escrita la insistencia.</param>
/// <param name="Canal">Por dónde se presentó la carta, como se escribe: «por {canal}».</param>
/// <param name="ConAnexo">La carta llevaba su relación de comparendos (<see cref="SolicitudInsistencia.CartaConAnexo"/>).</param>
/// <param name="Correos">Los del último intento de envío.</param>
/// <param name="EnEstudio"><see cref="SolicitudInsistencia.EnEstudio"/></param>
internal sealed record DatosInsistencia(
    DatosDocumentoCarta Carta, DateOnly Fecha, string Canal, DateOnly RadicadaEl, string? RadicadoOrganismo, DateOnly VencioEl, int HabilesVencidos, IReadOnlyList<Guid> SinFondo, int TotalCarta, bool ConAnexo,
    IReadOnlyList<Guid> Correos, DateOnly? EnEstudio = null);

internal static class DatosCongelados
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static string AJson<T>(T datos) => JsonSerializer.Serialize(datos, Json);

    public static T Leer<T>(string json) => JsonSerializer.Deserialize<T>(json, Json) ?? throw new InvalidOperationException("La carta no tiene guardados los datos con que se armó.");
}

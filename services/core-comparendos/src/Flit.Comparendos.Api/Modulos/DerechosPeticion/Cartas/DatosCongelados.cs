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

internal static class DatosCongelados
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static string AJson<T>(T datos) => JsonSerializer.Serialize(datos, Json);

    public static T Leer<T>(string json) => JsonSerializer.Deserialize<T>(json, Json) ?? throw new InvalidOperationException("La carta no tiene guardados los datos con que se armó.");
}

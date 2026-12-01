using System.Text.Json.Serialization;

namespace Flit.Diagnostico.Api.Modulos.Preferencias;

/// <summary>
/// <c>PreferenciaColumnasExcel</c> del contrato (F#14804 §2): <c>guardada=false</c> sin preferencia (entonces <c>columnas</c> = todas y
/// <c>actualizada_en</c> null); <c>columnas</c> son las seleccionadas sobre el catálogo GLOBAL, en el orden del catálogo.
/// </summary>
internal sealed record PreferenciaColumnasExcelDto(
    [property: JsonPropertyName("guardada")] bool Guardada,
    [property: JsonPropertyName("columnas")] IReadOnlyList<string> Columnas,
    [property: JsonPropertyName("actualizada_en")] DateTimeOffset? ActualizadaEn,
    [property: JsonPropertyName("catalogo")] IReadOnlyList<GrupoColumnasExcelDto> Catalogo);

/// <summary>Grupo del catálogo: <c>FIJAS</c>, código de fuente o <c>SIN_FUENTE</c>.</summary>
internal sealed record GrupoColumnasExcelDto(
    [property: JsonPropertyName("grupo")] string Grupo,
    [property: JsonPropertyName("titulo")] string Titulo,
    [property: JsonPropertyName("columnas")] IReadOnlyList<ColumnaExcelDto> Columnas);

/// <summary>Columna del catálogo: código estable y título sin prefijo de fuente.</summary>
internal sealed record ColumnaExcelDto(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("titulo")] string Titulo);

/// <summary>Cuerpo del PUT: las columnas seleccionadas (1..200 códigos del catálogo).</summary>
internal sealed record GuardarColumnasRequest([property: JsonPropertyName("columnas")] IReadOnlyList<string?>? Columnas);

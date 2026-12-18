using System.Text.Json.Serialization;

namespace Flit.Diagnostico.Api.Modulos.Saneamiento;

/// <summary>
/// Saneamiento de un vehículo para la compañía (plan §6.3, §3.5; HU #14576 AC26). Tipo separado del de FLIT (SP-15): nunca trae
/// <c>usuario_id</c>, quién tomó, cerró o anuló, la referencia del almacén, el sha256 ni quién subió la evidencia. <c>version</c> es el
/// <c>xmin</c> del saneamiento. El historial no trae <c>RENGLON_ACTUALIZADO</c> ni <c>OBSERVACION_EDITADA</c> y su actor es
/// <c>COMPANIA</c> o <c>FLIT</c>.
/// </summary>
public sealed record SaneamientoClienteDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("version")] uint Version,
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("solicitado_en")] DateTimeOffset SolicitadoEn,
    [property: JsonPropertyName("solicitado_por_mi")] bool SolicitadoPorMi,
    [property: JsonPropertyName("tomado_en")] DateTimeOffset? TomadoEn,
    [property: JsonPropertyName("cerrado_en")] DateTimeOffset? CerradoEn,
    [property: JsonPropertyName("motivo_cierre")] string? MotivoCierre,
    [property: JsonPropertyName("motivo_anulacion")] string? MotivoAnulacion,
    [property: JsonPropertyName("observacion_flit")] string? ObservacionFlit,
    [property: JsonPropertyName("renglones")] IReadOnlyList<RenglonClienteDto> Renglones,
    [property: JsonPropertyName("historial")] IReadOnlyList<EventoClienteDto> Historial,
    [property: JsonPropertyName("reconsulta")] ReconsultaSaneamientoDto? Reconsulta = null);

/// <summary>
/// Reconsulta de las fuentes con novedad al marcar (HU #14810, ADR-0095). No cambia celdas, semáforo, dictamen ni estado del lote. El
/// agregado: EN_CURSO si alguna fuente sigue en curso; si no, NO_CONFIRMADO si alguna; si no, NO_SANEADO si alguna; si no, SANEADO.
/// <c>terminada_en</c> es el mayor cierre cuando ninguna sigue en curso. Una fuente EN_CURSO con <c>vence_en</c> pasado sale
/// NO_CONFIRMADO / VENCIDA. Nunca trae <c>payload_parcial</c>, <c>trabajo_id</c> ni <c>intentos_auto</c> (SP-4): estos records no
/// tienen dónde ponerlos.
/// </summary>
public sealed record ReconsultaSaneamientoDto(
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("iniciada_en")] DateTimeOffset IniciadaEn,
    [property: JsonPropertyName("vence_en")] DateTimeOffset VenceEn,
    [property: JsonPropertyName("terminada_en")] DateTimeOffset? TerminadaEn,
    [property: JsonPropertyName("fuentes")] IReadOnlyList<ReconsultaFuenteDto> Fuentes);

/// <summary>
/// Una fuente de la reconsulta: la fuente de saneamiento, la celda donde se pinta (RUNT para SOAT y RTM), su estado y, solo con
/// NO_CONFIRMADO, el motivo (<c>REINTENTOS_AGOTADOS</c>, <c>ERROR_DEFINITIVO</c>, <c>DESDE_CACHE</c>, <c>VENCIDA</c>, <c>CANCELADA</c>).
/// </summary>
public sealed record ReconsultaFuenteDto(
    [property: JsonPropertyName("fuente")] string Fuente,
    [property: JsonPropertyName("celda")] string Celda,
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("motivo")] string? Motivo);

/// <summary>Un renglón no quitado del saneamiento, para la compañía. <c>version</c> es su <c>xmin</c>.</summary>
public sealed record RenglonClienteDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("version")] uint Version,
    [property: JsonPropertyName("fuente")] string Fuente,
    [property: JsonPropertyName("hallazgo")] string? Hallazgo,
    [property: JsonPropertyName("descripcion")] string? Descripcion,
    [property: JsonPropertyName("automatico")] bool Automatico,
    [property: JsonPropertyName("resultado")] string Resultado,
    [property: JsonPropertyName("nota")] string? Nota,
    [property: JsonPropertyName("evidencia")] EvidenciaClienteDto? Evidencia);

/// <summary>La evidencia de un renglón: solo nombre, tamaño e instante de carga (§6.3).</summary>
public sealed record EvidenciaClienteDto(
    [property: JsonPropertyName("nombre")] string Nombre,
    [property: JsonPropertyName("tamano")] long Tamano,
    [property: JsonPropertyName("subida_en")] DateTimeOffset SubidaEn);

/// <summary>Un evento del historial para la compañía: actor genérico, sin usuario.</summary>
public sealed record EventoClienteDto(
    [property: JsonPropertyName("evento")] string Evento,
    [property: JsonPropertyName("ocurrido_en")] DateTimeOffset OcurridoEn,
    [property: JsonPropertyName("actor")] string Actor,
    [property: JsonPropertyName("fuente")] string? Fuente,
    [property: JsonPropertyName("motivo")] string? Motivo);

/// <summary>Respuesta del masivo <c>POST /saneamientos/solicitudes</c> (§6.1): cuántos se solicitaron y los omitidos con su motivo, en el orden pedido.</summary>
public sealed record SolicitudesSaneamientoDto(
    [property: JsonPropertyName("solicitados")] int Solicitados,
    [property: JsonPropertyName("omitidos")] IReadOnlyList<OmitidoSaneamientoDto> Omitidos,
    [property: JsonPropertyName("reconsultas_lanzadas")] int ReconsultasLanzadas = 0);

/// <summary>Vehículo omitido del masivo: <c>NO_TERMINADO</c>, <c>YA_SOLICITADO</c> o <c>NO_ENCONTRADO</c> (este último también si el usuario no lo ve).</summary>
public sealed record OmitidoSaneamientoDto(
    [property: JsonPropertyName("vehiculo_id")] Guid VehiculoId,
    [property: JsonPropertyName("motivo")] string Motivo);

/// <summary>
/// El saneamiento en cada fila de la grilla del lote (§6.1, AC35): estado del no anulado (null si no hay), si se puede marcar y por
/// qué no (<c>NO_TERMINADO</c> o <c>YA_SOLICITADO</c>).
/// </summary>
public sealed record SaneamientoFilaDto(
    [property: JsonPropertyName("estado")] string? Estado,
    [property: JsonPropertyName("elegible")] bool Elegible,
    [property: JsonPropertyName("motivo_no_elegible")] string? MotivoNoElegible,
    [property: JsonPropertyName("reconsulta")] ReconsultaSaneamientoDto? Reconsulta = null);

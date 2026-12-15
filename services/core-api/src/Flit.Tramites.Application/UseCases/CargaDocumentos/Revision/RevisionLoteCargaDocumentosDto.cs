namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;

/// <summary>Opción de tipo que el usuario puede elegir para un archivo de un trámite: un faltante cargable o una bolsa.</summary>
public sealed record OpcionTipoRevisionDto(string DocTipo, string Label, bool Obligatorio, bool EsBolsa);

/// <summary>Lo que el trámite ya tiene del mismo tipo que el archivo (opción C).</summary>
/// <param name="Reemplazable"><c>false</c> si lo cargó el cliente externo (FLITO): gana quien carga primero, nunca se reemplaza.</param>
public sealed record ConflictoRevisionDto(Guid AdjuntoId, string NombreArchivo, bool EsFlito, bool Reemplazable);

/// <summary>Veredicto de lectura automática del archivo (sin el JSON crudo, que es dato personal y no sale de la base).</summary>
public sealed record OcrRevisionDto(string Estado, bool? Ok, string? Mensaje);

/// <summary>Un archivo de la revisión con todo lo que la ventana necesita para pintar la fila y sus controles.</summary>
/// <param name="OrigenTipo"><c>nombre</c>, <c>ocr</c>, <c>manual</c> (lo eligió la persona) o <c>ninguno</c>.</param>
/// <param name="Marcado">Estado efectivo de la casilla: la decisión de la persona o, sin ella, el marcado por defecto.</param>
/// <param name="Marcable"><c>false</c> = la casilla va deshabilitada (con <paramref name="MotivoCodigo"/> explicando por qué).</param>
/// <param name="Reemplazar"><c>true</c> si está marcado y hay un adjunto del mismo tipo que se reemplaza.</param>
/// <param name="EsError"><c>true</c> = el análisis falló (archivo dañado, ausente o fallo técnico); no se puede cambiar.</param>
/// <param name="PuedeElegirTipo">Se ofrece el selector «Elegir tipo» (opciones en el trámite: <c>opcionesTipo</c>).</param>
/// <param name="PuedeElegirTramite">Se ofrece «Asignar a trámite» (opciones: <c>tramites</c> de la revisión).</param>
/// <param name="OcrStatus">Veredicto OCR (<c>verified</c>/<c>rejected</c>/<c>skipped</c>); <c>skipped</c> también si se cambió el trámite o el tipo (no se reverificó).</param>
/// <param name="OcrReason">Motivo cerrado del catálogo del adjunto (<c>vin_mismatch</c>, <c>tipo_invalido</c>…) o <c>null</c>.</param>
public sealed record ItemRevisionDto(
    Guid ArchivoId,
    string Nombre,
    long TamanoBytes,
    string Mimetype,
    string? Carpeta,
    Guid? InstanceId,
    string? DocTipo,
    string OrigenTipo,
    bool Marcado,
    bool Marcable,
    bool Reemplazar,
    string? MotivoCodigo,
    string? Motivo,
    bool EsError,
    ConflictoRevisionDto? Conflicto,
    OcrRevisionDto Ocr,
    string? OcrStatus,
    string? OcrReason,
    bool PuedeElegirTipo,
    bool PuedeElegirTramite);

/// <summary>Aviso del grupo (hoy: <c>prenda_sin_decision</c>).</summary>
public sealed record AvisoRevisionDto(string Codigo, string Mensaje);

/// <summary>Grupo de la revisión: un trámite del conjunto congelado con sus archivos.</summary>
public sealed record TramiteRevisionDto(
    Guid InstanceId,
    string Id,
    string? Placa,
    string ProcedureId,
    string? Vin,
    bool Editable,
    IReadOnlyList<FaltanteDocumentalDto> Faltantes,
    IReadOnlyList<OpcionTipoRevisionDto> OpcionesTipo,
    IReadOnlyList<AvisoRevisionDto> Avisos,
    IReadOnlyList<ItemRevisionDto> Archivos);

public sealed record ResumenRevisionDto(
    int ArchivosTotal,
    int Marcados,
    int Desmarcados,
    int SinAsignar,
    int ConError,
    int YaCargados,
    int Reemplazos,
    int TramitesConMarcados);

/// <summary>Contrato de <c>GET /lotes/{id}/revision</c>.</summary>
public sealed record RevisionLoteCargaDocumentosDto(
    Guid Id,
    string Estado,
    bool OcrHabilitado,
    ResumenRevisionDto Resumen,
    IReadOnlyList<TramiteRevisionDto> Tramites,
    IReadOnlyList<ItemRevisionDto> SinAsignar);

/// <summary>Contrato de la respuesta de <c>PATCH /lotes/{id}/revision</c>: los archivos cambiados, ya reevaluados, y el resumen.</summary>
public sealed record DecisionesGuardadasDto(IReadOnlyList<ItemRevisionDto> Actualizados, ResumenRevisionDto Resumen);

/// <summary>Resultado de una operación de revisión: el valor o un error de negocio con código estable.</summary>
public sealed record ResultadoRevision<T>(T? Valor, CargaDocumentosError? Error) where T : class
{
    public bool Ok => Error is null;

    public static ResultadoRevision<T> Exito(T valor) => new(valor, null);

    public static ResultadoRevision<T> Falla(string codigo, string mensaje) => new(null, new CargaDocumentosError(codigo, mensaje));
}

/// <summary>Decisión de un archivo tal como la envía el cliente; <c>null</c> en un campo = no cambia.</summary>
/// <param name="Incluir">Marcar (<c>true</c>) o desmarcar (<c>false</c>). Marcar un «ya cargado» implica reemplazarlo.</param>
/// <param name="DocTipo">Tipo elegido: un faltante cargable del trámite o una bolsa (<c>otro</c>, <c>anexos_generales</c>).</param>
/// <param name="InstanceId">Trámite elegido: debe ser uno del conjunto congelado del lote.</param>
/// <param name="Reemplazar"><c>true</c> = reemplazar el adjunto existente (implica marcar); nunca con lo cargado por FLITO.</param>
public sealed record DecisionRevisionEntrada(Guid ArchivoId, bool? Incluir, string? DocTipo, Guid? InstanceId, bool? Reemplazar);

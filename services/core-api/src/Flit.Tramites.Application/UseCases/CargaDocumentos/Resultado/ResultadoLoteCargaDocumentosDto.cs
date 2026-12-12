namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Resultado;

/// <summary>Estados de un archivo en el resultado.</summary>
public static class ResultadoArchivoEstado
{
    public const string Cargado = "cargado";
    public const string NoCargado = "no_cargado";
}

/// <summary>Lo que le queda a un trámite: sin faltantes obligatorios, con faltantes, o ya no admite cambios (no se puede afirmar «Completo»).</summary>
public static class ResultadoTramiteSituacion
{
    public const string Completo = "completo";
    public const string FaltanDocumentos = "faltan_documentos";
    public const string NoEditable = "no_editable";
}

/// <summary>Cifras del resultado. <c>Reemplazados</c> = archivos adjuntados con la marca de reemplazo (<c>decision_replace</c>, HU 3.5); también cuentan en <c>Cargados</c>.</summary>
public sealed record ResumenResultadoLoteDto(
    int Cargados, int NoCargados, int Reemplazados, int Tramites, int TramitesCompletos, int TramitesConFaltantes);

/// <summary>Archivo del resultado. El nombre es del dueño del lote; nunca va a registros ni auditoría.</summary>
public sealed record ArchivoResultadoDto(
    Guid ArchivoId,
    string Nombre,
    Guid? InstanceId,
    string? TramiteId,
    string? Placa,
    string? DocTipo,
    string? DocTipoEtiqueta,
    string Estado,
    string? MotivoCodigo,
    string? Motivo,
    bool Reemplazado = false);

/// <param name="PendienteEnTramite"><c>true</c> = no se carga en lote (prenda sin acreedor, entidad…): «se completa en el trámite».</param>
public sealed record FaltanteResultadoDto(
    string DocTipo, string Etiqueta, bool Obligatorio, bool PendienteEnTramite, string? Texto);

public sealed record TramiteResultadoDto(
    Guid InstanceId,
    string TramiteId,
    string? Placa,
    string ProcedureId,
    int Cargados,
    int NoCargados,
    IReadOnlyList<ArchivoResultadoDto> ArchivosCargados,
    IReadOnlyList<ArchivoResultadoDto> ArchivosNoCargados,
    string Situacion,
    string? SituacionTexto,
    IReadOnlyList<FaltanteResultadoDto> Faltantes);

/// <summary>Contrato de <c>GET /lotes/{id}/resultado</c> (<c>ResultadoLoteCargaDocumentos</c> en el OpenAPI).</summary>
public sealed record ResultadoLoteCargaDocumentosDto(
    Guid LoteId,
    string Estado,
    DateTimeOffset? TerminadoEn,
    DateTimeOffset? ExpiraEn,
    ResumenResultadoLoteDto Resumen,
    IReadOnlyList<TramiteResultadoDto> PorTramite,
    IReadOnlyList<ArchivoResultadoDto> PorArchivo);

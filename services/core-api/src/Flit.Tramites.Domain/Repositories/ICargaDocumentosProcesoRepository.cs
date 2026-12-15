using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>Archivo reclamado por el worker junto con su lote (con el <c>TenantId</c> y la DEK).</summary>
public sealed record ArchivoLoteReclamado(CargaDocumentosBatch Lote, CargaDocumentosFile Archivo);

/// <summary>Resultado del análisis de un archivo, listo para persistir (HU #15001).</summary>
/// <param name="TargetInstanceId">Trámite destino resuelto; <c>null</c> = sin asignar.</param>
/// <param name="DocTipo">Tipo propuesto; <c>null</c> = sin tipo.</param>
/// <param name="DocTipoSource"><c>nombre</c> u <c>ocr</c> (el <c>manual</c> lo fija la revisión).</param>
/// <param name="MotivoCodigo">Uno de <see cref="CargaDocumentosMotivos"/>; <c>null</c> = sin reparos (queda marcado por defecto).</param>
/// <param name="OcrState">Uno de <see cref="CargaDocumentosOcrEstado"/>.</param>
/// <param name="OcrDataJson">JSON crudo del OCR (datos personales; HU 3.2); <c>null</c> mientras no haya OCR.</param>
public sealed record ResultadoAnalisisArchivo(
    Guid? TargetInstanceId,
    string? DocTipo,
    string? DocTipoSource,
    string? MotivoCodigo,
    string OcrState,
    bool? OcrOk = null,
    string? OcrDataJson = null,
    string? OcrMessage = null,
    string? AssignSource = null);

/// <summary>Lote cuyo análisis terminó y pasó a <c>listo_revision</c>.</summary>
public sealed record LoteAnalisisCerrado(
    Guid LoteId, Guid TenantId, Guid? RequestedByUserId, int Archivos, int Analizados, int ConError);

/// <summary>
/// Épica #14676 (HU #15001, ADR-0100 / ADR-0070) — puerto del WORKER de análisis del lote: reclamo por archivo con
/// <c>FOR UPDATE SKIP LOCKED</c> y lease, persistencia del análisis con sus contadores en UNA transacción, reintento y cierre del
/// lote. El worker no tiene JWT: el reclamo recorre todas las compañías (es su trabajo) pero TODO lo que sigue lleva el
/// <c>tenant_id</c> y el <c>batch_id</c> del archivo reclamado, nunca el de otra entrada.
/// </summary>
public interface ICargaDocumentosProcesoRepository
{
    /// <summary>
    /// <c>subiendo → en_cola</c> (idempotente: un lote que ya salió de <c>subiendo</c> devuelve su estado actual). Del dueño y de
    /// su compañía. <c>false</c> en <see cref="IniciarLoteCargaEstado.SinArchivos"/> deja el lote como estaba.
    /// </summary>
    Task<IniciarLoteCargaEstado> IniciarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>
    /// Reclama el siguiente archivo pendiente (o con lease vencido) de un lote <c>en_cola</c>/<c>analizando</c>, con equidad entre
    /// lotes (el menos atendido primero). Pasa el lote <c>en_cola → analizando</c>. <c>null</c> si no hay nada.
    /// </summary>
    Task<ArchivoLoteReclamado?> ReclamarSiguienteArchivoAsync(
        string reclamante, int leaseSegundos, CancellationToken ct = default);

    /// <summary>
    /// Guarda el análisis (<c>analizando → analizado</c>) y suma <c>analyzed_count</c> en la misma transacción. Solo si el archivo
    /// sigue <c>analizando</c> en un lote activo (no cancelado, no purgado); <c>false</c> si ya estaba cerrado: no duplica contadores.
    /// </summary>
    Task<bool> GuardarAnalisisAsync(
        Guid tenantId, Guid loteId, Guid archivoId, ResultadoAnalisisArchivo resultado, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>Cierra el archivo con error (<c>analizando → error</c>) y suma <c>error_count</c>. Mismas condiciones que guardar.</summary>
    Task<bool> MarcarErrorAsync(
        Guid tenantId, Guid loteId, Guid archivoId, string codigo, short intentos, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>Devuelve el archivo a <c>pendiente</c> con <c>attempts</c> actualizado y reintento después de <paramref name="reintentoEn"/>.</summary>
    Task<bool> ReprogramarAsync(
        Guid tenantId, Guid loteId, Guid archivoId, short intentos, DateTimeOffset reintentoEn, CancellationToken ct = default);

    /// <summary>
    /// Lotes <c>en_cola</c>/<c>analizando</c> sin archivos pendientes ni en análisis → <c>listo_revision</c> (<c>ready_at</c>,
    /// <c>expires_at = ready_at + retention</c>) y auditoría <c>analisis_listo</c>. Hasta <paramref name="max"/> lotes por llamada.
    /// </summary>
    Task<IReadOnlyList<LoteAnalisisCerrado>> CerrarLotesAnalizadosAsync(
        int max, int retencionHoras, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>
    /// Trámites del conjunto congelado del lote como referencias (<c>Id</c>, <c>TenantId</c> REAL del trámite, número, placa). El OT
    /// ve trámites de varias compañías cliente: el tenant del trámite puede no ser el del lote. Se acota por el conjunto
    /// congelado del lote (<c>batch_id</c> + <c>tenant_id</c> del lote), nunca por búsqueda global.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceRef>> ObtenerReferenciasDelLoteAsync(
        Guid loteId, Guid tenantId, CancellationToken ct = default);
}

public enum IniciarLoteCargaEstado
{
    /// <summary>El lote pasó (o ya estaba) en cola o más allá.</summary>
    Iniciado,

    LoteNoEncontrado,

    /// <summary>No hay archivos que analizar.</summary>
    SinArchivos,

    /// <summary>El lote ya terminó o se canceló: no se vuelve a poner en cola.</summary>
    NoAdmite,
}

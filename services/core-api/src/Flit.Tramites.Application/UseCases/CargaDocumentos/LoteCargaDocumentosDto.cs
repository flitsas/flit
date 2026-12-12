using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

public sealed record LimitesLoteCargaDocumentosDto(int MaxAdjuntoMb, int MaxZipMb, int MaxArchivos);

/// <param name="ArchivosProcesados">Analizados + con error: el numerador del avance («40 de 100»).</param>
public sealed record AvanceLoteCargaDocumentosDto(
    int ArchivosTotal, int ArchivosAnalizados, int ArchivosConError, int TramitesTotal, int ArchivosProcesados = 0);

/// <summary>Contrato de lectura del lote (<c>LoteCargaDocumentos</c> en el OpenAPI). El canal y el tipo de principal los fija el servidor.</summary>
public sealed record LoteCargaDocumentosDto(
    Guid Id,
    string Estado,
    bool OcrHabilitado,
    int TotalTramites,
    AvanceLoteCargaDocumentosDto Avance,
    LimitesLoteCargaDocumentosDto Limites,
    string Origen,
    string Canal,
    string TipoPrincipal,
    string Confirmacion,
    DateTimeOffset CreadoEn,
    DateTimeOffset? ExpiraEn,
    DateTimeOffset? VenceSinActividadEn = null)
{
    public static LoteCargaDocumentosDto Desde(CargaDocumentosBatch lote, CargaDocumentosSettings settings, int maxZipMb) =>
        new(
            lote.Id,
            lote.Status,
            lote.OcrApplied,
            lote.TotalTramites,
            new AvanceLoteCargaDocumentosDto(lote.FilesCount, lote.AnalyzedCount, lote.ErrorCount, lote.TotalTramites, lote.AnalyzedCount + lote.ErrorCount),
            new LimitesLoteCargaDocumentosDto(
                (int)(Flit.Tramites.Application.UseCases.ProcedureInstances.AttachmentRules.MaxSizeBytes / (1024 * 1024)),
                maxZipMb,
                settings.MaxFilesPerBatch),
            lote.Origin == CargaDocumentosOrigen.PorTramite ? "porTramite" : lote.Origin,
            lote.Channel,
            lote.PrincipalType,
            lote.ConfirmationMode,
            lote.CreatedAt,
            lote.ExpiresAt,
            // Un lote sin terminar se purga por inactividad (HU #14999): la fecha en que vencería si nadie lo toca.
            lote.PurgedAt is null && lote.Status != CargaDocumentosLoteEstado.Confirmando
                && CargaDocumentosLoteEstado.Activos.Contains(lote.Status)
                ? lote.LastActivityAt.AddDays(settings.InactivityExpiryDays)
                : null);
}

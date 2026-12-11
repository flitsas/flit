namespace Flit.Tramites.Domain.Entities.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14997) — un trámite del conjunto congelado del lote (<c>tramites.carga_documentos_batch_tramites</c>). El
/// cruce del zip y los destinos se resuelven SOLO contra este conjunto, nunca contra <c>procedure_instances</c> (ADR-0100 §7).
/// </summary>
public sealed class CargaDocumentosBatchTramite
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid BatchId { get; set; }

    public Guid ProcedureInstanceId { get; set; }

    /// <summary>ID de negocio del trámite (<c>reference_number</c>): el que va en el nombre de carpeta del zip.</summary>
    public string TramiteCode { get; set; } = string.Empty;

    public string? Plate { get; set; }

    public string ProcedureId { get; set; } = string.Empty;

    public string? Vin { get; set; }

    /// <summary>ID o placa con que el canal identificó el trámite; <c>null</c> si vino por selección.</summary>
    public string? RequestedReference { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

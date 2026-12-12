using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>Un trámite del conjunto congelado del lote tal como lo ve el worker en este momento.</summary>
/// <param name="Editable"><c>false</c> si ya no admite cambios (estado o bloqueo a nivel de trámite).</param>
/// <param name="PrendasVigentes">Decisiones de prenda vigentes (0 a 2); 0 = sin decisión.</param>
/// <param name="Vin">VIN del trámite (HU #15002: el OCR del lote lo cruza con el del documento); <c>null</c> = sin dato.</param>
public sealed record TramiteContextoLote(
    ProcedureInstanceRef Ref,
    bool Editable,
    IReadOnlyList<FaltanteDocumentalDto> Faltantes,
    IReadOnlyList<DocumentoYaCargadoDto> YaCargados,
    int PrendasVigentes,
    string? Vin = null);

/// <summary>
/// Épica #14676 (HU #15001) — foto del conjunto de trámites del lote: faltantes, ya cargados y estado, calculada UNA vez por lote
/// (una carga en bloque, no una por archivo) y compartida por los archivos que se analizan.
/// </summary>
public sealed class CargaDocumentosContextoLote(Guid loteId, IReadOnlyDictionary<Guid, TramiteContextoLote> tramites)
{
    public Guid LoteId { get; } = loteId;

    public IReadOnlyDictionary<Guid, TramiteContextoLote> Tramites { get; } = tramites;

    public TramiteContextoLote? De(Guid? instanceId) =>
        instanceId is { } id && Tramites.TryGetValue(id, out var t) ? t : null;
}

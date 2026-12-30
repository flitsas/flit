using Flit.Tramites.Domain.Tramites.Cotizacion;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <param name="CurrentQuoteId">Id de la vigente que ve el usuario; null si no hay ninguna.</param>
public sealed record CotizarTramiteRequest(Guid? CurrentQuoteId);

/// <summary>
/// Cotización vigente de un trámite (contrato F4b §4). Lista cerrada: sin placa, VIN, documentos, nombres, autores ni
/// ids de las filas de tarifa (SG-15).
/// </summary>
public sealed record QuoteDto
{
    public required Guid Id { get; init; }

    public required Guid ProcedureInstanceId { get; init; }

    public required DateTimeOffset QuotedAt { get; init; }

    public required int TariffYear { get; init; }

    /// <summary>Cuándo salió de borrador el trámite; null mientras se puede recotizar.</summary>
    public required DateTimeOffset? FrozenAt { get; init; }

    public required bool CanRequote { get; init; }

    public required long TotalCop { get; init; }

    public required QuoteTransitOfficeDto? TransitOffice { get; init; }

    public required string? RuntClass { get; init; }

    public required QuoteClassDto? CanonicalClass { get; init; }

    public required long? SaleCop { get; init; }

    public required long? AppraisalCop { get; init; }

    public required bool SaleBelowAppraisal { get; init; }

    public required bool TaxOrSemaforizacionNotice { get; init; }

    public required bool HasFines { get; init; }

    /// <summary>Siempre los cinco rubros, en el orden del contrato.</summary>
    public required IReadOnlyList<QuoteLineDto> Lines { get; init; }

    public required IReadOnlyList<QuoteBreakdownDto> OrganismBreakdown { get; init; }

    public required QuoteMatrixDto? Matrix { get; init; }

    public required IReadOnlyList<QuoteAdditionalChargeDto> AdditionalCharges { get; init; }

    public required IReadOnlyList<QuoteFinesSourceDto> FinesSources { get; init; }

    public required IReadOnlyList<QuoteFineDto> Fines { get; init; }

    /// <summary>Conciliación vigente; null si no hay (EF-1).</summary>
    public required QuoteReconciliationDto? Reconciliation { get; init; }
}

public sealed record QuoteTransitOfficeDto(Guid Id, string Name);

public sealed record QuoteClassDto(Guid Id, string Code, string Name);

/// <param name="AmountCop">Null si no está calculado.</param>
/// <param name="ReasonCode">De <see cref="CotizacionMotivos"/>; null si está calculado.</param>
public sealed record QuoteLineDto(
    string Concept, string Group, string Status, long? AmountCop, string Label, string? ReasonCode, string? Warning, string Source);

public sealed record QuoteBreakdownDto(string Concept, long? AmountCop);

public sealed record QuoteMatrixDto(IReadOnlyList<QuoteClassDto> Classes, IReadOnlyList<QuoteMatrixRowDto> Rows);

public sealed record QuoteMatrixRowDto(Guid ProcedureTypeId, string Name, IReadOnlyList<QuoteMatrixCellDto> Cells);

public sealed record QuoteMatrixCellDto(Guid ClassId, long TotalCop, bool Used);

public sealed record QuoteAdditionalChargeDto(
    string Concept, string? Applies, string? ProceduresText, string ValueType, long? AmountCop, decimal? Rate);

/// <param name="Count">Null si la fuente falló, no se consultó o no dijo cuáles son.</param>
public sealed record QuoteFinesSourceDto(string Kind, string Status, string? ReasonCode, int? Count, long? AmountCop);

public sealed record QuoteFineDto(string? Number, long? AmountCop, string SourceKind)
{
    /// <summary>Sin el número, para que no llegue a un log.</summary>
    public override string ToString() => nameof(QuoteFineDto);
}

/// <summary>Sin autor (SG-14).</summary>
/// <param name="IsComparable">Corresponde a la cotización vigente.</param>
public sealed record QuoteReconciliationDto(
    Guid Id, long InvoiceAmountCop, long QuotedOrganismAmountCop, long DifferenceCop, DateTimeOffset ReconciledAt, bool IsComparable);

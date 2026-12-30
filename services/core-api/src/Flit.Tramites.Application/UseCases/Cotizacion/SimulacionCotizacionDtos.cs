using System.Text.Json;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// Cuerpo de una simulación (contrato F6 §3.1). Lleva placa y documentos: es una clase, no un record, para que su texto
/// no los muestre (SG-3).
/// </summary>
public sealed class SimularCotizacionRequest
{
    public string? Plate { get; init; }

    /// <summary>Solo existe para rechazarlo: sin él, un VIN enviado se ignoraría en silencio.</summary>
    public JsonElement? Vin { get; init; }

    public Guid? ProcedureTypeId { get; init; }

    public Guid? CompanyTenantId { get; init; }

    public decimal? SaleCop { get; init; }

    /// <summary>Null = no se sabe. Solo en Traspaso.</summary>
    public bool? SellerIsNaturalPerson { get; init; }

    /// <summary>Comprador; en los trámites que no son Traspaso, el propietario.</summary>
    public SimulacionDocumentoRequest? BuyerDocument { get; init; }

    /// <summary>Solo en Traspaso.</summary>
    public SimulacionDocumentoRequest? SellerDocument { get; init; }
}

/// <summary>Clase y no record por lo mismo que <see cref="SimularCotizacionRequest"/>.</summary>
public sealed class SimulacionDocumentoRequest
{
    public string? Type { get; init; }

    public string? Number { get; init; }
}

/// <summary>
/// Los campos de <see cref="QuoteDto"/> que tienen sentido sin trámite. Lista cerrada: sin placa, VIN, documentos ni
/// números de comparendo (CG-4 y SG-7).
/// </summary>
public sealed record QuoteSimulationDto
{
    public required DateTimeOffset SimulatedAt { get; init; }

    public required QuoteSimulationRefDto ProcedureType { get; init; }

    public required QuoteSimulationRefDto Company { get; init; }

    public required int TariffYear { get; init; }

    public required long TotalCop { get; init; }

    public required QuoteTransitOfficeDto? TransitOffice { get; init; }

    public required string? RuntClass { get; init; }

    public required QuoteClassDto? CanonicalClass { get; init; }

    public required long? SaleCop { get; init; }

    public required long? AppraisalCop { get; init; }

    public required bool SaleBelowAppraisal { get; init; }

    public required bool TaxOrSemaforizacionNotice { get; init; }

    public required bool HasFines { get; init; }

    public required IReadOnlyList<QuoteLineDto> Lines { get; init; }

    public required IReadOnlyList<QuoteBreakdownDto> OrganismBreakdown { get; init; }

    public required QuoteMatrixDto? Matrix { get; init; }

    public required IReadOnlyList<QuoteAdditionalChargeDto> AdditionalCharges { get; init; }

    public required IReadOnlyList<QuoteFinesSourceDto> FinesSources { get; init; }
}

public sealed record QuoteSimulationRefDto(Guid Id, string Name);

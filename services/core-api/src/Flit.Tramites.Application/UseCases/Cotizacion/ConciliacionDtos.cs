using System.Text.Json;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>Lo único que decide quien registra. Rubro, diferencia, fecha y autor los pone el servidor (SG-13).</summary>
/// <param name="QuoteId">Cotización vigente que ve el usuario.</param>
/// <param name="CurrentReconciliationId">Conciliación vigente que ve el usuario; null si no hay ninguna.</param>
/// <param name="InvoiceAmountCop">Pesos enteros. Se lee sin convertir: un decimal o un texto no se redondea.</param>
public sealed record ConciliarCotizacionRequest(Guid? QuoteId, Guid? CurrentReconciliationId, JsonElement InvoiceAmountCop);

/// <summary>Conciliaciones de un trámite (contrato F7 §4.1). Solo para el Super Admin.</summary>
/// <param name="BlockedReason">De <see cref="ConciliacionErrores"/>; null si se puede registrar.</param>
/// <param name="Quote">Cotización vigente; null si no hay.</param>
public sealed record ReconciliationHistoryDto(
    Guid ProcedureInstanceId,
    bool CanReconcile,
    string? BlockedReason,
    ReconciliationQuoteDto? Quote,
    IReadOnlyList<ReconciliationItemDto> Items);

/// <param name="OrganismAmountCop">Null si el rubro organismo no está calculado.</param>
public sealed record ReconciliationQuoteDto(Guid Id, DateTimeOffset QuotedAt, long? OrganismAmountCop);

/// <param name="IsComparable">Corresponde a la cotización vigente.</param>
/// <param name="ReconciledByName">Null si no se encuentra el usuario.</param>
public sealed record ReconciliationItemDto(
    Guid Id,
    Guid QuoteId,
    long InvoiceAmountCop,
    long QuotedOrganismAmountCop,
    long DifferenceCop,
    bool IsCurrent,
    bool IsComparable,
    DateTimeOffset ReconciledAt,
    string? ReconciledByName);

/// <summary>Códigos propios; los demás son de <see cref="CotizacionErrores"/>.</summary>
public static class ConciliacionErrores
{
    public const string SoloAprobado = "conciliacion_solo_aprobado";
    public const string MontoInvalido = "monto_invalido";
    public const string CotizacionAusente = "cotizacion_ausente";
    public const string OrganismoNoDisponible = "organismo_no_disponible";
}

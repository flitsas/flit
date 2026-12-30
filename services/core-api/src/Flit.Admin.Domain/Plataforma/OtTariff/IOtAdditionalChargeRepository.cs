namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Cobros adicionales vigentes de un organismo × año (HU #15316). No suman en el total.</summary>
public interface IOtAdditionalChargeRepository
{
    Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default);

    /// <summary>Nombre y código del organismo; null si no existe.</summary>
    Task<(string Name, string? Code)?> GetTransitOfficeAsync(
        Guid transitOfficeId, CancellationToken cancellationToken = default);

    Task<bool> ClassIsActiveAsync(Guid classId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OtAdditionalChargeItem>> ListCurrentAsync(
        Guid transitOfficeId, short year, CancellationToken cancellationToken = default);

    Task<OtAdditionalChargeItem> CreateAsync(
        Guid transitOfficeId,
        short year,
        OtAdditionalChargeDraft data,
        Guid actorId,
        CancellationToken cancellationToken = default);

    /// <summary>Guardar lo mismo no escribe: ni versión nueva ni origen editado.</summary>
    Task<OtAdditionalChargeItem> UpdateAsync(
        Guid transitOfficeId,
        short year,
        Guid chargeId,
        OtAdditionalChargeDraft data,
        long rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default);

    /// <summary>Retiro lógico: deja de listarse y queda en historial.</summary>
    Task RetireAsync(
        Guid transitOfficeId,
        short year,
        Guid chargeId,
        long rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default);
}

namespace Flit.Admin.Domain.Plataforma.Soat;

/// <summary>
/// Prima de renovación SOAT por año, clase y tramo — <c>admin.soat_renewal_tariffs</c> (HU #15298).
/// Una vigente por celda; retirarla es borrado lógico.
/// </summary>
public sealed class SoatRenewalTariff
{
    public Guid Id { get; set; }

    public short TariffYear { get; set; }

    public Guid VehicleTariffClassId { get; set; }

    public Guid SoatDisplacementBandId { get; set; }

    /// <summary>Pesos enteros, mínimo 1.</summary>
    public long AmountCop { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }
}

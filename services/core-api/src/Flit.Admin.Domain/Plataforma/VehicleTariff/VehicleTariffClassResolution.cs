namespace Flit.Admin.Domain.Plataforma.VehicleTariff;

/// <summary>Entrada de la cadena: clase RUNT, organismo y, si el OT nombra distinto, su denominación.</summary>
public sealed record VehicleTariffClassResolveRequest(
    string? RuntClass,
    Guid? TransitOfficeId,
    string? OtClass);

/// <summary>
/// Resultado de la cadena. Si no hay canónico usable, el consumidor deja el rubro organismo
/// en No disponible. Nunca se inventa una clase.
/// </summary>
public sealed class VehicleTariffClassResolution
{
    private VehicleTariffClassResolution(
        bool hasUsableCanonicalClass,
        Guid? vehicleTariffClassId,
        string? canonicalClassCode,
        bool organismRubroUnavailable)
    {
        HasUsableCanonicalClass = hasUsableCanonicalClass;
        VehicleTariffClassId = vehicleTariffClassId;
        CanonicalClassCode = canonicalClassCode;
        OrganismRubroUnavailable = organismRubroUnavailable;
    }

    public bool HasUsableCanonicalClass { get; }

    public Guid? VehicleTariffClassId { get; }

    public string? CanonicalClassCode { get; }

    /// <summary>Señal para el consumidor: rubro organismo No disponible.</summary>
    public bool OrganismRubroUnavailable { get; }

    public static VehicleTariffClassResolution Available(Guid vehicleTariffClassId, string canonicalClassCode) =>
        new(true, vehicleTariffClassId, canonicalClassCode, organismRubroUnavailable: false);

    public static VehicleTariffClassResolution Unavailable() =>
        new(false, null, null, organismRubroUnavailable: true);
}

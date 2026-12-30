namespace Flit.Admin.Domain.Plataforma.Soat;

/// <summary>
/// Tramo de cilindraje SOAT — <c>catalogs.soat_displacement_bands</c> (HU #15298). Catálogo global; la base
/// impide que dos tramos activos se traslapen.
/// </summary>
public sealed class SoatDisplacementBand
{
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Límite inferior, incluido.</summary>
    public int MinCc { get; set; }

    /// <summary>Límite superior, incluido. Null = sin tope.</summary>
    public int? MaxCc { get; set; }

    public bool IsActive { get; set; } = true;

    public string ExternalRefs { get; set; } = "{}";

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }
}

namespace Flit.Admin.Domain.Plataforma.FlitService;

/// <summary>
/// Servicio FLIT de una compañía por año y tipo de trámite — <c>admin.company_flit_service_tariffs</c> (HU #15297).
/// Una vigente por celda; retirarla es borrado lógico.
/// </summary>
public sealed class CompanyFlitServiceTariff
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public short TariffYear { get; set; }

    public Guid ProcedureTypeId { get; set; }

    /// <summary>Pesos enteros. 0 es válido y significa «sin costo».</summary>
    public long AmountCop { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }
}

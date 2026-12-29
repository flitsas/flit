namespace Flit.Admin.Domain.Companies.MandateSigners;

/// <summary>
/// HU #15268 — mandatario del organismo visto por una compañía. Datos mínimos a propósito (Ley 1581): no lleva
/// documento, correo ni compañías.
/// </summary>
public sealed record OrganismMandateSigner(
    Guid Id,
    Guid TransitOfficeId,
    string TransitOfficeName,
    string FullName);

/// <summary>
/// HU #15268 — consulta de SOLO LECTURA del mandatario que el organismo creó para una compañía: uno del organismo
/// (sin compañía propietaria), activo y sin baja lógica, que está asignado a la compañía (regla compañía×OT) o
/// asociado a ella en ese organismo. El mandatario general del organismo no cuenta.
///
/// <para>Es aparte de <see cref="IMandateSignerReader.ListByCompanyAsync"/>, que autoriza escrituras y solo trae
/// vínculos propietarios: nada de lo que devuelve esta consulta habilita a la compañía a modificar.</para>
/// </summary>
public interface IOrganismMandateSignerReader
{
    Task<IReadOnlyList<OrganismMandateSigner>> ListForCompanyAsync(
        Guid companyTenantId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// HU #15268 (AC3) — la compañía intenta crear o asociar un mandatario propio en un organismo que ya configuró el
/// suyo. La API responde 409 y no se guarda nada.
/// </summary>
public sealed class OrganismMandateSignerExistsException : Exception
{
    public const string Code = "mandatario_del_organismo_existente";

    public OrganismMandateSignerExistsException()
        : this([])
    {
    }

    public OrganismMandateSignerExistsException(string message)
        : base(message)
    {
        TransitOffices = [];
    }

    public OrganismMandateSignerExistsException(string message, Exception innerException)
        : base(message, innerException)
    {
        TransitOffices = [];
    }

    /// <param name="transitOffices">Organismos bloqueados (id y nombre).</param>
    public OrganismMandateSignerExistsException(IReadOnlyList<(Guid Id, string Name)> transitOffices)
        : base(MessageFor(transitOffices))
    {
        TransitOffices = transitOffices;
    }

    public IReadOnlyList<(Guid Id, string Name)> TransitOffices { get; }

    private static string MessageFor(IReadOnlyList<(Guid Id, string Name)> offices) =>
        $"Para {string.Join(", ", offices.Select(o => o.Name))} ya hay un mandatario. "
        + "Prevalece el del organismo, así que la compañía no puede configurar otro.";
}

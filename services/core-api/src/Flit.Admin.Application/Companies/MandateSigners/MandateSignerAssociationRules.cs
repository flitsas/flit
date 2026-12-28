using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;

namespace Flit.Admin.Application.Companies.MandateSigners;

/// <summary>
/// HU #13179 (Feature #13119 F7) — validación de las compañías asociadas de un mandatario al crearlo o editarlo,
/// compartida por los tres caminos de escritura (compañía, cliente hijo y OT), que confluyen en
/// <c>CreateMandateSignerHandler</c> / <c>UpdateMandateSignerHandler</c>.
///
/// <list type="bullet">
///   <item>Ficha de la compañía (origen <c>compania</c>, o <c>super_admin</c> con
///   <c>limitarAsociadasAHijas</c>): solo las hijas directas activas de esa ficha; una que no lo sea se
///   rechaza con <see cref="AssociatedCompanyOutOfScopeException"/> (403) y NO se guarda nada. El origen
///   que se persiste no cambia.</item>
///   <item>Ruta del organismo (origen <c>organismo</c> o <c>super_admin</c> sin ese límite): cualquier
///   compañía gestora activa, y además RF33: debe operar en el organismo
///   (lista efectiva de red, <see cref="OtCompanyVisibility.WholeNetwork"/>), sin exigir trámites previos.</item>
///   <item>Para todos: la compañía propia del mandatario, una inactiva o un id inexistente dan 422 con el motivo
///   por elemento.</item>
/// </list>
/// Un mandatario sin compañías asociadas es válido: aplica solo a su propia compañía.
/// </summary>
public static class MandateSignerAssociationRules
{
    public const string Field = "associatedCompanyTenantIds";

    public const string PropiaMessage = "La compañía del mandatario no se puede asociar a sí misma. Quítala de la lista.";
    public const string InactivaMessage = "Esta compañía está inactiva o bloqueada y no se puede asociar.";
    public const string InexistenteMessage = "No encontramos esta compañía. Actualiza la lista y vuelve a elegirla.";
    public const string NoOperaEnOrganismoMessage =
        "Esta compañía no puede registrar mandatarios en este organismo: no lo tiene habilitado o está inactiva.";
    public const string OrganismoAjenoMessage =
        "Solo puedes asociar compañías en los organismos donde aplica el mandatario.";

    /// <summary>Origen de configuración que identifica al Admin de Compañía (ver <c>MandateSignerOrigins</c>).</summary>
    private const string OrigenCompania = "compania";

    /// <summary>
    /// HU #15269 (HU #15268 AC3) — lanza <see cref="OrganismMandateSignerExistsException"/> (409) si un mandatario
    /// propio (con compañía propietaria) AGREGA una asociación a una compañía que ya tiene mandatario del organismo en
    /// ese organismo. Las asociaciones que ya estaban no se revisan.
    /// </summary>
    public static async Task EnsureNoOrganismSignerAsync(
        IOrganismMandateSignerReader? organismReader,
        IReadOnlyList<Guid> ownerCompanyTenantIds,
        IReadOnlyList<MandateSignerOfficeCompanies>? requested,
        IReadOnlyList<MandateSignerOfficeCompanies> persisted,
        CancellationToken cancellationToken)
    {
        if (organismReader is null || ownerCompanyTenantIds.Count == 0 || requested is null)
        {
            return;
        }

        var added = requested
            .SelectMany(o => (o.AssociatedCompanyTenantIds ?? []).Select(c => (Office: o.TransitOfficeId, Company: c)))
            .Where(p => !persisted.Any(x =>
                x.TransitOfficeId == p.Office && x.AssociatedCompanyTenantIds.Contains(p.Company)))
            .Distinct()
            .ToList();

        var blocked = new List<(Guid Id, string Name)>();
        foreach (var company in added.GroupBy(p => p.Company))
        {
            var offices = company.Select(p => p.Office).ToHashSet();
            var signers = await organismReader
                .ListForCompanyAsync(company.Key, cancellationToken).ConfigureAwait(false);
            blocked.AddRange(signers
                .Where(s => offices.Contains(s.TransitOfficeId))
                .Select(s => (s.TransitOfficeId, s.TransitOfficeName)));
        }

        if (blocked.Count > 0)
        {
            throw new OrganismMandateSignerExistsException([.. blocked.Distinct()]);
        }
    }

    /// <summary>
    /// Devuelve los errores 422 (vacío si todo es válido) o lanza <see cref="AssociatedCompanyOutOfScopeException"/>.
    /// Sin servicio inyectado (constructores antiguos de los handlers) no se valida.
    /// </summary>
    public static async Task<List<MandateSignerValidationError>> ValidateAsync(
        IMandatarioAssociableCompanies? service,
        IMandateSignerReader reader,
        IReadOnlyList<MandateSignerOfficeCompanies>? officeCompanies,
        IReadOnlyList<Guid> ownerCompanyTenantIds,
        IReadOnlyCollection<Guid> mandatarioOfficeIds,
        string configuredByScope,
        CancellationToken cancellationToken,
        bool limitarAsociadasAHijas = false)
    {
        var errors = new List<MandateSignerValidationError>();
        if (service is null || officeCompanies is null)
        {
            return errors;
        }

        var candidates = officeCompanies
            .SelectMany(o => o.AssociatedCompanyTenantIds ?? [])
            .Distinct()
            .ToList();

        foreach (var entry in officeCompanies.Where(o => !mandatarioOfficeIds.Contains(o.TransitOfficeId)))
        {
            if ((entry.AssociatedCompanyTenantIds ?? []).Count > 0)
            {
                errors.Add(new MandateSignerValidationError(
                    Field, OrganismoAjenoMessage, entry.TransitOfficeId.ToString()));
            }
        }

        if (candidates.Count == 0)
        {
            return errors;
        }

        // La ficha (Admin de Compañía o Super Admin) limita a las hijas. El origen guardado no decide el alcance:
        // en la ruta del organismo el Super Admin también queda como super_admin y sigue viendo el catálogo.
        var porFicha = limitarAsociadasAHijas
            || string.Equals(configuredByScope, OrigenCompania, StringComparison.Ordinal);
        Guid? scope = porFicha && ownerCompanyTenantIds.Count > 0 ? ownerCompanyTenantIds[0] : null;

        var rechazos = await service
            .RejectionsAsync(scope, ownerCompanyTenantIds, candidates, cancellationToken)
            .ConfigureAwait(false);

        // 403 primero: nada de lo demás se revela ni se guarda si alguna compañía está fuera del alcance.
        if (rechazos.Values.Any(r => r == AssociableCompanyRejections.FueraDeAlcance))
        {
            throw new AssociatedCompanyOutOfScopeException();
        }

        foreach (var (id, motivo) in rechazos)
        {
            errors.Add(new MandateSignerValidationError(Field, MessageFor(motivo), id.ToString()));
        }

        if (!porFicha)
        {
            await AddOperaEnOrganismoErrorsAsync(errors, reader, officeCompanies, rechazos.Keys.ToHashSet(), cancellationToken)
                .ConfigureAwait(false);
        }

        return errors;
    }

    /// <summary>RF33 (se conserva): el OT solo asocia compañías que operan en el organismo.</summary>
    private static async Task AddOperaEnOrganismoErrorsAsync(
        List<MandateSignerValidationError> errors,
        IMandateSignerReader reader,
        IReadOnlyList<MandateSignerOfficeCompanies> officeCompanies,
        HashSet<Guid> yaRechazadas,
        CancellationToken cancellationToken)
    {
        foreach (var entry in officeCompanies)
        {
            var pendientes = (entry.AssociatedCompanyTenantIds ?? []).Distinct().Where(id => !yaRechazadas.Contains(id)).ToList();
            if (pendientes.Count == 0)
            {
                continue;
            }

            var opera = (await reader
                    .ListOtCompaniesAsync(entry.TransitOfficeId, OtCompanyVisibility.WholeNetwork, cancellationToken)
                    .ConfigureAwait(false))
                .Where(c => c.IsEnabled && c.IsActive)
                .Select(c => c.CompanyTenantId)
                .ToHashSet();

            foreach (var id in pendientes.Where(id => !opera.Contains(id)))
            {
                errors.Add(new MandateSignerValidationError(Field, NoOperaEnOrganismoMessage, id.ToString()));
            }
        }
    }

    private static string MessageFor(string motivo) => motivo switch
    {
        AssociableCompanyRejections.CompaniaPropia => PropiaMessage,
        AssociableCompanyRejections.CompaniaInactiva => InactivaMessage,
        _ => InexistenteMessage,
    };
}

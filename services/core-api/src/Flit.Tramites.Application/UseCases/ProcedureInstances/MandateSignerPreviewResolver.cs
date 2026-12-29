using Flit.Tramites.Application.Documents;
using Flit.Tramites.Domain.Integration;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// HU #15263 — puerta pública, de solo lectura, a la MISMA resolución del firmante que usan la pantalla, el PDF y la
/// aprobación (<see cref="MandateSignerPrelacionLoader"/>), sin trámite: sin elección del OT ni firmante guardado. La
/// usan la vista previa y las vistas de solo lectura del Mandatario de FLIT, que dice cuál aplicar (o ninguno).
/// </summary>
public static class MandateSignerPreviewResolver
{
    public static async Task<(MandateSignerResolution Resolution, MandateSignerPrelacion Prelacion)> ResolveAsync(
        IMandateSignerDirectory directory,
        ISignatureVaultPolicy? vaultPolicy,
        Guid transitOfficeId,
        Guid companyTenantId,
        MandateOtConfig? config,
        MandateSignerCandidate? mandatarioFlit,
        CancellationToken cancellationToken)
    {
        var (prelacion, _) = await MandateSignerPrelacionLoader
            .ResolveConFlitAsync(
                directory, vaultPolicy, transitOfficeId, companyTenantId, nitMandante: null, config,
                eleccionOt: null, guardado: null, mandatarioFlit, cancellationToken)
            .ConfigureAwait(false);
        return (MandateSignerPrelacionLoader.Decidir(prelacion, approvingUserId: null), prelacion);
    }
}

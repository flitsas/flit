using Flit.Tramites.Application.Documents;
using Flit.Tramites.Domain.Integration;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// HU #15263 — puerta pública, de solo lectura, a la MISMA resolución del firmante que usan la pantalla, el PDF y la
/// aprobación (<see cref="MandateSignerPrelacionLoader"/>), sin trámite: sin elección del OT ni firmante guardado. La
/// usa la vista previa de las asignaciones del Mandatario de FLIT.
/// </summary>
public static class MandateSignerPreviewResolver
{
    public static async Task<(MandateSignerResolution Resolution, MandateSignerPrelacion Prelacion)> ResolveAsync(
        IMandateSignerDirectory directory,
        ISignatureVaultPolicy? vaultPolicy,
        Guid transitOfficeId,
        Guid companyTenantId,
        MandateOtConfig? config,
        CancellationToken cancellationToken)
    {
        var (prelacion, _) = await MandateSignerPrelacionLoader
            .ResolveAsync(
                directory, vaultPolicy, transitOfficeId, companyTenantId, nitMandante: null, config,
                eleccionOt: null, guardado: null, cancellationToken)
            .ConfigureAwait(false);
        return (MandateSignerPrelacionLoader.Decidir(prelacion, approvingUserId: null), prelacion);
    }
}

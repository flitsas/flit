using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Identity;

namespace Flit.Admin.Application.Companies.MandateSigners.FlitSigners;

public enum ResendFlitMandateSignerIdentityOutcome
{
    /// <summary>Se lanzó una validación nueva y el enlace salió al correo del mandatario.</summary>
    Sent,

    /// <summary>El proveedor falló de forma transitoria: la validación nueva quedó encolada para reintento.</summary>
    Queued,

    /// <summary>No existe, no es de FLIT o está inactiva (404).</summary>
    NotFound,

    /// <summary>La identidad está aprobada y vigente: no se lanza otra (409).</summary>
    IdentidadYaAprobada,

    /// <summary>El ambiente no tiene la compañía Plataforma (tipo FLIT) activa (409).</summary>
    SinPlataforma,

    /// <summary>El proveedor rechazó el envío de forma definitiva (502).</summary>
    ProveedorError,
}

public sealed record ResendFlitMandateSignerIdentityResult(
    ResendFlitMandateSignerIdentityOutcome Outcome,
    Guid? ValidationId = null,
    string? IdentityStatus = null,
    IReadOnlyList<FlitMandateSignerCompanyName>? Companies = null);

/// <summary>
/// HU #15259 — «Reenviar validación» del Mandatario de FLIT: un solo enlace y un solo estado para la persona, sin importar
/// cuántas compañías tenga asociadas. La validación nace en la compañía Plataforma (tipo FLIT). Se ofrece mientras la
/// identidad no esté aprobada y vigente; a diferencia de los demás mandatarios (HU #14788), una aprobada cuyo rango terminó
/// deja de contar como aprobada y sí admite el reenvío.
/// </summary>
public sealed class ResendFlitMandateSignerIdentityHandler(
    IMandateSignerReader reader,
    IFlitMandateSignerStore store,
    IMandateSignerIdentityLauncher launcher)
{
    public async Task<ResendFlitMandateSignerIdentityResult> HandleAsync(
        Guid mandateSignerId, CancellationToken cancellationToken = default)
    {
        var signer = await reader.GetByIdAsync(mandateSignerId, cancellationToken).ConfigureAwait(false);
        if (signer is not { IsFlit: true, IsActive: true }
            || string.IsNullOrWhiteSpace(signer.DocumentNumber)
            || string.IsNullOrWhiteSpace(signer.Email))
        {
            return new(ResendFlitMandateSignerIdentityOutcome.NotFound);
        }

        if (signer.IdentityStatus == AdminIdentityVigencia.Valid)
        {
            return new(ResendFlitMandateSignerIdentityOutcome.IdentidadYaAprobada);
        }

        if (await store.GetPlatformTenantIdAsync(cancellationToken).ConfigureAwait(false) is not { } tenantId)
        {
            return new(ResendFlitMandateSignerIdentityOutcome.SinPlataforma);
        }

        var launch = await launcher
            .LaunchAsync(
                new MandateSignerIdentityLaunchRequest(
                    signer.Id, tenantId, signer.DocumentType, signer.DocumentNumber.Trim(), signer.FullName,
                    signer.Email.Trim()),
                cancellationToken)
            .ConfigureAwait(false);
        if (launch.Outcome == MandateSignerIdentityLaunchOutcome.Failed)
        {
            return new(ResendFlitMandateSignerIdentityOutcome.ProveedorError);
        }

        var current = await reader.GetByIdAsync(mandateSignerId, cancellationToken).ConfigureAwait(false);
        var companies = await store.ListCompanyNamesAsync(mandateSignerId, cancellationToken).ConfigureAwait(false);
        return new(
            launch.Outcome == MandateSignerIdentityLaunchOutcome.Queued
                ? ResendFlitMandateSignerIdentityOutcome.Queued
                : ResendFlitMandateSignerIdentityOutcome.Sent,
            launch.ValidationId,
            current?.IdentityStatus,
            companies);
    }
}

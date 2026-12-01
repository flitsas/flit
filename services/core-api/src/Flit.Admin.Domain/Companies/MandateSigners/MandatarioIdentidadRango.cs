namespace Flit.Admin.Domain.Companies.MandateSigners;

/// <summary>
/// HU #14788 — decide si la identidad aprobada de un mandatario vence con el fin de su vigencia por rango. Punto único: lo
/// consultan todos los lectores de mandatarios (listados, ficha, directorio de trámites) antes de resolver la identidad, para que
/// vean lo mismo. La fecha de fin NO se guarda: se toma del rango ACTUAL del mandatario cada vez que se lee.
/// </summary>
public static class MandatarioIdentidadRango
{
    /// <summary>
    /// Último día de la identidad (incluido, hora de Colombia), o <c>null</c> si la identidad no vence con el rango. Solo aplica a la
    /// Persona natural que firma con validación de identidad (forma <c>biometria</c>, o legado sin forma y sin baúl) y vigencia por
    /// rango; la vigencia fija, la persona jurídica, el formato en blanco y la firma del baúl no vencen su identidad.
    /// </summary>
    public static DateOnly? FinDeIdentidad(
        string? signerModel,
        string? signatureMethod,
        bool hasVaultSignature,
        string? validityKind,
        DateOnly? validTo)
    {
        if (signerModel != MandateSignerModels.Natural
            || validityKind != MandateValidityKinds.Range
            || validTo is null)
        {
            return null;
        }

        var metodo = signatureMethod
            ?? (hasVaultSignature ? MandateSignatureMethods.Baul : MandateSignatureMethods.Biometria);

        return metodo == MandateSignatureMethods.Biometria ? validTo : null;
    }
}

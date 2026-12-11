using System.Globalization;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances.ManualCapture;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Consulta de una imagen de una validación (cualquier proveedor): <paramref name="Kind"/> ∈ rostro|anverso|reverso|firma (o face|front|back|signature).</summary>
public sealed record GetProviderImageQuery(Guid ValidationId, string Kind, Guid ConsultedByUserId);

/// <summary>
/// HU #14951 (Feature #14943) — entrega una imagen (rostro, anverso, reverso o firma) de una validación de identidad, sea del
/// certificado Kyverum (prevalidación o validación de trámite) o de la captura manual, con un contrato uniforme. Los bytes salen
/// SOLO por el endpoint autenticado del Super Admin (el rol lo exige el endpoint); nunca una URL ni la ruta del storage.
/// Audita cada entrega con <c>manual_imagenes_consultadas</c> (<c>recurso=imagen:&lt;kind&gt;; origen=&lt;proveedor&gt;</c>), sin PII
/// ni rutas. Lee del mismo <see cref="IAttachmentStorage"/> que los documentos del trámite.
/// <para>Errores: <c>not_found</c> (404): kind inválido, validación inexistente o sin esa imagen.</para>
/// </summary>
public sealed class GetProviderImageHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    IIdentityValidationAuditLog audit)
{
    public const string NoEncontrada = "not_found";

    private const long MaxBytes = ManualCaptureImages.MaxImageBytes;

    /// <summary>Kinds del contrato (los mismos de <c>manual-images</c>) y sus alias en inglés.</summary>
    public static string? NormalizeKind(string? kind) =>
        kind?.Trim().ToLowerInvariant() switch
        {
            ManualImageKinds.Rostro or "face" => ManualImageKinds.Rostro,
            ManualImageKinds.Anverso or "front" => ManualImageKinds.Anverso,
            ManualImageKinds.Reverso or "back" => ManualImageKinds.Reverso,
            ManualImageKinds.Firma or "signature" => ManualImageKinds.Firma,
            _ => null,
        };

    public async Task<(ManualImageContent? Result, string? Error)> HandleAsync(
        GetProviderImageQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var kind = NormalizeKind(query.Kind);
        if (kind is null)
            return (null, NoEncontrada);

        var v = await repo.GetBiometricByIdAsync(query.ValidationId, ct).ConfigureAwait(false);
        var path = v is null ? null : PathOf(v, kind);
        if (v is null || string.IsNullOrWhiteSpace(path))
            return (null, NoEncontrada);

        var bytes = await ReadAsync(path, ct).ConfigureAwait(false);
        if (bytes is null)
            return (null, NoEncontrada);

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.ManualImagenesConsultadas, IdentityValidationAuditOutcomes.Ok,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id, PartyRole: v.PartyRole,
            Message: $"El usuario {query.ConsultedByUserId} consultó una imagen de la validación.",
            Detail: string.Create(
                CultureInfo.InvariantCulture,
                $"usuario={query.ConsultedByUserId}; recurso=imagen:{kind}; origen={v.Provider}")), ct)
            .ConfigureAwait(false);

        return (new ManualImageContent(bytes, ManualCaptureImages.ContentType(ManualCaptureImages.Detect(bytes))), null);
    }

    /// <summary>
    /// Ruta de la imagen. En una validación manual solo cuenta la captura del ciclo actual (pendiente de revisión, aprobada o
    /// rechazada), igual que <c>manual-images</c>: en <c>manual_activo</c> las rutas son de un ciclo anterior.
    /// </summary>
    private static string? PathOf(ProcedureInstanceBiometricValidation v, string kind)
    {
        if (string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.Ordinal)
            && v.Status is not (BiometricEstados.PendienteRevisionManual or BiometricEstados.Aprobado or BiometricEstados.Rechazado))
            return null;

        return kind switch
        {
            ManualImageKinds.Rostro => v.FacePhotoPath,
            ManualImageKinds.Anverso => v.IdFrontPhotoPath,
            ManualImageKinds.Reverso => v.IdBackPhotoPath,
            ManualImageKinds.Firma => v.SignatureImagePath,
            _ => null,
        };
    }

    private async Task<byte[]?> ReadAsync(string path, CancellationToken ct)
    {
        var stream = await storage.OpenReadAsync(path, ct).ConfigureAwait(false);
        if (stream is null)
            return null;

        await using (stream.ConfigureAwait(false))
        {
            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + read > MaxBytes)
                    return null;
                ms.Write(buffer, 0, read);
            }

            return ms.Length == 0 ? null : ms.ToArray();
        }
    }
}

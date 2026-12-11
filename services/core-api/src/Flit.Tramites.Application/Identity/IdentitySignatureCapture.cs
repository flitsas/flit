using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.Identity;

/// <summary>
/// Captura idempotente de la rúbrica Kyverum. No lanza por proveedor ni layout (ADR-0054).
/// </summary>
public sealed class IdentitySignatureCapture(
    IKyverumCertificateClient certClient,
    IIdentitySignatureExtractor extractor,
    IIdentitySignatureArtifactStorage artifacts,
    IProcedureInstanceRepository repo,
    ILogger<IdentitySignatureCapture> logger) : IIdentitySignatureCapture
{
    public async Task<IdentitySignatureCaptureOutcome> EnsureAsync(
        ProcedureInstanceBiometricValidation validation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(validation);
        var gate = await GateAsync(validation, cancellationToken).ConfigureAwait(false);
        if (gate is not null)
            return gate.Value;

        try
        {
            var cert = await certClient
                .DownloadCertificateAsync(validation.KyverumVerificationId!, cancellationToken)
                .ConfigureAwait(false);
            if (cert is null || cert.Content.Length == 0)
                return IdentitySignatureCaptureOutcome.Retryable;

            return await PersistAsync(validation, cert.Content, cancellationToken).ConfigureAwait(false);
        }
        catch (KyverumCertificateException ex) when (ex.Transient)
        {
            IdentitySignatureCaptureLog.Retryable(logger, validation.Id);
            return IdentitySignatureCaptureOutcome.Retryable;
        }
        catch (KyverumCertificateException)
        {
            IdentitySignatureCaptureLog.Skipped(logger, validation.Id);
            return IdentitySignatureCaptureOutcome.Skipped;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            IdentitySignatureCaptureLog.Retryable(logger, validation.Id);
            return IdentitySignatureCaptureOutcome.Retryable;
        }
    }

    public async Task<IdentitySignatureCaptureOutcome> EnsureFromPdfAsync(
        ProcedureInstanceBiometricValidation validation,
        byte[] pdfBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(pdfBytes);
        var gate = await GateAsync(validation, cancellationToken).ConfigureAwait(false);
        if (gate == IdentitySignatureCaptureOutcome.AlreadyPresent && pdfBytes.Length > 0)
        {
            // HU #14951 — el PDF ya está en la mano: se aprovecha para completar las fotos que falten (backfill).
            var filled = await PersistCapturesAsync(validation, pdfBytes, cancellationToken).ConfigureAwait(false);
            if (filled)
                validation.UpdatedAt = DateTimeOffset.UtcNow;
            return filled ? IdentitySignatureCaptureOutcome.Captured : IdentitySignatureCaptureOutcome.AlreadyPresent;
        }

        if (gate is not null)
            return gate.Value;
        if (pdfBytes.Length == 0)
            return IdentitySignatureCaptureOutcome.Retryable;

        try
        {
            return await PersistAsync(validation, pdfBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            IdentitySignatureCaptureLog.Retryable(logger, validation.Id);
            return IdentitySignatureCaptureOutcome.Retryable;
        }
    }

    /// <summary>
    /// HU #14951 — backfill de las fotos del certificado (rostro, anverso, reverso) al abrir el detalle: solo Kyverum con
    /// verificación, y solo si falta alguna foto o la rúbrica. Descarga el PDF una vez y guarda lo que falte; la rúbrica solo
    /// se completa si no existe (nunca se pisa una existente). No lanza por
    /// proveedor ni layout; el llamador persiste (<c>SaveChanges</c>) cuando el resultado es <c>Captured</c>.
    /// </summary>
    public async Task<IdentitySignatureCaptureOutcome> EnsureCapturesAsync(
        ProcedureInstanceBiometricValidation validation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(validation);
        if (!string.Equals(validation.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(validation.KyverumVerificationId)
            || validation.Status != BiometricEstados.Aprobado)
            return IdentitySignatureCaptureOutcome.Skipped;
        var missingSignature = string.IsNullOrWhiteSpace(validation.SignatureImagePath);
        if (HasAllCaptures(validation) && !missingSignature)
            return IdentitySignatureCaptureOutcome.AlreadyPresent;

        try
        {
            var cert = await certClient
                .DownloadCertificateAsync(validation.KyverumVerificationId!, cancellationToken)
                .ConfigureAwait(false);
            if (cert is null || cert.Content.Length == 0)
                return IdentitySignatureCaptureOutcome.Retryable;

            // Sin rúbrica: mismo camino que la aprobación (fotos faltantes + firma). Nunca pisa una firma existente.
            if (missingSignature)
                return await PersistAsync(validation, cert.Content, cancellationToken).ConfigureAwait(false);

            if (!await PersistCapturesAsync(validation, cert.Content, cancellationToken).ConfigureAwait(false))
                return IdentitySignatureCaptureOutcome.Skipped;
            validation.UpdatedAt = DateTimeOffset.UtcNow;
            return IdentitySignatureCaptureOutcome.Captured;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            IdentitySignatureCaptureLog.Retryable(logger, validation.Id);
            return IdentitySignatureCaptureOutcome.Retryable;
        }
    }

    private static bool HasAllCaptures(ProcedureInstanceBiometricValidation v) =>
        !string.IsNullOrWhiteSpace(v.FacePhotoPath)
        && !string.IsNullOrWhiteSpace(v.IdFrontPhotoPath)
        && !string.IsNullOrWhiteSpace(v.IdBackPhotoPath);

    /// <summary>
    /// HU #14951 — guarda las fotos del certificado que aún no tengan ruta (idempotente: nunca pisa una existente).
    /// Best-effort: un fallo de layout o de storage se registra y se sigue. <c>true</c> si dejó alguna ruta nueva.
    /// </summary>
    private async Task<bool> PersistCapturesAsync(
        ProcedureInstanceBiometricValidation validation,
        byte[] pdfBytes,
        CancellationToken cancellationToken)
    {
        if (HasAllCaptures(validation))
            return false;

        try
        {
            var captures = extractor.TryExtractCaptures(pdfBytes);
            if (captures is not { HasAny: true })
                return false;

            var changed = false;
            if (string.IsNullOrWhiteSpace(validation.FacePhotoPath)
                && await SaveCaptureAsync(validation, "rostro", captures.Face, cancellationToken).ConfigureAwait(false) is { } face)
            {
                validation.FacePhotoPath = face;
                changed = true;
            }

            if (string.IsNullOrWhiteSpace(validation.IdFrontPhotoPath)
                && await SaveCaptureAsync(validation, "anverso", captures.Front, cancellationToken).ConfigureAwait(false) is { } front)
            {
                validation.IdFrontPhotoPath = front;
                changed = true;
            }

            if (string.IsNullOrWhiteSpace(validation.IdBackPhotoPath)
                && await SaveCaptureAsync(validation, "reverso", captures.Back, cancellationToken).ConfigureAwait(false) is { } back)
            {
                validation.IdBackPhotoPath = back;
                changed = true;
            }

            return changed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            IdentitySignatureCaptureLog.CapturesFailed(logger, validation.Id);
            return false;
        }
    }

    private async Task<string?> SaveCaptureAsync(
        ProcedureInstanceBiometricValidation validation, string kind, byte[]? image, CancellationToken cancellationToken)
    {
        if (image is not { Length: > 0 } || !IdentitySignatureImageFormat.IsSupported(image))
            return null;

        try
        {
            var stored = await artifacts.SaveCaptureAsync(validation.TenantId, kind, image, cancellationToken)
                .ConfigureAwait(false);
            return stored.StoragePath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            IdentitySignatureCaptureLog.CapturesFailed(logger, validation.Id);
            return null;
        }
    }

    /// <summary>Carga la validación por id y captura. Usado por la outbox (mismo scope/DbContext).</summary>
    public async Task<IdentitySignatureCaptureOutcome> EnsureForValidationAsync(
        Guid validationId,
        CancellationToken cancellationToken = default)
    {
        var validation = await repo.GetBiometricByIdAsync(validationId, cancellationToken).ConfigureAwait(false);
        if (validation is null)
            return IdentitySignatureCaptureOutcome.Skipped;

        var outcome = await EnsureAsync(validation, cancellationToken).ConfigureAwait(false);
        if (outcome == IdentitySignatureCaptureOutcome.Captured)
            await repo.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return outcome;
    }

    private async Task<IdentitySignatureCaptureOutcome?> GateAsync(
        ProcedureInstanceBiometricValidation validation,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(validation.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(validation.KyverumVerificationId))
            return IdentitySignatureCaptureOutcome.Skipped;

        if (string.IsNullOrWhiteSpace(validation.SignatureImagePath))
            return null;

        if (await ArtifactLooksValidAsync(validation.SignatureImagePath, cancellationToken).ConfigureAwait(false))
            return IdentitySignatureCaptureOutcome.AlreadyPresent;

        return null;
    }

    private async Task<bool> ArtifactLooksValidAsync(string storagePath, CancellationToken cancellationToken)
    {
        try
        {
            var stream = await artifacts.OpenReadAsync(storagePath, cancellationToken).ConfigureAwait(false);
            if (stream is null)
                return false;
            await using (stream.ConfigureAwait(false))
            {
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
                var bytes = ms.ToArray();
                return IdentitySignatureImageFormat.IsSupported(bytes) && extractor.IsUsableInk(bytes);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<IdentitySignatureCaptureOutcome> PersistAsync(
        ProcedureInstanceBiometricValidation validation,
        byte[] pdfBytes,
        CancellationToken cancellationToken)
    {
        // HU #14951 — las fotos del certificado se guardan aparte de la rúbrica: que una falte no impide la otra.
        var capturesSaved = await PersistCapturesAsync(validation, pdfBytes, cancellationToken).ConfigureAwait(false);
        var crop = extractor.TryExtract(pdfBytes);
        if (crop is null
            || !IdentitySignatureImageFormat.IsSupported(crop.PngBytes)
            || !extractor.IsUsableInk(crop.PngBytes))
        {
            IdentitySignatureCaptureLog.Skipped(logger, validation.Id);
            if (!capturesSaved)
                return IdentitySignatureCaptureOutcome.Skipped;
            validation.UpdatedAt = DateTimeOffset.UtcNow;
            return IdentitySignatureCaptureOutcome.Captured;
        }

        var stored = await artifacts.SaveAsync(validation.TenantId, crop.PngBytes, cancellationToken)
            .ConfigureAwait(false);
        validation.SignatureImagePath = stored.StoragePath;
        validation.SignatureImageSha256 = stored.Sha256;
        validation.UpdatedAt = DateTimeOffset.UtcNow;
        IdentitySignatureCaptureLog.Captured(logger, validation.Id);
        return IdentitySignatureCaptureOutcome.Captured;
    }
}

internal static partial class IdentitySignatureCaptureLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Rúbrica de identidad capturada para la validación {ValidationId}.")]
    public static partial void Captured(ILogger logger, Guid validationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rúbrica de identidad omitida para la validación {ValidationId} (sin imagen extraíble o proveedor no Kyverum).")]
    public static partial void Skipped(ILogger logger, Guid validationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fotos del certificado de identidad no guardadas para la validación {ValidationId} (layout o storage); se reintentará al abrir el detalle.")]
    public static partial void CapturesFailed(ILogger logger, Guid validationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rúbrica de identidad no disponible aún para la validación {ValidationId}; se reintentará.")]
    public static partial void Retryable(ILogger logger, Guid validationId);
}

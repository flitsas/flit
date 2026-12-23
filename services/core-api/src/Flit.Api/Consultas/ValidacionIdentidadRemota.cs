using Flit.Consultas.Grpc.V1;
using Flit.Infrastructure.Persistence;
using Flit.Platform.Sdk.Grpc;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Domain.Entities;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;

namespace Flit.Api.Consultas;

/// <summary>
/// HU #13351 (ADR-0065 §6-7) — Kyverum Verify a través de core-consultas, detrás de
/// <see cref="ConsultasRemoto.ValidacionIdentidadFlagKey"/>. Consultas crea la validación y se queda con el secreto del
/// aviso: aquí el secreto vuelve vacío, así que la validación no guarda ninguno y su aviso llega por el bus
/// (<see cref="AvisoKyverumConsumer"/>). Consultas caído al crear = fallo transitorio: la validación queda en
/// <c>pendiente_envio</c> y la reintenta el worker de siempre.
/// </summary>
internal sealed class KyverumVerifyPorConsultas(
    ValidacionIdentidadService.ValidacionIdentidadServiceClient client,
    FlitDbContext db) : IKyverumVerifyClient
{
    public async Task<KyverumVerifyStartResult> StartVerificationAsync(KyverumVerifyStartRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = request.TenantId
            ?? throw new InvalidOperationException("Con Kyverum por Consultas, KyverumVerifyStartRequest.TenantId es obligatorio.");
        var pedido = new IniciarValidacionRequest
        {
            ValidacionId = request.CorrelationId.ToString(),
            Nombre = request.Nombre,
            TipoDocumento = request.TipoDoc,
            Documento = request.Documento,
            Email = request.Email ?? string.Empty,
        };
        if (request.ProcedureInstanceId is { } tramite)
            pedido.TramiteId = tramite.ToString();
        if (request.Parte is not null)
            pedido.Parte = request.Parte;

        try
        {
            var r = await client.IniciarValidacionAsync(pedido, ConsultasRemotoMetadata.Empresa(tenantId), cancellationToken: ct).ConfigureAwait(false);
            return new KyverumVerifyStartResult(
                r.VerificationId, r.CaptureUrl, WebhookSecret: string.Empty, r.ProviderStatus, r.RawPayloadSanitized, r.Expira?.ToDateTimeOffset());
        }
        catch (RpcException ex)
        {
            throw new KyverumVerifyException($"Consultas respondió {ex.StatusCode} al crear la validación.", ConsultasRemotoMetadata.Transitorio(ex));
        }
    }

    public async Task<KyverumVerifyStatus?> GetStatusAsync(string verificationId, string? parte, CancellationToken ct = default)
    {
        var tenantId = await ConsultasRemotoMetadata.EmpresaDeLaVerificacionAsync(db, verificationId, ct).ConfigureAwait(false)
            ?? throw new KyverumVerifyException("No hay validación con ese id de verificación.", transient: false);
        var pedido = new ConsultarEstadoValidacionRequest { VerificationId = verificationId };
        if (parte is not null)
            pedido.Parte = parte;

        try
        {
            var r = await client.ConsultarEstadoValidacionAsync(pedido, ConsultasRemotoMetadata.Empresa(tenantId), cancellationToken: ct).ConfigureAwait(false);
            return r.Encontrada
                ? new KyverumVerifyStatus(
                    r.Status, r.HasScore ? r.Score : null, r.RawPayloadSanitized,
                    r.HasAttemptAt ? r.AttemptAt : null, r.HasMotivo ? r.Motivo : null, r.HasFirmaSerie ? r.FirmaSerie : null,
                    r.HasIntentos ? r.Intentos : null, r.HasMaxIntentos ? r.MaxIntentos : null)
                : null;
        }
        catch (RpcException ex)
        {
            throw new KyverumVerifyException($"Consultas respondió {ex.StatusCode} al consultar el estado.", ConsultasRemotoMetadata.Transitorio(ex));
        }
    }

    public async Task<KyverumReissueResult> AnularEnlaceAsync(string verificationId, CancellationToken ct = default)
    {
        var tenantId = await ConsultasRemotoMetadata.EmpresaDeLaVerificacionAsync(db, verificationId, ct).ConfigureAwait(false)
            ?? throw new KyverumVerifyException("No hay validación con ese id de verificación.", transient: false);
        try
        {
            var r = await client.AnularEnlaceAsync(
                new AnularEnlaceRequest { VerificationId = verificationId }, ConsultasRemotoMetadata.Empresa(tenantId), cancellationToken: ct).ConfigureAwait(false);
            return r.Resultado switch
            {
                KyverumReissueOutcome.Reemitido => KyverumReissueResult.Reemitido(string.Empty, false),
                KyverumReissueOutcome.Aprobada => KyverumReissueResult.Aprobada(),
                KyverumReissueOutcome.NoExiste => KyverumReissueResult.NoExiste(),
                _ => throw new KyverumVerifyException($"Consultas devolvió un resultado de anulación desconocido: {r.Resultado}.", transient: false),
            };
        }
        catch (RpcException ex)
        {
            // Incluye Unimplemented (Consultas desactualizado): sin confirmación no se anula ni se activa.
            throw new KyverumVerifyException($"Consultas respondió {ex.StatusCode} al anular el enlace.", ConsultasRemotoMetadata.Transitorio(ex));
        }
    }

    public async Task<KyverumReissueResult> ReissueAsync(string verificationId, CancellationToken ct = default)
    {
        var tenantId = await ConsultasRemotoMetadata.EmpresaDeLaVerificacionAsync(db, verificationId, ct).ConfigureAwait(false)
            ?? throw new KyverumVerifyException("No hay validación con ese id de verificación.", transient: false);
        try
        {
            var r = await client.ReemitirEnlaceAsync(
                new ReemitirEnlaceRequest { VerificationId = verificationId }, ConsultasRemotoMetadata.Empresa(tenantId), cancellationToken: ct).ConfigureAwait(false);
            return r.Resultado switch
            {
                KyverumReissueOutcome.Reemitido => KyverumReissueResult.Reemitido(r.CaptureUrl, r.Enviado),
                KyverumReissueOutcome.Aprobada => KyverumReissueResult.Aprobada(),
                KyverumReissueOutcome.NoExiste => KyverumReissueResult.NoExiste(),
                _ => throw new KyverumVerifyException($"Consultas devolvió un resultado de reenvío desconocido: {r.Resultado}.", transient: false),
            };
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Unimplemented)
        {
            // Consultas aún sin el RPC de reenvío (despliegue desfasado): el llamador usa el camino de creación.
            return KyverumReissueResult.NoSoportado();
        }
        catch (RpcException ex)
        {
            throw new KyverumVerifyException($"Consultas respondió {ex.StatusCode} al reenviar la validación.", ConsultasRemotoMetadata.Transitorio(ex));
        }
    }
}

/// <summary>HU #13351 — certificado de la validación (PDF) a través de core-consultas.</summary>
internal sealed class KyverumCertificadoPorConsultas(
    ValidacionIdentidadService.ValidacionIdentidadServiceClient client,
    FlitDbContext db) : IKyverumCertificateClient
{
    public async Task<KyverumCertificate?> DownloadCertificateAsync(string verificationId, CancellationToken ct = default)
    {
        var tenantId = await ConsultasRemotoMetadata.EmpresaDeLaVerificacionAsync(db, verificationId, ct).ConfigureAwait(false)
            ?? throw new KyverumCertificateException("No hay validación con ese id de verificación.", transient: false);
        try
        {
            var r = await client.DescargarCertificadoAsync(
                new DescargarCertificadoRequest { VerificationId = verificationId }, ConsultasRemotoMetadata.Empresa(tenantId), cancellationToken: ct).ConfigureAwait(false);
            return r.Encontrado ? new KyverumCertificate(r.Contenido.ToByteArray(), r.ContentType, r.NombreArchivo) : null;
        }
        catch (RpcException ex)
        {
            throw new KyverumCertificateException($"Consultas respondió {ex.StatusCode} al descargar el certificado.", ConsultasRemotoMetadata.Transitorio(ex));
        }
    }
}

internal static class ConsultasRemotoMetadata
{
    /// <summary>La empresa va explícita: los workers (reintento de envío, reconciliación) no tienen petición en curso.</summary>
    public static Metadata Empresa(Guid tenantId) => new() { { PlatformServiceCallInterceptor.TenantMetadata, tenantId.ToString() } };

    /// <summary>Solo un rechazo del proveedor o un pedido inválido es definitivo; lo demás se reintenta.</summary>
    public static bool Transitorio(RpcException ex) => ex.StatusCode is not (StatusCode.FailedPrecondition or StatusCode.InvalidArgument);

    /// <summary>Empresa de la validación con ese id de verificación de Kyverum (cualquiera: trámite, prevalidación, mandatario).</summary>
    public static async Task<Guid?> EmpresaDeLaVerificacionAsync(FlitDbContext db, string verificationId, CancellationToken ct) =>
        await db.Set<ProcedureInstanceBiometricValidation>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            // Bug #15224 (K-00) — activar el flujo manual mueve el id a «previous» y la recuperación consulta con él.
            .Where(v => v.KyverumVerificationId == verificationId || v.KyverumVerificationIdPrevious == verificationId)
            .Select(v => (Guid?)v.TenantId)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false)
        // Filas activadas antes de la columna «previous»: el id solo quedó en la auditoría de la activación.
        ?? await db.IdentityValidationAudits
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.KyverumVerificationId == verificationId && a.TenantId != null)
            .Select(a => a.TenantId)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
}

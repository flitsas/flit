using System.Text.Json;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances.ManualCapture;

/// <summary>Pasos de la captura desde los que el cliente puede pedir ayuda (lista cerrada, contrato de la Épica #14777).</summary>
public static class ManualCaptureHelpSteps
{
    public const string Datos = "datos";
    public const string Rostro = "rostro";
    public const string Anverso = "anverso";
    public const string Reverso = "reverso";
    public const string Firma = "firma";
    public const string Enviando = "enviando";
    public const string Terminal = "terminal";

    private static readonly HashSet<string> All = new(StringComparer.Ordinal)
    {
        Datos, Rostro, Anverso, Reverso, Firma, Enviando, Terminal,
    };

    /// <summary>
    /// Paso normalizado (recortado, minúsculas) si pertenece a la lista cerrada; <c>null</c> en cualquier otro caso. Un paso
    /// desconocido NUNCA bloquea la ayuda: simplemente no se informa.
    /// </summary>
    public static string? Normalize(string? paso)
    {
        var p = paso?.Trim().ToLowerInvariant();
        return p is not null && All.Contains(p) ? p : null;
    }
}

/// <summary>Orden de pedir ayuda desde la captura manual. <see cref="ClientIp"/> la resuelve el servidor, nunca el cuerpo.</summary>
public sealed record SolicitarAyudaCapturaManualCommand(string Token, string? Novedad, string? Paso, string? ClientIp);

/// <summary>Un error de campo del cuerpo (contrato: <c>{ errors: [{ field, message }] }</c>).</summary>
public sealed record ManualCaptureHelpFieldError(string Field, string Message);

/// <summary>
/// Respuesta 202 (contrato #14777). <see cref="TicketId"/> es el id del ticket de soporte como texto, o null mientras no se haya
/// creado (el ticket se crea en segundo plano). <see cref="Reenvio"/> = ya había una solicitud para esta validación.
/// </summary>
public sealed record SolicitarAyudaCapturaManualResult(string SolicitudId, string? TicketId, bool Reenvio);

/// <summary>
/// Épica #14777 — <c>POST /public/manual-capture/{token}/help</c>: el cliente pide ayuda desde su enlace. Resuelve la validación por
/// el hash del token SIN exigir vigencia (el cliente con el enlace vencido, reemplazado por el flujo o en estado terminal también
/// debe poder pedir ayuda); un token desconocido o de otro proveedor responde <c>not_found</c> (404). Persiste la solicitud y deja
/// el evento de tracking; el correo a soporte y el ticket los despacha un proceso en segundo plano (esta petición NO llama a
/// Azure DevOps ni a SMTP).
/// <para>Errores: <c>not_found</c> (404), validación del cuerpo (400, <see cref="ManualCaptureHelpFieldError"/>), y
/// <c>demasiadas_solicitudes</c> (429; tope de <see cref="MaxEnviosPorHora"/> por validación).</para>
/// </summary>
public sealed class SolicitarAyudaCapturaManualHandler(
    IProcedureInstanceRepository repo,
    IIdentityHelpRequestStore store,
    TimeProvider? clock = null)
{
    public const int NovedadMaxLength = 1000;
    public const int MaxEnviosPorHora = 5;
    public const string NovedadRequerida = "Describe el problema para poder ayudarte.";

    /// <summary>Tipo del evento de tracking que deja cada solicitud (Épica #14777).</summary>
    public const string EventoTipo = "identidad_ayuda_solicitada";

    public async Task<(SolicitarAyudaCapturaManualResult? Result, string? Error, IReadOnlyList<ManualCaptureHelpFieldError>? FieldErrors)>
        HandleAsync(SolicitarAyudaCapturaManualCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        // 1) Token → validación, sin vigencia: solo importa que exista y sea del flujo manual.
        if (string.IsNullOrWhiteSpace(command.Token))
            return (null, ManualCaptureErrors.NotFound, null);
        var v = await repo.GetBiometricByTokenHashAsync(BiometricToken.Hash(command.Token), ct).ConfigureAwait(false);
        if (v is null || !string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.Ordinal))
            return (null, ManualCaptureErrors.NotFound, null);

        // 2) Cuerpo. El 400 va después de resolver el token: uno desconocido sigue siendo 404 sin importar el cuerpo.
        var novedad = command.Novedad?.Trim();
        if (string.IsNullOrEmpty(novedad))
        {
            return (null, ManualCaptureErrors.CuerpoInvalido,
                [new ManualCaptureHelpFieldError("novedad", NovedadRequerida)]);
        }

        if (novedad.Length > NovedadMaxLength)
        {
            return (null, ManualCaptureErrors.CuerpoInvalido,
                [new ManualCaptureHelpFieldError("novedad", $"La descripción no puede superar {NovedadMaxLength} caracteres.")]);
        }

        var now = (clock ?? TimeProvider.System).GetUtcNow();

        // 3) Tope adicional por validación (además del límite por IP del endpoint).
        var recientes = await store.CountEntriesSinceAsync(v.Id, now.AddHours(-1), ct).ConfigureAwait(false);
        if (recientes >= MaxEnviosPorHora)
            return (null, ManualCaptureErrors.DemasiadasSolicitudes, null);

        var paso = ManualCaptureHelpSteps.Normalize(command.Paso);
        var registered = await store.RegisterAsync(
            new IdentityHelpRegistration(v.TenantId, v.Id, v.ProcedureInstanceId, novedad, paso, command.ClientIp, now), ct)
            .ConfigureAwait(false);

        // 4) Tracking del trámite (sin trámite —prevalidación standalone— no hay timeline donde pintarlo). Sin autor: lo pide el
        // cliente. La novedad es texto del cliente y se muestra tal cual a quien ve el tracking.
        if (v.ProcedureInstanceId is { } procedureInstanceId)
        {
            await repo.AddEventAsync(new ProcedureInstanceEvent
            {
                Id = Guid.NewGuid(),
                TenantId = v.TenantId,
                ProcedureInstanceId = procedureInstanceId,
                Tipo = EventoTipo,
                Payload = JsonSerializer.Serialize(new
                {
                    party_role = v.PartyRole,
                    novedad,
                    paso,
                    solicitud_id = registered.RequestId,
                }),
                CreatedAt = now,
                CreatedBy = null,
            }, ct).ConfigureAwait(false);
            await repo.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return (new SolicitarAyudaCapturaManualResult(
            registered.RequestId.ToString(), registered.TicketId?.ToString(System.Globalization.CultureInfo.InvariantCulture), registered.Reenvio),
            null, null);
    }
}

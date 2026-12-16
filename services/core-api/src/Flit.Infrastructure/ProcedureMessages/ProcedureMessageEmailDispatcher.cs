using System.Text.Json;
using Flit.Admin.Domain.Companies.Settings;
using Flit.Infrastructure.Notifications.Routing;
using Flit.Infrastructure.Notifications.Theme;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Modules.Security.Application.Auth.Network;
using Flit.Modules.Security.Domain.Auth;
using Flit.Platform.Sdk;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.ProcedureMessages;

public readonly record struct ProcedureMessageDispatchSummary(
    int Claimed,
    int Dispatched,
    int Retried,
    int Failed,
    int Skipped);

/// <summary>
/// Despachador transaccional de la tabla <c>tramites.procedure_message_email_dispatches</c>
/// (Épica #14775, HU 2.2, ADR-0091).
/// <para>
/// Toma despachos en estado <c>pendiente</c> o <c>fallido</c> con <c>next_attempt_at &lt;= now</c>
/// y sin arriendo vigente (<c>lease_until</c>), nunca reintenta <c>omitido</c> y compone el correo
/// con <see cref="ProcedureMessageEmailComposer"/>. Ramifica por <c>recipient_side</c> (HU #15075/#15080, diseño §3.3):
/// </para>
/// <list type="bullet">
/// <item>OT / SUPER_ADMIN (como siempre): <see cref="PlatformTenants.Plataforma"/>, tema FLIT, todos en <c>Para</c>
/// (<c>ToEmail</c> + <c>AdditionalToEmails</c>) y enlace con <c>PublicBranding:PublicBaseUrl</c>.</item>
/// <item>GESTOR: canal, tema y dominio de la empresa del trámite (mismo resolvedor que el correo de cambio de estado),
/// <c>TenantId</c> del trámite, primer destinatario en <c>Para</c> y el resto en CCO (el canal Renting no garantiza
/// <c>AdditionalToEmails</c>). Un solo envío por despacho: el reintento no duplica.</item>
/// </list>
/// <para><b>Ley 1581:</b> nunca se registran correos electrónicos ni el cuerpo del mensaje en logs.</para>
/// </summary>
internal sealed partial class ProcedureMessageEmailDispatcher(
    FlitDbContext db,
    IEmailSender emailSender,
    Flit.Infrastructure.Notifications.Routing.INotificationChannelResolver channelResolver,
    IEmailThemeResolver themeResolver,
    Flit.Modules.Security.Application.Auth.Network.INetworkUrlBaseResolver urlBaseResolver,
    EmailThemePublicBrandingOptions branding,
    IOptions<ProcedureMessageEmailOptions> options,
    TimeProvider clock,
    ILogger<ProcedureMessageEmailDispatcher> logger)
{
    private const string PlatformThemeKind = "flit";

    public async Task<ProcedureMessageDispatchSummary> RunAsync(CancellationToken ct = default)
    {
        var opts = options.Value;
        var batchSize = Math.Max(1, opts.BatchSize);
        var maxAttempts = Math.Max(1, opts.MaxAttempts);
        var leaseSeconds = Math.Max(30, opts.LeaseSeconds);
        var now = clock.GetUtcNow();

        var claimedIds = await ClaimDueDispatchesAsync(now, batchSize, maxAttempts, leaseSeconds, ct)
            .ConfigureAwait(false);

        if (claimedIds.Count == 0)
            return default;

        var dispatched = 0;
        var retried = 0;
        var failed = 0;
        var skipped = 0;

        foreach (var dispatchId in claimedIds)
        {
            var outcome = await ProcessSingleAsync(dispatchId, maxAttempts, ct).ConfigureAwait(false);
            switch (outcome)
            {
                case SingleOutcome.Dispatched: dispatched++; break;
                case SingleOutcome.Retried: retried++; break;
                case SingleOutcome.Failed: failed++; break;
                case SingleOutcome.Skipped: skipped++; break;
            }
        }

        return new ProcedureMessageDispatchSummary(claimedIds.Count, dispatched, retried, failed, skipped);
    }

    private enum SingleOutcome { Dispatched, Retried, Failed, Skipped }

    private Task<List<Guid>> ClaimDueDispatchesAsync(
        DateTimeOffset now,
        int batchSize,
        int maxAttempts,
        int leaseSeconds,
        CancellationToken ct) =>
        ExecuteCrossTenantAsync(async () =>
        {
            var candidates = await db.ProcedureMessageEmailDispatches
                .Where(d =>
                    (d.Status == ProcedureMessageDispatchStatus.Pendiente
                     || d.Status == ProcedureMessageDispatchStatus.Fallido)
                    && d.Attempts < maxAttempts
                    && (d.NextAttemptAt == null || d.NextAttemptAt <= now)
                    && (d.LeaseUntil == null || d.LeaseUntil <= now))
                .OrderBy(d => d.NextAttemptAt ?? d.CreatedAt)
                .ThenBy(d => d.Id)
                .Take(batchSize)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            if (candidates.Count == 0)
                return new List<Guid>();

            var leaseUntil = now.AddSeconds(leaseSeconds);
            foreach (var row in candidates)
            {
                row.LeaseUntil = leaseUntil;
                row.UpdatedAt = now;
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            db.ChangeTracker.Clear();
            return candidates.Select(c => c.Id).ToList();
        }, ct);

    private async Task<SingleOutcome> ProcessSingleAsync(Guid dispatchId, int maxAttempts, CancellationToken ct)
    {
        var loaded = await LoadDispatchPayloadAsync(dispatchId, ct).ConfigureAwait(false);
        if (loaded is null)
            return SingleOutcome.Skipped;

        var (dispatch, emailContext, recipients, procedureStatus) = loaded.Value;
        var now = clock.GetUtcNow();

        if (procedureStatus is not null && TramiteEstado.EsFinal(procedureStatus))
        {
            await MarkSkippedAsync(
                    dispatch.Id,
                    now,
                    FailureReasonForFinalProcedure(procedureStatus),
                    ct)
                .ConfigureAwait(false);
            return SingleOutcome.Skipped;
        }

        if (recipients.Count == 0 || emailContext is null)
        {
            await MarkSkippedAsync(dispatch.Id, now, ProcedureMessageFailureReasons.SinDestinatarioConfigurado, ct)
                .ConfigureAwait(false);
            return SingleOutcome.Skipped;
        }

        EmailMessage message;
        try
        {
            message = string.Equals(emailContext.RecipientSide, ProcedureMessageAuthorSide.Gestor, StringComparison.Ordinal)
                ? await BuildGestorMessageAsync(emailContext, recipients, ct).ConfigureAwait(false)
                : BuildPlatformMessage(emailContext, recipients);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // CR-1: no es un fallo del proveedor SMTP; razón propia sin detalle de la excepción (SP-17).
            LogDispatchException(logger, dispatch.Id, dispatch.MessageId, ex.GetType().Name);
            const string reasonCompose = ProcedureMessageFailureReasons.ErrorComposicion;
            var attemptsCompose = dispatch.Attempts + 1;
            var terminalCompose = attemptsCompose >= maxAttempts;
            var at = clock.GetUtcNow();
            await MarkFailedAsync(dispatch.Id, attemptsCompose, terminalCompose ? null : at.Add(ComputeBackoff(attemptsCompose)), reasonCompose, at, ct)
                .ConfigureAwait(false);
            return terminalCompose ? SingleOutcome.Failed : SingleOutcome.Retried;
        }

        EmailSendResult sendResult;
        try
        {
            sendResult = await emailSender.SendAsync(message, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogDispatchException(logger, dispatch.Id, dispatch.MessageId, ex.GetType().Name);
            sendResult = EmailSendResult.Failed(EmailSendOutcome.ProviderUnavailable);
        }

        var finishedAt = clock.GetUtcNow();
        if (sendResult.Success)
        {
            var finalStatus = sendResult.Outcome == EmailSendOutcome.Queued
                ? ProcedureMessageDispatchStatus.Encolado
                : ProcedureMessageDispatchStatus.Enviado;

            await MarkDeliveredAsync(dispatch.Id, finalStatus, finishedAt, ct).ConfigureAwait(false);
            LogDispatched(logger, dispatch.Id, dispatch.MessageId, finalStatus, recipients.Count);
            return SingleOutcome.Dispatched;
        }

        var nextAttempts = dispatch.Attempts + 1;
        var terminal = nextAttempts >= maxAttempts;
        var nextAttemptAt = terminal ? (DateTimeOffset?)null : finishedAt.Add(ComputeBackoff(nextAttempts));
        var reason = $"{ProcedureMessageFailureReasons.ErrorEnvioSmtp}:{sendResult.Outcome}";

        await MarkFailedAsync(dispatch.Id, nextAttempts, nextAttemptAt, reason, finishedAt, ct).ConfigureAwait(false);
        LogDispatchFailed(logger, dispatch.Id, dispatch.MessageId, nextAttempts, maxAttempts, sendResult.Outcome);
        return terminal ? SingleOutcome.Failed : SingleOutcome.Retried;
    }

    /// <summary>OT y Super Admin: sin cambios salvo el <c>&amp;hilo=</c> del enlace (diseño §3.4).</summary>
    private EmailMessage BuildPlatformMessage(ProcedureMessageEmailContext context, IReadOnlyList<string> recipients)
    {
        var (subject, html) = ProcedureMessageEmailComposer.Compose(context, branding.PublicBaseUrl, EmailTheme.Flit);
        return new EmailMessage(
            TenantId: PlatformTenants.Plataforma,
            TemplateKey: ProcedureMessageEmailComposer.TemplateId,
            ToEmail: recipients[0],
            ToName: string.Empty,
            Subject: subject,
            HtmlBody: html)
        {
            AdditionalToEmails = recipients.Count > 1 ? recipients.Skip(1).ToList() : [],
            ThemeKind = PlatformThemeKind,
        };
    }

    /// <summary>
    /// Lado gestor (D-marca): canal, tema y dominio de la empresa del trámite, como el correo de cambio de estado
    /// (<c>ProcedureStateChangeEmailDispatchProcessor</c>). El canal Renting (TenantApi) nunca resuelve marca.
    /// </summary>
    private async Task<EmailMessage> BuildGestorMessageAsync(
        ProcedureMessageEmailContext context,
        IReadOnlyList<string> recipients,
        CancellationToken ct)
    {
        var tenantId = context.TenantId;
        var channel = await channelResolver.ResolveAsync(tenantId, ct).ConfigureAwait(false);
        var isTenantApi = channel == NotificationChannel.TenantApi;
        var theme = isTenantApi
            ? EmailTheme.Flit
            : await themeResolver.ResolveAsync(tenantId, ct).ConfigureAwait(false);
        var linkBase = await ResolveGestorLinkBaseAsync(tenantId, ct).ConfigureAwait(false);

        var (subject, html) = ProcedureMessageEmailComposer.Compose(context, linkBase, theme);
        return new EmailMessage(
            TenantId: tenantId,
            TemplateKey: ProcedureMessageEmailComposer.TemplateId,
            ToEmail: recipients[0],
            ToName: string.Empty,
            Subject: subject,
            HtmlBody: html)
        {
            BccEmails = recipients.Count > 1 ? recipients.Skip(1).ToList() : [],
            ThemeKind = isTenantApi ? null : theme.KindWireValue,
            ThemeVersion = isTenantApi ? null : (theme.IsBrand ? theme.Version : null),
            SenderDisplayName = theme.IsBrand ? theme.PlatformName : null,
        };
    }

    /// <summary>
    /// SP-14 — base del enlace del gestor solo desde configuración del servidor: dominio activo de la red de marca
    /// blanca o <c>PublicBaseUrl</c>, ambos https (CR-2: el respaldo también). Nunca de la petición.
    /// Ninguno https ⇒ vacío ⇒ correo sin botón.
    /// </summary>
    private async Task<string> ResolveGestorLinkBaseAsync(Guid tenantId, CancellationToken ct)
    {
        var platformBase = branding.PublicBaseUrl ?? string.Empty;
        var resolved = await urlBaseResolver.ForTenantAsync(tenantId, platformBase, ct).ConfigureAwait(false);
        if (IsHttpsBase(resolved))
            return resolved!.Trim();

        return IsHttpsBase(platformBase) ? platformBase.Trim() : string.Empty;
    }

    private static bool IsHttpsBase(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && !string.IsNullOrEmpty(uri.Host);

    private Task<(ProcedureMessageEmailDispatchRow Dispatch, ProcedureMessageEmailContext? Context, IReadOnlyList<string> Recipients, string? ProcedureStatus)?> LoadDispatchPayloadAsync(
        Guid dispatchId,
        CancellationToken ct) =>
        ExecuteCrossTenantAsync(async () =>
        {
            var dispatch = await db.ProcedureMessageEmailDispatches
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == dispatchId, ct)
                .ConfigureAwait(false);

            if (dispatch is null)
                return ((ProcedureMessageEmailDispatchRow, ProcedureMessageEmailContext?, IReadOnlyList<string>, string?)?)null;

            var recipients = ParseRecipients(dispatch.RecipientsJson);
            var messageRow = await db.ProcedureInstanceMessages
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == dispatch.MessageId && m.DeletedAt == null, ct)
                .ConfigureAwait(false);

            var procedure = await db.ProcedureInstances
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == dispatch.ProcedureInstanceId && p.DeletedAt == null, ct)
                .ConfigureAwait(false);

            if (messageRow is null || procedure is null)
                return (dispatch, null, recipients, null);

            var officeName = procedure.TransitOfficeId.HasValue
                ? await db.TransitOffices
                    .AsNoTracking()
                    .Where(o => o.Id == procedure.TransitOfficeId.Value)
                    .Select(o => o.Name)
                    .FirstOrDefaultAsync(ct)
                    .ConfigureAwait(false)
                : null;

            // Entidad del autor (SP-13): author_entity_name de la fila (DDL 220). Respaldo solo si viene null:
            // filas OT anteriores que el backfill del DDL 220 no alcanzó (organismo del trámite) y filas GESTOR
            // escritas antes de que el repositorio fije la columna (razón social del tenant del trámite).
            var authorEntityName = messageRow.AuthorEntityName;
            if (string.IsNullOrWhiteSpace(authorEntityName))
            {
                authorEntityName = messageRow.AuthorSide switch
                {
                    ProcedureMessageAuthorSide.Gestor => await db.Tenants
                        .AsNoTracking()
                        .Where(t => t.Id == procedure.TenantId)
                        .Select(t => t.LegalName)
                        .FirstOrDefaultAsync(ct)
                        .ConfigureAwait(false),
                    ProcedureMessageAuthorSide.Ot => officeName,
                    _ => null,
                };
            }

            var context = new ProcedureMessageEmailContext(
                ProcedureInstanceId: procedure.Id,
                TenantId: procedure.TenantId,
                ReferenceNumber: procedure.ReferenceNumber,
                Plate: procedure.Plate,
                Vin: procedure.Vin,
                TransitOfficeId: procedure.TransitOfficeId,
                TransitOfficeName: officeName,
                AuthorSide: messageRow.AuthorSide,
                AuthorDisplayName: messageRow.AuthorDisplayName,
                RecipientSide: dispatch.RecipientSide,
                MessageBody: messageRow.Body,
                PublishedAtUtc: messageRow.CreatedAt,
                // El hilo se lee de la fila (DDL 220), no se deduce; fuera de la lista blanca el enlace sale sin «hilo».
                Thread: messageRow.Thread,
                AuthorEntityName: authorEntityName);

            return (dispatch, context, recipients, procedure.Status);
        }, ct);

    internal static string FailureReasonForFinalProcedure(string status) => status switch
    {
        TramiteEstado.Anulado => ProcedureMessageFailureReasons.TramiteAnulado,
        TramiteEstado.Aprobado => ProcedureMessageFailureReasons.TramiteAprobado,
        TramiteEstado.Revocado => ProcedureMessageFailureReasons.TramiteRevocado,
        _ => ProcedureMessageFailureReasons.TramiteAnulado,
    };

    private Task<int> MarkDeliveredAsync(Guid dispatchId, string status, DateTimeOffset now, CancellationToken ct) =>
        ExecuteCrossTenantAsync(async () =>
        {
            var row = await db.ProcedureMessageEmailDispatches.FirstOrDefaultAsync(d => d.Id == dispatchId, ct).ConfigureAwait(false);
            if (row is null) return 0;

            row.Status = status;
            row.Attempts += 1;
            row.DispatchedAt = now;
            row.NextAttemptAt = null;
            row.LeaseUntil = null;
            row.FailureReason = null;
            row.UpdatedAt = now;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return 1;
        }, ct);

    private Task<int> MarkFailedAsync(
        Guid dispatchId,
        int attempts,
        DateTimeOffset? nextAttemptAt,
        string reason,
        DateTimeOffset now,
        CancellationToken ct) =>
        ExecuteCrossTenantAsync(async () =>
        {
            var row = await db.ProcedureMessageEmailDispatches.FirstOrDefaultAsync(d => d.Id == dispatchId, ct).ConfigureAwait(false);
            if (row is null) return 0;

            row.Status = ProcedureMessageDispatchStatus.Fallido;
            row.Attempts = attempts;
            row.NextAttemptAt = nextAttemptAt;
            row.LeaseUntil = null;
            row.FailureReason = reason.Length > 500 ? reason[..500] : reason;
            row.UpdatedAt = now;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return 1;
        }, ct);

    private Task<int> MarkSkippedAsync(Guid dispatchId, DateTimeOffset now, string reason, CancellationToken ct) =>
        ExecuteCrossTenantAsync(async () =>
        {
            var row = await db.ProcedureMessageEmailDispatches.FirstOrDefaultAsync(d => d.Id == dispatchId, ct).ConfigureAwait(false);
            if (row is null) return 0;

            row.Status = ProcedureMessageDispatchStatus.Omitido;
            row.NextAttemptAt = null;
            row.LeaseUntil = null;
            row.FailureReason = reason.Length > 80 ? reason[..80] : reason;
            row.UpdatedAt = now;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return 1;
        }, ct);

    internal static TimeSpan ComputeBackoff(int attempts) => attempts switch
    {
        <= 1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(15),
        4 => TimeSpan.FromMinutes(60),
        _ => TimeSpan.FromHours(4),
    };

    private static List<string> ParseRecipients(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json);
            return list is null
                ? []
                : list
                    .Where(e => !string.IsNullOrWhiteSpace(e))
                    .Select(e => e.Trim().ToLowerInvariant())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task<T> ExecuteCrossTenantAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            var strategy = db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                await using (tx.ConfigureAwait(false))
                {
                    await db.Database.ExecuteSqlRawAsync("SET LOCAL row_security = off", ct).ConfigureAwait(false);
                    var res = await action().ConfigureAwait(false);
                    await tx.CommitAsync(ct).ConfigureAwait(false);
                    return res;
                }
            }).ConfigureAwait(false);
        }

        return await action().ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Muro mensajes: despacho {DispatchId} (mensaje {MessageId}) procesado con estado {Status} para {RecipientCount} destinatario(s).")]
    private static partial void LogDispatched(ILogger logger, Guid dispatchId, Guid messageId, string status, int recipientCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Muro mensajes: despacho {DispatchId} (mensaje {MessageId}) falló intento {Attempt}/{MaxAttempts} (causa={Outcome}).")]
    private static partial void LogDispatchFailed(ILogger logger, Guid dispatchId, Guid messageId, int attempt, int maxAttempts, EmailSendOutcome outcome);

    [LoggerMessage(Level = LogLevel.Error, Message = "Muro mensajes: excepción {ExceptionType} despachando {DispatchId} (mensaje {MessageId}).")]
    private static partial void LogDispatchException(ILogger logger, Guid dispatchId, Guid messageId, string exceptionType);
}

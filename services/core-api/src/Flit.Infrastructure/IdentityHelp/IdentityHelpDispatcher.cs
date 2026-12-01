using Flit.DrFlit.Application.Abstractions;
using Flit.Infrastructure.Notifications;
using Flit.Modules.Security.Domain.Auth;
using Flit.Platform.Sdk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.IdentityHelp;

/// <summary>Conteo de una corrida del despacho (sin datos personales).</summary>
internal readonly record struct IdentityHelpDispatchSummary(int Solicitudes, int CorreosEnviados, int CorreosFallidos, int TicketsCreados, int ComentariosAgregados, int TicketsFallidos);

/// <summary>
/// Épica #14777 — despacha una solicitud de ayuda de la captura manual por DOS canales independientes:
/// <list type="number">
///   <item>Correo a soporte: uno por cada envío del cliente, por el <see cref="IEmailSender"/> de la plataforma (canal SMTP de FLIT).</item>
///   <item>Ticket: el primer envío crea un Bug en el proyecto de soporte (origen «[ Validación de identidad ]») y guarda su id; los
///   reenvíos AGREGAN un comentario al mismo Bug. Un reenvío que llega antes de que exista el ticket se acumula y entra al crearlo.</item>
/// </list>
/// Un fallo de un canal no frena al otro ni se pierde la solicitud: la entrada queda pendiente con una espera creciente. Sin PAT de
/// Azure DevOps, el ticket queda pendiente (espera larga) y el correo sale igual. Los logs llevan solo ids y códigos de error.
/// </summary>
internal sealed partial class IdentityHelpDispatcher(
    IIdentityHelpDispatchStore store,
    IEmailSender emailSender,
    IDrFlitSupportCaseGateway gateway,
    IDrFlitSupportCaseSettings caseSettings,
    IOptions<IdentityHelpOptions> options,
    IOptions<NotificationEmailAssetsOptions> assets,
    TimeProvider clock,
    ILogger<IdentityHelpDispatcher> logger)
{
    public async Task<IdentityHelpDispatchSummary> RunAsync(CancellationToken ct = default)
    {
        var settings = options.Value;
        var summary = new IdentityHelpDispatchSummary();

        // De a UNA solicitud por iteración: el arrendamiento corre desde el reclamo, y reclamar un lote entero haría que las últimas
        // lo vieran vencer mientras esperan su turno (otra réplica las despacharía a la vez). Así el arrendamiento solo cubre una.
        for (var i = 0; i < Math.Max(1, settings.BatchSize); i++)
        {
            ct.ThrowIfCancellationRequested();
            var claimed = await store.ClaimAsync(
                clock.GetUtcNow(), TimeSpan.FromSeconds(Math.Max(30, settings.LeaseSeconds)), 1, ct).ConfigureAwait(false);
            if (claimed.Count == 0)
                break;

            summary = Add(summary, await DispatchOneAsync(claimed[0], ct).ConfigureAwait(false));
        }

        return summary;
    }

    private static IdentityHelpDispatchSummary Add(IdentityHelpDispatchSummary a, IdentityHelpDispatchSummary b) =>
        new(a.Solicitudes + b.Solicitudes, a.CorreosEnviados + b.CorreosEnviados, a.CorreosFallidos + b.CorreosFallidos,
            a.TicketsCreados + b.TicketsCreados, a.ComentariosAgregados + b.ComentariosAgregados, a.TicketsFallidos + b.TicketsFallidos);

    /// <summary>Despacha UNA solicitud ya reclamada y libera su arrendamiento al terminar, pase lo que pase.</summary>
    internal async Task<IdentityHelpDispatchSummary> DispatchOneAsync(Guid requestId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ctx = await store.LoadAsync(requestId, now, ct).ConfigureAwait(false);
        if (ctx is null)
            return default;

        var emailResult = new ChannelResult();
        var ticketResult = new ChannelResult();
        try
        {
            // Canales independientes: cada uno atrapa lo suyo y el otro corre igual.
            emailResult = await RunChannelAsync(() => DispatchEmailsAsync(ctx, now, ct), ctx.Header.Id, "correo").ConfigureAwait(false);
            ticketResult = await RunChannelAsync(() => DispatchTicketAsync(ctx, now, ct), ctx.Header.Id, "ticket").ConfigureAwait(false);
        }
        finally
        {
            // Siempre se libera el arrendamiento y se registra el estado; CancellationToken.None para no dejarlo tomado al apagar.
            // Una excepción al cerrar NO debe enmascarar la original (si la hubo): se registra y sigue; el arrendamiento vence solo.
            try
            {
                await store.FinishAsync(
                    requestId, emailResult.Attempts, emailResult.Error, ticketResult.Attempts, ticketResult.Error, clock.GetUtcNow(), CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFinishFailed(logger, requestId, ex.GetType().Name);
            }
        }

        return new IdentityHelpDispatchSummary(
            1, emailResult.Done, emailResult.Failed, ticketResult.Created, ticketResult.Done, ticketResult.Failed);
    }

    private sealed record ChannelResult(int Attempts = 0, string? Error = null, int Done = 0, int Failed = 0, int Created = 0);

    private async Task<ChannelResult> RunChannelAsync(Func<Task<ChannelResult>> run, Guid requestId, string channel)
    {
        try
        {
            return await run().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Solo el tipo: el mensaje podría arrastrar el correo del cliente o del destinatario.
            LogChannelError(logger, requestId, channel, ex.GetType().Name);
            return new ChannelResult(Attempts: 1, Error: ex.GetType().Name, Failed: 1);
        }
    }

    private async Task<ChannelResult> DispatchEmailsAsync(HelpDispatchContext ctx, DateTimeOffset now, CancellationToken ct)
    {
        var settings = options.Value;
        var attempts = 0;
        var done = 0;
        var failed = 0;
        string? error = null;
        foreach (var entry in ctx.Entries.Where(e => e.EmailPending && e.EmailDue))
        {
            ct.ThrowIfCancellationRequested();
            attempts++;
            string? code = null;
            if (string.IsNullOrWhiteSpace(settings.SupportEmail))
            {
                code = "not_configured";
            }
            else
            {
                var (subject, html) = IdentityHelpComposer.ComposeEmail(ctx, entry, assets.Value.BaseUrl);
                // Canal SMTP de FLIT (empresa Plataforma): es un aviso interno a soporte, no un correo de la empresa del cliente.
                var result = await emailSender.SendAsync(
                    new EmailMessage(PlatformTenants.Plataforma, IdentityHelpComposer.TemplateId, settings.SupportEmail.Trim(), "Soporte FLIT", subject, html), ct)
                    .ConfigureAwait(false);
                if (!result.Success)
                    code = result.Outcome.ToString();
            }

            if (code is null)
            {
                await store.MarkEmailSentAsync(entry.Id, now, ct).ConfigureAwait(false);
                done++;
            }
            else
            {
                var wait = code == "not_configured" ? settings.NotConfiguredBackoff : settings.Backoff(entry.EmailAttempts + 1);
                await store.MarkEmailFailedAsync(entry.Id, now + wait, ct).ConfigureAwait(false);
                failed++;
                error = code;
                LogEmailFailed(logger, ctx.Header.Id, code);
            }
        }

        return new ChannelResult(attempts, error, done, failed);
    }

    private async Task<ChannelResult> DispatchTicketAsync(HelpDispatchContext ctx, DateTimeOffset now, CancellationToken ct)
    {
        var settings = options.Value;
        var due = ctx.Entries.Where(e => e.TicketPending && e.TicketDue).ToList();
        if (due.Count == 0)
            return new ChannelResult();

        var ticketId = ctx.Header.TicketId;
        if (ticketId is null)
        {
            // Primer envío: crea el Bug con TODO lo pendiente (también lo que aún no vencía su espera: se acumula).
            var pending = ctx.Entries.Where(e => e.TicketPending).ToList();

            // Idempotencia: (1) un Bug ya creado cuyo id no se guardó (huérfano) o (2) uno hallado en ADO por el marcador de la
            // solicitud. Si la búsqueda falla NO se crea (podría duplicar): se reintenta luego.
            var reused = ctx.Header.OrphanTicketId;
            if (reused is null)
            {
                var found = await gateway.SearchByMarkerAsync(IdentityHelpComposer.TicketMarker(ctx.Header.Id), ct).ConfigureAwait(false);
                if (!found.Succeeded)
                    return await FailPendingAsync(ctx, pending, found.ErrorCode ?? "unknown", now, ct).ConfigureAwait(false);
                reused = found.WorkItemId;
            }

            if (reused is null)
            {
                var ticket = IdentityHelpComposer.ComposeTicket(
                    ctx, pending, caseSettings.DeployEnvironment, gateway.ResolveAffectedModule(settings.AffectedModule), now);
                var created = await gateway.CreateBugAsync(ticket, [], ct).ConfigureAwait(false);
                if (!(created.Created && created.WorkItemId is { } workItemId))
                    return await FailPendingAsync(ctx, pending, created.ErrorCode ?? "unknown", now, ct).ConfigureAwait(false);

                if (!await PersistTicketAsync(ctx.Header.Id, workItemId, pending.Select(e => e.Id).ToList(), now).ConfigureAwait(false))
                {
                    // El Bug existe en ADO pero su id no quedó guardado: se deja constancia (huérfano) para que NO se cree otro; si
                    // tampoco eso se logra, el marcador del título lo encontrará la próxima vez.
                    LogOrphanTicket(logger, ctx.Header.Id, workItemId);
                    await SaveOrphanSafelyAsync(ctx.Header.Id, workItemId).ConfigureAwait(false);
                    return await FailPendingAsync(ctx, pending, "persist_failed", now, ct).ConfigureAwait(false);
                }

                LogTicketCreated(logger, ctx.Header.Id, workItemId, pending.Count);
                return new ChannelResult(Attempts: 1, Done: 0, Created: 1);
            }

            // Reutiliza el Bug existente: se guarda su id y los envíos pendientes se agregan como comentarios.
            if (!await PersistTicketAsync(ctx.Header.Id, reused.Value, [], now).ConfigureAwait(false))
            {
                LogOrphanTicket(logger, ctx.Header.Id, reused.Value);
                await SaveOrphanSafelyAsync(ctx.Header.Id, reused.Value).ConfigureAwait(false);
                return await FailPendingAsync(ctx, pending, "persist_failed", now, ct).ConfigureAwait(false);
            }

            ticketId = reused;
        }

        // Reenvíos: un comentario por entrada, en orden. Ante el primer fallo se detiene (se conserva el orden) y reintenta luego.
        // Un correo duplicado en un reintento se ACEPTA (el envío no es idempotente y es solo un aviso a soporte); un comentario
        // duplicado no: antes de reintentar se leen los comentarios del Bug y se omite el que ya lleva el marcador del envío.
        var attempts = 0;
        var added = 0;
        foreach (var entry in due)
        {
            ct.ThrowIfCancellationRequested();
            attempts++;
            if (entry.TicketAttempts > 0)
            {
                var existing = await gateway.GetCommentsAsync(ticketId.Value, ct).ConfigureAwait(false);
                if (!existing.Succeeded)
                    return await FailEntriesAsync(ctx, [entry], existing.ErrorCode ?? "unknown", now, attempts, added, ct).ConfigureAwait(false);
                if (existing.Texts.Any(t => t.Contains(IdentityHelpComposer.EntryMarker(entry.Id), StringComparison.Ordinal)))
                {
                    await store.MarkTicketSyncedAsync(entry.Id, now, ct).ConfigureAwait(false);
                    added++;
                    continue;
                }
            }

            var result = await gateway.AddCommentAsync(ticketId.Value, IdentityHelpComposer.ComposeComment(entry), ct).ConfigureAwait(false);
            if (result.Added)
            {
                await store.MarkTicketSyncedAsync(entry.Id, now, ct).ConfigureAwait(false);
                added++;
                continue;
            }

            return await FailEntriesAsync(ctx, [entry], result.ErrorCode ?? "unknown", now, attempts, added, ct).ConfigureAwait(false);
        }

        return new ChannelResult(attempts, null, added);
    }

    private Task<ChannelResult> FailPendingAsync(
        HelpDispatchContext ctx, IReadOnlyList<HelpDispatchEntry> pending, string code, DateTimeOffset now, CancellationToken ct) =>
        FailEntriesAsync(ctx, pending, code, now, 1, 0, ct);

    private async Task<ChannelResult> FailEntriesAsync(
        HelpDispatchContext ctx, IReadOnlyList<HelpDispatchEntry> entries, string code, DateTimeOffset now, int attempts, int done, CancellationToken ct)
    {
        foreach (var e in entries)
            await store.MarkTicketFailedAsync(e.Id, now + TicketWait(options.Value, code, e.TicketAttempts), ct).ConfigureAwait(false);
        LogTicketFailed(logger, ctx.Header.Id, code);
        return new ChannelResult(attempts, code, done, 1);
    }

    /// <summary>
    /// Guarda el id del Bug recién creado con reintento propio (3 intentos cortos, sin el token de la petición: un apagado no debe
    /// dejar el Bug sin id). <c>false</c> si no se logró o si la cabecera ya tenía otro ticket.
    /// </summary>
    private async Task<bool> PersistTicketAsync(Guid requestId, int ticketId, IReadOnlyCollection<Guid> entryIds, DateTimeOffset now)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                return await store.MarkTicketCreatedAsync(requestId, ticketId, entryIds, now, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPersistFailed(logger, requestId, attempt, ex.GetType().Name);
                if (attempt < 3)
                    await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt)).ConfigureAwait(false);
            }
        }

        return false;
    }

    private async Task SaveOrphanSafelyAsync(Guid requestId, int ticketId)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                await store.SaveOrphanTicketAsync(requestId, ticketId, CancellationToken.None).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPersistFailed(logger, requestId, attempt, ex.GetType().Name);
                if (attempt < 3)
                    await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt)).ConfigureAwait(false);
            }
        }
    }

    private static TimeSpan TicketWait(IdentityHelpOptions settings, string code, int previousAttempts) =>
        code == "not_configured" ? settings.NotConfiguredBackoff : settings.Backoff(previousAttempts + 1);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ayuda de identidad: el correo a soporte de la solicitud {RequestId} no salió ({ErrorCode}); se reintenta.")]
    private static partial void LogEmailFailed(ILogger logger, Guid requestId, string errorCode);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ayuda de identidad: ticket {TicketId} creado para la solicitud {RequestId} ({Entradas} novedad(es)).")]
    private static partial void LogTicketCreated(ILogger logger, Guid requestId, int ticketId, int entradas);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ayuda de identidad: el ticket de la solicitud {RequestId} quedó pendiente ({ErrorCode}); se reintenta.")]
    private static partial void LogTicketFailed(ILogger logger, Guid requestId, string errorCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ayuda de identidad: el Bug {WorkItemId} de la solicitud {RequestId} existe en ADO pero su id no se pudo guardar; se marca como huérfano para no crear otro.")]
    private static partial void LogOrphanTicket(ILogger logger, Guid requestId, int workItemId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ayuda de identidad: no se pudo guardar el ticket de la solicitud {RequestId} (intento {Attempt}, {ErrorType}).")]
    private static partial void LogPersistFailed(ILogger logger, Guid requestId, int attempt, string errorType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ayuda de identidad: no se pudo cerrar el ciclo de la solicitud {RequestId} ({ErrorType}); el arrendamiento vence solo.")]
    private static partial void LogFinishFailed(ILogger logger, Guid requestId, string errorType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ayuda de identidad: error inesperado en el canal {Channel} de la solicitud {RequestId} ({ErrorType}).")]
    private static partial void LogChannelError(ILogger logger, Guid requestId, string channel, string errorType);
}

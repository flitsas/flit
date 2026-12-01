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
        var now = clock.GetUtcNow();
        var claimed = await store.ClaimAsync(now, TimeSpan.FromSeconds(Math.Max(30, settings.LeaseSeconds)), Math.Max(1, settings.BatchSize), ct)
            .ConfigureAwait(false);

        var summary = new IdentityHelpDispatchSummary();
        foreach (var requestId in claimed)
        {
            ct.ThrowIfCancellationRequested();
            summary = Add(summary, await DispatchOneAsync(requestId, ct).ConfigureAwait(false));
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
            await store.FinishAsync(
                requestId, emailResult.Attempts, emailResult.Error, ticketResult.Attempts, ticketResult.Error, clock.GetUtcNow(), CancellationToken.None)
                .ConfigureAwait(false);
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

        // Primer envío: crea el Bug con TODO lo pendiente (también lo que aún no vencía su espera: se acumula).
        if (ctx.Header.TicketId is null)
        {
            var pending = ctx.Entries.Where(e => e.TicketPending).ToList();
            var ticket = IdentityHelpComposer.ComposeTicket(
                ctx, pending, caseSettings.DeployEnvironment, gateway.ResolveAffectedModule(settings.AffectedModule), now);
            var created = await gateway.CreateBugAsync(ticket, [], ct).ConfigureAwait(false);
            if (created.Created && created.WorkItemId is { } workItemId)
            {
                await store.MarkTicketCreatedAsync(ctx.Header.Id, workItemId, pending.Select(e => e.Id).ToList(), now, ct).ConfigureAwait(false);
                LogTicketCreated(logger, ctx.Header.Id, workItemId, pending.Count);
                return new ChannelResult(Attempts: 1, Done: 0, Created: 1);
            }

            var code = created.ErrorCode ?? "unknown";
            foreach (var e in pending)
                await store.MarkTicketFailedAsync(e.Id, now + TicketWait(settings, code, e.TicketAttempts), ct).ConfigureAwait(false);
            LogTicketFailed(logger, ctx.Header.Id, code);
            return new ChannelResult(Attempts: 1, Error: code, Failed: 1);
        }

        // Reenvíos: un comentario por entrada, en orden. Ante el primer fallo se detiene (se conserva el orden) y reintenta luego.
        var attempts = 0;
        var added = 0;
        foreach (var entry in due)
        {
            ct.ThrowIfCancellationRequested();
            attempts++;
            var result = await gateway.AddCommentAsync(ctx.Header.TicketId.Value, IdentityHelpComposer.ComposeComment(entry), ct).ConfigureAwait(false);
            if (result.Added)
            {
                await store.MarkTicketSyncedAsync(entry.Id, now, ct).ConfigureAwait(false);
                added++;
                continue;
            }

            var code = result.ErrorCode ?? "unknown";
            await store.MarkTicketFailedAsync(entry.Id, now + TicketWait(settings, code, entry.TicketAttempts), ct).ConfigureAwait(false);
            LogTicketFailed(logger, ctx.Header.Id, code);
            return new ChannelResult(attempts, code, added, 1);
        }

        return new ChannelResult(attempts, null, added);
    }

    private static TimeSpan TicketWait(IdentityHelpOptions settings, string code, int previousAttempts) =>
        code == "not_configured" ? settings.NotConfiguredBackoff : settings.Backoff(previousAttempts + 1);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ayuda de identidad: el correo a soporte de la solicitud {RequestId} no salió ({ErrorCode}); se reintenta.")]
    private static partial void LogEmailFailed(ILogger logger, Guid requestId, string errorCode);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ayuda de identidad: ticket {TicketId} creado para la solicitud {RequestId} ({Entradas} novedad(es)).")]
    private static partial void LogTicketCreated(ILogger logger, Guid requestId, int ticketId, int entradas);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ayuda de identidad: el ticket de la solicitud {RequestId} quedó pendiente ({ErrorCode}); se reintenta.")]
    private static partial void LogTicketFailed(ILogger logger, Guid requestId, string errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ayuda de identidad: error inesperado en el canal {Channel} de la solicitud {RequestId} ({ErrorType}).")]
    private static partial void LogChannelError(ILogger logger, Guid requestId, string channel, string errorType);
}

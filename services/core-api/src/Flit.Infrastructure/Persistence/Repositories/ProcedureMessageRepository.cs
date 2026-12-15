using System.Text.Json;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.ProcedureMessages;
using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Persistencia transaccional del muro de mensajes por trámite (Épica #14775, HU 2.1, ADR-0091).
/// Aplica la matriz de acceso OT vs SuperAdmin (incluyendo alcance de clientes OT
/// <see cref="IOtUserClientScopeResolver"/>) y escribe mensaje + despacho en una sola transacción.
/// </summary>
public sealed class ProcedureMessageRepository : IProcedureMessageRepository
{
    private const string CannotPublishWithoutOfficeMessage =
        "El muro de mensajes se habilita cuando el trámite ha sido radicado ante un organismo de tránsito.";

    private readonly FlitDbContext _db;
    private readonly TimeProvider _clock;
    private readonly IOtUserClientScopeResolver? _clientScope;

    public ProcedureMessageRepository(
        FlitDbContext db,
        TimeProvider clock,
        IOtUserClientScopeResolver? clientScope = null)
    {
        _db = db;
        _clock = clock;
        _clientScope = clientScope;
    }

    public Task<ProcedureMessageOperationResult<ProcedureMessageThreadResult>> GetThreadAsync(
        Guid procedureInstanceId,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantAsync(async () =>
        {
            var access = await ResolveProcedureAccessAsync(procedureInstanceId, caller, cancellationToken)
                .ConfigureAwait(false);
            if (!access.Found)
                return ProcedureMessageOperationResult<ProcedureMessageThreadResult>.NotFound();

            var procedure = access.Procedure!;
            var (maxCharacters, superAdminEmails) = await LoadGlobalSettingsAsync(cancellationToken)
                .ConfigureAwait(false);

            var canPublish = procedure.TransitOfficeId.HasValue
                && TramiteEstado.RecibidosPorOrganismo.Contains(procedure.Status);

            var officeName = procedure.TransitOfficeId.HasValue
                ? await _db.TransitOffices
                    .AsNoTracking()
                    .Where(o => o.Id == procedure.TransitOfficeId.Value)
                    .Select(o => o.Name)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false)
                : null;

            var counterpartRecipients = await ResolveCounterpartRecipientsAsync(
                caller.Side,
                procedure.TransitOfficeId,
                superAdminEmails,
                cancellationToken).ConfigureAwait(false);

            var messages = await LoadMessagesAsync(procedure.Id, caller, cancellationToken)
                .ConfigureAwait(false);

            return ProcedureMessageOperationResult<ProcedureMessageThreadResult>.Ok(
                new ProcedureMessageThreadResult(
                    ProcedureInstanceId: procedure.Id,
                    ReferenceNumber: procedure.ReferenceNumber,
                    TransitOfficeId: procedure.TransitOfficeId,
                    TransitOfficeName: officeName,
                    MaxCharacters: maxCharacters,
                    CanPublish: canPublish,
                    CannotPublishReason: canPublish ? null : CannotPublishWithoutOfficeMessage,
                    CounterpartHasRecipients: counterpartRecipients.Count > 0,
                    CounterpartRecipientsCount: counterpartRecipients.Count,
                    Messages: messages));
        }, cancellationToken);

    public Task<ProcedureMessageOperationResult<ProcedureMessageItem>> PublishAsync(
        Guid procedureInstanceId,
        string body,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantAsync(async () =>
        {
            var access = await ResolveProcedureAccessAsync(procedureInstanceId, caller, cancellationToken)
                .ConfigureAwait(false);
            if (!access.Found)
                return ProcedureMessageOperationResult<ProcedureMessageItem>.NotFound();

            var procedure = access.Procedure!;
            if (!procedure.TransitOfficeId.HasValue
                || !TramiteEstado.RecibidosPorOrganismo.Contains(procedure.Status))
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.OrganismoNoAsignado(
                    CannotPublishWithoutOfficeMessage);
            }

            var (maxCharacters, superAdminEmails) = await LoadGlobalSettingsAsync(cancellationToken)
                .ConfigureAwait(false);

            if (body.Length > maxCharacters)
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                    ProcedureMessageErrorCodes.MaxCharactersExceeded,
                    $"El mensaje supera el límite configurado de {maxCharacters} caracteres.",
                    maxCharacters);
            }

            var displayName = await ResolveAuthorDisplayNameAsync(caller, cancellationToken)
                .ConfigureAwait(false);

            var now = _clock.GetUtcNow();
            var messageId = Guid.NewGuid();
            var messageRow = new ProcedureInstanceMessageRow
            {
                Id = messageId,
                TenantId = procedure.TenantId,
                ProcedureInstanceId = procedure.Id,
                AuthorSide = caller.Side,
                AuthorUserId = caller.UserId,
                AuthorDisplayName = displayName,
                Body = body,
                IsEdited = false,
                EditedAt = null,
                CreatedAt = now,
                CreatedBy = caller.UserId,
                UpdatedAt = now,
                UpdatedBy = caller.UserId,
                RowVersion = 1,
            };

            var recipientSide = ProcedureMessageAuthorSide.Counterpart(caller.Side);
            var recipients = await ResolveCounterpartRecipientsAsync(
                caller.Side,
                procedure.TransitOfficeId,
                superAdminEmails,
                cancellationToken).ConfigureAwait(false);

            var hasRecipients = recipients.Count > 0;
            var dispatchRow = new ProcedureMessageEmailDispatchRow
            {
                Id = Guid.NewGuid(),
                TenantId = procedure.TenantId,
                ProcedureInstanceId = procedure.Id,
                MessageId = messageId,
                RecipientSide = recipientSide,
                RecipientsJson = JsonSerializer.Serialize(recipients),
                Status = hasRecipients
                    ? ProcedureMessageDispatchStatus.Pendiente
                    : ProcedureMessageDispatchStatus.Omitido,
                Attempts = 0,
                NextAttemptAt = hasRecipients ? now : null,
                LeaseUntil = null,
                DispatchedAt = null,
                FailureReason = hasRecipients
                    ? null
                    : ProcedureMessageFailureReasons.SinDestinatarioConfigurado,
                CreatedAt = now,
                CreatedBy = caller.UserId,
                UpdatedAt = now,
                UpdatedBy = caller.UserId,
                RowVersion = 1,
            };

            _db.ProcedureInstanceMessages.Add(messageRow);
            _db.ProcedureMessageEmailDispatches.Add(dispatchRow);
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            return ProcedureMessageOperationResult<ProcedureMessageItem>.Ok(
                MapItem(messageRow, [], caller));
        }, cancellationToken);

    public Task<ProcedureMessageOperationResult<ProcedureMessageItem>> EditAsync(
        Guid procedureInstanceId,
        Guid messageId,
        string newBody,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantAsync(async () =>
        {
            var access = await ResolveProcedureAccessAsync(procedureInstanceId, caller, cancellationToken)
                .ConfigureAwait(false);
            if (!access.Found)
                return ProcedureMessageOperationResult<ProcedureMessageItem>.NotFound();

            var procedure = access.Procedure!;
            var messageRow = await _db.ProcedureInstanceMessages
                .FirstOrDefaultAsync(
                    m => m.Id == messageId
                         && m.ProcedureInstanceId == procedure.Id
                         && m.DeletedAt == null,
                    cancellationToken)
                .ConfigureAwait(false);

            if (messageRow is null)
                return ProcedureMessageOperationResult<ProcedureMessageItem>.NotFound("Mensaje no encontrado.");

            if (messageRow.AuthorUserId != caller.UserId
                || !string.Equals(messageRow.AuthorSide, caller.Side, StringComparison.Ordinal))
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.Forbidden(
                    ProcedureMessageErrorCodes.NotAuthor,
                    "Solo el autor puede editar su propio mensaje.");
            }

            if (string.Equals(messageRow.Body, newBody, StringComparison.Ordinal))
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                    ProcedureMessageErrorCodes.NoChanges,
                    "El texto editado debe ser diferente al mensaje actual.");
            }

            var (maxCharacters, _) = await LoadGlobalSettingsAsync(cancellationToken)
                .ConfigureAwait(false);
            if (newBody.Length > maxCharacters)
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                    ProcedureMessageErrorCodes.MaxCharactersExceeded,
                    $"El mensaje supera el límite configurado de {maxCharacters} caracteres.",
                    maxCharacters);
            }

            var existingRevisions = await _db.ProcedureInstanceMessageRevisions
                .AsNoTracking()
                .Where(r => r.MessageId == messageRow.Id)
                .OrderBy(r => r.RevisionNumber)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var nextRevisionNumber = existingRevisions.Count == 0
                ? 1
                : existingRevisions[^1].RevisionNumber + 1;

            var now = _clock.GetUtcNow();
            var previousRecordedAt = messageRow.EditedAt ?? messageRow.CreatedAt;
            var revisionRow = new ProcedureInstanceMessageRevisionRow
            {
                Id = Guid.NewGuid(),
                TenantId = procedure.TenantId,
                MessageId = messageRow.Id,
                RevisionNumber = nextRevisionNumber,
                PreviousBody = messageRow.Body,
                PreviousRecordedAt = previousRecordedAt,
                EditedAt = now,
                EditedBy = caller.UserId,
                CreatedAt = now,
                CreatedBy = caller.UserId,
            };

            messageRow.Body = newBody;
            messageRow.IsEdited = true;
            messageRow.EditedAt = now;
            messageRow.UpdatedAt = now;
            messageRow.UpdatedBy = caller.UserId;

            _db.ProcedureInstanceMessageRevisions.Add(revisionRow);
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            var allRevisions = new List<ProcedureInstanceMessageRevisionRow>(existingRevisions.Count + 1);
            allRevisions.AddRange(existingRevisions);
            allRevisions.Add(revisionRow);

            return ProcedureMessageOperationResult<ProcedureMessageItem>.Ok(
                MapItem(messageRow, allRevisions, caller));
        }, cancellationToken);

    private async Task<(bool Found, ProcedureInstance? Procedure)> ResolveProcedureAccessAsync(
        Guid procedureInstanceId,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken)
    {
        var procedure = await _db.ProcedureInstances
            .AsNoTracking()
            .FirstOrDefaultAsync(
                p => p.Id == procedureInstanceId && p.DeletedAt == null,
                cancellationToken)
            .ConfigureAwait(false);

        if (procedure is null)
            return (false, null);

        // SuperAdmin desde Operación (/api/v1/superadmin/tramites/instances/{id}/messages):
        // acceso a cualquier trámite no eliminado (la validación de OT asignado se hace por operación).
        if (caller.IsSuperAdmin && (!caller.TransitOfficeIdOverride.HasValue || caller.TransitOfficeIdOverride == Guid.Empty))
        {
            return (true, procedure);
        }

        // Contexto OT (usuario OT o SuperAdmin operando un hub OT concreto).
        Guid? scopedOfficeId = caller.TransitOfficeIdOverride is Guid overrideId && overrideId != Guid.Empty
            ? overrideId
            : await ResolveOtOfficeIdAsync(caller.OtTenantId, cancellationToken).ConfigureAwait(false);

        if (scopedOfficeId is null)
            return (false, null);

        if (procedure.TransitOfficeId != scopedOfficeId.Value
            || !TramiteEstado.RecibidosPorOrganismo.Contains(procedure.Status))
        {
            return (false, null);
        }

        if (!caller.IsSuperAdmin && _clientScope is not null)
        {
            var restriction = await _clientScope
                .GetRestrictionAsync(scopedOfficeId.Value, cancellationToken)
                .ConfigureAwait(false);

            if (restriction is not null && !restriction.Allows(procedure.TenantId))
                throw new OtProcedureOutOfClientScopeException();
        }

        return (true, procedure);
    }

    private async Task<Guid?> ResolveOtOfficeIdAsync(Guid? otTenantId, CancellationToken cancellationToken)
    {
        if (!otTenantId.HasValue || otTenantId.Value == Guid.Empty)
            return null;

        return await _db.TransitOfficeProfiles
            .AsNoTracking()
            .Where(p => p.TenantId == otTenantId.Value)
            .Select(p => (Guid?)p.TransitOfficeId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<(int MaxCharacters, IReadOnlyList<string> SuperAdminEmails)> LoadGlobalSettingsAsync(
        CancellationToken cancellationToken)
    {
        var settings = await _db.ProcedureMessageSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (settings is null)
            return (ProcedureMessageSettingsRules.DefaultMaxCharacters, []);

        var maxChars = ProcedureMessageSettingsRules.IsValidMaxCharacters(settings.MaxCharacters)
            ? settings.MaxCharacters
            : ProcedureMessageSettingsRules.DefaultMaxCharacters;

        return (maxChars, ParseEmailsJson(settings.SuperAdminEmailsJson));
    }

    private async Task<IReadOnlyList<string>> ResolveCounterpartRecipientsAsync(
        string authorSide,
        Guid? transitOfficeId,
        IReadOnlyList<string> superAdminEmails,
        CancellationToken cancellationToken)
    {
        if (string.Equals(authorSide, ProcedureMessageAuthorSide.Ot, StringComparison.Ordinal))
            return superAdminEmails;

        if (!transitOfficeId.HasValue)
            return [];

        var row = await _db.TransitOfficeMessageRecipients
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.TransitOfficeId == transitOfficeId.Value, cancellationToken)
            .ConfigureAwait(false);

        return row is null ? [] : ParseEmailsJson(row.EmailsJson);
    }

    private async Task<string> ResolveAuthorDisplayNameAsync(
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken)
    {
        var fromDb = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == caller.UserId)
            .Select(u => u.DisplayName)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(fromDb))
            return fromDb.Trim();

        if (!string.IsNullOrWhiteSpace(caller.DisplayName))
            return caller.DisplayName.Trim();

        return string.Equals(caller.Side, ProcedureMessageAuthorSide.SuperAdmin, StringComparison.Ordinal)
            ? "Super Administrador"
            : "Organismo de Tránsito";
    }

    private async Task<IReadOnlyList<ProcedureMessageItem>> LoadMessagesAsync(
        Guid procedureInstanceId,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken)
    {
        var rows = await _db.ProcedureInstanceMessages
            .AsNoTracking()
            .Where(m => m.ProcedureInstanceId == procedureInstanceId && m.DeletedAt == null)
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (rows.Count == 0)
            return [];

        var messageIds = rows.Select(r => r.Id).ToList();
        var revisions = await _db.ProcedureInstanceMessageRevisions
            .AsNoTracking()
            .Where(r => messageIds.Contains(r.MessageId))
            .OrderBy(r => r.RevisionNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var revisionsByMessage = revisions
            .GroupBy(r => r.MessageId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ProcedureInstanceMessageRevisionRow>)g.ToList());

        return rows
            .Select(r => MapItem(
                r,
                revisionsByMessage.TryGetValue(r.Id, out var revs) ? revs : [],
                caller))
            .ToList();
    }

    private static ProcedureMessageItem MapItem(
        ProcedureInstanceMessageRow row,
        IReadOnlyList<ProcedureInstanceMessageRevisionRow> revisions,
        ProcedureMessageCaller caller) =>
        new(
            Id: row.Id,
            ProcedureInstanceId: row.ProcedureInstanceId,
            AuthorSide: row.AuthorSide,
            AuthorUserId: row.AuthorUserId,
            AuthorDisplayName: row.AuthorDisplayName,
            Body: row.Body,
            IsEdited: row.IsEdited,
            CreatedAt: row.CreatedAt,
            EditedAt: row.EditedAt,
            IsOwnMessage: row.AuthorUserId == caller.UserId
                && string.Equals(row.AuthorSide, caller.Side, StringComparison.Ordinal),
            Revisions: revisions
                .OrderBy(r => r.RevisionNumber)
                .Select(r => new ProcedureMessageRevisionItem(
                    r.Id,
                    r.RevisionNumber,
                    r.PreviousBody,
                    r.PreviousRecordedAt,
                    r.EditedAt,
                    r.EditedBy))
                .ToList());

    private static List<string> ParseEmailsJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(json);
            return parsed is null
                ? []
                : parsed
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

    private async Task<T> ExecuteCrossTenantAsync<T>(
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (_db.Database.IsRelational())
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                var transaction = await _db.Database
                    .BeginTransactionAsync(cancellationToken)
                    .ConfigureAwait(false);

                await using (transaction.ConfigureAwait(false))
                {
                    await _db.Database.ExecuteSqlRawAsync(
                        "SET LOCAL row_security = off",
                        cancellationToken).ConfigureAwait(false);

                    var result = await action().ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return result;
                }
            }).ConfigureAwait(false);
        }

        return await action().ConfigureAwait(false);
    }
}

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
/// Persistencia transaccional del muro de mensajes por trámite, por hilo de canal (Épica #14775; ADR-0091 y ADR-0102).
/// <list type="bullet">
///   <item>El hilo es obligatorio en cada operación y pasa por <see cref="ProcedureMessageThreadPolicy"/> (única matriz):
///   no visible ⇒ <c>NotFound</c>; solo lectura con POST/PATCH ⇒ <c>ReadOnly</c> (SP-2, SP-3).</item>
///   <item>Ninguna consulta de mensajes omite el hilo; en <c>gestor-organismo</c> solo se ven los del organismo actual
///   del trámite (S-3). La edición busca por (id, trámite, hilo): fuera del hilo visible ⇒ <c>NotFound</c> (SP-9).</item>
///   <item>Acceso al trámite por viewer con defensa en profundidad (SP-7): la RLS está desactivada en la transacción
///   (<c>row_security = off</c>), así que el tenant del gestor y el alcance de la red se vuelven a comprobar aquí. En el
///   camino OT, sin <see cref="IOtUserClientScopeResolver"/> no hay acceso (fail-closed, SP-6).</item>
///   <item>Mensaje + despacho en una sola transacción; el lado y los correos del despacho los decide
///   <see cref="IProcedureMessageRecipientResolver"/> (G6). H-A: el mensaje guarda el organismo actual del trámite.</item>
/// </list>
/// </summary>
public sealed class ProcedureMessageRepository : IProcedureMessageRepository
{
    private const string CannotPublishWithoutOfficeMessage =
        "El muro de mensajes se habilita cuando el trámite ha sido radicado ante un organismo de tránsito.";

    private const string ReadOnlyMessage = "Este hilo es de solo lectura para tu perfil.";

    /// <summary>Orden de las pestañas por viewer (contrato §3.1).</summary>
    private static readonly Dictionary<ProcedureMessageViewer, string[]> ThreadOrder =
        new Dictionary<ProcedureMessageViewer, string[]>
        {
            [ProcedureMessageViewer.Gestor] = [ProcedureMessageThread.GestorOrganismo, ProcedureMessageThread.GestorPlataforma],
            [ProcedureMessageViewer.Red] = [ProcedureMessageThread.GestorOrganismo, ProcedureMessageThread.GestorPlataforma],
            [ProcedureMessageViewer.Ot] = [ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageThread.GestorOrganismo],
            [ProcedureMessageViewer.SuperAdmin] =
            [
                ProcedureMessageThread.OrganismoPlataforma,
                ProcedureMessageThread.GestorPlataforma,
                ProcedureMessageThread.GestorOrganismo,
            ],
        };

    private readonly FlitDbContext _db;
    private readonly TimeProvider _clock;
    private readonly IProcedureMessageRecipientResolver _recipients;
    private readonly IOtUserClientScopeResolver? _clientScope;

    public ProcedureMessageRepository(
        FlitDbContext db,
        TimeProvider clock,
        IProcedureMessageRecipientResolver recipients,
        IOtUserClientScopeResolver? clientScope = null)
    {
        _db = db;
        _clock = clock;
        _recipients = recipients;
        _clientScope = clientScope;
    }

    public Task<ProcedureMessageOperationResult<ProcedureMessageThreadResult>> GetThreadAsync(
        Guid procedureInstanceId,
        string? thread,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (ProcedureMessageThreadPolicy.Authorize(caller.Viewer, thread, ProcedureMessageOperation.Leer)
            != ProcedureMessageThreadDecision.Permitido)
        {
            return Task.FromResult(ProcedureMessageOperationResult<ProcedureMessageThreadResult>.NotFound());
        }

        var hilo = thread!;
        return ExecuteCrossTenantAsync(async () =>
        {
            var procedure = await ResolveProcedureAccessAsync(procedureInstanceId, caller, cancellationToken)
                .ConfigureAwait(false);
            if (procedure is null)
                return ProcedureMessageOperationResult<ProcedureMessageThreadResult>.NotFound();

            var maxCharacters = await LoadMaxCharactersAsync(cancellationToken).ConfigureAwait(false);
            var enabled = IsEnabled(procedure);
            var readOnly = ProcedureMessageThreadPolicy.Resolve(caller.Viewer, hilo) == ProcedureMessageThreadAccess.Read;
            var canPublish = !readOnly && enabled;

            // Destinatarios solo donde se puede publicar (contrato §3.1, nota S-a): en solo lectura no hay lado propio.
            var recipientsCount = canPublish
                ? (await _recipients.ResolveAsync(procedure, hilo, caller.Side!, cancellationToken).ConfigureAwait(false)).Count
                : 0;

            var officeName = await LoadOfficeNameAsync(procedure.TransitOfficeId, cancellationToken).ConfigureAwait(false);
            var companyName = await LoadCompanyNameAsync(procedure.TenantId, cancellationToken).ConfigureAwait(false);
            var messages = await LoadMessagesAsync(procedure, hilo, caller, cancellationToken).ConfigureAwait(false);
            var seesOffice = caller.Viewer is ProcedureMessageViewer.Ot or ProcedureMessageViewer.SuperAdmin;

            return ProcedureMessageOperationResult<ProcedureMessageThreadResult>.Ok(
                new ProcedureMessageThreadResult(
                    ProcedureInstanceId: procedure.Id,
                    ReferenceNumber: procedure.ReferenceNumber,
                    Thread: hilo,
                    TransitOfficeId: seesOffice ? procedure.TransitOfficeId : null,
                    TransitOfficeName: officeName,
                    CompanyName: companyName,
                    MaxCharacters: maxCharacters,
                    CanPublish: canPublish,
                    ReadOnly: readOnly,
                    CannotPublishCode: CannotPublishCode(readOnly, enabled),
                    CannotPublishReason: readOnly ? ReadOnlyMessage : enabled ? null : CannotPublishWithoutOfficeMessage,
                    CounterpartHasRecipients: canPublish && recipientsCount > 0,
                    CounterpartRecipientsCount: caller.IsSuperAdmin ? recipientsCount : null,
                    AvailableThreads: BuildAvailableThreads(caller.Viewer, enabled),
                    Messages: messages));
        }, cancellationToken);
    }

    public Task<ProcedureMessageOperationResult<ProcedureMessageItem>> PublishAsync(
        Guid procedureInstanceId,
        string? thread,
        string body,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var decision = ProcedureMessageThreadPolicy.Authorize(caller.Viewer, thread, ProcedureMessageOperation.Publicar);
        if (decision == ProcedureMessageThreadDecision.NoVisible)
            return Task.FromResult(ProcedureMessageOperationResult<ProcedureMessageItem>.NotFound());

        var hilo = thread!;
        return ExecuteCrossTenantAsync(async () =>
        {
            var procedure = await ResolveProcedureAccessAsync(procedureInstanceId, caller, cancellationToken)
                .ConfigureAwait(false);
            if (procedure is null)
                return ProcedureMessageOperationResult<ProcedureMessageItem>.NotFound();

            if (decision == ProcedureMessageThreadDecision.SoloLectura || caller.Side is null)
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ReadOnly(ReadOnlyMessage);

            if (!IsEnabled(procedure))
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.OrganismoNoAsignado(
                    CannotPublishWithoutOfficeMessage);
            }

            var maxCharacters = await LoadMaxCharactersAsync(cancellationToken).ConfigureAwait(false);
            if (body.Length > maxCharacters)
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                    ProcedureMessageErrorCodes.MaxCharactersExceeded,
                    $"El mensaje supera el límite configurado de {maxCharacters} caracteres.",
                    maxCharacters);
            }

            var side = caller.Side;
            var displayName = await ResolveAuthorDisplayNameAsync(caller, side, cancellationToken).ConfigureAwait(false);
            var entityName = await ResolveAuthorEntityNameAsync(procedure, side, cancellationToken).ConfigureAwait(false);
            var recipientSide = _recipients.RecipientSide(hilo, side);
            var recipients = await _recipients.ResolveAsync(procedure, hilo, side, cancellationToken).ConfigureAwait(false);

            var now = _clock.GetUtcNow();
            var messageId = Guid.NewGuid();
            var messageRow = new ProcedureInstanceMessageRow
            {
                Id = messageId,
                TenantId = procedure.TenantId,
                ProcedureInstanceId = procedure.Id,
                // H-A: la columna es NOT NULL con FK; IsEnabled ya garantizó que el trámite tiene organismo.
                TransitOfficeId = procedure.TransitOfficeId!.Value,
                Thread = hilo,
                AuthorSide = side,
                AuthorUserId = caller.UserId,
                AuthorDisplayName = displayName,
                AuthorEntityName = entityName,
                Body = body,
                IsEdited = false,
                EditedAt = null,
                CreatedAt = now,
                CreatedBy = caller.UserId,
                UpdatedAt = now,
                UpdatedBy = caller.UserId,
                RowVersion = 1,
            };

            var hasRecipients = recipients.Count > 0;
            var dispatchStatus = hasRecipients
                ? ProcedureMessageDispatchStatus.Pendiente
                : ProcedureMessageDispatchStatus.Omitido;
            var dispatchRow = new ProcedureMessageEmailDispatchRow
            {
                Id = Guid.NewGuid(),
                TenantId = procedure.TenantId,
                ProcedureInstanceId = procedure.Id,
                MessageId = messageId,
                RecipientSide = recipientSide,
                RecipientsJson = JsonSerializer.Serialize(recipients),
                Status = dispatchStatus,
                Attempts = 0,
                NextAttemptAt = hasRecipients ? now : null,
                LeaseUntil = null,
                DispatchedAt = null,
                FailureReason = hasRecipients ? null : ProcedureMessageFailureReasons.SinDestinatarioConfigurado,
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
                MapItem(messageRow, [], caller) with { DispatchStatus = dispatchStatus });
        }, cancellationToken);
    }

    public Task<ProcedureMessageOperationResult<ProcedureMessageItem>> EditAsync(
        Guid procedureInstanceId,
        string? thread,
        Guid messageId,
        string newBody,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var decision = ProcedureMessageThreadPolicy.Authorize(caller.Viewer, thread, ProcedureMessageOperation.Editar);
        if (decision == ProcedureMessageThreadDecision.NoVisible)
            return Task.FromResult(ProcedureMessageOperationResult<ProcedureMessageItem>.NotFound());

        var hilo = thread!;
        return ExecuteCrossTenantAsync(async () =>
        {
            var procedure = await ResolveProcedureAccessAsync(procedureInstanceId, caller, cancellationToken)
                .ConfigureAwait(false);
            if (procedure is null)
                return ProcedureMessageOperationResult<ProcedureMessageItem>.NotFound();

            if (decision == ProcedureMessageThreadDecision.SoloLectura || caller.Side is null)
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ReadOnly(ReadOnlyMessage);

            // SP-9: el mensaje se busca SOLO dentro del hilo visible (y, en gestor-organismo, del organismo actual).
            var officeFilter = OfficeFilter(procedure, hilo);
            var messageRow = await _db.ProcedureInstanceMessages
                .Where(m => m.Id == messageId
                            && m.ProcedureInstanceId == procedure.Id
                            && m.Thread == hilo
                            && m.DeletedAt == null
                            && (officeFilter == null || m.TransitOfficeId == officeFilter))
                .FirstOrDefaultAsync(cancellationToken)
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

            var existingRevisions = await _db.ProcedureInstanceMessageRevisions
                .AsNoTracking()
                .Where(r => r.MessageId == messageRow.Id)
                .OrderBy(r => r.RevisionNumber)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            // SP-19: con el tope alcanzado no se crea revisión; el usuario debe publicar un mensaje nuevo.
            if (existingRevisions.Count >= ProcedureMessageLimits.MaxRevisionsPerMessage)
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                    ProcedureMessageErrorCodes.LimiteRevisionesExcedido,
                    ProcedureMessageLimits.MaxRevisionsMessage);
            }

            if (string.Equals(messageRow.Body, newBody, StringComparison.Ordinal))
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                    ProcedureMessageErrorCodes.NoChanges,
                    "El texto editado debe ser diferente al mensaje actual.");
            }

            var maxCharacters = await LoadMaxCharactersAsync(cancellationToken).ConfigureAwait(false);
            if (newBody.Length > maxCharacters)
            {
                return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                    ProcedureMessageErrorCodes.MaxCharactersExceeded,
                    $"El mensaje supera el límite configurado de {maxCharacters} caracteres.",
                    maxCharacters);
            }

            var nextRevisionNumber = existingRevisions.Count == 0
                ? 1
                : existingRevisions[^1].RevisionNumber + 1;

            var now = _clock.GetUtcNow();
            var revisionRow = new ProcedureInstanceMessageRevisionRow
            {
                Id = Guid.NewGuid(),
                TenantId = procedure.TenantId,
                MessageId = messageRow.Id,
                RevisionNumber = nextRevisionNumber,
                PreviousBody = messageRow.Body,
                PreviousRecordedAt = messageRow.EditedAt ?? messageRow.CreatedAt,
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

            return ProcedureMessageOperationResult<ProcedureMessageItem>.Ok(MapItem(messageRow, allRevisions, caller));
        }, cancellationToken);
    }

    /// <summary>
    /// Trámite visible para el viewer, o <c>null</c> (⇒ 404). Gestor: su tenant; Red: su alcance de lectura; Super Admin:
    /// cualquiera no eliminado; OT (o SA en el hub): organismo asignado, estado recibido y alcance de cliente.
    /// </summary>
    private async Task<ProcedureInstance?> ResolveProcedureAccessAsync(
        Guid procedureInstanceId,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken)
    {
        var procedure = await _db.ProcedureInstances
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == procedureInstanceId && p.DeletedAt == null, cancellationToken)
            .ConfigureAwait(false);

        if (procedure is null)
            return null;

        switch (caller.Viewer)
        {
            case ProcedureMessageViewer.Gestor:
                // SP-7: el endpoint ya validó el acceso del detalle; aquí se repite el tenant porque la RLS está apagada.
                return caller.TenantId is { } tenantId && tenantId != Guid.Empty && procedure.TenantId == tenantId
                    ? procedure
                    : null;

            case ProcedureMessageViewer.Red:
                return caller.NetworkScope is { IsAll: false } scope && scope.CanRead(procedure.TenantId)
                    ? procedure
                    : null;

            case ProcedureMessageViewer.SuperAdmin
                when !caller.TransitOfficeIdOverride.HasValue || caller.TransitOfficeIdOverride == Guid.Empty:
                return procedure;

            case ProcedureMessageViewer.SuperAdmin:
            case ProcedureMessageViewer.Ot:
                return await ResolveOtAccessAsync(procedure, caller, cancellationToken).ConfigureAwait(false);

            default:
                return null;
        }
    }

    private async Task<ProcedureInstance?> ResolveOtAccessAsync(
        ProcedureInstance procedure,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken)
    {
        // SP-6: sin el resolvedor de alcance de clientes no se puede decidir el acceso de un usuario OT ⇒ fail-closed.
        if (!caller.IsSuperAdmin && _clientScope is null)
        {
            throw new InvalidOperationException(
                "IOtUserClientScopeResolver no está registrado: el acceso OT al muro de mensajes no se puede validar.");
        }

        Guid? scopedOfficeId = caller.TransitOfficeIdOverride is Guid overrideId && overrideId != Guid.Empty
            ? overrideId
            : await ResolveOtOfficeIdAsync(caller.OtTenantId, cancellationToken).ConfigureAwait(false);

        if (scopedOfficeId is null
            || procedure.TransitOfficeId != scopedOfficeId.Value
            || !TramiteEstado.RecibidosPorOrganismo.Contains(procedure.Status))
        {
            return null;
        }

        if (!caller.IsSuperAdmin)
        {
            var restriction = await _clientScope!
                .GetRestrictionAsync(scopedOfficeId.Value, cancellationToken)
                .ConfigureAwait(false);

            if (restriction is not null && !restriction.Allows(procedure.TenantId))
                throw new OtProcedureOutOfClientScopeException();
        }

        return procedure;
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

    /// <summary>Habilitación de publicación, la misma para los tres hilos (D-estado): organismo asignado + recibido.</summary>
    private static bool IsEnabled(ProcedureInstance procedure) =>
        procedure.TransitOfficeId.HasValue && TramiteEstado.RecibidosPorOrganismo.Contains(procedure.Status);

    private static string? CannotPublishCode(bool readOnly, bool enabled) =>
        readOnly
            ? ProcedureMessageErrorCodes.HiloSoloLectura
            : enabled ? null : ProcedureMessageErrorCodes.OrganismoNoAsignado;

    private static List<ProcedureMessageThreadCapability> BuildAvailableThreads(
        ProcedureMessageViewer viewer,
        bool enabled)
    {
        if (!ThreadOrder.TryGetValue(viewer, out var order))
            return [];

        return order
            .Select(t => (Thread: t, Access: ProcedureMessageThreadPolicy.Resolve(viewer, t)))
            .Where(x => x.Access != ProcedureMessageThreadAccess.None)
            .Select(x =>
            {
                var readOnly = x.Access == ProcedureMessageThreadAccess.Read;
                return new ProcedureMessageThreadCapability(
                    x.Thread,
                    readOnly,
                    CanPublish: !readOnly && enabled,
                    CannotPublishCode(readOnly, enabled));
            })
            .ToList();
    }

    /// <summary>S-3: en <c>gestor-organismo</c> solo cuenta el organismo actual del trámite; en los otros hilos, ninguno.</summary>
    private static Guid? OfficeFilter(ProcedureInstance procedure, string thread) =>
        string.Equals(thread, ProcedureMessageThread.GestorOrganismo, StringComparison.Ordinal)
            ? procedure.TransitOfficeId ?? Guid.Empty
            : null;

    private async Task<int> LoadMaxCharactersAsync(CancellationToken cancellationToken)
    {
        var maxChars = await _db.ProcedureMessageSettings
            .AsNoTracking()
            .Select(s => (int?)s.MaxCharacters)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return maxChars is { } value && ProcedureMessageSettingsRules.IsValidMaxCharacters(value)
            ? value
            : ProcedureMessageSettingsRules.DefaultMaxCharacters;
    }

    private async Task<string?> LoadOfficeNameAsync(Guid? transitOfficeId, CancellationToken cancellationToken) =>
        transitOfficeId.HasValue
            ? await _db.TransitOffices
                .AsNoTracking()
                .Where(o => o.Id == transitOfficeId.Value)
                .Select(o => o.Name)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
            : null;

    /// <summary>Mismo dato que <c>tenantName</c> del detalle de red (<c>GetTenantNamesAsync</c>: razón social).</summary>
    private async Task<string?> LoadCompanyNameAsync(Guid tenantId, CancellationToken cancellationToken) =>
        await _db.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.LegalName)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    private async Task<string> ResolveAuthorDisplayNameAsync(
        ProcedureMessageCaller caller,
        string side,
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

        return side switch
        {
            ProcedureMessageAuthorSide.SuperAdmin => "Super Administrador",
            ProcedureMessageAuthorSide.Ot => "Organismo de Tránsito",
            ProcedureMessageAuthorSide.Gestor => "Empresa gestora",
            _ => throw new InvalidOperationException("Lado del autor desconocido."),
        };
    }

    /// <summary>
    /// Entidad visible del autor (D-autor «Nombre · Entidad»), resuelta en el servidor (SP-8): organismo del trámite (OT),
    /// razón social de la empresa del trámite (GESTOR) o <c>null</c> para la plataforma (la UI pone «Plataforma»).
    /// </summary>
    private async Task<string?> ResolveAuthorEntityNameAsync(
        ProcedureInstance procedure,
        string side,
        CancellationToken cancellationToken) =>
        side switch
        {
            ProcedureMessageAuthorSide.Ot => await LoadOfficeNameAsync(procedure.TransitOfficeId, cancellationToken).ConfigureAwait(false),
            ProcedureMessageAuthorSide.Gestor => await LoadCompanyNameAsync(procedure.TenantId, cancellationToken).ConfigureAwait(false),
            ProcedureMessageAuthorSide.SuperAdmin => null,
            _ => throw new InvalidOperationException("Lado del autor desconocido."),
        };

    private async Task<IReadOnlyList<ProcedureMessageItem>> LoadMessagesAsync(
        ProcedureInstance procedure,
        string thread,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken)
    {
        var officeFilter = OfficeFilter(procedure, thread);
        var rows = await _db.ProcedureInstanceMessages
            .AsNoTracking()
            .Where(m => m.ProcedureInstanceId == procedure.Id
                        && m.Thread == thread
                        && m.DeletedAt == null
                        && (officeFilter == null || m.TransitOfficeId == officeFilter))
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (rows.Count == 0)
            return [];

        // Revisiones solo de los mensajes ya filtrados por hilo (SP-2).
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

    /// <summary>DTO sin <c>AuthorUserId</c> ni <c>EditedBy</c> (SP-11). Para la cabeza de red, nunca es mensaje propio.</summary>
    private static ProcedureMessageItem MapItem(
        ProcedureInstanceMessageRow row,
        IReadOnlyList<ProcedureInstanceMessageRevisionRow> revisions,
        ProcedureMessageCaller caller) =>
        new(
            Id: row.Id,
            ProcedureInstanceId: row.ProcedureInstanceId,
            Thread: row.Thread,
            AuthorSide: row.AuthorSide,
            AuthorDisplayName: row.AuthorDisplayName,
            AuthorEntityName: row.AuthorEntityName,
            Body: row.Body,
            IsEdited: row.IsEdited,
            CreatedAt: row.CreatedAt,
            EditedAt: row.EditedAt,
            IsOwnMessage: caller.Side is not null
                && row.AuthorUserId == caller.UserId
                && string.Equals(row.AuthorSide, caller.Side, StringComparison.Ordinal),
            Revisions: revisions
                .OrderBy(r => r.RevisionNumber)
                .Select(r => new ProcedureMessageRevisionItem(
                    r.Id,
                    r.RevisionNumber,
                    r.PreviousBody,
                    r.PreviousRecordedAt,
                    r.EditedAt))
                .ToList());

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

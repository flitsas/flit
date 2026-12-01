using System.Data;
using System.Data.Common;
using Flit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Flit.Infrastructure.IdentityHelp;

/// <summary>Cabecera de la solicitud (una por validación) tal como la ve el despacho.</summary>
/// <param name="OrphanTicketId">Bug creado en ADO cuyo id no alcanzó a guardarse como <c>ticket_id</c>: impide crear otro (Épica #14777).</param>
internal sealed record HelpDispatchHeader(
    Guid Id, Guid TenantId, Guid ValidationId, Guid? ProcedureInstanceId, int? TicketId, int? OrphanTicketId = null);

/// <summary>Un envío del cliente con el estado de despacho de cada canal.</summary>
internal sealed record HelpDispatchEntry(
    Guid Id,
    string Novedad,
    string? Paso,
    DateTimeOffset CreatedAt,
    bool EmailPending,
    bool EmailDue,
    int EmailAttempts,
    bool TicketPending,
    bool TicketDue,
    int TicketAttempts);

/// <summary>
/// Contexto para armar el correo y el ticket: lo que se lee de la validación al despachar (no se duplica en las tablas de la
/// solicitud). NUNCA incluye documento, imágenes ni token.
/// </summary>
internal sealed record HelpDispatchContext(
    HelpDispatchHeader Header,
    IReadOnlyList<HelpDispatchEntry> Entries,
    string ClientName,
    string ClientEmail,
    int Attempt,
    string? PartyRole,
    string? ProcedureReference,
    string CompanyName);

/// <summary>
/// Épica #14777 — acceso del despacho a <c>tramites.identity_help_requests</c> / <c>identity_help_request_entries</c> (DDL 209), con SQL
/// parametrizado y sin entidad EF. El despacho es entre tenants: la app conecta como owner de las tablas (RLS decorativa), igual que
/// los demás procesos en segundo plano.
/// </summary>
internal interface IIdentityHelpDispatchStore
{
    /// <summary>Reclama (arrendamiento) hasta <paramref name="batch"/> solicitudes con algún canal pendiente y vencido.</summary>
    Task<IReadOnlyList<Guid>> ClaimAsync(DateTimeOffset now, TimeSpan lease, int batch, CancellationToken ct = default);

    Task<HelpDispatchContext?> LoadAsync(Guid requestId, DateTimeOffset now, CancellationToken ct = default);

    Task MarkEmailSentAsync(Guid entryId, DateTimeOffset now, CancellationToken ct = default);

    Task MarkEmailFailedAsync(Guid entryId, DateTimeOffset nextAttemptAt, CancellationToken ct = default);

    /// <summary>
    /// Guarda el ticket en la cabecera y marca como reflejadas en él las entradas incluidas al crearlo. <c>false</c> = la cabecera ya
    /// tenía ticket (no se tocó nada).
    /// </summary>
    Task<bool> MarkTicketCreatedAsync(Guid requestId, int ticketId, IReadOnlyCollection<Guid> entryIds, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Deja constancia del Bug cuyo <c>ticket_id</c> no se pudo guardar, para que no se cree otro.</summary>
    Task SaveOrphanTicketAsync(Guid requestId, int ticketId, CancellationToken ct = default);

    Task MarkTicketSyncedAsync(Guid entryId, DateTimeOffset now, CancellationToken ct = default);

    Task MarkTicketFailedAsync(Guid entryId, DateTimeOffset nextAttemptAt, CancellationToken ct = default);

    /// <summary>
    /// Cierra el ciclo de la cabecera: recalcula el estado resumen de cada canal a partir de las entradas, suma los intentos,
    /// guarda el último código de error (sin PII) y libera el arrendamiento.
    /// </summary>
    Task FinishAsync(
        Guid requestId, int emailAttempts, string? emailError, int ticketAttempts, string? ticketError, DateTimeOffset now, CancellationToken ct = default);
}

internal sealed class IdentityHelpDispatchStore(FlitDbContext db) : IIdentityHelpDispatchStore
{
    public async Task<IReadOnlyList<Guid>> ClaimAsync(DateTimeOffset now, TimeSpan lease, int batch, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE tramites.identity_help_requests h
               SET lease_until = @leaseUntil
             WHERE h.id IN (
                   SELECT r.id
                     FROM tramites.identity_help_requests r
                    WHERE (r.lease_until IS NULL OR r.lease_until < @now)
                      AND EXISTS (
                          SELECT 1 FROM tramites.identity_help_request_entries e
                           WHERE e.request_id = r.id
                             AND ((e.email_sent_at IS NULL AND (e.email_next_attempt_at IS NULL OR e.email_next_attempt_at <= @now))
                               OR (e.ticket_synced_at IS NULL AND (e.ticket_next_attempt_at IS NULL OR e.ticket_next_attempt_at <= @now))))
                    ORDER BY r.created_at
                    LIMIT @batch
                      FOR UPDATE SKIP LOCKED)
            RETURNING h.id
            """;
        return await WithCommandAsync(sql, cmd =>
        {
            Add(cmd, "now", NpgsqlDbType.TimestampTz, now.ToUniversalTime());
            Add(cmd, "leaseUntil", NpgsqlDbType.TimestampTz, (now + lease).ToUniversalTime());
            Add(cmd, "batch", NpgsqlDbType.Integer, batch);
        }, async cmd =>
        {
            var ids = new List<Guid>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                ids.Add(reader.GetGuid(0));
            return (IReadOnlyList<Guid>)ids;
        }, ct).ConfigureAwait(false);
    }

    public async Task<HelpDispatchContext?> LoadAsync(Guid requestId, DateTimeOffset now, CancellationToken ct = default)
    {
        const string headerSql = """
            SELECT r.id, r.tenant_id, r.validation_id, r.procedure_instance_id, r.ticket_id,
                   v.name, v.email, v.attempts, v.party_role, pi.reference_number, t.legal_name, r.ticket_orphan_id
              FROM tramites.identity_help_requests r
              JOIN tramites.procedure_instance_biometric_validations v ON v.id = r.validation_id
              LEFT JOIN tramites.procedure_instances pi ON pi.id = r.procedure_instance_id
              LEFT JOIN identity.tenants t ON t.id = r.tenant_id
             WHERE r.id = @id
            """;
        var head = await WithCommandAsync(headerSql, cmd => Add(cmd, "id", NpgsqlDbType.Uuid, requestId), async cmd =>
        {
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                return null;
            return new
            {
                Header = new HelpDispatchHeader(
                    reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2),
                    reader.IsDBNull(3) ? null : reader.GetGuid(3),
                    reader.IsDBNull(4) ? null : reader.GetInt32(4),
                    reader.IsDBNull(11) ? null : reader.GetInt32(11)),
                Name = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                Email = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                Attempt = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                PartyRole = reader.IsDBNull(8) ? null : reader.GetString(8),
                Reference = reader.IsDBNull(9) ? null : reader.GetString(9),
                Company = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
            };
        }, ct).ConfigureAwait(false);
        if (head is null)
            return null;

        const string entriesSql = """
            SELECT id, novedad, paso, created_at,
                   email_sent_at IS NULL, (email_sent_at IS NULL AND (email_next_attempt_at IS NULL OR email_next_attempt_at <= @now)), email_attempts,
                   ticket_synced_at IS NULL, (ticket_synced_at IS NULL AND (ticket_next_attempt_at IS NULL OR ticket_next_attempt_at <= @now)), ticket_attempts
              FROM tramites.identity_help_request_entries
             WHERE request_id = @id AND (email_sent_at IS NULL OR ticket_synced_at IS NULL)
             ORDER BY created_at, id
            """;
        var entries = await WithCommandAsync(entriesSql, cmd =>
        {
            Add(cmd, "id", NpgsqlDbType.Uuid, requestId);
            Add(cmd, "now", NpgsqlDbType.TimestampTz, now.ToUniversalTime());
        }, async cmd =>
        {
            var list = new List<HelpDispatchEntry>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new HelpDispatchEntry(
                    reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetFieldValue<DateTimeOffset>(3),
                    reader.GetBoolean(4), reader.GetBoolean(5), reader.GetInt32(6),
                    reader.GetBoolean(7), reader.GetBoolean(8), reader.GetInt32(9)));
            }

            return (IReadOnlyList<HelpDispatchEntry>)list;
        }, ct).ConfigureAwait(false);

        return new HelpDispatchContext(head.Header, entries, head.Name, head.Email, head.Attempt, head.PartyRole, head.Reference, head.Company);
    }

    public Task MarkEmailSentAsync(Guid entryId, DateTimeOffset now, CancellationToken ct = default) =>
        ExecuteAsync(
            "UPDATE tramites.identity_help_request_entries SET email_sent_at = @now, email_attempts = email_attempts + 1, email_next_attempt_at = NULL WHERE id = @id",
            cmd =>
            {
                Add(cmd, "id", NpgsqlDbType.Uuid, entryId);
                Add(cmd, "now", NpgsqlDbType.TimestampTz, now.ToUniversalTime());
            }, ct);

    public Task MarkEmailFailedAsync(Guid entryId, DateTimeOffset nextAttemptAt, CancellationToken ct = default) =>
        ExecuteAsync(
            "UPDATE tramites.identity_help_request_entries SET email_attempts = email_attempts + 1, email_next_attempt_at = @next WHERE id = @id",
            cmd =>
            {
                Add(cmd, "id", NpgsqlDbType.Uuid, entryId);
                Add(cmd, "next", NpgsqlDbType.TimestampTz, nextAttemptAt.ToUniversalTime());
            }, ct);

    public async Task<bool> MarkTicketCreatedAsync(
        Guid requestId, int ticketId, IReadOnlyCollection<Guid> entryIds, DateTimeOffset now, CancellationToken ct = default)
    {
        // Una sola sentencia: el ticket y las entradas incluidas quedan consistentes o no queda nada.
        const string sql = """
            WITH upd AS (
                UPDATE tramites.identity_help_requests
                   SET ticket_id = @ticket, ticket_created_at = @now, ticket_orphan_id = NULL
                 WHERE id = @id AND ticket_id IS NULL
                RETURNING id),
            ent AS (
                UPDATE tramites.identity_help_request_entries e
                   SET ticket_synced_at = @now, ticket_attempts = ticket_attempts + 1, ticket_next_attempt_at = NULL
                  FROM upd
                 WHERE e.request_id = upd.id AND e.id = ANY(@entries)
                RETURNING 1)
            SELECT (SELECT count(*) FROM upd)
            """;
        var updated = await WithCommandAsync(sql, cmd =>
        {
            Add(cmd, "id", NpgsqlDbType.Uuid, requestId);
            Add(cmd, "ticket", NpgsqlDbType.Integer, ticketId);
            Add(cmd, "now", NpgsqlDbType.TimestampTz, now.ToUniversalTime());
            cmd.Parameters.Add(new NpgsqlParameter("entries", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = entryIds.ToArray() });
        }, async cmd => Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture), ct)
            .ConfigureAwait(false);
        return updated > 0;
    }

    public Task SaveOrphanTicketAsync(Guid requestId, int ticketId, CancellationToken ct = default) =>
        ExecuteAsync(
            "UPDATE tramites.identity_help_requests SET ticket_orphan_id = @ticket WHERE id = @id AND ticket_id IS NULL",
            cmd =>
            {
                Add(cmd, "id", NpgsqlDbType.Uuid, requestId);
                Add(cmd, "ticket", NpgsqlDbType.Integer, ticketId);
            }, ct);

    public Task MarkTicketSyncedAsync(Guid entryId, DateTimeOffset now, CancellationToken ct = default) =>
        ExecuteAsync(
            "UPDATE tramites.identity_help_request_entries SET ticket_synced_at = @now, ticket_attempts = ticket_attempts + 1, ticket_next_attempt_at = NULL WHERE id = @id",
            cmd =>
            {
                Add(cmd, "id", NpgsqlDbType.Uuid, entryId);
                Add(cmd, "now", NpgsqlDbType.TimestampTz, now.ToUniversalTime());
            }, ct);

    public Task MarkTicketFailedAsync(Guid entryId, DateTimeOffset nextAttemptAt, CancellationToken ct = default) =>
        ExecuteAsync(
            "UPDATE tramites.identity_help_request_entries SET ticket_attempts = ticket_attempts + 1, ticket_next_attempt_at = @next WHERE id = @id",
            cmd =>
            {
                Add(cmd, "id", NpgsqlDbType.Uuid, entryId);
                Add(cmd, "next", NpgsqlDbType.TimestampTz, nextAttemptAt.ToUniversalTime());
            }, ct);

    public Task FinishAsync(
        Guid requestId, int emailAttempts, string? emailError, int ticketAttempts, string? ticketError, DateTimeOffset now, CancellationToken ct = default)
    {
        // Las columnas de último error son varchar(60): un código más largo haría fallar el cierre y dejaría el arrendamiento tomado.
        emailError = Truncate(emailError, 60);
        ticketError = Truncate(ticketError, 60);
        const string sql = """
            UPDATE tramites.identity_help_requests r
               SET email_status = CASE
                       WHEN NOT EXISTS (SELECT 1 FROM tramites.identity_help_request_entries e WHERE e.request_id = r.id AND e.email_sent_at IS NULL) THEN 'enviado'
                       WHEN @emailError IS NOT NULL THEN 'fallido'
                       ELSE r.email_status END,
                   email_attempts = r.email_attempts + @emailAttempts,
                   email_last_error = CASE WHEN @emailError IS NOT NULL THEN @emailError ELSE r.email_last_error END,
                   ticket_status = CASE
                       WHEN r.ticket_id IS NOT NULL
                            AND NOT EXISTS (SELECT 1 FROM tramites.identity_help_request_entries e WHERE e.request_id = r.id AND e.ticket_synced_at IS NULL) THEN 'creado'
                       WHEN @ticketError IS NOT NULL THEN 'fallido'
                       ELSE r.ticket_status END,
                   ticket_attempts = r.ticket_attempts + @ticketAttempts,
                   ticket_last_error = CASE WHEN @ticketError IS NOT NULL THEN @ticketError ELSE r.ticket_last_error END,
                   updated_at = @now,
                   lease_until = NULL
             WHERE r.id = @id
            """;
        return ExecuteAsync(sql, cmd =>
        {
            Add(cmd, "id", NpgsqlDbType.Uuid, requestId);
            Add(cmd, "now", NpgsqlDbType.TimestampTz, now.ToUniversalTime());
            Add(cmd, "emailAttempts", NpgsqlDbType.Integer, emailAttempts);
            Add(cmd, "ticketAttempts", NpgsqlDbType.Integer, ticketAttempts);
            cmd.Parameters.Add(new NpgsqlParameter("emailError", NpgsqlDbType.Varchar) { Value = (object?)emailError ?? DBNull.Value });
            cmd.Parameters.Add(new NpgsqlParameter("ticketError", NpgsqlDbType.Varchar) { Value = (object?)ticketError ?? DBNull.Value });
        }, ct);
    }

    private static string? Truncate(string? value, int max) => value is { Length: var n } && n > max ? value[..max] : value;

    private static void Add(DbCommand cmd, string name, NpgsqlDbType type, object value) =>
        cmd.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private Task<int> ExecuteAsync(string sql, Action<DbCommand> bind, CancellationToken ct) =>
        WithCommandAsync<int>(sql, bind, async cmd => await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false), ct);

    private async Task<T> WithCommandAsync<T>(string sql, Action<DbCommand> bind, Func<DbCommand, Task<T>> run, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
            await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            bind(cmd);
            return await run(cmd).ConfigureAwait(false);
        }
        finally
        {
            if (openedHere)
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }
}

using System.Data;
using System.Data.Common;
using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Flit.Infrastructure.IdentityHelp;

/// <summary>
/// Épica #14777 — persistencia de la solicitud de ayuda de la captura manual con SQL parametrizado sobre
/// <c>tramites.identity_help_requests</c> / <c>identity_help_request_entries</c> (DDL 209; sin entidad EF: no toca el snapshot).
/// Registrar es UNA sentencia: cabecera (si no existe) + detalle, atómicas. Nada de concatenar valores en el SQL.
/// </summary>
internal sealed class IdentityHelpRequestStore(FlitDbContext db) : IIdentityHelpRequestStore
{
    // Si dos peticiones crean la cabecera a la vez, la perdedora no ve la fila de la ganadora dentro de su snapshot: se repite.
    private const int MaxRegisterAttempts = 3;

    public async Task<int> CountEntriesSinceAsync(Guid validationId, DateTimeOffset since, CancellationToken ct = default)
    {
        const string sql = """
            SELECT count(*)
              FROM tramites.identity_help_request_entries e
              JOIN tramites.identity_help_requests r ON r.id = e.request_id
             WHERE r.validation_id = @validation AND e.created_at >= @since
            """;
        return await WithCommandAsync(sql, cmd =>
        {
            cmd.Parameters.Add(new NpgsqlParameter("validation", NpgsqlDbType.Uuid) { Value = validationId });
            cmd.Parameters.Add(new NpgsqlParameter("since", NpgsqlDbType.TimestampTz) { Value = since.ToUniversalTime() });
        }, async cmd => Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture), ct)
            .ConfigureAwait(false);
    }

    public async Task<IdentityHelpRegistered> RegisterAsync(IdentityHelpRegistration registration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(registration);

        const string sql = """
            WITH ins AS (
                INSERT INTO tramites.identity_help_requests (id, tenant_id, validation_id, procedure_instance_id, created_at)
                VALUES (@requestId, @tenant, @validation, @instance, @now)
                ON CONFLICT (validation_id) DO NOTHING
                RETURNING id, ticket_id
            ),
            hdr AS (
                SELECT id, ticket_id, false AS reenvio FROM ins
                UNION ALL
                SELECT r.id, r.ticket_id, true
                  FROM tramites.identity_help_requests r
                 WHERE r.validation_id = @validation AND NOT EXISTS (SELECT 1 FROM ins)
            ),
            ent AS (
                INSERT INTO tramites.identity_help_request_entries (id, tenant_id, request_id, novedad, paso, ip, created_at)
                SELECT @entryId, @tenant, hdr.id, @novedad, @paso, @ip, @now FROM hdr
                RETURNING 1
            )
            SELECT hdr.id, hdr.ticket_id, hdr.reenvio FROM hdr, ent
            """;

        for (var attempt = 1; attempt <= MaxRegisterAttempts; attempt++)
        {
            var registered = await WithCommandAsync(sql, cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter("requestId", NpgsqlDbType.Uuid) { Value = Guid.CreateVersion7() });
                cmd.Parameters.Add(new NpgsqlParameter("entryId", NpgsqlDbType.Uuid) { Value = Guid.CreateVersion7() });
                cmd.Parameters.Add(new NpgsqlParameter("tenant", NpgsqlDbType.Uuid) { Value = registration.TenantId });
                cmd.Parameters.Add(new NpgsqlParameter("validation", NpgsqlDbType.Uuid) { Value = registration.ValidationId });
                cmd.Parameters.Add(new NpgsqlParameter("instance", NpgsqlDbType.Uuid) { Value = (object?)registration.ProcedureInstanceId ?? DBNull.Value });
                cmd.Parameters.Add(new NpgsqlParameter("novedad", NpgsqlDbType.Varchar) { Value = registration.Novedad });
                cmd.Parameters.Add(new NpgsqlParameter("paso", NpgsqlDbType.Varchar) { Value = (object?)registration.Paso ?? DBNull.Value });
                cmd.Parameters.Add(new NpgsqlParameter("ip", NpgsqlDbType.Text) { Value = (object?)registration.Ip ?? DBNull.Value });
                cmd.Parameters.Add(new NpgsqlParameter("now", NpgsqlDbType.TimestampTz) { Value = registration.Now.ToUniversalTime() });
            }, async cmd =>
            {
                await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    return null;
                return new IdentityHelpRegistered(
                    reader.GetGuid(0),
                    await reader.IsDBNullAsync(1, ct).ConfigureAwait(false) ? null : reader.GetInt32(1),
                    reader.GetBoolean(2));
            }, ct).ConfigureAwait(false);

            if (registered is not null)
                return registered;
        }

        throw new InvalidOperationException("No se pudo registrar la solicitud de ayuda de identidad.");
    }

    private async Task<T> WithCommandAsync<T>(
        string sql, Action<DbCommand> bind, Func<DbCommand, Task<T>> run, CancellationToken ct)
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

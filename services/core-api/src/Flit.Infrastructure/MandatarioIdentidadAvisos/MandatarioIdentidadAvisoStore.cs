using System.Data;
using System.Data.Common;
using Flit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Flit.Infrastructure.MandatarioIdentidadAvisos;

/// <summary>
/// Auditoría e idempotencia de los avisos (<c>admin.mandate_signer_identity_expiry_notices</c>, HU #14790). El aviso se
/// RECLAMA antes de enviar: el <c>UNIQUE (mandate_signer_id, fecha_aviso)</c> hace que, con dos corridas el mismo día o varias
/// réplicas, solo una gane el reclamo y mande el correo.
/// </summary>
internal interface IMandatarioIdentidadAvisoStore
{
    /// <summary>Reclama el aviso del día; <c>null</c> si ya estaba reclamado (otra corrida o réplica lo tiene o lo envió).</summary>
    Task<Guid?> TryClaimAsync(
        Guid mandateSignerId, DateOnly fechaAviso, int diasRestantes, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Deja el resultado final del aviso reclamado (<see cref="MandatarioIdentidadAvisoResultados"/>).</summary>
    Task CompleteAsync(Guid noticeId, string resultado, CancellationToken ct = default);
}

/// <summary>
/// SQL parametrizado sobre la tabla global (sin RLS, sin entidad EF: no toca el modelo ni el snapshot), igual que
/// <c>IdentityRoundsStore</c>. Si el contexto tiene una transacción abierta los comandos la usan.
/// </summary>
internal sealed class MandatarioIdentidadAvisoStore(FlitDbContext db) : IMandatarioIdentidadAvisoStore
{
    public async Task<Guid?> TryClaimAsync(
        Guid mandateSignerId, DateOnly fechaAviso, int diasRestantes, DateTimeOffset now, CancellationToken ct = default)
    {
        const string sql = """
            INSERT INTO admin.mandate_signer_identity_expiry_notices
                (id, mandate_signer_id, fecha_aviso, dias_restantes, resultado, created_at)
            VALUES (@id, @signer, @fecha, @dias, 'pendiente', @now)
            ON CONFLICT (mandate_signer_id, fecha_aviso) DO NOTHING
            """;
        var id = Guid.CreateVersion7();
        var inserted = await WithCommandAsync(sql, cmd =>
        {
            cmd.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = id });
            cmd.Parameters.Add(new NpgsqlParameter("signer", NpgsqlDbType.Uuid) { Value = mandateSignerId });
            cmd.Parameters.Add(new NpgsqlParameter("fecha", NpgsqlDbType.Date) { Value = fechaAviso });
            cmd.Parameters.Add(new NpgsqlParameter("dias", NpgsqlDbType.Smallint) { Value = (short)diasRestantes });
            cmd.Parameters.Add(new NpgsqlParameter("now", NpgsqlDbType.TimestampTz) { Value = now.ToUniversalTime() });
        }, async cmd => await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        return inserted == 1 ? id : null;
    }

    public Task CompleteAsync(Guid noticeId, string resultado, CancellationToken ct = default)
    {
        const string sql = "UPDATE admin.mandate_signer_identity_expiry_notices SET resultado = @resultado WHERE id = @id";
        return WithCommandAsync(sql, cmd =>
        {
            cmd.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = noticeId });
            cmd.Parameters.Add(new NpgsqlParameter("resultado", NpgsqlDbType.Text) { Value = resultado });
        }, async cmd => await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false), ct);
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

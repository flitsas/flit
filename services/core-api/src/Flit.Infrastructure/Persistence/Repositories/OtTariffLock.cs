using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Candado y huella del tarifario de un organismo × año (contrato §3.7). Toda escritura del tarifario
/// pasa por <see cref="WriteAsync{T}"/>: así quien confirma un lote no pisa una fila o un cobro que otra
/// persona está creando en ese momento.
/// </summary>
internal static class OtTariffLock
{
    /// <summary>
    /// Ejecuta la escritura en una transacción con el candado tomado. Un corte transitorio la repite entera
    /// desde cero, así que <paramref name="write"/> debe releer todo y reconocer si ya se aplicó.
    /// </summary>
    public static Task<T> WriteAsync<T>(
        FlitDbContext context,
        Guid transitOfficeId,
        short year,
        Func<Task<T>> write,
        CancellationToken cancellationToken)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"ot-tariff:{transitOfficeId}:{year}");
        var strategy = context.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            // Lo rastreado en un intento revertido pasaría por guardado en el siguiente.
            context.ChangeTracker.Clear();

            await using var tx = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await context.Database
                .ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken)
                .ConfigureAwait(false);
            var result = await write().ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        });
    }

    /// <summary>
    /// Hora con la precisión de PostgreSQL. Tomada fuera de <see cref="WriteAsync{T}"/>, identifica la
    /// operación: si un reintento la encuentra guardada, el intento anterior sí se aplicó.
    /// </summary>
    public static DateTimeOffset Now()
    {
        var now = DateTimeOffset.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    /// <summary>
    /// SHA-256 de lo vigente: filas, cobros y marca de impuesto. Cambia con cualquier edición; se guarda en
    /// la vista previa para saber después si el tarifario sigue siendo el mismo.
    /// </summary>
    public static async Task<string> FingerprintAsync(
        FlitDbContext context, Guid transitOfficeId, short year, CancellationToken cancellationToken)
    {
        var rows = await context.TransitOfficeTariffRows.AsNoTracking()
            .Where(x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent)
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.RowVersion })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var charges = await context.TransitOfficeAdditionalCharges.AsNoTracking()
            .Where(x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent)
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.RowVersion })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var chargesTax = await context.TransitOfficeYearSettings.AsNoTracking()
            .AnyAsync(
                x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.ChargesTaxOrSemaforizacion,
                cancellationToken)
            .ConfigureAwait(false);

        var state = new StringBuilder();
        foreach (var row in rows)
            state.Append(CultureInfo.InvariantCulture, $"{row.Id}:{row.RowVersion};");
        state.Append('|');
        foreach (var charge in charges)
            state.Append(CultureInfo.InvariantCulture, $"{charge.Id}:{charge.RowVersion};");
        state.Append('|').Append(chargesTax);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state.ToString())));
    }
}

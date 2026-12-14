using Flit.Consultas.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Consultas.Api.Cupos;

public sealed record EstadoDeCupo(bool Existe, long Total, long Consumido);

/// <summary>
/// Contador atómico de cupos (HU #14848). La garantía vive en la base: la reserva es un solo
/// <c>UPDATE ... WHERE consumido &lt; total</c>, así que dos reservas simultáneas con un cupo restante no pueden ganar las dos.
/// </summary>
public sealed class ContadorCupos(ConsultasDb db, TimeProvider time)
{
    public const string ClaveHabilitado = "Consultas:Cupos:Habilitado";

    public async Task<EstadoDeCupo> FijarTotalAsync(Guid tenantId, string servicio, long total, CancellationToken ct)
    {
        Validar(tenantId, servicio);
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        var ahora = time.GetUtcNow();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO consultas.cupos_consulta (tenant_id, servicio, total, consumido, actualizado_en)
            VALUES ({tenantId}, {servicio}, {total}, 0, {ahora})
            ON CONFLICT (tenant_id, servicio) DO UPDATE SET total = EXCLUDED.total, actualizado_en = EXCLUDED.actualizado_en
            """, ct).ConfigureAwait(false);
        return await ObtenerAsync(tenantId, servicio, ct).ConfigureAwait(false);
    }

    /// <returns><c>Reservado</c> true si había cupo y se descontó; false si no (sin cambios).</returns>
    public async Task<(bool Reservado, EstadoDeCupo Estado)> ReservarAsync(Guid tenantId, string servicio, CancellationToken ct)
    {
        Validar(tenantId, servicio);
        var ahora = time.GetUtcNow();
        var filas = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE consultas.cupos_consulta SET consumido = consumido + 1, actualizado_en = {ahora}
            WHERE tenant_id = {tenantId} AND servicio = {servicio} AND consumido < total
            """, ct).ConfigureAwait(false);
        return (filas == 1, await ObtenerAsync(tenantId, servicio, ct).ConfigureAwait(false));
    }

    public async Task<EstadoDeCupo> DevolverAsync(Guid tenantId, string servicio, CancellationToken ct)
    {
        Validar(tenantId, servicio);
        var ahora = time.GetUtcNow();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE consultas.cupos_consulta SET consumido = consumido - 1, actualizado_en = {ahora}
            WHERE tenant_id = {tenantId} AND servicio = {servicio} AND consumido > 0
            """, ct).ConfigureAwait(false);
        return await ObtenerAsync(tenantId, servicio, ct).ConfigureAwait(false);
    }

    public async Task<EstadoDeCupo> ObtenerAsync(Guid tenantId, string servicio, CancellationToken ct)
    {
        Validar(tenantId, servicio);
        var fila = await db.CuposConsulta.AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Servicio == servicio, ct).ConfigureAwait(false);
        return fila is null ? new EstadoDeCupo(false, 0, 0) : new EstadoDeCupo(true, fila.Total, fila.Consumido);
    }

    private static void Validar(Guid tenantId, string servicio)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("La empresa es obligatoria.", nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(servicio);
    }
}

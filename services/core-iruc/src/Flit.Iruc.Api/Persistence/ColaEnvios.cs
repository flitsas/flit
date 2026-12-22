using Flit.Iruc.Api.Habilitaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Iruc.Api.Persistence;

/// <summary>
/// Cola de envíos programados (HU #15173). Las filas se toman con <c>FOR UPDATE SKIP LOCKED</c>, así varias réplicas no se
/// pisan. Cada operación es una transacción con la estrategia de reintento de la base y empieza con el contexto limpio: un
/// intento fallido no deja cambios (ni correos en la outbox) para el siguiente.
/// </summary>
internal sealed class ColaEnvios(IrucDb db) : IColaEnvios
{
    public Task<int> MaterializarVencidasAsync(DateTimeOffset ahora, int maximo, CancellationToken ct) =>
        EnTransaccionAsync(async () =>
        {
            var vencidas = await db.ProgramacionesConsulta.FromSqlInterpolated($"""
                SELECT * FROM iruc.programaciones_consulta
                WHERE activa AND proxima_ejecucion <= {ahora}
                ORDER BY proxima_ejecucion
                LIMIT {maximo}
                FOR UPDATE SKIP LOCKED
                """).ToListAsync(ct).ConfigureAwait(false);
            foreach (var p in vencidas)
            {
                // Si el servicio estuvo apagado, sale un solo correo y se sigue desde la próxima fecha futura.
                db.EnviosConsulta.Add(EnvioConsulta.Crear(p, p.ProximaEjecucion!.Value));
                p.Avanzar(CalculoProximaEjecucion.Siguiente(p.Periodicidad, p.DiasSemana, p.DiaMes, p.Hora, ahora));
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return vencidas.Count;
        }, ct);

    public Task<EnvioTomado?> TomarSiguienteAsync(DateTimeOffset ahora, TimeSpan arrendamiento, CancellationToken ct) =>
        EnTransaccionAsync(async () =>
        {
            while (true)
            {
                var envio = (await db.EnviosConsulta.FromSqlInterpolated($"""
                    SELECT * FROM iruc.envios_consulta
                    WHERE estado = 1 AND (claim_hasta IS NULL OR claim_hasta <= {ahora})
                    ORDER BY programada_para
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """).ToListAsync(ct).ConfigureAwait(false)).SingleOrDefault();
                if (envio is null)
                    return null;

                // Agotó los intentos sin llegar a registrar el fallo (el proceso se cayó enviando): no se insiste más.
                if (envio.Intentos >= EnvioConsulta.IntentosMaximos)
                {
                    envio.MarcarFallido();
                    await db.SaveChangesAsync(ct).ConfigureAwait(false);
                    continue;
                }

                envio.TomarArrendamiento(ahora, arrendamiento);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                var programacion = await db.ProgramacionesConsulta.AsNoTracking()
                    .SingleAsync(p => p.Id == envio.ProgramacionId, ct).ConfigureAwait(false);
                var consulta = await db.ConsultasGuardadas.AsNoTracking()
                    .SingleAsync(c => c.Id == programacion.ConsultaId, ct).ConfigureAwait(false);
                return new EnvioTomado(envio.Id, envio.Intentos, programacion, consulta);
            }
        }, ct);

    public Task<bool> CerrarAsync(Guid envioId, int intentos, Action<EnvioConsulta, ProgramacionConsulta> cambios, CancellationToken ct) =>
        EnTransaccionAsync(async () =>
        {
            var envio = (await db.EnviosConsulta
                .FromSqlInterpolated($"SELECT * FROM iruc.envios_consulta WHERE id = {envioId} FOR UPDATE")
                .ToListAsync(ct).ConfigureAwait(false)).SingleOrDefault();
            if (envio is null || envio.Estado != EstadoEnvioConsulta.Pendiente || envio.Intentos != intentos)
                return false;
            var programacion = await db.ProgramacionesConsulta.SingleAsync(p => p.Id == envio.ProgramacionId, ct).ConfigureAwait(false);
            cambios(envio, programacion);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return true;
        }, ct);

    private Task<T> EnTransaccionAsync<T>(Func<Task<T>> accion, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var resultado = await accion().ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return resultado;
        });
}

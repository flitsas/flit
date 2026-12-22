using Flit.Iruc.Api.Habilitaciones;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Iruc.Api.Persistence;

/// <summary>Programaciones de envío (HU #15172). La consulta llega ya filtrada por dueño.</summary>
internal sealed class ProgramacionesRepositorio(IrucDb db) : IProgramacionesRepositorio
{
    public Task<ProgramacionConsulta?> ObtenerPorConsultaAsync(Guid consultaId, CancellationToken ct) =>
        db.ProgramacionesConsulta.FirstOrDefaultAsync(p => p.ConsultaId == consultaId, ct);

    public void Agregar(ProgramacionConsulta programacion) => db.ProgramacionesConsulta.Add(programacion);

    public Task OmitirPendientesAsync(Guid programacionId, CancellationToken ct) =>
        db.EnviosConsulta.Where(e => e.ProgramacionId == programacionId && e.Estado == EstadoEnvioConsulta.Pendiente)
            .ExecuteUpdateAsync(
                s => s.SetProperty(e => e.Estado, EstadoEnvioConsulta.Omitido).SetProperty(e => e.ClaimHasta, (DateTimeOffset?)null), ct);

    public async Task<IReadOnlyList<FilaProgramacion>> ListarAsync(Guid tenantId, string propietario, bool todas, int tope, CancellationToken ct)
    {
        var filas = await (
            from p in db.ProgramacionesConsulta.AsNoTracking()
            join c in db.ConsultasGuardadas.AsNoTracking() on p.ConsultaId equals c.Id
            where p.TenantId == tenantId && (todas || c.Propietario == propietario)
            orderby c.Nombre, p.Id
            select new
            {
                p.ConsultaId, c.Nombre, p.Periodicidad, p.DiasSemana, p.DiaMes, p.Hora, p.Activa, p.ProximaEjecucion, p.Para, p.Cc,
                EsMia = c.Propietario == propietario,
                // El último envío que terminó (enviado o fallido); los pendientes y omitidos no cuentan.
                UltimoEstado = db.EnviosConsulta
                    .Where(e => e.ProgramacionId == p.Id && (e.Estado == EstadoEnvioConsulta.Enviado || e.Estado == EstadoEnvioConsulta.Fallido))
                    .OrderByDescending(e => e.ProgramadaPara).Select(e => (EstadoEnvioConsulta?)e.Estado).FirstOrDefault(),
                UltimaFecha = db.EnviosConsulta
                    .Where(e => e.ProgramacionId == p.Id && (e.Estado == EstadoEnvioConsulta.Enviado || e.Estado == EstadoEnvioConsulta.Fallido))
                    .OrderByDescending(e => e.ProgramadaPara).Select(e => (DateTimeOffset?)(e.EnviadoEn ?? e.ProgramadaPara)).FirstOrDefault(),
            }).Take(Math.Clamp(tope, 1, 500)).ToListAsync(ct).ConfigureAwait(false);
        return [.. filas.Select(f => new FilaProgramacion(
            f.ConsultaId, f.Nombre, f.Periodicidad, f.DiasSemana, f.DiaMes, f.Hora, f.Activa, f.ProximaEjecucion, f.Para.Count + f.Cc.Count,
            f.UltimoEstado, f.UltimaFecha, f.EsMia))];
    }

    public async Task<bool> GuardarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }
}

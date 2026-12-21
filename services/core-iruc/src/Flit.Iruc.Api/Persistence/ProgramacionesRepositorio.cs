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

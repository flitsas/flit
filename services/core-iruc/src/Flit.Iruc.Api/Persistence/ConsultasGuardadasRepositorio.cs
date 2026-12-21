using Flit.Iruc.Api.Habilitaciones;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Iruc.Api.Persistence;

/// <summary>Consultas guardadas (HU #15165): toda lectura filtra por compañía y propietario.</summary>
internal sealed class ConsultasGuardadasRepositorio(IrucDb db) : IConsultasGuardadasRepositorio
{
    public async Task<IReadOnlyList<ConsultaGuardada>> ListarAsync(Guid tenantId, string propietario, CancellationToken ct) =>
        await db.ConsultasGuardadas.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.Propietario == propietario)
            .OrderBy(c => c.Nombre)
            .ToListAsync(ct).ConfigureAwait(false);

    public Task<ConsultaGuardada?> ObtenerAsync(Guid id, Guid tenantId, string propietario, CancellationToken ct) =>
        db.ConsultasGuardadas.FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId && c.Propietario == propietario, ct);

    public Task<bool> ExisteNombreAsync(Guid tenantId, string propietario, string nombre, Guid? excepto, CancellationToken ct)
    {
        // Sin distinguir mayúsculas: «Fallidas» y «fallidas» se verían como la misma consulta.
        var buscado = nombre.ToUpperInvariant();
        return db.ConsultasGuardadas.AsNoTracking().AnyAsync(
#pragma warning disable CA1304, CA1311, CA1862 // ToUpper se traduce a upper() de Postgres; no corre en .NET.
            c => c.TenantId == tenantId && c.Propietario == propietario && c.Id != excepto && c.Nombre.ToUpper() == buscado, ct);
#pragma warning restore CA1304, CA1311, CA1862
    }

    public void Agregar(ConsultaGuardada consulta) => db.ConsultasGuardadas.Add(consulta);

    public void Quitar(ConsultaGuardada consulta) => db.ConsultasGuardadas.Remove(consulta);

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

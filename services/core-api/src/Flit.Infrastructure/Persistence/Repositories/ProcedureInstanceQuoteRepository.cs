using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

internal sealed class ProcedureInstanceQuoteRepository(FlitDbContext context) : IProcedureInstanceQuoteRepository
{
    private const string IndiceVigente = "uq_procedure_instance_quotes_current";

    public Task<Guid?> FindCurrentIdAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct) =>
        TenantRlsScope.ExecuteAsync(context, tenantId, () => IdVigenteAsync(procedureInstanceId, tenantId, ct), ct);

    public Task<CotizacionDelTramite?> GetCurrentAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct) =>
        TenantRlsScope.ExecuteAsync(context, tenantId, () => LeerAsync(procedureInstanceId, tenantId, ct), ct);

    public async Task<CotizacionGuardado> SaveAsync(
        ProcedureInstanceQuote nueva, Guid? vigenteEsperada, Func<ProcedureInstance, bool> conservaLosDatos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(nueva);
        ArgumentNullException.ThrowIfNull(conservaLosDatos);

        try
        {
            return await TenantRlsScope.ExecuteAsync(
                context, nueva.TenantId, () => GuardarAsync(nueva, vigenteEsperada, conservaLosDatos, ct), ct).ConfigureAwait(false);
        }
        catch (GuardadoEnConflictoException)
        {
            return CotizacionGuardado.Conflicto;
        }
    }

    private async Task<CotizacionGuardado> GuardarAsync(
        ProcedureInstanceQuote nueva, Guid? vigenteEsperada, Func<ProcedureInstance, bool> conservaLosDatos, CancellationToken ct)
    {
        try
        {
            // Puede ser un reintento de la transacción: nada del intento anterior sirve.
            context.ChangeTracker.Clear();
            await context.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", ct).ConfigureAwait(false);
            return await ValidarBloqueadoAsync(nueva, vigenteEsperada, conservaLosDatos, ct).ConfigureAwait(false) is { } rechazo
                ? rechazo
                : await ReemplazarAsync(nueva, vigenteEsperada, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (EsConflicto(ex))
        {
            // Con el error original, Npgsql repetiría la espera del bloqueo.
            throw new GuardadoEnConflictoException();
        }
    }

    /// <summary>Bloquea el trámite, para que ni su estado ni otra cotización cambien hasta confirmar. Null si falta guardarla.</summary>
    private async Task<CotizacionGuardado?> ValidarBloqueadoAsync(
        ProcedureInstanceQuote nueva, Guid? vigenteEsperada, Func<ProcedureInstance, bool> conservaLosDatos, CancellationToken ct)
    {
        var estados = await context.Database.SqlQuery<string>(
            $"""
            SELECT status AS "Value" FROM tramites.procedure_instances
             WHERE id = {nueva.ProcedureInstanceId} AND tenant_id = {nueva.TenantId} AND deleted_at IS NULL
               FOR NO KEY UPDATE
            """).ToListAsync(ct).ConfigureAwait(false);
        if (estados is not [var estado])
            return CotizacionGuardado.TramiteNoEncontrado;

        // Un intento anterior pudo confirmar mientras este esperaba el bloqueo: por eso se mira aquí y antes que el estado.
        if (await context.ProcedureInstanceQuotes.AnyAsync(q => q.Id == nueva.Id && q.TenantId == nueva.TenantId, ct).ConfigureAwait(false))
            return CotizacionGuardado.Guardada;
        if (estado != TramiteEstado.Borrador)
            return CotizacionGuardado.FueraDeBorrador;
        if (await IdVigenteAsync(nueva.ProcedureInstanceId, nueva.TenantId, ct).ConfigureAwait(false) != vigenteEsperada)
            return CotizacionGuardado.Conflicto;

        var releido = await context.ProcedureInstances
            .AsNoTracking()
            .AsSplitQuery()
            .Include(t => t.ProcedureType)
            .Include(t => t.FieldValues)
            .Include(t => t.Actors)
            .Include(t => t.Commercial)
            .SingleAsync(t => t.Id == nueva.ProcedureInstanceId && t.TenantId == nueva.TenantId, ct).ConfigureAwait(false);
        return conservaLosDatos(releido) ? null : CotizacionGuardado.Conflicto;
    }

    private async Task<CotizacionGuardado> ReemplazarAsync(ProcedureInstanceQuote nueva, Guid? anterior, CancellationToken ct)
    {
        if (anterior is { } id)
        {
            await context.ProcedureInstanceQuotes
                .Where(q => q.Id == id && q.TenantId == nueva.TenantId && q.ProcedureInstanceId == nueva.ProcedureInstanceId)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(q => q.IsCurrent, false)
                        .SetProperty(q => q.UpdatedAt, nueva.CreatedAt)
                        .SetProperty(q => q.UpdatedBy, nueva.CreatedBy),
                    ct).ConfigureAwait(false);
        }

        context.ProcedureInstanceQuotes.Add(nueva);
        await context.SaveChangesAsync(ct).ConfigureAwait(false);
        return CotizacionGuardado.Guardada;
    }

    private Task<Guid?> IdVigenteAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct) =>
        context.ProcedureInstanceQuotes
            .Where(q => q.ProcedureInstanceId == procedureInstanceId && q.TenantId == tenantId && q.IsCurrent)
            .Select(q => (Guid?)q.Id)
            .SingleOrDefaultAsync(ct);

    private async Task<CotizacionDelTramite?> LeerAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct)
    {
        var estado = await context.ProcedureInstances
            .Where(t => t.Id == procedureInstanceId && t.TenantId == tenantId && t.DeletedAt == null)
            .Select(t => t.Status)
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (estado is null)
            return null;

        var vigente = await context.ProcedureInstanceQuotes
            .AsNoTracking()
            .AsSplitQuery()
            .Include(q => q.Lines)
            .Include(q => q.Fines)
            .SingleOrDefaultAsync(q => q.ProcedureInstanceId == procedureInstanceId && q.TenantId == tenantId && q.IsCurrent, ct)
            .ConfigureAwait(false);
        if (vigente is null)
            return new CotizacionDelTramite(estado, null, null, null);

        var organismo = await context.TransitOffices
            .Where(o => o.Id == vigente.TransitOfficeId)
            .Select(o => o.Name)
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);

        // También una clase retirada: la cotización ya se hizo con ella.
        var clase = await context.VehicleTariffClasses
            .IgnoreQueryFilters()
            .Where(c => c.Id == vigente.VehicleTariffClassId)
            .Select(c => new CotizacionMatrizClase(c.Id, c.Code, c.Name))
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);

        var conciliacion = await context.ProcedureInstanceQuoteReconciliations
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.ProcedureInstanceId == procedureInstanceId && c.TenantId == tenantId && c.IsCurrent, ct)
            .ConfigureAwait(false);
        return new CotizacionDelTramite(estado, vigente, organismo, clase, conciliacion);
    }

    private static bool EsConflicto(Exception ex) =>
        (ex as PostgresException ?? ex.InnerException as PostgresException) is { } pg
        && (pg.SqlState == PostgresErrorCodes.LockNotAvailable
            || (pg.SqlState == PostgresErrorCodes.UniqueViolation && pg.ConstraintName == IndiceVigente));

    private sealed class GuardadoEnConflictoException() : Exception("Otra operación tiene el trámite o ya guardó una cotización.");
}

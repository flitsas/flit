using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

internal sealed class ProcedureInstanceQuoteReconciliationRepository(FlitDbContext context) : IProcedureInstanceQuoteReconciliationRepository
{
    private const string IndiceVigente = "uq_procedure_instance_quote_reconciliations_current";

    private const int MaximoHistorial = 100;

    public Task<ConciliacionesDelTramite?> GetHistoryAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct) =>
        TenantRlsScope.ExecuteAsync(context, tenantId, () => LeerAsync(procedureInstanceId, tenantId, ct), ct);

    public async Task<(ConciliacionGuardado Resultado, ConciliacionesDelTramite? Historial)> SaveAsync(FacturaDelOrganismo factura, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factura);

        try
        {
            return await TenantRlsScope.ExecuteAsync(context, factura.TenantId, () => GuardarAsync(factura, ct), ct).ConfigureAwait(false);
        }
        catch (GuardadoEnConflictoException)
        {
            return (ConciliacionGuardado.Conflicto, null);
        }
    }

    private async Task<(ConciliacionGuardado Resultado, ConciliacionesDelTramite? Historial)> GuardarAsync(FacturaDelOrganismo factura, CancellationToken ct)
    {
        try
        {
            // Puede ser un reintento de la transacción: nada del intento anterior sirve.
            context.ChangeTracker.Clear();
            await context.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", ct).ConfigureAwait(false);
            var resultado = await ValidarYReemplazarAsync(factura, ct).ConfigureAwait(false);

            // Dentro de la transacción: si no se puede leer, tampoco queda guardada.
            return resultado == ConciliacionGuardado.Guardada
                ? (resultado, await LeerAsync(factura.ProcedureInstanceId, factura.TenantId, ct).ConfigureAwait(false))
                : (resultado, null);
        }
        catch (Exception ex) when (EsConflicto(ex))
        {
            // Con el error original, Npgsql repetiría la espera del bloqueo.
            throw new GuardadoEnConflictoException();
        }
    }

    /// <summary>Bloquea el trámite, para que ni su estado, ni su cotización, ni otra conciliación cambien hasta confirmar.</summary>
    private async Task<ConciliacionGuardado> ValidarYReemplazarAsync(FacturaDelOrganismo factura, CancellationToken ct)
    {
        var estados = await context.Database.SqlQuery<string>(
            $"""
            SELECT status AS "Value" FROM tramites.procedure_instances
             WHERE id = {factura.ProcedureInstanceId} AND tenant_id = {factura.TenantId} AND deleted_at IS NULL
               FOR NO KEY UPDATE
            """).ToListAsync(ct).ConfigureAwait(false);
        if (estados is not [var estado])
            return ConciliacionGuardado.TramiteNoEncontrado;

        // Un intento anterior pudo confirmar mientras este esperaba el bloqueo: por eso se mira aquí y antes que el estado.
        if (await DelTramite(factura.ProcedureInstanceId, factura.TenantId).AnyAsync(c => c.Id == factura.Id, ct).ConfigureAwait(false))
            return ConciliacionGuardado.Guardada;
        if (estado != TramiteEstado.Aprobado)
            return ConciliacionGuardado.SoloAprobado;

        var cotizacion = await CotizacionVigenteAsync(factura.ProcedureInstanceId, factura.TenantId, ct).ConfigureAwait(false);
        if (cotizacion is null)
            return ConciliacionGuardado.CotizacionAusente;
        if (cotizacion.Id != factura.CotizacionEsperada)
            return ConciliacionGuardado.Conflicto;
        if (cotizacion.OrganismoCop is not { } rubro)
            return ConciliacionGuardado.OrganismoNoDisponible;

        var vigentes = DelTramite(factura.ProcedureInstanceId, factura.TenantId).Where(c => c.IsCurrent);
        if (await vigentes.Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct).ConfigureAwait(false) != factura.ConciliacionEsperada)
            return ConciliacionGuardado.Conflicto;

        await vigentes.ExecuteUpdateAsync(
            s => s.SetProperty(c => c.IsCurrent, false)
                .SetProperty(c => c.UpdatedAt, factura.RegistradaEn)
                .SetProperty(c => c.UpdatedBy, factura.ActorId),
            ct).ConfigureAwait(false);
        context.ProcedureInstanceQuoteReconciliations.Add(new ProcedureInstanceQuoteReconciliation
        {
            Id = factura.Id,
            TenantId = factura.TenantId,
            ProcedureInstanceId = factura.ProcedureInstanceId,
            QuoteId = cotizacion.Id,
            InvoiceAmountCop = factura.ValorCop,
            QuotedOrganismAmountCop = rubro,
            DifferenceCop = factura.ValorCop - rubro,
            ReconciledAt = factura.RegistradaEn,
            ReconciledBy = factura.ActorId,
            CreatedAt = factura.RegistradaEn,
            CreatedBy = factura.ActorId,
        });
        await context.SaveChangesAsync(ct).ConfigureAwait(false);
        return ConciliacionGuardado.Guardada;
    }

    private async Task<ConciliacionesDelTramite?> LeerAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct)
    {
        var estado = await context.ProcedureInstances
            .Where(t => t.Id == procedureInstanceId && t.TenantId == tenantId && t.DeletedAt == null)
            .Select(t => t.Status)
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (estado is null)
            return null;

        var cotizacion = await CotizacionVigenteAsync(procedureInstanceId, tenantId, ct).ConfigureAwait(false);

        // La vigente va primero aunque los relojes de dos réplicas no coincidan. Sin nombre completo, la cuenta se creó con
        // el correo como nombre: no se muestra (SG-14).
        var historial = await DelTramite(procedureInstanceId, tenantId)
            .AsNoTracking()
            .OrderByDescending(c => c.IsCurrent)
            .ThenByDescending(c => c.ReconciledAt)
            .ThenByDescending(c => c.Id)
            .Take(MaximoHistorial)
            .Select(c => new
            {
                Datos = c,
                Autor = context.Users
                    .Where(u => u.Id == c.ReconciledBy && u.DisplayName.ToLower() != u.Email.ToLower())
                    .Select(u => u.DisplayName)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct).ConfigureAwait(false);
        return new ConciliacionesDelTramite(
            estado, cotizacion, [.. historial.Select(h => new ConciliacionRegistrada(h.Datos, string.IsNullOrWhiteSpace(h.Autor) ? null : h.Autor))]);
    }

    private Task<CotizacionConciliable?> CotizacionVigenteAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct) =>
        context.ProcedureInstanceQuotes
            .Where(q => q.ProcedureInstanceId == procedureInstanceId && q.TenantId == tenantId && q.IsCurrent)
            .Select(q => new CotizacionConciliable(q.Id, q.QuotedAt, q.OrganismAmountCop))
            .SingleOrDefaultAsync(ct);

    private IQueryable<ProcedureInstanceQuoteReconciliation> DelTramite(Guid procedureInstanceId, Guid tenantId) =>
        context.ProcedureInstanceQuoteReconciliations.Where(c => c.ProcedureInstanceId == procedureInstanceId && c.TenantId == tenantId);

    private static bool EsConflicto(Exception ex) =>
        (ex as PostgresException ?? ex.InnerException as PostgresException) is { } pg
        && (pg.SqlState == PostgresErrorCodes.LockNotAvailable
            || (pg.SqlState == PostgresErrorCodes.UniqueViolation && pg.ConstraintName == IndiceVigente));

    private sealed class GuardadoEnConflictoException() : Exception("Otra operación tiene el trámite o ya registró una conciliación.");
}

using System.Text.Json;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Domain.Entities;
using Flit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Messaging;

/// <summary>
/// Encola un evento de validación de identidad en la outbox usando el <see cref="FlitDbContext"/> scoped
/// del handler (sin <c>SaveChanges</c>: se confirma con la unidad de trabajo del caso de uso — outbox
/// transaccional, HU #10233). Compartido por los publishers in-process y RabbitMQ (stub).
/// </summary>
internal static class IdentityValidationOutboxWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<IdentityValidationOutbox?> EnqueueAsync(
        FlitDbContext db, IdentityValidationEvent evt, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        // HU #10349 (fase 2): los eventos 'completed' se dejan PENDIENTES (published_at = null) para que
        // el procesador de outbox encadene el auto-flujo (firma/FUR) de los borradores finalizados y luego
        // selle published_at. Los 'requested' no tienen consumidor → se sellan al despachar (in-process).
        var pending = string.Equals(
            evt.EventType, IdentityValidationEventTypes.Completed, StringComparison.Ordinal);

        // Bug #15224 (K-01) — un 'completed' por CICLO y resultado, no por validación: la misma fila puede terminar rechazada y
        // luego aprobada, y la aprobación debe encadenar firma/FUR. Solo se omite si el último sigue pendiente con el mismo
        // resultado (se va a consumir igual). El índice único (validation_id, cycle) frena las aplicaciones simultáneas.
        var cycle = 1;
        if (pending && evt is IdentityValidationCompleted completed)
        {
            var enUnidadDeTrabajo = db.ChangeTracker.Entries<IdentityValidationOutbox>()
                .Where(e => e.State == EntityState.Added
                    && e.Entity.ValidationId == evt.ValidationId
                    && e.Entity.EventType == IdentityValidationEventTypes.Completed)
                .Select(e => e.Entity);
            var guardados = await db.Set<IdentityValidationOutbox>()
                .AsNoTracking()
                .Where(x => x.ValidationId == evt.ValidationId && x.EventType == IdentityValidationEventTypes.Completed)
                .ToListAsync(ct);
            var ultimo = enUnidadDeTrabajo.Concat(guardados).MaxBy(x => x.Cycle);
            if (ultimo is not null)
            {
                if (ultimo.PublishedAt is null
                    && ultimo.Attempts < IdentityValidationOutbox.MaxDeliveryAttempts
                    && string.Equals(EstadoDe(ultimo.Payload), completed.Estado, StringComparison.Ordinal))
                    return null;
                cycle = ultimo.Cycle + 1;
            }
        }

        var outbox = new IdentityValidationOutbox
        {
            Id = Guid.NewGuid(),
            TenantId = evt.TenantId,
            ValidationId = evt.ValidationId,
            EventType = evt.EventType,
            Payload = JsonSerializer.Serialize(evt, evt.GetType(), JsonOptions),
            OccurredAt = now,
            PublishedAt = pending ? null : now,
            Attempts = pending ? 0 : 1,
            CreatedAt = now,
            Cycle = cycle,
        };

        // Added explícito: la PK es store-generated (uuidv7()) pero se asigna en código.
        db.Add(outbox);
        return outbox;
    }

    /// <summary>Resultado (<c>estado</c>) que lleva un payload 'completed' ya encolado.</summary>
    internal static string? EstadoDe(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        return doc.RootElement.TryGetProperty("estado", out var estado) ? estado.GetString() : null;
    }
}

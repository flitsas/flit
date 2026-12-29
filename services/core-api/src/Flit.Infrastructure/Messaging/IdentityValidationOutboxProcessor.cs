using System.Text.Json;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Domain.Entities;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Messaging;

/// <summary>
/// Procesador de la outbox de validación de identidad (HU #10349, fase 2 — AC4/AC6). Sondea
/// <c>tramites.identity_validation_outbox</c> en busca de eventos <c>completed</c> pendientes
/// (<c>published_at IS NULL</c>), los deserializa y delega en <see cref="IdentityValidationCompletedConsumer"/>
/// (que encadena firma/FUR de los borradores finalizados del sujeto), y sella <c>published_at</c> al
/// terminar. Es el "worker" único para ambos modos de <c>Messaging:IdentityValidation</c>:
/// in-process (default DEV, sin broker) y el stub RabbitMQ — en ambos los eventos quedan en la outbox y
/// este servicio los consume. La firma NUNCA se dispara desde el webhook: el webhook solo encola el
/// evento; aquí ocurre el encadenamiento, de forma idempotente.
/// </summary>
internal sealed class IdentityValidationOutboxProcessor(
    IServiceScopeFactory scopeFactory,
    ILogger<IdentityValidationOutboxProcessor> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(5);
    private const int BatchSize = 50;

    /// <summary>
    /// Tope de intentos por evento (fuente de verdad en <see cref="IdentityValidationOutbox.MaxDeliveryAttempts"/>).
    /// Al alcanzarlo, la fila deja de reclamarse (dead-letter observable: <c>published_at IS NULL AND
    /// attempts &gt;= MaxAttempts</c>) para no reintentar un veneno por siempre, y queda visible vía la
    /// consulta de eventos atascados.
    /// </summary>
    private const int MaxAttempts = IdentityValidationOutbox.MaxDeliveryAttempts;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Pequeño retraso inicial: deja terminar migraciones/seed del arranque antes de sondear.
        try { await Task.Delay(StartupDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                OutboxProcessorLog.CycleError(logger, ex);
            }

            try { await Task.Delay(PollInterval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>
    /// Procesa hasta <see cref="BatchSize"/> eventos <c>completed</c> pendientes. Cada fila se reclama y
    /// procesa en su PROPIA transacción con <c>FOR UPDATE SKIP LOCKED</c>: así, si core-api corre con
    /// varias réplicas, cada evento lo toma exactamente una de ellas (las demás saltan la fila bloqueada)
    /// → no hay doble-procesamiento al escalar horizontalmente. La transacción por fila acota el tiempo
    /// que se mantiene el lock.
    /// </summary>
    internal async Task ProcessPendingAsync(CancellationToken ct)
    {
        for (var i = 0; i < BatchSize; i++)
        {
            if (ct.IsCancellationRequested)
                break;
            var claimed = await ProcessNextClaimedAsync(ct);
            if (!claimed)
                break; // no quedan filas reclamables en este ciclo
        }
    }

    /// <summary>
    /// Reclama UNA fila <c>completed</c> pendiente con <c>FOR UPDATE SKIP LOCKED</c> (no bloqueante: si otra
    /// réplica ya la tomó, la salta), la procesa vía el consumer y sella <c>published_at</c>. Ante fallo,
    /// deja <c>published_at</c> en null e incrementa <c>attempts</c> (los handlers de firma/FUR son
    /// idempotentes, así que reprocesar es seguro); al alcanzar <see cref="MaxAttempts"/> deja de
    /// reclamarse (dead-letter observable). Devuelve <c>false</c> si no había ninguna fila reclamable.
    /// </summary>
    private async Task<bool> ProcessNextClaimedAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FlitDbContext>();
        var consumer = scope.ServiceProvider.GetRequiredService<IdentityValidationCompletedConsumer>();
        // HU #11196 — el lote de firma a posteriori consume el MISMO evento. Va aquí y no dentro del otro
        // consumidor porque son dos políticas distintas (aquel encadena borradores finalizados por actor;
        // este aplica marcas explícitas) y mezclarlas haría imposible saber cuál disparó qué.
        var deferred = scope.ServiceProvider.GetRequiredService<DeferredSignatureBatchConsumer>();
        var signatureCapture = scope.ServiceProvider.GetRequiredService<IIdentitySignatureCapture>();
        var letters = scope.ServiceProvider.GetRequiredService<IIdentityLetterService>();
        var mandatos = scope.ServiceProvider.GetService<IFlitMandatoRefresh>();

        // El DbContext usa EnableRetryOnFailure → la transacción manual debe ir dentro de la execution
        // strategy (reintenta el bloque completo ante fallos transitorios de BD).
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () => await ProcessOneAsync(db, consumer, deferred, signatureCapture, letters, mandatos, ct));
    }

    private async Task<bool> ProcessOneAsync(
        FlitDbContext db,
        IdentityValidationCompletedConsumer consumer,
        DeferredSignatureBatchConsumer deferred,
        IIdentitySignatureCapture signatureCapture,
        IIdentityLetterService letters,
        IFlitMandatoRefresh? mandatos,
        CancellationToken ct)
    {
        db.ChangeTracker.Clear(); // estado limpio en cada (re)intento de la strategy
        Guid? fallida = null;
        var intentos = 0;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var claimedId = await ClaimNextIdAsync(db, ct);
        if (claimedId is null)
        {
            await tx.CommitAsync(ct);
            return false;
        }

        // La fila está bloqueada por esta transacción (FOR UPDATE); se carga rastreada para sellarla.
        var row = await db.IdentityValidationOutbox.FirstAsync(o => o.Id == claimedId.Value, ct);
        row.Attempts += 1;
        fallida = row.Id;
        intentos = row.Attempts;
        try
        {
            var evt = JsonSerializer.Deserialize<IdentityValidationCompleted>(row.Payload, JsonOptions);
            if (evt is not null)
            {
                // ADR-0054 — recorte ANTES del auto-FUR. Retryable no aborta el ciclo ni el evento.
                var rubrica = await signatureCapture.EnsureForValidationAsync(evt.ValidationId, ct);

                // HU #14301 — carta de identidad de FLIT (solo aprobaciones manuales; el resto devuelve Skipped). Va ANTES del
                // encadenamiento para que la carta exista cuando #14302 la adjunte, pero su fallo NO frena la firma/FUR: se
                // guarda, se corre el resto del evento y al final se relanza para que la outbox reintente el evento completo
                // (todo es idempotente). La aprobación ya está confirmada y no se revierte.
                Exception? letterError = null;
                try
                {
                    await letters.EnsureForValidationAsync(evt.ValidationId, ct);
                }
                catch (IdentityLetterGenerationException ex)
                {
                    letterError = ex;
                }

                var result = await consumer.HandleAsync(evt, ct);
                OutboxProcessorLog.Dispatched(logger, row.ValidationId, result.Matched, result.Processed);

                // HU #11196 — y el lote de los trámites que quedaron marcados esperando a esta persona.
                var lote = await deferred.HandleAsync(evt, ct);
                OutboxProcessorLog.Dispatched(logger, row.ValidationId, lote.Marcados, lote.Firmados);

                if (mandatos is not null)
                    await RefreshFlitMandatesAsync(db, mandatos, evt, ct);

                if (letterError is not null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(letterError).Throw();

                // Bug #15224 (A-03/F-03) — si algo quedó a medias, el evento NO se sella: se reintenta con espera (todo es
                // idempotente por trámite). Lo ya hecho se conserva.
                var fallidos = result.Fallidos + lote.Fallidos;
                if (fallidos > 0 || rubrica == IdentitySignatureCaptureOutcome.Retryable)
                {
                    Reprogramar(row);
                    OutboxProcessorLog.Incompleto(logger, row.ValidationId, fallidos, row.Attempts);
                }
                else
                {
                    row.PublishedAt = DateTimeOffset.UtcNow;
                }
            }
            else
            {
                row.PublishedAt = DateTimeOffset.UtcNow;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // published_at queda null → reintento en el próximo ciclo, salvo que se agoten los intentos.
            OutboxProcessorLog.DispatchError(logger, row.ValidationId, ex);
            Reprogramar(row);
        }

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && fallida is not null)
        {
            // La transacción quedó inservible: el intento y la espera se anotan aparte para que esta fila no bloquee la cola.
            OutboxProcessorLog.DispatchError(logger, row.ValidationId, ex);
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var proximo = DateTimeOffset.UtcNow + IdentityValidationOutbox.RetryDelay(intentos);
            await db.IdentityValidationOutbox
                .Where(o => o.Id == fallida.Value)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Attempts, intentos)
                    .SetProperty(o => o.NextAttemptAt, proximo), ct);
        }

        return true;
    }

    /// <summary>
    /// HU #15264 — una compañía puede quedar asociada ANTES de que el Mandatario de FLIT valide su identidad: al
    /// aprobarse, se vuelven a emitir los mandatos sin entregar de sus compañías, ya con su firma.
    /// </summary>
    internal static async Task RefreshFlitMandatesAsync(
        FlitDbContext db, IFlitMandatoRefresh mandatos, IdentityValidationCompleted evt, CancellationToken ct)
    {
        if (evt.Estado != BiometricEstados.Aprobado || evt.Parte != MandatarioParte)
            return;

        // Solo el Mandatario de FLIT tiene asignaciones: para cualquier otro mandatario la lista sale vacía.
        var companies = await CrossTenantRead.ExecuteAsync(
            db,
            () => (from v in db.ProcedureInstanceBiometricValidations.AsNoTracking()
                   join a in db.FlitMandataryAssignments.AsNoTracking() on v.MandateSignerId equals (Guid?)a.MandateSignerId
                   where v.Id == evt.ValidationId && a.IsActive
                   select a.CompanyTenantId).ToListAsync(ct),
            ct);
        if (companies.Count > 0)
            mandatos.Request(companies, actorId: null);
    }

    private const string MandatarioParte = "mandatario";

    /// <summary>Deja el evento pendiente para más tarde; al agotar los intentos queda en dead-letter.</summary>
    private void Reprogramar(IdentityValidationOutbox row)
    {
        row.NextAttemptAt = DateTimeOffset.UtcNow + IdentityValidationOutbox.RetryDelay(row.Attempts);
        if (row.Attempts >= MaxAttempts)
            OutboxProcessorLog.DeadLettered(logger, row.ValidationId, row.Attempts);
    }

    /// <summary>
    /// Reclama el id de la próxima fila <c>completed</c> pendiente (con intentos por debajo del tope) usando
    /// <c>FOR UPDATE SKIP LOCKED</c> sobre la conexión/transacción actuales, para que varias réplicas no
    /// tomen la misma fila. SQL crudo: EF Core no expone el locking clause en LINQ.
    /// </summary>
    private static async Task<Guid?> ClaimNextIdAsync(FlitDbContext db, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var transaction = db.Database.CurrentTransaction!.GetDbTransaction();

        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT id
            FROM tramites.identity_validation_outbox
            WHERE published_at IS NULL
              AND event_type = @event_type
              AND attempts < @max_attempts
              AND (next_attempt_at IS NULL OR next_attempt_at <= now())
            ORDER BY COALESCE(next_attempt_at, occurred_at)
            LIMIT 1
            FOR UPDATE SKIP LOCKED
            """;

        var pType = cmd.CreateParameter();
        pType.ParameterName = "event_type";
        pType.Value = IdentityValidationEventTypes.Completed;
        cmd.Parameters.Add(pType);

        var pMax = cmd.CreateParameter();
        pMax.ParameterName = "max_attempts";
        pMax.Value = MaxAttempts;
        cmd.Parameters.Add(pMax);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? reader.GetGuid(0) : null;
    }
}

/// <summary>Logging source-generated (CA1848) del procesador de outbox de identidad.</summary>
internal static partial class OutboxProcessorLog
{
    [LoggerMessage(Level = LogLevel.Information,
        Message = "Outbox identidad: validación {ValidationId} procesada (coincidencias={Matched}, encadenadas={Processed}).")]
    public static partial void Dispatched(ILogger logger, Guid validationId, int matched, int processed);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Outbox identidad: error al despachar la validación {ValidationId}; se reintentará.")]
    public static partial void DispatchError(ILogger logger, Guid validationId, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Outbox identidad: validación {ValidationId} incompleta (trámites fallidos={Failed}, intento {Attempts}); se reintentará.")]
    public static partial void Incompleto(ILogger logger, Guid validationId, int failed, int attempts);

    [LoggerMessage(Level = LogLevel.Critical,
        Message = "Outbox identidad: validación {ValidationId} agotó los reintentos ({Attempts}); queda en dead-letter (NO se reintentará). Requiere revisión manual.")]
    public static partial void DeadLettered(ILogger logger, Guid validationId, int attempts);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Outbox identidad: error en el ciclo de sondeo; se reintentará.")]
    public static partial void CycleError(ILogger logger, Exception ex);
}

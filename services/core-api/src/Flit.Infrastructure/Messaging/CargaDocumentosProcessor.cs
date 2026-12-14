using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Messaging;

/// <summary>Ritmo del worker de la carga masiva de documentos (los parámetros de negocio viven en <c>tramites.carga_documentos_settings</c>).</summary>
/// <param name="Sondeo">Espera entre ciclos cuando no hay nada que reclamar o todos los slots están ocupados.</param>
/// <param name="RetrasoInicial">Espera al arrancar el host (deja terminar migraciones y seeds).</param>
/// <param name="RetrasoReintento">Espera antes de reintentar un archivo que falló por una causa técnica.</param>
internal sealed record CargaDocumentosProcessorOptions(TimeSpan Sondeo, TimeSpan RetrasoInicial, TimeSpan RetrasoReintento)
{
    public static CargaDocumentosProcessorOptions Predeterminadas { get; } =
        new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15));
}

/// <summary>
/// HU #15001 (Épica #14676, ADR-0100 / ADR-0070) — worker de ANÁLISIS del lote de carga masiva de documentos: reclama archivos de
/// lotes <c>en_cola</c>/<c>analizando</c> con <c>FOR UPDATE SKIP LOCKED</c> y lease, los clasifica
/// (<see cref="AnalizarArchivoCargaDocumentosHandler"/>) y, cuando un lote no tiene más archivos por analizar, lo pasa a
/// <c>listo_revision</c> con su auditoría. Mismo patrón que <see cref="ConsolidadoLoteProcessor"/>:
/// <list type="bullet">
///   <item><b>Concurrencia acotada</b>: como mucho <c>item_slots</c> archivos en ejecución en esta instancia, repartidos entre lotes con
///   equidad (el lote menos atendido primero).</item>
///   <item><b>Timeout &lt; lease</b>: cada archivo corre con un token que vence a <c>item_timeout_seconds</c>; el lease vence después.
///   El timeout o una excepción técnica cuentan un intento (<c>max_item_attempts</c>): reintento con espera y, agotados,
///   <c>error_tecnico</c> sin frenar el lote.</item>
///   <item><b>Reanudación</b>: una parada del host cancela los archivos en vuelo sin cerrarlos; el reclamo por lease vencido los
///   retoma. Los archivos ya terminados (<c>analizado</c>/<c>error</c>) no se reclaman, así que no se reprocesan ni se duplican.</item>
///   <item><b>Aislamiento</b>: sin JWT; cada paso lleva el <c>tenant_id</c> y el <c>batch_id</c> del archivo reclamado.</item>
/// </list>
/// <para>HU #15004 — la fase de CONFIRMACIÓN (adjuntar) vive en el mismo procesador y con el mismo patrón (SKIP LOCKED, lease, slots,
/// <c>max_item_attempts</c>, timeout menor que el lease): reclama archivos marcados de lotes <c>confirmando</c> y los adjunta por el
/// camino del trámite (<see cref="AdjuntarArchivoCargaDocumentosHandler"/>). Cada reclamo cuenta un intento; un fallo técnico se
/// reintenta con espera y, agotados los intentos, el archivo queda <c>fallido</c> con <c>error_almacenamiento</c> sin frenar el lote.
/// Cuando no quedan archivos pendientes el lote pasa a <c>completado</c>/<c>completado_parcial</c> con <c>expires_at</c> (la purga
/// borra entonces los temporales). La confirmación comparte slots con el análisis y va primero: es lo que la persona está esperando.</para>
/// Logs sin PII: ids de lote y archivo, códigos y conteos; nunca nombres de archivo, placas ni contenido OCR.
/// </summary>
internal sealed partial class CargaDocumentosProcessor : BackgroundService
{
    /// <summary>Lotes que se cierran como mucho en un ciclo (el resto, en el siguiente).</summary>
    internal const int MaxCierresPorCiclo = 20;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<CargaDocumentosProcessor> _logger;
    private readonly CargaDocumentosProcessorOptions _opciones;
    private readonly TimeProvider _time;
    private readonly string _instancia = $"{Environment.MachineName}/{Environment.ProcessId}";

    /// <summary>Archivos en ejecución. Solo lo toca el bucle de <see cref="ExecuteAsync"/>.</summary>
    private readonly List<Task> _enCurso = [];

    private bool? _parametrosValidos;

    public CargaDocumentosProcessor(IServiceScopeFactory scopeFactory, ILogger<CargaDocumentosProcessor> logger)
        : this(scopeFactory, logger, CargaDocumentosProcessorOptions.Predeterminadas, TimeProvider.System)
    {
    }

    internal CargaDocumentosProcessor(
        IServiceScopeFactory scopeFactory,
        ILogger<CargaDocumentosProcessor> logger,
        CargaDocumentosProcessorOptions opciones,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _opciones = opciones ?? throw new ArgumentNullException(nameof(opciones));
        _time = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <summary>Invariante timeout &lt; lease y mínimos del carril.</summary>
    internal static bool ParametrosValidos(CargaDocumentosSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.ItemSlots >= 1
            && settings.ItemTimeoutSeconds > 0
            && settings.ItemLeaseSeconds > settings.ItemTimeoutSeconds
            && settings.MaxItemAttempts >= 1;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (_opciones.RetrasoInicial > TimeSpan.Zero)
                await Task.Delay(_opciones.RetrasoInicial, _time, stoppingToken).ConfigureAwait(false);

            while (!stoppingToken.IsCancellationRequested)
            {
                await CicloAsync(stoppingToken).ConfigureAwait(false);

                // Despierta con el sondeo o en cuanto un slot se libera.
                var sondeo = Task.Delay(_opciones.Sondeo, _time, stoppingToken);
                List<Task> despertadores = [.. _enCurso.Where(t => !t.IsCompleted)];
                if (despertadores.Count > 0)
                    await Task.WhenAny([.. despertadores, sondeo]).ConfigureAwait(false);
                else
                    await sondeo.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Parada del host.
        }
        finally
        {
            // Los archivos en vuelo ven la cancelación por su token enlazado y no cierran: los retoma el reclamo por lease.
            await Task.WhenAll(_enCurso).ConfigureAwait(false);
        }
    }

    /// <summary>Un ciclo completo. Nunca lanza (salvo cancelación): el carril no puede morir por un ciclo.</summary>
    internal async Task CicloAsync(CancellationToken stoppingToken)
    {
        _enCurso.RemoveAll(t => t.IsCompleted);
        try
        {
            await DespacharAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Parada del host.
        }
#pragma warning disable CA1031 // El carril no puede morir por un ciclo: se registra y sigue.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // Solo el tipo: el mensaje de una excepción de BD puede citar valores de la fila.
            LogCicloFallido(_logger, ex.GetType().Name);
        }
    }

    /// <summary>Espera a que terminen los archivos lanzados (pruebas y parada ordenada).</summary>
    internal Task EsperarEnCursoAsync() => Task.WhenAll(_enCurso);

    private async Task DespacharAsync(CancellationToken stoppingToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICargaDocumentosProcesoRepository>();
        var ajustes = await scope.ServiceProvider.GetRequiredService<ICargaDocumentosLoteRepository>()
            .ObtenerSettingsAsync(stoppingToken).ConfigureAwait(false);
        if (!Habilitado(ajustes))
            return;

        // Cierra los lotes sin archivos por analizar (los que terminaron en el ciclo anterior) → listo_revision.
        await CerrarLotesAsync(repo, scope, ajustes, stoppingToken).ConfigureAwait(false);

        // HU #15004 — y los lotes confirmados sin archivos por adjuntar → completado / completado_parcial.
        // Opcional: un contenedor sin el carril de adjuntado (p. ej. pruebas del análisis) sigue analizando como antes.
        var confirmacion = scope.ServiceProvider.GetService<ICargaDocumentosConfirmacionRepository>();
        if (confirmacion is not null)
            await CerrarConfirmacionesAsync(confirmacion, scope, ajustes, stoppingToken).ConfigureAwait(false);

        while (_enCurso.Count(t => !t.IsCompleted) < ajustes.ItemSlots)
        {
            var porAdjuntar = confirmacion is null
                ? null
                : await confirmacion
                    .ReclamarSiguienteConfirmacionAsync(_instancia, ajustes.ItemLeaseSeconds, stoppingToken).ConfigureAwait(false);
            if (porAdjuntar is not null)
            {
                LogConfirmacionReclamada(_logger, porAdjuntar.Lote.Id, porAdjuntar.Archivo.Id, porAdjuntar.Archivo.Attempts);
                _enCurso.Add(Task.Run(() => AdjuntarAsync(porAdjuntar, ajustes, stoppingToken), CancellationToken.None));
                continue;
            }

            var reclamado = await repo
                .ReclamarSiguienteArchivoAsync(_instancia, ajustes.ItemLeaseSeconds, stoppingToken)
                .ConfigureAwait(false);
            if (reclamado is null)
                return;

            LogReclamado(_logger, reclamado.Lote.Id, reclamado.Archivo.Id, reclamado.Archivo.Attempts);
            _enCurso.Add(Task.Run(() => ProcesarAsync(reclamado, ajustes, stoppingToken), CancellationToken.None));
        }
    }

    private async Task CerrarLotesAsync(
        ICargaDocumentosProcesoRepository repo, AsyncServiceScope scope, CargaDocumentosSettings ajustes, CancellationToken ct)
    {
        try
        {
            var cerrados = await repo.CerrarLotesAnalizadosAsync(MaxCierresPorCiclo, ajustes.RetentionHours, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
            var cache = scope.ServiceProvider.GetService<CargaDocumentosContextoCache>();
            foreach (var l in cerrados)
            {
                cache?.Olvidar(l.LoteId);
                LogLoteListo(_logger, l.LoteId, l.Archivos, l.Analizados, l.ConError);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCierreFallido(_logger, ex.GetType().Name);
        }
    }

    private async Task CerrarConfirmacionesAsync(
        ICargaDocumentosConfirmacionRepository repo, AsyncServiceScope scope, CargaDocumentosSettings ajustes, CancellationToken ct)
    {
        try
        {
            var cerrados = await repo.CerrarLotesConfirmadosAsync(MaxCierresPorCiclo, ajustes.RetentionHours, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
            var fresco = scope.ServiceProvider.GetService<CargaDocumentosContextoFresco>();
            var frescoLicencias = scope.ServiceProvider.GetService<Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt.LicenciasOtContextoFresco>();
            foreach (var l in cerrados)
            {
                fresco?.Cache.Olvidar(l.LoteId);
                frescoLicencias?.Olvidar(l.LoteId);
                LogLoteConfirmado(_logger, l.LoteId, l.EstadoFinal, l.Adjuntados, l.Fallidos, l.Omitidos);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCierreConfirmacionFallido(_logger, ex.GetType().Name);
        }
    }

    private bool Habilitado(CargaDocumentosSettings ajustes)
    {
        var valido = ParametrosValidos(ajustes);
        if (valido != _parametrosValidos)
        {
            _parametrosValidos = valido;
            if (valido)
                LogActivo(_logger, ajustes.ItemSlots, ajustes.ItemTimeoutSeconds, ajustes.ItemLeaseSeconds);
            else
                LogParametrosInvalidos(_logger, ajustes.ItemTimeoutSeconds, ajustes.ItemLeaseSeconds, ajustes.ItemSlots, ajustes.MaxItemAttempts);
        }

        return valido;
    }

    /// <summary>Procesa un archivo reclamado. Nunca lanza: el carril sigue con el siguiente y el lote nunca se frena por uno.</summary>
    private async Task ProcesarAsync(ArchivoLoteReclamado reclamado, CargaDocumentosSettings ajustes, CancellationToken stoppingToken)
    {
        var (lote, archivo) = (reclamado.Lote, reclamado.Archivo);
        try
        {
            if (archivo.Attempts >= ajustes.MaxItemAttempts)
            {
                // Re-reclamado tras max_item_attempts ejecuciones sin cierre: no se vuelve a ejecutar.
                await CerrarPorFalloAsync(lote, archivo, archivo.Attempts, ajustes, stoppingToken).ConfigureAwait(false);
                return;
            }

            using var porTiempo = new CancellationTokenSource(TimeSpan.FromSeconds(ajustes.ItemTimeoutSeconds), _time);
            using var enlazado = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, porTiempo.Token);
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<AnalizarArchivoCargaDocumentosHandler>();
                // El OCR de un archivo tiene un presupuesto menor que el timeout del ítem (70 %): un proveedor lento degrada a
                // «OCR no disponible» y el archivo sigue, en lugar de agotar el ítem y terminar en error técnico (HU #15002).
                var presupuestoOcr = TimeSpan.FromSeconds(ajustes.ItemTimeoutSeconds * 0.7);
                var desenlace = await handler.HandleAsync(reclamado, presupuestoOcr, enlazado.Token).ConfigureAwait(false);
                if (desenlace == AnalisisArchivoDesenlace.NoAplicado)
                    LogCierreNoAplicado(_logger, lote.Id, archivo.Id);
            }
            catch (OperationCanceledException) when (porTiempo.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
            {
                LogTimeout(_logger, lote.Id, archivo.Id, ajustes.ItemTimeoutSeconds);
                await CerrarPorFalloAsync(lote, archivo, (short)(archivo.Attempts + 1), ajustes, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogArchivoFallido(_logger, lote.Id, archivo.Id, ex.GetType().Name);
                await CerrarPorFalloAsync(lote, archivo, (short)(archivo.Attempts + 1), ajustes, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            LogInterrumpido(_logger, lote.Id, archivo.Id);
        }
#pragma warning disable CA1031 // Un archivo fallido no tumba el carril: queda analizando y lo retoma el reclamo por lease.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogArchivoFallido(_logger, lote.Id, archivo.Id, ex.GetType().Name);
        }
    }

    /// <summary>
    /// Adjunta un archivo reclamado de un lote <c>confirmando</c> (HU #15004). Nunca lanza: el carril sigue con el siguiente y el lote
    /// nunca se frena por uno. Un fallo técnico cuenta contra los intentos del archivo (cada reclamo ya sumó uno).
    /// </summary>
    private async Task AdjuntarAsync(ArchivoLoteReclamado reclamado, CargaDocumentosSettings ajustes, CancellationToken stoppingToken)
    {
        var (lote, archivo) = (reclamado.Lote, reclamado.Archivo);
        try
        {
            if (archivo.Attempts > ajustes.MaxItemAttempts)
            {
                // Re-reclamado tras agotar los intentos sin cierre: no se vuelve a ejecutar.
                await CerrarAdjuntoPorFalloAsync(lote, archivo, ajustes, agotado: true, stoppingToken).ConfigureAwait(false);
                return;
            }

            using var porTiempo = new CancellationTokenSource(TimeSpan.FromSeconds(ajustes.ItemTimeoutSeconds), _time);
            using var enlazado = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, porTiempo.Token);
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                // HU #15066 — el lote de licencias del OT adjunta con la LT individual (AdjuntarLicenciaTransitoHandler); el resto del
                // carril (reclamo, lease, intentos, cierre del lote) es el mismo.
                var desenlace = lote.Kind == CargaDocumentosTipoLote.LicenciasOt
                    ? await scope.ServiceProvider.GetRequiredService<Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt.AdjuntarLicenciaOtArchivoHandler>()
                        .HandleAsync(reclamado, enlazado.Token).ConfigureAwait(false)
                    : await scope.ServiceProvider.GetRequiredService<AdjuntarArchivoCargaDocumentosHandler>()
                        .HandleAsync(reclamado, enlazado.Token).ConfigureAwait(false);
                if (desenlace == AdjuntoArchivoDesenlace.NoAplicado)
                    LogCierreNoAplicado(_logger, lote.Id, archivo.Id);
            }
            catch (OperationCanceledException) when (porTiempo.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
            {
                LogTimeout(_logger, lote.Id, archivo.Id, ajustes.ItemTimeoutSeconds);
                await CerrarAdjuntoPorFalloAsync(lote, archivo, ajustes, agotado: false, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogArchivoFallido(_logger, lote.Id, archivo.Id, ex.GetType().Name);
                await CerrarAdjuntoPorFalloAsync(lote, archivo, ajustes, agotado: false, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            LogInterrumpido(_logger, lote.Id, archivo.Id);
        }
#pragma warning disable CA1031 // Un archivo fallido no tumba el carril: queda pendiente y lo retoma el reclamo por lease.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogArchivoFallido(_logger, lote.Id, archivo.Id, ex.GetType().Name);
        }
    }

    /// <summary>
    /// Fallo técnico al adjuntar: reintento con espera o, agotados los <c>max_item_attempts</c>, el archivo queda <c>fallido</c> con
    /// <c>error_almacenamiento</c> (sigue en el temporal hasta que el lote expire) y el lote sigue.
    /// </summary>
    private async Task CerrarAdjuntoPorFalloAsync(
        CargaDocumentosBatch lote, CargaDocumentosFile archivo, CargaDocumentosSettings ajustes, bool agotado, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICargaDocumentosConfirmacionRepository>();
        var ahora = _time.GetUtcNow();
        var aplicado = agotado || archivo.Attempts >= ajustes.MaxItemAttempts
            ? await repo.GuardarConfirmacionAsync(
                    lote.TenantId, lote.Id, archivo.Id,
                    new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Fallido, CargaDocumentosMotivos.ErrorAlmacenamiento),
                    ahora, ct).ConfigureAwait(false)
            : await repo.ReprogramarConfirmacionAsync(lote.TenantId, lote.Id, archivo.Id, ahora.Add(_opciones.RetrasoReintento), ct)
                .ConfigureAwait(false);
        LogFalloCerrado(_logger, lote.Id, archivo.Id, archivo.Attempts, ajustes.MaxItemAttempts, aplicado);
    }

    /// <summary>
    /// Fallo técnico sin desenlace del handler: reintento con espera o, al llegar a <c>max_item_attempts</c>, el archivo queda
    /// «con error» (<c>error_tecnico</c>) y el lote sigue.
    /// </summary>
    private async Task CerrarPorFalloAsync(
        CargaDocumentosBatch lote, CargaDocumentosFile archivo, short intentos, CargaDocumentosSettings ajustes, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICargaDocumentosProcesoRepository>();
        var ahora = _time.GetUtcNow();
        var aplicado = intentos >= ajustes.MaxItemAttempts
            ? await repo.MarcarErrorAsync(lote.TenantId, lote.Id, archivo.Id, CargaDocumentosMotivos.ErrorTecnico, intentos, ahora, ct)
                .ConfigureAwait(false)
            : await repo.ReprogramarAsync(lote.TenantId, lote.Id, archivo.Id, intentos, ahora.Add(_opciones.RetrasoReintento), ct)
                .ConfigureAwait(false);
        LogFalloCerrado(_logger, lote.Id, archivo.Id, intentos, ajustes.MaxItemAttempts, aplicado);
    }

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Carga de documentos: el worker NO arranca, parámetros incoherentes (item_timeout_seconds={Timeout}, item_lease_seconds={Lease}, item_slots={Slots}, max_item_attempts={MaxIntentos}); el lease debe ser mayor que el timeout.")]
    private static partial void LogParametrosInvalidos(ILogger logger, int timeout, int lease, short slots, short maxIntentos);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Carga de documentos: worker activo (item_slots={Slots}, item_timeout_seconds={Timeout}, item_lease_seconds={Lease}).")]
    private static partial void LogActivo(ILogger logger, short slots, int timeout, int lease);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Lote {BatchId}: archivo {FileId} reclamado (intentos previos {Intentos}).")]
    private static partial void LogReclamado(ILogger logger, Guid batchId, Guid fileId, short intentos);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Lote {BatchId}: el cierre del archivo {FileId} no se aplicó (lote cancelado o purgado, o archivo ya cerrado).")]
    private static partial void LogCierreNoAplicado(ILogger logger, Guid batchId, Guid fileId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Lote {BatchId}: archivo {FileId} cancelado por timeout ({TimeoutSegundos} s).")]
    private static partial void LogTimeout(ILogger logger, Guid batchId, Guid fileId, int timeoutSegundos);

    [LoggerMessage(Level = LogLevel.Error, Message = "Lote {BatchId}: el archivo {FileId} lanzó {ExceptionType}.")]
    private static partial void LogArchivoFallido(ILogger logger, Guid batchId, Guid fileId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Lote {BatchId}: archivo {FileId} con fallo técnico, intento {Intentos} de {MaxIntentos}; aplicado={Aplicado}.")]
    private static partial void LogFalloCerrado(ILogger logger, Guid batchId, Guid fileId, short intentos, short maxIntentos, bool aplicado);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Lote {BatchId}: archivo {FileId} interrumpido por la parada del host; lo retoma el reclamo por lease.")]
    private static partial void LogInterrumpido(ILogger logger, Guid batchId, Guid fileId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Lote {BatchId}: análisis terminado ({Archivos} archivos, {Analizados} analizados, {ConError} con error); listo para revisión.")]
    private static partial void LogLoteListo(ILogger logger, Guid batchId, int archivos, int analizados, int conError);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Lote {BatchId}: archivo {FileId} reclamado para adjuntar (intento {Intentos}).")]
    private static partial void LogConfirmacionReclamada(ILogger logger, Guid batchId, Guid fileId, short intentos);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Lote {BatchId}: confirmación terminada ({Estado}; {Adjuntados} adjuntados, {Fallidos} fallidos, {Omitidos} omitidos).")]
    private static partial void LogLoteConfirmado(ILogger logger, Guid batchId, string estado, int adjuntados, int fallidos, int omitidos);

    [LoggerMessage(Level = LogLevel.Error, Message = "Carga de documentos: el cierre de confirmaciones lanzó {ExceptionType}; se reintentará en el ciclo siguiente.")]
    private static partial void LogCierreConfirmacionFallido(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Carga de documentos: el cierre de lotes lanzó {ExceptionType}; se reintentará en el ciclo siguiente.")]
    private static partial void LogCierreFallido(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Carga de documentos: falló un ciclo ({ExceptionType}); se reintentará.")]
    private static partial void LogCicloFallido(ILogger logger, string exceptionType);
}

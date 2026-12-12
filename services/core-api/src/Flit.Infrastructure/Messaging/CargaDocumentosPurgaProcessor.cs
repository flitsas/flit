using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Messaging;

/// <summary>Ritmo del carril de purga de la carga masiva de documentos.</summary>
/// <param name="Periodo">Espera entre ciclos (10 min en producción).</param>
/// <param name="RetrasoInicial">Espera al arrancar el host (deja terminar migraciones y seeds).</param>
internal sealed record CargaDocumentosPurgaOptions(TimeSpan Periodo, TimeSpan RetrasoInicial)
{
    public static CargaDocumentosPurgaOptions Predeterminadas { get; } =
        new(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30));
}

/// <summary>
/// Épica #14676 (HU #14999, ADR-0100 §11) — carril de expiración y purga de los temporales de la carga masiva de documentos entre
/// trámites. Mismo patrón que <see cref="ConsolidadoLotePurgaProcessor"/> (retraso inicial, scope de DI por ciclo, nunca muere por
/// un ciclo fallido, logs sin PII y repetición inmediata si el ciclo sale lleno) delegando en
/// <see cref="PurgarCargaDocumentosVencidosHandler"/>. Clase NUEVA: no modifica el carril de consolidados.
/// <para><b>Corre aunque el interruptor de OCR esté apagado</b>: la retención de temporales es una garantía de privacidad (Ley 1581,
/// Habeas Data), no un trabajo del motor de análisis; por eso no lee el interruptor ni los parámetros del motor.</para>
/// </summary>
/// <remarks>Uso de ejemplo: <c>services.AddHostedService&lt;CargaDocumentosPurgaProcessor&gt;();</c> (<c>InfrastructureExtensions</c>).</remarks>
internal sealed partial class CargaDocumentosPurgaProcessor : BackgroundService
{
    /// <summary>Ciclos seguidos como mucho cuando salen llenos (100 × 10 = 1.000 lotes) antes de esperar el periodo.</summary>
    internal const int MaxCiclosSeguidos = 10;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<CargaDocumentosPurgaProcessor> _logger;
    private readonly CargaDocumentosPurgaOptions _opciones;
    private readonly TimeProvider _time;

    public CargaDocumentosPurgaProcessor(IServiceScopeFactory scopeFactory, ILogger<CargaDocumentosPurgaProcessor> logger)
        : this(scopeFactory, logger, CargaDocumentosPurgaOptions.Predeterminadas, TimeProvider.System)
    {
    }

    internal CargaDocumentosPurgaProcessor(
        IServiceScopeFactory scopeFactory,
        ILogger<CargaDocumentosPurgaProcessor> logger,
        CargaDocumentosPurgaOptions opciones,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _opciones = opciones ?? throw new ArgumentNullException(nameof(opciones));
        _time = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (_opciones.RetrasoInicial > TimeSpan.Zero)
                await Task.Delay(_opciones.RetrasoInicial, _time, stoppingToken).ConfigureAwait(false);

            while (!stoppingToken.IsCancellationRequested)
            {
                await PurgarAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(_opciones.Periodo, _time, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Parada del host: la purga pendiente la retoma el arranque siguiente.
        }
    }

    /// <summary>Un ciclo (con repeticiones si sale lleno). Nunca lanza salvo la cancelación del host.</summary>
    internal async Task PurgarAsync(CancellationToken stoppingToken)
    {
        for (var ciclo = 0; ciclo < MaxCiclosSeguidos; ciclo++)
        {
            PurgaCargaResultado resultado;
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<PurgarCargaDocumentosVencidosHandler>();
                resultado = await handler.HandleAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // El carril no puede morir por un ciclo: se registra y se reintenta en el periodo siguiente.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                // Solo el tipo: el mensaje de una excepción de BD puede citar valores de la fila.
                LogCicloFallido(_logger, ex.GetType().Name);
                return;
            }

            if (resultado.Vencidos > 0)
                LogCiclo(_logger, resultado.Vencidos, resultado.Purgados, resultado.Fallidos);
            if (resultado.Vencidos < PurgarCargaDocumentosVencidosHandler.MaxPorCiclo)
                return;
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Carril de purga de carga de documentos: {Vencidos} vencido(s), {Purgados} purgado(s), {Fallidos} con fallo (se reintentan).")]
    private static partial void LogCiclo(ILogger logger, int vencidos, int purgados, int fallidos);

    [LoggerMessage(Level = LogLevel.Error, Message = "Carril de purga de carga de documentos: falló un ciclo ({ExceptionType}); se reintentará.")]
    private static partial void LogCicloFallido(ILogger logger, string exceptionType);
}

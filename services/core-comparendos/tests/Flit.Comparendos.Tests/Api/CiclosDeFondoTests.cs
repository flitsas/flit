using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// Los ciclos que corren mientras la API está viva. Una excepción que se les escape detiene el proceso, y <c>HttpClient</c> avisa que se
/// venció su plazo con una <see cref="TaskCanceledException"/>, que parece una cancelación y no lo es.
/// </summary>
public sealed class CiclosDeFondoTests
{
    [Theory]
    [InlineData("cartas")]
    [InlineData("correos")]
    [InlineData("agenda")]
    [InlineData("trabajos")]
    [InlineData("ocr")]
    [InlineData("evaluación del OCR")]
    public async Task SiVenceElPlazoDeOtroServicio_ElCicloSigue(string cual)
    {
        var ct = TestContext.Current.CancellationToken;
        var servicio = new ServicioQueSeDemora();
        var cola = new ColaTrabajos();
        for (var i = 0; i < 3; i++)
            await cola.EncolarAsync(new SolicitudTrabajo(TipoTrabajo.EnvioAutomaticoDp, Disparo.Programado), ct);
        using var calendario = new CalendarioService(servicio);
        using BackgroundService ciclo = cual switch
        {
            "cartas" => new ProcesadorCartas(servicio, new SinEsperas(), NullLogger<ProcesadorCartas>.Instance),
            "correos" => new DespachadorCorreos(servicio, new SinEsperas(), NullLogger<DespachadorCorreos>.Instance),
            "agenda" => new ProgramadorTrabajos(servicio, cola, calendario, new SinEsperas(), NullLogger<ProgramadorTrabajos>.Instance),
            "trabajos" => new ProcesadorTrabajos(servicio, cola, NullLogger<ProcesadorTrabajos>.Instance),
            "ocr" => new ProcesadorOcr(servicio, new SinEsperas(), NullLogger<ProcesadorOcr>.Instance),
            _ => new EvaluadorPromptOcr(servicio, new SinEsperas(), NullLogger<EvaluadorPromptOcr>.Instance),
        };

        await ciclo.StartAsync(ct);
        await Task.WhenAny(servicio.TerceraVuelta.Task, ciclo.ExecuteTask!, Task.Delay(TimeSpan.FromSeconds(10), ct));

        servicio.TerceraVuelta.Task.IsCompleted.Should().BeTrue("el ciclo volvió a intentarlo en vez de terminar");
        ciclo.ExecuteTask!.IsCompleted.Should().BeFalse();

        // Apagar la API sí lo termina.
        await ciclo.StopAsync(ct);
        ciclo.ExecuteTask!.IsCompleted.Should().BeTrue();
    }

    private sealed class ServicioQueSeDemora : IServiceScopeFactory
    {
        private int _vueltas;

        public TaskCompletionSource TerceraVuelta { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IServiceScope CreateScope()
        {
            if (Interlocked.Increment(ref _vueltas) == 3)
                TerceraVuelta.TrySetResult();
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 60 seconds elapsing.");
        }
    }

    private sealed class SinEsperas : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => base.CreateTimer(callback, state, TimeSpan.FromMilliseconds(5), period);
    }
}

using System.Net.Http.Json;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// HttpClient avisa que venció su plazo con una cancelación. Para el ciclo es una falla como cualquier otra: solo se detiene si se está
/// apagando el servicio.
/// </summary>
public sealed class CicloDeIngestaDemorasTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TaskCanceledException Demora() => new("The request was canceled due to the configured HttpClient.Timeout of 60 seconds elapsing.");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SiAlgoSeDemoraDeMas_ElCicloQuedaFallidoConSuMotivo_YSoloElApagadoLoInterrumpe(bool apagando)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nits) = await EmpresaAsync(1);
        api.Fuente.Respuestas[$"SimitNit:{nits[0]}"] = () => RespuestaFuente.Error(TipoErrorFuente.HttpNoExitoso, "500", 500);
        using var servicio = new CancellationTokenSource();
        var alertas = new AlertasQueSeDemoran(apagando ? servicio : null);
        await using var scope = api.App.Services.CreateAsyncScope();
        var ciclo = ActivatorUtilities.CreateInstance<CicloDeIngesta>(scope.ServiceProvider, alertas);

        var correr = () => ciclo.EjecutarAsync(CanalIngesta.SimitNit, Disparo.Manual, empresa, null, servicio.Token);

        if (apagando)
            await correr.Should().ThrowAsync<OperationCanceledException>();
        else
            await correr.Should().NotThrowAsync();
        var fila = await api.EnDbAsync(db => db.CiclosIngesta.AsNoTracking().SingleAsync(c => c.TenantIdManual == empresa, Ct));
        fila.FinEn.Should().NotBeNull("en los dos casos se cierra: si no, no arranca otro");
        fila.Resultado.Should().Be(apagando ? ResultadoCiclo.Parcial : ResultadoCiclo.Fallido);
        (fila.MensajeError?.Contains("HttpClient.Timeout", StringComparison.Ordinal) ?? false).Should().Be(!apagando);
        alertas.DelTrabajo.Should().Be(apagando ? 0 : 1);
    }

    [Fact]
    public async Task SiElRepartoDeUnaClaveSeDemoraDeMas_LasDemasEntran()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nits) = await EmpresaAsync(2);
        foreach (var nit in nits)
            api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([new ItemFuente { Numero = $"DEM-{nit}", Placa = "DEM123", FechaImposicion = new DateOnly(2026, 9, 25), ValorTotal = 100000m }]);
        await using var scope = api.App.Services.CreateAsyncScope();
        var ciclo = ActivatorUtilities.CreateInstance<CicloDeIngesta>(scope.ServiceProvider, new PrimerRepartoSeDemora(api.App.Services.GetRequiredService<IServiceScopeFactory>()));

        var id = await ciclo.EjecutarAsync(CanalIngesta.SimitNit, Disparo.Manual, empresa, null, Ct);

        (await api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(1, "la clave que se demoró no detiene a la otra");
        (await api.EnDbAsync(db => db.CiclosIngesta.AsNoTracking().SingleAsync(c => c.Id == id, Ct))).Should().BeEquivalentTo(new { Resultado = ResultadoCiclo.Parcial, ClavesTotal = 4, ClavesError = 1, MensajeError = (string?)null });
    }

    private async Task<(Guid Empresa, string[] Nits)> EmpresaAsync(int cuantos)
    {
        var empresa = Guid.NewGuid();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar]));
        var nits = Enumerable.Range(0, cuantos).Select(_ => $"9{Random.Shared.Next(10000000, 99999999)}").ToArray();
        foreach (var nit in nits)
            (await cliente.PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit }, Ct)).EnsureSuccessStatusCode();
        await api.ConfigurarConsultasAsync();
        return (empresa, nits);
    }

    /// <param name="apagar">Con valor = el servicio se apaga justo ahí.</param>
    private sealed class AlertasQueSeDemoran(CancellationTokenSource? apagar) : IAlertasIntegracion
    {
        public int DelTrabajo { get; private set; }

        public async Task FallosDelCicloAsync(CicloIngesta ciclo, IReadOnlyList<(ConsultaFuente Consulta, IReadOnlyList<Guid> Empresas)> fallos, CancellationToken ct)
        {
            if (apagar is not null)
                await apagar.CancelAsync();
            throw Demora();
        }

        public Task FalloDelTrabajoAsync(CicloIngesta ciclo, Exception falla, CancellationToken ct)
        {
            DelTrabajo++;
            return Task.CompletedTask;
        }
    }

    /// <summary>Los servicios de siempre, salvo que el primer reparto se demora de más.</summary>
    private sealed class PrimerRepartoSeDemora(IServiceScopeFactory real) : IServiceScopeFactory
    {
        private int _repartos;

        public IServiceScope CreateScope() => new Ambito(this, real.CreateScope());

        private sealed class Ambito(PrimerRepartoSeDemora dueno, IServiceScope real) : IServiceScope, IServiceProvider, IAsyncDisposable
        {
            public IServiceProvider ServiceProvider => this;

            public object? GetService(Type serviceType) =>
                serviceType == typeof(Reconciliador) && Interlocked.Increment(ref dueno._repartos) == 1 ? throw Demora() : real.ServiceProvider.GetService(serviceType);

            public void Dispose() => real.Dispose();

            public ValueTask DisposeAsync() => real is IAsyncDisposable a ? a.DisposeAsync() : ValueTask.CompletedTask;
        }
    }
}

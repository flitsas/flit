using Flit.Infrastructure.Messaging;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Flit.Infrastructure.Tests.Messaging;

/// <summary>
/// HU #14999 (Épica #14676) — <see cref="CargaDocumentosPurgaProcessor"/>: cada 10 min purga los lotes vencidos con
/// <see cref="PurgarCargaDocumentosVencidosHandler"/> (real) sobre dobles del repositorio y los temporales. Corre aunque el
/// interruptor de OCR esté apagado, repite si el ciclo sale lleno y un ciclo fallido no lo tumba.
/// </summary>
public sealed class CargaDocumentosPurgaProcessorTests
{
    private readonly ICargaDocumentosLoteRepository _repo = Substitute.For<ICargaDocumentosLoteRepository>();
    private readonly ICargaDocumentosTemporales _temporales = Substitute.For<ICargaDocumentosTemporales>();
    private readonly ICargaDocumentosOcrSwitch _interruptor = Substitute.For<ICargaDocumentosOcrSwitch>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CargaDocumentosPurgaProcessor Crear(TimeSpan? periodo = null)
    {
        _repo.ObtenerSettingsAsync(Arg.Any<CancellationToken>()).Returns(CargaDocumentosSettings.Default);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => _repo);
        services.AddScoped(_ => _temporales);
        services.AddScoped<PurgarCargaDocumentosVencidosHandler>();
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        return new CargaDocumentosPurgaProcessor(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<CargaDocumentosPurgaProcessor>.Instance,
            new CargaDocumentosPurgaOptions(periodo ?? TimeSpan.FromMinutes(10), TimeSpan.Zero),
            TimeProvider.System);
    }

    private static LotePurgableCarga Lote() => new(Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void El_carril_corre_cada_diez_minutos()
    {
        CargaDocumentosPurgaOptions.Predeterminadas.Periodo.Should().Be(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public async Task Con_el_interruptor_de_OCR_apagado_purga_igual_y_no_lo_consulta()
    {
        _interruptor.GetAsync(Arg.Any<CancellationToken>()).Returns(new CargaDocumentosOcrConfig(false, 200));
        var a = Lote();
        _repo.ObtenerPurgablesAsync(Arg.Any<PoliticaPurgaCarga>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([a]);
        _repo.PurgarAsync(a.LoteId, a.TenantId, Arg.Any<PoliticaPurgaCarga>(), Arg.Any<CancellationToken>())
            .Returns(new PurgaLoteCargaResultado(true, "expirado", ["obj/1"]));

        await Crear().PurgarAsync(Ct);

        await _repo.Received(1).PurgarAsync(a.LoteId, a.TenantId, Arg.Any<PoliticaPurgaCarga>(), Arg.Any<CancellationToken>());
        _temporales.Received(1).Descartar(Arg.Is<IEnumerable<string>>(r => r.Contains("obj/1")));
        await _interruptor.DidNotReceiveWithAnyArgs().GetAsync(Ct);
    }

    [Fact]
    public async Task Ciclo_lleno_repite_hasta_vaciar()
    {
        var lleno = Enumerable.Range(0, PurgarCargaDocumentosVencidosHandler.MaxPorCiclo).Select(_ => Lote()).ToList();
        _repo.ObtenerPurgablesAsync(Arg.Any<PoliticaPurgaCarga>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(lleno, [Lote()]);
        _repo.PurgarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<PoliticaPurgaCarga>(), Arg.Any<CancellationToken>())
            .Returns(new PurgaLoteCargaResultado(true, "expirado", []));

        await Crear().PurgarAsync(Ct);

        await _repo.Received(2).ObtenerPurgablesAsync(Arg.Any<PoliticaPurgaCarga>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _repo.Received(PurgarCargaDocumentosVencidosHandler.MaxPorCiclo + 1)
            .PurgarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<PoliticaPurgaCarga>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Un_ciclo_fallido_no_lanza()
    {
        _repo.ObtenerPurgablesAsync(Arg.Any<PoliticaPurgaCarga>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("bd caida"));

        var act = () => Crear().PurgarAsync(Ct);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task El_servicio_alojado_ejecuta_la_purga_periodicamente()
    {
        var llamadas = 0;
        _repo.ObtenerPurgablesAsync(Arg.Any<PoliticaPurgaCarga>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref llamadas);
                return (IReadOnlyList<LotePurgableCarga>)[];
            });
        var processor = Crear(TimeSpan.FromMilliseconds(30));

        await processor.StartAsync(Ct);
        var limite = DateTime.UtcNow.AddSeconds(10);
        while (Volatile.Read(ref llamadas) < 2 && DateTime.UtcNow < limite)
            await Task.Delay(20, Ct);
        await processor.StopAsync(Ct);

        Volatile.Read(ref llamadas).Should().BeGreaterThanOrEqualTo(2, "un ciclo por periodo");
    }
}

using Flit.Tramites.Application.EnvioOtMasivo;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Entities.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using static Flit.Tramites.Application.Tests.EnvioOtMasivo.EnvioOtMasivoTestKit;

namespace Flit.Tramites.Application.Tests.EnvioOtMasivo;

/// <summary>HU #14910 AC4/AC5/AC6 — el worker aplica ítem por ítem con «Enviar al OT», sin que un fallo corte el lote.</summary>
public sealed class EnvioOtMasivoProcesadorTests
{
    private static readonly Guid Usuario = Guid.NewGuid();
    private readonly FakeEnvioOtMasivoRepository _repo = new();
    private readonly IProcedureInstanceRepository _tramites = Substitute.For<IProcedureInstanceRepository>();
    private readonly IEnvioOtMasivoEnviador _enviar = Substitute.For<IEnvioOtMasivoEnviador>();
    private readonly List<(Guid Id, Guid Tenant, Guid? ChangedBy)> _llamadas = [];

    private EnvioOtMasivoLote Lote(params (Guid Tenant, string Estado)[] items)
    {
        var lote = new EnvioOtMasivoLote
        {
            Id = Guid.NewGuid(), TenantId = null, Origen = "superadmin", Clave = "LT-1", Estado = EnvioOtMasivoEstado.EnCola,
            Total = items.Length, Listos = items.Length, CreatedBy = Usuario,
        };
        var i = 0;
        foreach (var (tenant, estado) in items)
        {
            var t = Tramite(tenant, "R" + i, estado);
            _tramites.GetByIdAsync(t.Id, tenant, Arg.Any<CancellationToken>()).Returns(t);
            lote.Items.Add(new EnvioOtMasivoItem
            {
                Id = Guid.NewGuid(), LoteId = lote.Id, TenantId = tenant, Linea = i + 2, ProcedureInstanceId = t.Id, Radicado = t.ReferenceNumber,
            });
            i++;
        }

        _repo.Lotes.Add(lote);
        return lote;
    }

    private EnvioOtMasivoItemProcessor Item() => new(_repo, _tramites, _enviar, TimeProvider.System, NullLogger<EnvioOtMasivoItemProcessor>.Instance);

    private void EnviarDevuelve(Func<Guid, (string? Error, string? Warning)> f) =>
        _enviar.EnviarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _llamadas.Add((call.ArgAt<Guid>(0), call.ArgAt<Guid>(1), call.ArgAt<Guid?>(2)));
                var (e, w) = f(call.ArgAt<Guid>(0));
                return (e, w);
            });

    private EnvioOtMasivoBatchProcessor Batch()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IEnvioOtMasivoRepository>(_repo);
        services.AddSingleton(_tramites);
        services.AddSingleton(_enviar);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EnvioOtMasivoItemProcessor>>(NullLogger<EnvioOtMasivoItemProcessor>.Instance);
        services.AddScoped<EnvioOtMasivoItemProcessor>();
        var sp = services.BuildServiceProvider();
        return new EnvioOtMasivoBatchProcessor(sp.GetRequiredService<IServiceScopeFactory>(), _repo, TimeProvider.System);
    }

    [Fact]
    public async Task Ok_QuedaEntregado_ConElUsuarioDelLote()
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado));
        EnviarDevuelve(_ => (null, null));

        await Item().ProcessAsync(lote.Items.Single().Id, Ct);

        var item = lote.Items.Single();
        (item.Resultado, item.Codigo).Should().Be(("entregado", (string?)null));
        item.ProcesadoEn.Should().NotBeNull();
        var llamada = _llamadas.Single();
        llamada.ChangedBy.Should().Be(Usuario, "changedBy es el usuario que creó el lote");
    }

    [Fact]
    public async Task OkConAdvertenciaDeSoat_QuedaEntregadoAdvertencia()
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado));
        EnviarDevuelve(_ => (null, EnviarAlOtHandler.SoatNoVigenteAdvertencia));

        await Item().ProcessAsync(lote.Items.Single().Id, Ct);

        lote.Items.Single().Should().Match<EnvioOtMasivoItem>(i =>
            i.Resultado == "entregado_advertencia" && i.Codigo == "soat_no_vigente_advertencia");
    }

    [Theory]
    [InlineData("soat_no_vigente")]
    [InlineData("firma_pendiente")]
    [InlineData("transicion_no_permitida")]
    [InlineData("conflicto_concurrencia")]
    public async Task Error_QuedaFallidoConSuCodigo(string codigo)
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado));
        EnviarDevuelve(_ => (codigo, null));

        await Item().ProcessAsync(lote.Items.Single().Id, Ct);

        lote.Items.Single().Should().Match<EnvioOtMasivoItem>(i => i.Resultado == "fallido" && i.Codigo == codigo && i.Detalle != null);
    }

    [Fact]
    public async Task YaEntregadoAlProcesar_QuedaOmitido_SinLlamarAlHandler_NiEscribirHistorial()
    {
        var lote = Lote((TenantA, TramiteEstado.Entregado));
        EnviarDevuelve(_ => (null, null));

        await Item().ProcessAsync(lote.Items.Single().Id, Ct);

        lote.Items.Single().Should().Match<EnvioOtMasivoItem>(i => i.Resultado == "omitido" && i.Codigo == "ya_entregado");
        _llamadas.Should().BeEmpty("la idempotencia no pasa por EnviarAlOtHandler: no hay transición ni historial");
    }

    [Fact]
    public async Task UnaExcepcion_QuedaFallidoGenerico_SinFiltrarElMensaje()
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado));
        EnviarDevuelve(_ => throw new InvalidOperationException("secreto: cadena de conexión"));

        await Item().ProcessAsync(lote.Items.Single().Id, Ct);

        var item = lote.Items.Single();
        item.Resultado.Should().Be("fallido");
        item.Codigo.Should().Be("error_inesperado");
        item.Detalle.Should().NotContain("secreto");
    }

    [Fact]
    public async Task ItemYaResuelto_NoSeReprocesa()
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado));
        lote.Items.Single().Resultado = EnvioOtMasivoResultado.Entregado;
        EnviarDevuelve(_ => (null, null));

        await Item().ProcessAsync(lote.Items.Single().Id, Ct);

        _llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task ItemSinTenant_QuedaFallido_SinLlamarAlHandler()
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado));
        lote.Items.Single().TenantId = null;
        EnviarDevuelve(_ => (null, null));

        await Item().ProcessAsync(lote.Items.Single().Id, Ct);

        lote.Items.Single().Resultado.Should().Be("fallido");
        _llamadas.Should().BeEmpty();
    }

    // ── Lote: orden, aislamiento de fallos y tenant por ítem ─────────────────────────────────────────

    [Fact]
    public async Task UnFalloNoCortaElLote_YElWorkerAplicaConElTenantDeCadaItem()
    {
        var lote = Lote(
            (TenantA, TramiteEstado.Asignado), (TenantB, TramiteEstado.Asignado), (TenantA, TramiteEstado.Asignado), (TenantB, TramiteEstado.Asignado));
        var segundo = lote.Items.OrderBy(i => i.Linea).ElementAt(1).ProcedureInstanceId;
        var tercero = lote.Items.OrderBy(i => i.Linea).ElementAt(2).ProcedureInstanceId;
        EnviarDevuelve(id => id == segundo ? throw new InvalidOperationException("boom") : id == tercero ? ("soat_no_vigente", null) : (null, null));

        await Batch().ProcessAsync(lote.Id, TimeSpan.Zero, Ct);

        lote.Items.OrderBy(i => i.Linea).Select(i => i.Resultado).Should().Equal("entregado", "fallido", "fallido", "entregado");
        _llamadas.Select(l => l.Tenant).Should().Equal(new[] { TenantA, TenantB, TenantA, TenantB }, "cada ítem se aplica con el tenant de SU trámite, en orden");
        lote.Estado.Should().Be("terminado");
        lote.FinishedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task LoteYaTerminado_NoSeProcesa()
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado));
        lote.Estado = EnvioOtMasivoEstado.Terminado;
        EnviarDevuelve(_ => (null, null));

        await Batch().ProcessAsync(lote.Id, TimeSpan.Zero, Ct);

        _llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task Reintento_VuelveAAplicarSoloLosFallidos()
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado), (TenantA, TramiteEstado.Asignado));
        var fallaUnaVez = lote.Items.OrderBy(i => i.Linea).Last().ProcedureInstanceId;
        var intentos = 0;
        EnviarDevuelve(id => id == fallaUnaVez && intentos++ == 0 ? ("conflicto_concurrencia", null) : (null, null));
        await Batch().ProcessAsync(lote.Id, TimeSpan.Zero, Ct);
        lote.Items.Select(i => i.Resultado).Should().Contain("fallido");
        _llamadas.Clear();

        await new EnvioOtMasivoReintentarHandler(_repo, TimeProvider.System).HandleAsync(null, lote.Id, Ct);
        await Batch().ProcessAsync(lote.Id, TimeSpan.Zero, Ct);

        _llamadas.Should().ContainSingle().Which.Id.Should().Be(fallaUnaVez, "los entregados no se reprocesan");
        lote.Items.Should().OnlyContain(i => i.Resultado == "entregado");
    }

    [Fact]
    public async Task PausaEntreItems_SeRespeta_SecuencialmenteSinSolaparse()
    {
        var lote = Lote((TenantA, TramiteEstado.Asignado), (TenantA, TramiteEstado.Asignado), (TenantA, TramiteEstado.Asignado));
        var activos = 0;
        var maximo = 0;
        _enviar.EnviarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                maximo = Math.Max(maximo, Interlocked.Increment(ref activos));
                await Task.Delay(5, Ct);
                Interlocked.Decrement(ref activos);
                return ((string?)null, (string?)null);
            });

        var reloj = System.Diagnostics.Stopwatch.StartNew();
        await Batch().ProcessAsync(lote.Id, TimeSpan.FromMilliseconds(40), Ct);

        maximo.Should().Be(1);
        reloj.ElapsedMilliseconds.Should().BeGreaterThanOrEqualTo(110, "3 ítems con 40 ms de pausa cada uno");
    }
}

/// <summary>
/// HU #14910 — el envío masivo usa <see cref="EnviarAlOtHandler"/> tal cual, con checks SOAT/impuesto en null y con el
/// tenant y el usuario que le pasa el worker (la notificación de firmas es la normal del handler: no hay flag que la apague).
/// </summary>
public sealed class EnvioOtMasivoEnviadorTests
{
    [Fact]
    public async Task UsaElHandlerTalCual_ConRequestVacio_YMapeaErrorYAdvertencia()
    {
        var instance = Tramite(TenantB);
        var repo = Substitute.For<IProcedureInstanceRepository>();
        repo.GetByIdWithDetailsAsync(instance.Id, TenantB, Arg.Any<CancellationToken>()).Returns(instance);
        repo.SaveChangesWithConcurrencyGuardAsync(Arg.Any<CancellationToken>()).Returns(true);
        var lifecycle = Substitute.For<ITramiteLifecycleService>();
        TramiteTransitionCommand? orden = null;
        lifecycle.TransitionAsync(Arg.Any<TramiteTransitionCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            orden = call.Arg<TramiteTransitionCommand>();
            instance.Status = orden.ToStatus;
            return TramiteTransitionOutcome.Ok(instance);
        });
        var usuario = Guid.NewGuid();

        var (error, warning) = await new EnvioOtMasivoEnviador(new EnviarAlOtHandler(repo, lifecycle))
            .EnviarAsync(instance.Id, TenantB, usuario, Ct);

        (error, warning).Should().Be(((string?)null, (string?)null));
        orden!.TenantId.Should().Be(TenantB);
        orden.ChangedByUserId.Should().Be(usuario);
        orden.Actor.Should().Be(TramiteActor.Gestor);
        orden.ToStatus.Should().Be(TramiteEstado.Entregado);
        instance.FieldValues.Should().BeEmpty("no se escriben marcas SOAT/impuesto");
    }

    [Fact]
    public async Task ElGateDeFirmaBloquea_ConFirmaPendiente_PeroEsElMismoHandlerDeSiempre()
    {
        var instance = Tramite(TenantA);
        var repo = Substitute.For<IProcedureInstanceRepository>();
        repo.GetByIdWithDetailsAsync(instance.Id, TenantA, Arg.Any<CancellationToken>()).Returns(instance);
        var gate = FirmaGate((instance.Id, ["comprador"]));
        var notifier = Substitute.For<IFirmaPendienteNotifier>();
        var handler = new EnviarAlOtHandler(repo, Substitute.For<ITramiteLifecycleService>(), firmaGate: gate, firmaNotifier: notifier);

        var (error, _) = await new EnvioOtMasivoEnviador(handler).EnviarAsync(instance.Id, TenantA, null, Ct);

        error.Should().Be("firma_pendiente");
        await notifier.Received(1).NotificarAsync(instance.Id, TenantA, "comprador", Arg.Any<CancellationToken>());
    }
}

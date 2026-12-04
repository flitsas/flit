using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// «Forzar matrícula» no repite la consulta paga al proveedor: el preview del paso 1 guarda la consulta del 422
/// forzable (previewToken) y el preflight de una instancia bloqueada deja la suya por instancia+VIN. Los dobles
/// cuentan las llamadas al proveedor.
/// </summary>
public sealed class MatriculaForzadaReutilizaConsultaTests
{
    private const string Vin = "1HGCM82633A004352";
    private static readonly Guid Secretaria = Guid.Parse("11111111-1111-1111-1111-111111111199");

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly InMemoryPreflightPreviewStore _store = new();
    private int _llamadas;

    private sealed class CountingProvider(string key, ConsultationResult result, Action onCall) : IConsultationProvider
    {
        public string Key => key;

        public Task<ConsultationResult> ConsultAsync(ConsultationContext ctx, CancellationToken ct)
        {
            onCall();
            return Task.FromResult(result with { Provider = key });
        }
    }

    private sealed class StaticRegistry(Dictionary<string, IConsultationProvider> providers) : IConsultationProviderRegistry
    {
        public IConsultationProvider? Resolve(string providerKey) =>
            providers.TryGetValue(providerKey, out var p) ? p : null;
    }

    private sealed class NullOverrideProvider : IConsultationTenantOverrideProvider
    {
        public Task<ConsultationTenantOverride?> GetAsync(Guid tenantId, CancellationToken ct) =>
            Task.FromResult<ConsultationTenantOverride?>(null);
    }

    private sealed class SingleOfficeResolver(Guid enabledId) : ITransitOfficeResolver
    {
        public Task<ResolvedTransitOffice?> ResolveEnabledByNameAsync(
            Guid tenantId, string transitOfficeName, CancellationToken ct = default) =>
            Task.FromResult<ResolvedTransitOffice?>(null);

        public Task<ResolvedTransitOffice?> ResolveEnabledByIdAsync(
            Guid tenantId, Guid transitOfficeId, CancellationToken ct = default) =>
            Task.FromResult(transitOfficeId == enabledId
                ? new ResolvedTransitOffice(enabledId, "05001000", "Secretaría de Medellín", "05001")
                : null);
    }

    private (StaticRegistry Registry, ConsultationProviderChainResolver Chain) Cadena(string estadoStatus)
    {
        var result = new ConsultationResult("stub", "green",
            [new ConsultationCheck("estado_vehiculo", "Estado del vehículo", estadoStatus, "stub", "Estado: ACTIVO")],
            [new HydratedField("transit_office_name", "SECRETARIA DE TRANSITO DE ENVIGADO", null)]);
        var registry = new StaticRegistry(new Dictionary<string, IConsultationProvider>
        {
            ["verifik"] = new CountingProvider("verifik", result, () => _llamadas++),
        });
        return (registry, new ConsultationProviderChainResolver(registry, new ConsultationChainOptions()));
    }

    private RunPreflightPreviewHandler Preview(string estadoStatus)
    {
        var (registry, chain) = Cadena(estadoStatus);
        return new RunPreflightPreviewHandler(
            _repo, registry, chain, new NullOverrideProvider(),
            NullConsultationRestrictionPolicy.Instance, _store, new SingleOfficeResolver(Secretaria),
            NullConsultationBlockingPolicy.Instance);
    }

    private RunPreflightHandler Preflight(string estadoStatus)
    {
        var (registry, chain) = Cadena(estadoStatus);
        return new RunPreflightHandler(
            _repo, registry, chain, new NullOverrideProvider(),
            NullConsultationRestrictionPolicy.Instance, NullTransitOfficeResolver.Instance,
            NullConsultationBlockingPolicy.Instance, previewStore: _store);
    }

    private static PreflightPreviewRequest Pedido(
        Guid tenant, bool forzar, string? token = null, string vin = Vin, bool puedeForzar = true) =>
        new(tenant, "matricula_inicial", vin, null, null, null, Secretaria, ForzarMatricula: forzar, PreviewToken: token,
            PuedeForzar: puedeForzar);

    private async Task<(Guid Tenant, string Token)> PreviewBloqueado(string estado = "ok")
    {
        var tenant = Guid.NewGuid();
        _repo.FindTramitesByVinAsync(tenant, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);
        var (res, error, _, block) = await Preview(estado)
            .HandleAsync(Pedido(tenant, forzar: false), TestContext.Current.CancellationToken);
        res.Should().BeNull();
        error.Should().Be(VehicleStatePolicy.ErrorCode);
        return (tenant, block!.PreviewToken!);
    }

    [Fact]
    public async Task Preview_BloqueoForzable_DevuelveToken_ConUnaSolaConsulta()
    {
        var (_, token) = await PreviewBloqueado();

        token.Should().NotBeNullOrWhiteSpace();
        _llamadas.Should().Be(1);
    }

    [Fact]
    public async Task Preview_BloqueoForzable_LlamadorQueNoPuedeForzar_NoGuardaNiDevuelveToken()
    {
        var tenant = Guid.NewGuid();
        _repo.FindTramitesByVinAsync(tenant, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);

        var (res, error, _, block) = await Preview("ok")
            .HandleAsync(Pedido(tenant, forzar: false, puedeForzar: false), TestContext.Current.CancellationToken);

        res.Should().BeNull();
        error.Should().Be(VehicleStatePolicy.ErrorCode);
        block!.Forzable.Should().BeTrue();
        block.PreviewToken.Should().BeNull();
    }

    [Fact]
    public void Store_TokenDeOtroTenant_NoSeConsume()
    {
        var tenant = Guid.NewGuid();
        var snapshot = new PreflightVehicleSnapshot([], [], []);
        var token = _store.Save(tenant, snapshot, "VIN1");

        _store.TryTake(Guid.NewGuid(), token, "VIN1").Should().BeNull();
        _store.TryTake(tenant, token, "VIN1").Should().BeSameAs(snapshot, "el intento de otro tenant no lo consumió");
    }

    [Fact]
    public async Task Preview_Forzado_ConToken_NoLlamaAlProveedor_YDevuelveTokenNuevo()
    {
        var ct = TestContext.Current.CancellationToken;
        var (tenant, token) = await PreviewBloqueado();

        var (res, error, _, block) = await Preview("ok").HandleAsync(Pedido(tenant, forzar: true, token), ct);

        error.Should().BeNull();
        block.Should().BeNull();
        _llamadas.Should().Be(1, "la consulta se reusó del token");
        res!.PreviewToken.Should().NotBeNullOrWhiteSpace().And.NotBe(token);
        res.Checks.Should().Contain(c => c.Key == "matricula_forzada");
        // El token nuevo sirve para from-consulta: lleva la consulta guardada.
        _store.TryTake(tenant, res.PreviewToken).Should().NotBeNull();
    }

    [Fact]
    public async Task Preview_Forzado_TokenVencidoOInexistente_ConsultaDeNuevo()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        _repo.FindTramitesByVinAsync(tenant, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);

        var (res, error, _, _) = await Preview("ok").HandleAsync(Pedido(tenant, forzar: true, "token-que-no-existe"), ct);

        error.Should().BeNull();
        res.Should().NotBeNull();
        _llamadas.Should().Be(1);
    }

    [Fact]
    public async Task Preview_Forzado_TokenDeOtroVin_ConsultaDeNuevo_YNoConsumeElToken()
    {
        var ct = TestContext.Current.CancellationToken;
        var (tenant, token) = await PreviewBloqueado();

        var (res, error, _, _) = await Preview("ok")
            .HandleAsync(Pedido(tenant, forzar: true, token, vin: "JTDKB20U793012345"), ct);

        error.Should().BeNull();
        res.Should().NotBeNull();
        _llamadas.Should().Be(2, "el VIN no coincide: consulta fresca");
        _store.TryTake(tenant, token, "1HGCM82633A004352").Should().NotBeNull("el token legítimo sigue vivo");
    }

    [Fact]
    public async Task Preview_Forzado_TokenDeOtroTenant_ConsultaDeNuevo()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, token) = await PreviewBloqueado();
        var otro = Guid.NewGuid();
        _repo.FindTramitesByVinAsync(otro, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);

        var (res, _, _, _) = await Preview("ok").HandleAsync(Pedido(otro, forzar: true, token), ct);

        res.Should().NotBeNull();
        _llamadas.Should().Be(2);
    }

    [Fact]
    public async Task Preview_BloqueoDesconocido_NoDevuelveToken()
    {
        var tenant = Guid.NewGuid();
        _repo.FindTramitesByVinAsync(tenant, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);

        var (_, error, _, block) = await Preview("unknown")
            .HandleAsync(Pedido(tenant, forzar: false), TestContext.Current.CancellationToken);

        error.Should().Be(VehicleStatePolicy.ErrorCode);
        block!.Forzable.Should().BeFalse();
        block.PreviewToken.Should().BeNull();
    }

    private ProcedureInstance Instancia()
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000001",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        instance.FieldValues.Add(new ProcedureInstanceFieldValue { FieldKey = "vin", ValueText = Vin, Source = "user" });
        _repo.GetByIdWithWizardGraphAsync(instance.Id, instance.TenantId, Arg.Any<CancellationToken>()).Returns(instance);
        return instance;
    }

    [Fact]
    public async Task ForzarMatricula_ConConsultaDelPreflightBloqueado_NoLlamaAlProveedor()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Instancia();
        var preflight = Preflight("ok");

        var (_, error, _, _) = await preflight.HandleAsync(instance.Id, instance.TenantId, ct);
        error.Should().Be(VehicleStatePolicy.ErrorCode);
        _llamadas.Should().Be(1);

        var (result, errorForzar, _, _) = await new ForzarMatriculaHandler(_repo, preflight, _store)
            .HandleAsync(instance.Id, instance.TenantId, Guid.NewGuid(), ct);

        errorForzar.Should().BeNull();
        result!.Forzada.Should().BeTrue();
        result.Preflight!.Overall.Should().Be("yellow");
        _llamadas.Should().Be(1, "forzar reusó la consulta del preflight que bloqueó");
    }

    [Fact]
    public async Task ForzarMatricula_SinConsultaGuardada_ConsultaDeNuevo()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Instancia();

        var (result, error, _, _) = await new ForzarMatriculaHandler(_repo, Preflight("ok"), _store)
            .HandleAsync(instance.Id, instance.TenantId, Guid.NewGuid(), ct);

        error.Should().BeNull();
        result!.Forzada.Should().BeTrue();
        _llamadas.Should().Be(1);
    }
}

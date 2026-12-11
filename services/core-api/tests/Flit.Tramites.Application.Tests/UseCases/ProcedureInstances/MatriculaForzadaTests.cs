using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Forzar matrícula (paridad FLIT 1): el Admin FLIT puede dejar seguir un trámite de Matrícula Inicial cuyo
/// vehículo YA figura matriculado (RUNT ACTIVO o APROBADO en FLIT). Cubre el preflight de la instancia, la
/// consulta del paso 1 (preview), la creación desde consulta y el handler que marca el trámite. Lo que NO es
/// «ya matriculado» (DESCONOCIDO) no se puede forzar, y sin pedido ni marca el bloqueo CF-03 queda intacto.
/// </summary>
public sealed class MatriculaForzadaTests
{
    private const string Vin = "1HGCM82633A004352";

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly InMemoryPreflightPreviewStore _store = new();

    // ── Dobles ────────────────────────────────────────────────────────────────

    private sealed class StubProvider(string key, ConsultationResult result) : IConsultationProvider
    {
        public string Key => key;

        public Task<ConsultationResult> ConsultAsync(ConsultationContext ctx, CancellationToken ct) =>
            Task.FromResult(result with { Provider = key });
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

    private static readonly Guid Secretaria = Guid.Parse("11111111-1111-1111-1111-111111111199");
    private static readonly Guid Gestor = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static ConsultationCheck Estado(string status) =>
        new("estado_vehiculo", "Estado del vehículo", status, "stub", "Estado: ACTIVO");

    private static ConsultationResult Vehiculo(string estadoStatus) =>
        new("stub", "green", [Estado(estadoStatus)],
        [
            new HydratedField("transit_office_name", "SECRETARIA DE TRANSITO DE ENVIGADO", null),
            new HydratedField("vehicle_registration_date", "2021-03-04", null),
        ]);

    private RunPreflightHandler Preflight(string estadoStatus)
    {
        var registry = new StaticRegistry(new Dictionary<string, IConsultationProvider>
        {
            ["verifik"] = new StubProvider("verifik", Vehiculo(estadoStatus)),
        });
        return new RunPreflightHandler(
            _repo, registry,
            new ConsultationProviderChainResolver(registry, new ConsultationChainOptions()),
            new NullOverrideProvider(),
            NullConsultationRestrictionPolicy.Instance,
            NullTransitOfficeResolver.Instance,
            NullConsultationBlockingPolicy.Instance);
    }

    private RunPreflightPreviewHandler Preview(string estadoStatus)
    {
        var registry = new StaticRegistry(new Dictionary<string, IConsultationProvider>
        {
            ["verifik"] = new StubProvider("verifik", Vehiculo(estadoStatus)),
        });
        return new RunPreflightPreviewHandler(
            _repo, registry,
            new ConsultationProviderChainResolver(registry, new ConsultationChainOptions()),
            new NullOverrideProvider(),
            NullConsultationRestrictionPolicy.Instance,
            _store,
            new SingleOfficeResolver(Secretaria),
            NullConsultationBlockingPolicy.Instance);
    }

    private ProcedureInstance Matricula(string modalidad = "matricula_inicial")
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For(modalidad),
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000001",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        instance.FieldValues.Add(new ProcedureInstanceFieldValue { FieldKey = "vin", ValueText = Vin, Source = "user" });
        instance.FieldValues.Add(new ProcedureInstanceFieldValue { FieldKey = "plate", ValueText = "ABC123", Source = "user" });
        instance.Actors.Add(new ProcedureInstanceActor
        {
            ActorType = "comprador", DocumentType = "CC", DocumentNumber = "123", FullName = "X", Email = "x@x.com",
        });
        _repo.GetByIdWithWizardGraphAsync(instance.Id, instance.TenantId, Arg.Any<CancellationToken>()).Returns(instance);
        return instance;
    }

    private static ProcedureInstanceFieldValue MarcaDe(string vin, string source = MatriculaForzada.Source) => new()
    {
        FieldKey = MatriculaForzada.FieldKey,
        ValueText = "true",
        ValueJson = MatriculaForzada.SerializarDetalle(Gestor, DateTimeOffset.UtcNow, vin),
        Source = source,
    };

    private void ConAprobadaEnFlit(ProcedureInstance instance) =>
        _repo.FindTramitesByVinAsync(instance.TenantId, Arg.Any<string>(), instance.Id, Arg.Any<CancellationToken>())
            .Returns(new List<VinTramiteExistente>
            {
                new(Guid.NewGuid(), TramiteEstado.Aprobado, Paso: 5, Placa: "XYZ789", Vin: Vin,
                    Secretaria: "Secretaría de Movilidad de Bogotá",
                    FechaRegistro: new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero)),
            });

    // ── Preflight de la instancia ─────────────────────────────────────────────

    [Fact]
    public async Task Preflight_RuntActivo_SinPedidoNiMarca_SigueBloqueando_YExponeOrganismoYFecha()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();

        var (result, error, _, block) = await Preflight("ok").HandleAsync(instance.Id, instance.TenantId, ct);

        error.Should().Be(VehicleStatePolicy.ErrorCode);
        result.Should().BeNull();
        block!.VehicleStatus.Should().Be(VehicleStatePolicy.VehicleStatusActivoRunt);
        block.Forzable.Should().BeTrue();
        block.TransitOfficeName.Should().Be("SECRETARIA DE TRANSITO DE ENVIGADO");
        block.RegistrationDate.Should().Be("2021-03-04");
        await _repo.DidNotReceive().AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Preflight_RuntActivo_ConPedidoDeForzar_Sigue_MarcaElTramite_YDejaBitacora()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();

        var (result, error, _, block) = await Preflight("ok").HandleAsync(
            instance.Id, instance.TenantId, precomputedVehicle: null,
            new PreflightRunOptions(ForzarMatricula: true, ForzadoPorUserId: Gestor), ct);

        error.Should().BeNull();
        block.Should().BeNull();
        // Amarillo, no rojo: el hallazgo queda visible pero no corta.
        result!.Overall.Should().Be("yellow");
        result.Checks.Should().Contain(c => c.Key == "matricula_forzada" && c.Status == "warn");
        result.Checks.Should().Contain(c => c.Key == "estado_vehiculo" && c.Status == "warn");

        var marca = instance.FieldValues.Single(f => f.FieldKey == MatriculaForzada.FieldKey);
        marca.ValueText.Should().Be("true");
        marca.Source.Should().Be(MatriculaForzada.Source);
        MatriculaForzada.EstaVigente(marca.ValueText, marca.ValueJson, marca.Source, Vin).Should().BeTrue();
        marca.ValueJson.Should().Contain(Gestor.ToString());

        await _repo.Received(1).AddEventAsync(
            Arg.Is<ProcedureInstanceEvent>(e =>
                e.Tipo == "dato_modificado"
                && e.CreatedBy == Gestor
                && e.ProcedureInstanceId == instance.Id
                && e.Payload.Contains("\"campo\":\"matricula_forzada\"")),
            Arg.Any<CancellationToken>());
        await _repo.Received(1).AddPreflightSnapshotAsync(Arg.Any<ProcedureInstancePreflightSnapshot>(), ct);
    }

    [Fact]
    public async Task Preflight_RuntActivo_ConMarcaVigente_PasaSinDuplicarLaBitacora()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();
        instance.FieldValues.Add(MarcaDe(Vin));

        var (result, error, _, _) = await Preflight("ok").HandleAsync(instance.Id, instance.TenantId, ct);

        error.Should().BeNull();
        result!.Overall.Should().Be("yellow");
        await _repo.DidNotReceive().AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Preflight_MarcaDeOtroVin_NoVale_YSigueBloqueando()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();
        instance.FieldValues.Add(MarcaDe("OTROVIN0000000000"));

        var (_, error, _, block) = await Preflight("ok").HandleAsync(instance.Id, instance.TenantId, ct);

        error.Should().Be(VehicleStatePolicy.ErrorCode);
        block!.VehicleStatus.Should().Be(VehicleStatePolicy.VehicleStatusActivoRunt);
    }

    [Fact]
    public async Task Preflight_MarcaEscritaPorElUsuario_NoVale_YSigueBloqueando()
    {
        // Defensa en profundidad: aunque alguien lograra escribir la clave, solo vale la fila de sistema.
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();
        instance.FieldValues.Add(MarcaDe(Vin, source: "user"));

        var (_, error, _, _) = await Preflight("ok").HandleAsync(instance.Id, instance.TenantId, ct);

        error.Should().Be(VehicleStatePolicy.ErrorCode);
    }

    [Fact]
    public async Task Preflight_RuntDesconocido_NoSePuedeForzar_AunConPedidoYMarca()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();
        instance.FieldValues.Add(MarcaDe(Vin));

        var (result, error, _, block) = await Preflight("unknown").HandleAsync(
            instance.Id, instance.TenantId, precomputedVehicle: null,
            new PreflightRunOptions(ForzarMatricula: true, ForzadoPorUserId: Gestor), ct);

        error.Should().Be(VehicleStatePolicy.ErrorCode);
        result.Should().BeNull();
        block!.VehicleStatus.Should().Be(VehicleStatePolicy.VehicleStatusDesconocido);
        block.Forzable.Should().BeFalse();
        await _repo.DidNotReceive().AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Preflight_AprobadaEnFlit_ConPedidoDeForzar_Sigue_YExponeOrganismoYFechaDeFlit()
    {
        var ct = TestContext.Current.CancellationToken;

        // Sin pedido: bloquea y expone la secretaría/fecha de la matrícula aprobada en FLIT.
        var bloqueada = Matricula();
        ConAprobadaEnFlit(bloqueada);
        var (_, errorSinPedido, _, block) = await Preflight("fail").HandleAsync(bloqueada.Id, bloqueada.TenantId, ct);
        errorSinPedido.Should().Be(VehicleStatePolicy.ErrorCode);
        block!.VehicleStatus.Should().Be(VehicleStatePolicy.VehicleStatusAprobadoFlit);
        block.Forzable.Should().BeTrue();
        block.TransitOfficeName.Should().Be("Secretaría de Movilidad de Bogotá");
        block.RegistrationDate.Should().Be("2026-01-15");

        // Con pedido: sigue y deja marca.
        var forzada = Matricula();
        ConAprobadaEnFlit(forzada);
        var (result, error, _, _) = await Preflight("fail").HandleAsync(
            forzada.Id, forzada.TenantId, precomputedVehicle: null,
            new PreflightRunOptions(ForzarMatricula: true, ForzadoPorUserId: Gestor), ct);

        error.Should().BeNull();
        result!.Checks.Should().Contain(c => c.Key == "matricula_forzada");
        forzada.FieldValues.Should().Contain(f => f.FieldKey == MatriculaForzada.FieldKey);
    }

    [Fact]
    public async Task Preflight_ModoWarn_NoBloquea_NiMarcaNada_AunPidiendoForzar()
    {
        // HU #10970 — no se rompen los modos por ambiente: en warn no hay bloqueo que forzar.
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();
        var registry = new StaticRegistry(new Dictionary<string, IConsultationProvider>
        {
            ["verifik"] = new StubProvider("verifik", Vehiculo("ok")),
        });
        var handler = new RunPreflightHandler(
            _repo, registry,
            new ConsultationProviderChainResolver(registry, new ConsultationChainOptions()),
            new NullOverrideProvider(),
            NullConsultationRestrictionPolicy.Instance,
            NullTransitOfficeResolver.Instance,
            NullConsultationBlockingPolicy.Instance,
            new TramiteValidationPolicy(
                TramiteValidationMode.Block, TramiteValidationMode.Warn, TramiteValidationMode.Block));

        var (result, error, _, _) = await handler.HandleAsync(
            instance.Id, instance.TenantId, precomputedVehicle: null,
            new PreflightRunOptions(ForzarMatricula: true, ForzadoPorUserId: Gestor), ct);

        error.Should().BeNull();
        result!.Checks.Should().NotContain(c => c.Key == "matricula_forzada");
        instance.FieldValues.Should().NotContain(f => f.FieldKey == MatriculaForzada.FieldKey);
    }

    // ── Preview del paso 1 (sin instancia) ────────────────────────────────────

    private static PreflightPreviewRequest Pedido(Guid tenant, bool forzar) =>
        new(tenant, "matricula_inicial", Vin, null, null, null, Secretaria, ForzarMatricula: forzar);

    [Fact]
    public async Task Preview_RuntActivo_SinForzar_Bloquea_ConForzar_Sigue()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        _repo.FindTramitesByVinAsync(tenant, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);

        var (sin, errorSin, _, block) = await Preview("ok").HandleAsync(Pedido(tenant, forzar: false), ct);
        errorSin.Should().Be(VehicleStatePolicy.ErrorCode);
        sin.Should().BeNull();
        block!.Forzable.Should().BeTrue();
        block.TransitOfficeName.Should().Be("SECRETARIA DE TRANSITO DE ENVIGADO");

        var (con, errorCon, _, _) = await Preview("ok").HandleAsync(Pedido(tenant, forzar: true), ct);
        errorCon.Should().BeNull();
        con!.Checks.Should().Contain(c => c.Key == "matricula_forzada" && c.Status == "warn");
    }

    [Fact]
    public async Task Preview_RuntDesconocido_NoSePuedeForzar()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        _repo.FindTramitesByVinAsync(tenant, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);

        var (result, error, _, block) = await Preview("unknown").HandleAsync(Pedido(tenant, forzar: true), ct);

        error.Should().Be(VehicleStatePolicy.ErrorCode);
        result.Should().BeNull();
        block!.VehicleStatus.Should().Be(VehicleStatePolicy.VehicleStatusDesconocido);
        block.Forzable.Should().BeFalse();
    }

    [Fact]
    public async Task Preview_AprobadaEnFlit_ConForzar_Sigue()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        _repo.FindTramitesByVinAsync(tenant, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new List<VinTramiteExistente>
            {
                new(Guid.NewGuid(), TramiteEstado.Aprobado, 5, "XYZ789", Vin, "Bogotá", DateTimeOffset.UtcNow),
            });

        var (sin, errorSin, _, _) = await Preview("fail").HandleAsync(Pedido(tenant, forzar: false), ct);
        errorSin.Should().Be(VehicleStatePolicy.ErrorCode);
        sin.Should().BeNull();

        var (con, errorCon, _, _) = await Preview("fail").HandleAsync(Pedido(tenant, forzar: true), ct);
        errorCon.Should().BeNull();
        con.Should().NotBeNull();
    }

    // ── Handler que marca el trámite ──────────────────────────────────────────

    private ForzarMatriculaHandler Forzar(string estadoStatus) => new(_repo, Preflight(estadoStatus));

    [Fact]
    public async Task Forzar_RuntActivo_MarcaElTramite_YDevuelveElPreflightSinBloqueo()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();

        var (result, error, _, _) = await Forzar("ok").HandleAsync(instance.Id, instance.TenantId, Gestor, ct);

        error.Should().BeNull();
        result!.Forzada.Should().BeTrue();
        result.Preflight!.Overall.Should().Be("yellow");
        instance.FieldValues.Should().Contain(f => f.FieldKey == MatriculaForzada.FieldKey);
    }

    [Fact]
    public async Task Forzar_SinBloqueo_NoAplica_YNoMarcaNada()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();

        // estado REGISTRADO (fail) = 0 km sin matricular: no hay «ya matriculado» que forzar.
        var (result, error, _, _) = await Forzar("fail").HandleAsync(instance.Id, instance.TenantId, Gestor, ct);

        error.Should().Be(MatriculaForzada.NoAplicaErrorCode);
        result.Should().BeNull();
        instance.FieldValues.Should().NotContain(f => f.FieldKey == MatriculaForzada.FieldKey);
        await _repo.DidNotReceive().AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Forzar_RuntDesconocido_NoAplica()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();

        var (_, error, _, block) = await Forzar("unknown").HandleAsync(instance.Id, instance.TenantId, Gestor, ct);

        error.Should().Be(MatriculaForzada.NoAplicaErrorCode);
        block!.VehicleStatus.Should().Be(VehicleStatePolicy.VehicleStatusDesconocido);
        instance.FieldValues.Should().NotContain(f => f.FieldKey == MatriculaForzada.FieldKey);
    }

    [Fact]
    public async Task Forzar_Traspaso_NoAplica()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula("traspaso");

        var (_, error, _, _) = await Forzar("ok").HandleAsync(instance.Id, instance.TenantId, Gestor, ct);

        error.Should().Be(MatriculaForzada.NoAplicaErrorCode);
    }

    [Fact]
    public async Task Forzar_InstanciaInexistente_NotFound()
    {
        var (_, error, _, _) = await Forzar("ok").HandleAsync(
            Guid.NewGuid(), Guid.NewGuid(), Gestor, TestContext.Current.CancellationToken);

        error.Should().Be("not_found");
    }

    [Fact]
    public async Task Forzar_YaForzado_EsIdempotente_SinDuplicarBitacora()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = Matricula();
        instance.FieldValues.Add(MarcaDe(Vin));

        var (result, error, _, _) = await Forzar("ok").HandleAsync(instance.Id, instance.TenantId, Gestor, ct);

        error.Should().BeNull();
        result!.Forzada.Should().BeTrue();
        await _repo.DidNotReceive().AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    // ── Dominio ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(VehicleStatePolicy.VehicleStatusActivoRunt, true)]
    [InlineData(VehicleStatePolicy.VehicleStatusAprobadoFlit, true)]
    [InlineData(VehicleStatePolicy.VehicleStatusDesconocido, false)]
    [InlineData(VehicleStatePolicy.VehicleStatusOrganismoRuntNoHabilitado, false)]
    [InlineData(null, false)]
    public void EsForzable_SoloYaMatriculado(string? status, bool esperado) =>
        MatriculaForzada.EsForzable(status).Should().Be(esperado);

    [Fact]
    public void EstaVigente_ExigeValorSistemaYVinIgual()
    {
        var json = MatriculaForzada.SerializarDetalle(Gestor, DateTimeOffset.UtcNow, Vin);

        MatriculaForzada.EstaVigente("true", json, "system", Vin).Should().BeTrue();
        MatriculaForzada.EstaVigente("true", json, "system", Vin.ToLowerInvariant()).Should().BeTrue();
        MatriculaForzada.EstaVigente("false", json, "system", Vin).Should().BeFalse();
        MatriculaForzada.EstaVigente("true", json, "user", Vin).Should().BeFalse();
        MatriculaForzada.EstaVigente("true", json, "system", "OTRO").Should().BeFalse();
        MatriculaForzada.EstaVigente("true", null, "system", Vin).Should().BeFalse();
        MatriculaForzada.EstaVigente("true", "no-es-json", "system", Vin).Should().BeFalse();
    }
}

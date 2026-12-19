using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Regresión «Forzar matrícula»: preview bloqueado (422 + token) → preview forzado con ese token (token nuevo) →
/// from-consulta con el token nuevo y <c>ForzarMatricula</c>. El snapshot del preview forzado debe guardarse CRUDO
/// (sin el relajado fail→warn) para que el preflight de la creación vea el ACTIVO, escriba la marca
/// <c>matricula_forzada</c> y deje la bitácora. Una sola llamada al proveedor en todo el recorrido.
/// </summary>
public sealed class MatriculaForzadaCreateFromConsultaTests
{
    private const string Vin = "1HGCM82633A004352";
    private static readonly Guid Secretaria = Guid.Parse("11111111-1111-1111-1111-111111111199");
    private static readonly Guid Gestor = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IProcedureTypeRepository _typeRepo = Substitute.For<IProcedureTypeRepository>();
    private readonly InMemoryPreflightPreviewStore _store = new();
    private int _llamadas;

    private sealed class CountingProvider(ConsultationResult result, Action onCall) : IConsultationProvider
    {
        public string Key => "verifik";

        public Task<ConsultationResult> ConsultAsync(ConsultationContext ctx, CancellationToken ct)
        {
            onCall();
            return Task.FromResult(result with { Provider = "verifik" });
        }
    }

    private sealed class StaticRegistry(IConsultationProvider provider) : IConsultationProviderRegistry
    {
        public IConsultationProvider? Resolve(string providerKey) => providerKey == provider.Key ? provider : null;
    }

    private sealed class NullOverrideProvider : IConsultationTenantOverrideProvider
    {
        public Task<ConsultationTenantOverride?> GetAsync(Guid tenantId, CancellationToken ct) =>
            Task.FromResult<ConsultationTenantOverride?>(null);
    }

    private sealed class OficinaUnica : ITransitOfficeResolver
    {
        private static readonly ResolvedTransitOffice Oficina =
            new(Secretaria, "05001000", "Secretaría de Medellín", "05001");

        public Task<ResolvedTransitOffice?> ResolveEnabledByNameAsync(
            Guid tenantId, string transitOfficeName, CancellationToken ct = default) =>
            Task.FromResult<ResolvedTransitOffice?>(Oficina);

        public Task<ResolvedTransitOffice?> ResolveEnabledByIdAsync(
            Guid tenantId, Guid transitOfficeId, CancellationToken ct = default) =>
            Task.FromResult<ResolvedTransitOffice?>(transitOfficeId == Secretaria ? Oficina : null);
    }

    private (StaticRegistry Registry, ConsultationProviderChainResolver Chain) Cadena(bool conPlaca)
    {
        List<HydratedField> campos =
        [
            new("transit_office_name", "SECRETARIA DE TRANSITO DE ENVIGADO", null),
            new("vehicle_registration_date", "2021-03-04", null),
        ];
        if (conPlaca)
            campos.Add(new HydratedField("plate", "ABC123", null));

        var result = new ConsultationResult("stub", "green",
            [new ConsultationCheck("estado_vehiculo", "Estado del vehículo", "ok", "stub", "Estado: ACTIVO")],
            campos);
        var registry = new StaticRegistry(new CountingProvider(result, () => _llamadas++));
        return (registry, new ConsultationProviderChainResolver(registry, new ConsultationChainOptions()));
    }

    private RunPreflightPreviewHandler Preview(bool conPlaca)
    {
        var (registry, chain) = Cadena(conPlaca);
        return new RunPreflightPreviewHandler(
            _repo, registry, chain, new NullOverrideProvider(),
            NullConsultationRestrictionPolicy.Instance, _store, new OficinaUnica(),
            NullConsultationBlockingPolicy.Instance);
    }

    private CreateProcedureInstanceFromConsultaHandler FromConsulta(bool conPlaca)
    {
        var (registry, chain) = Cadena(conPlaca);
        var resolver = new OficinaUnica();
        var preflight = new RunPreflightHandler(
            _repo, registry, chain, new NullOverrideProvider(),
            NullConsultationRestrictionPolicy.Instance, resolver,
            NullConsultationBlockingPolicy.Instance, previewStore: _store);
        return new CreateProcedureInstanceFromConsultaHandler(
            _repo, new CreateProcedureInstanceHandler(_repo, _typeRepo), new PatchFieldValuesHandler(_repo),
            preflight, _store, resolver, typeRepo: _typeRepo);
    }

    private ProcedureInstance? _creada;

    private void ArmarRepositorio(Guid tenant)
    {
        var tipo = new ProcedureType
        {
            Id = Guid.NewGuid(),
            Code = "MATRICULA_NUEVA",
            Name = "Matrícula inicial",
            Family = "MATRICULAS",
            GateProfile = """{"entryMode":"VIN"}""",
            PublicationStatus = PublicationStatus.Published,
            WizardEnabled = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _typeRepo.GetByCodePublishedAsync("MATRICULA_NUEVA", Arg.Any<CancellationToken>()).Returns(tipo);
        _repo.FindTramitesByVinAsync(tenant, Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);
        _repo.AddIfVehicleFreeAsync(Arg.Any<ProcedureInstance>(), Arg.Any<VehiculoLlave>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _creada = call.Arg<ProcedureInstance>();
                _creada.ReferenceNumber = "TRM-2026-000001";
                return Task.FromResult((AddProcedureInstanceOutcome.Created, (Guid?)null));
            });
        _repo.GetByIdWithDetailsAsync(Arg.Any<Guid>(), tenant, Arg.Any<CancellationToken>()).Returns(_ => _creada);
        _repo.GetByIdWithWizardGraphAsync(Arg.Any<Guid>(), tenant, Arg.Any<CancellationToken>()).Returns(_ => _creada);
    }

    [Theory]
    [InlineData(true)]   // Ruta Corta: el RUNT reporta placa
    [InlineData(false)]  // Ruta Larga: sin placa
    public async Task PreviewBloqueado_PreviewForzado_FromConsulta_DejaMarcaYBitacora_ConUnaSolaConsulta(bool conPlaca)
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        ArmarRepositorio(tenant);

        PreflightPreviewRequest Pedido(bool forzar, string? token) =>
            new(tenant, "matricula_inicial", Vin, null, null, null, Secretaria, ForzarMatricula: forzar, PreviewToken: token, PuedeForzar: true);

        // 1) Preview bloqueado: 422 forzable con token.
        var (_, error1, _, block) = await Preview(conPlaca).HandleAsync(Pedido(false, null), ct);
        error1.Should().Be(VehicleStatePolicy.ErrorCode);
        block!.PreviewToken.Should().NotBeNullOrWhiteSpace();

        // 2) Preview forzado reutilizando el token: 200 con token nuevo.
        var (preview, error2, _, _) = await Preview(conPlaca).HandleAsync(Pedido(true, block.PreviewToken), ct);
        error2.Should().BeNull();
        preview!.Checks.Should().Contain(c => c.Key == "matricula_forzada");

        // 3) from-consulta con el token nuevo y ForzarMatricula.
        var (result, error3, _, vehicleState) = await FromConsulta(conPlaca).HandleAsync(
            new CreateFromConsultaRequest(
                tenant, Gestor, "matricula_inicial", Vin, null, null, null, preview.PreviewToken,
                TransitOfficeId: Secretaria, ProcedureTypeCode: "MATRICULA_NUEVA", ForzarMatricula: true),
            ct);

        error3.Should().BeNull();
        vehicleState.Should().BeNull();
        result.Should().NotBeNull();

        var marca = _creada!.FieldValues.Single(f => f.FieldKey == MatriculaForzada.FieldKey);
        marca.ValueText.Should().Be("true");
        marca.Source.Should().Be(MatriculaForzada.Source);
        MatriculaForzada.EstaVigente(marca.ValueText, marca.ValueJson, marca.Source, Vin).Should().BeTrue();
        marca.ValueJson.Should().Contain(Gestor.ToString()).And.Contain("\"por\"").And.Contain("\"en\"").And.Contain("\"vin\"");

        await _repo.Received(1).AddEventAsync(
            Arg.Is<ProcedureInstanceEvent>(e =>
                e.Tipo == "dato_modificado"
                && e.CreatedBy == Gestor
                && e.Payload.Contains("\"campo\":\"matricula_forzada\"")),
            Arg.Any<CancellationToken>());

        _llamadas.Should().Be(1, "toda la cadena reusa la consulta del primer preview");
    }
}

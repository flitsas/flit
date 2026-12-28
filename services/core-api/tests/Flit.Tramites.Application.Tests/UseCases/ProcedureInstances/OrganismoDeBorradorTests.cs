using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>Bug #15233 — en borrador la columna del organismo sigue al field_value <c>transit_office_id</c>.</summary>
public sealed class OrganismoDeBorradorTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid Anterior = Guid.NewGuid();
    private static readonly Guid Nuevo = Guid.NewGuid();

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly ITransitOfficeGrantGate _grant = Substitute.For<ITransitOfficeGrantGate>();
    private readonly IOtOperabilityGate _operable = Substitute.For<IOtOperabilityGate>();
    private readonly ITransitOfficeResolver _resolver = Substitute.For<ITransitOfficeResolver>();

    public OrganismoDeBorradorTests()
    {
        _grant.IsEnabledForTenantAsync(TenantId, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _operable.IsOperableAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _resolver.FindInCatalogByIdAsync(Nuevo, Arg.Any<CancellationToken>())
            .Returns(new ResolvedTransitOffice(Nuevo, "05001000", "OT NUEVO", "05001", "Medellín"));
    }

    private PatchFieldValuesHandler Sut() => new(_repo, null, _grant, _operable, _resolver);

    private ProcedureInstance Arrange(string status = TramiteEstado.Borrador, bool subsanacion = false)
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.Matricula,
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000001",
            Status = status,
            SubsanacionActiva = subsanacion,
            TransitOfficeId = Anterior,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        foreach (var (key, value) in new[]
        {
            ("transit_office_id", Anterior.ToString()), ("transit_office_code", "11001000"),
            ("transit_office_name", "OT ANTERIOR"), ("transit_office_city", "11001"),
            ("transit_office_city_name", "Bogotá"),
        })
        {
            instance.FieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(), TenantId = TenantId, ProcedureInstanceId = instance.Id,
                FieldKey = key, ValueText = value, Source = "user",
            });
        }

        _repo.GetByIdWithDetailsAsync(instance.Id, TenantId, Arg.Any<CancellationToken>()).Returns(instance);
        return instance;
    }

    private Task<(ProcedureInstanceDetailDto? Result, string? Error)> PatchAsync(
        ProcedureInstance instance, params (string Key, string? Value)[] items) =>
        Sut().HandleAsync(instance.Id, TenantId,
            new PatchFieldValuesRequest([.. items.Select(i => new FieldValueInput(null, i.Key, i.Value, null))]),
            TestContext.Current.CancellationToken);

    private static string? Valor(ProcedureInstance i, string key) =>
        i.FieldValues.Single(f => f.FieldKey == key).ValueText;

    private Task SinEscribirColumna() => _repo.DidNotReceive()
        .GuardarOrganismoDeBorradorAsync(Arg.Any<ProcedureInstance>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task CambioEnBorrador_EscribeLaColumnaYDerivaLosDatosDelCatalogo()
    {
        var instance = Arrange();

        // El asistente solo manda id y nombre (y aquí el nombre además viene mal).
        var (_, error) = await PatchAsync(instance,
            ("transit_office_id", Nuevo.ToString()), ("transit_office_name", "LO QUE SEA"));

        error.Should().BeNull();
        await _repo.Received(1).GuardarOrganismoDeBorradorAsync(instance, Nuevo, Arg.Any<CancellationToken>());
        Valor(instance, "transit_office_name").Should().Be("OT NUEVO");
        Valor(instance, "transit_office_code").Should().Be("05001000");
        Valor(instance, "transit_office_city").Should().Be("05001");
        Valor(instance, "transit_office_city_name").Should().Be("Medellín");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task OrganismoQueNoPasariaLaRadicacion_DejaLaColumnaVacia(bool conGrant, bool operativo)
    {
        var instance = Arrange();
        _grant.IsEnabledForTenantAsync(TenantId, Nuevo, Arg.Any<CancellationToken>()).Returns(conGrant);
        _operable.IsOperableAsync(Nuevo, Arg.Any<CancellationToken>()).Returns(operativo);

        await PatchAsync(instance, ("transit_office_id", Nuevo.ToString()));

        await _repo.Received(1).GuardarOrganismoDeBorradorAsync(instance, null, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task QuitarElOrganismo_VaciaLaColumna(string? valor)
    {
        var instance = Arrange();

        await PatchAsync(instance, ("transit_office_id", valor));

        await _repo.Received(1).GuardarOrganismoDeBorradorAsync(instance, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClavesActualYDestino_NoMuevenLaColumna()
    {
        var instance = Arrange();

        var (_, error) = await PatchAsync(instance,
            ("transit_office_actual_id", Nuevo.ToString()), ("transit_office_destino_id", Nuevo.ToString()));

        error.Should().BeNull();
        await SinEscribirColumna();
        Valor(instance, "transit_office_name").Should().Be("OT ANTERIOR");
    }

    [Fact]
    public async Task Subsanacion_DerivaLosDatosPeroNoMueveLaColumna()
    {
        var instance = Arrange(TramiteEstado.Rechazado, subsanacion: true);

        var (_, error) = await PatchAsync(instance, ("transit_office_id", Nuevo.ToString()));

        error.Should().BeNull();
        await SinEscribirColumna();
        Valor(instance, "transit_office_name").Should().Be("OT NUEVO");
        Valor(instance, "transit_office_code").Should().Be("05001000");
        Valor(instance, "transit_office_city").Should().Be("05001");
    }

    [Fact]
    public async Task MismoOrganismo_NoEscribeNiConsultaGates()
    {
        var instance = Arrange();

        await PatchAsync(instance, ("transit_office_id", Anterior.ToString()));

        await SinEscribirColumna();
        await _operable.DidNotReceive().IsOperableAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}

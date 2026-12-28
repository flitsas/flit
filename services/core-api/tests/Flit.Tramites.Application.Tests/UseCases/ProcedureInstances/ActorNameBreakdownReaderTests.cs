using System.Text.Json;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Services;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>Bug #15211 — de dónde sale el desglose del nombre para el FUR. Nombres ficticios.</summary>
public sealed class ActorNameBreakdownReaderTests
{
    private const string FullName = "ANA MARIA GOMEZ RESTREPO DE LA CRUZ";

    private readonly IExternalQueryCacheRepository _cache = Substitute.For<IExternalQueryCacheRepository>();
    private readonly ICatalogRepository _catalog = Substitute.For<ICatalogRepository>();
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly ProcedureInstance _instance = new() { Id = Guid.NewGuid(), TenantId = Guid.NewGuid() };
    private readonly Guid _sourceId = Guid.NewGuid();

    public ActorNameBreakdownReaderTests()
    {
        _catalog.GetExternalDataSourceByCodeAsync("RUNT", Arg.Any<CancellationToken>())
            .Returns(new ExternalDataSource { Id = _sourceId, Code = "RUNT" });
        _repo.ListRuntManualConfirmationPayloadsAsync(_instance.Id, _instance.TenantId, Arg.Any<CancellationToken>())
            .Returns([]);
    }

    private ActorNameBreakdownReader Reader => new(_cache, _catalog, _repo);

    private ProcedureInstanceActor Actor(string role, string document, string? personType = null)
    {
        var actor = new ProcedureInstanceActor
        {
            ActorType = role,
            DocumentType = "CC",
            DocumentNumber = document,
            FullName = FullName,
            PersonType = personType,
        };
        _instance.Actors.Add(actor);
        return actor;
    }

    private void Cached(string document, string first, string second, string firstLast, string secondLast)
    {
        var payload = JsonSerializer.Serialize(
            new[]
            {
                new HydratedField("person_first_name", first, null),
                new HydratedField("person_second_name", second, null),
                new HydratedField("person_first_last_name", firstLast, null),
                new HydratedField("person_second_last_name", secondLast, null),
            },
            JsonSerializerOptions.Web);
        _cache.FindPersonAsync(_instance.TenantId, _sourceId, "CC", document, Arg.Any<CancellationToken>())
            .Returns(new ExternalQueryCacheEntry { Payload = payload, ExpiresAt = DateTimeOffset.UtcNow.AddDays(-30) });
    }

    [Fact]
    public async Task Cache_VencidaYConApellidosRecortados_SirveParaCadaParte()
    {
        var comprador = Actor("comprador", "100");
        var vendedor = Actor("vendedor", "200");
        Cached("100", "ANA", "MARIA", "GOMEZ", "RESTREPO");
        Cached("200", "ANA", "MARIA", "GOMEZ", "RESTREPO DE LA CRUZ");

        var result = await Reader.ReadAsync(_instance, TestContext.Current.CancellationToken);

        result[comprador].FirstLastName.Should().Be("GOMEZ RESTREPO");
        result[comprador].SecondLastName.Should().Be("DE LA CRUZ");
        result[vendedor].FirstLastName.Should().Be("GOMEZ");
        result[vendedor].SecondLastName.Should().Be("RESTREPO DE LA CRUZ");
    }

    [Fact]
    public async Task Cache_DeOtroNombre_NoSeUsa()
    {
        Actor("comprador", "100");
        Cached("100", "PEDRO", "", "URIBE", "ARANGO");

        var result = await Reader.ReadAsync(_instance, TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task SinCache_UsaLaConfirmacionManual()
    {
        var comprador = Actor("comprador", "100");
        _repo.ListRuntManualConfirmationPayloadsAsync(_instance.Id, _instance.TenantId, Arg.Any<CancellationToken>())
            .Returns([RuntPersonaConsultada.PayloadConfirmacion("CC", "100", "ANA MARIA", "GOMEZ RESTREPO DE LA CRUZ")]);

        var result = await Reader.ReadAsync(_instance, TestContext.Current.CancellationToken);

        result[comprador].GivenNames.Should().Be("ANA MARIA");
        result[comprador].FirstLastName.Should().Be("GOMEZ RESTREPO");
        result[comprador].SecondLastName.Should().Be("DE LA CRUZ");
    }

    [Fact]
    public async Task PersonaJuridica_NoSeConsulta()
    {
        Actor("comprador", "900", "juridical");

        var result = await Reader.ReadAsync(_instance, TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
        await _cache.DidNotReceiveWithAnyArgs()
            .FindPersonAsync(default, default, default!, default!, TestContext.Current.CancellationToken);
    }
}

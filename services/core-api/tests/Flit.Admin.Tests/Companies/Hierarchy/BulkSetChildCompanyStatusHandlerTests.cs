using Flit.Admin.Application.Companies.Children.BulkSetChildCompanyStatus;
using Flit.Admin.Domain.Companies;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Companies.Hierarchy;

/// <summary>HU #14953 — desactivar varias hijas en lote.</summary>
public sealed class BulkSetChildCompanyStatusHandlerTests
{
    private static readonly Guid Head = Guid.NewGuid();

    private static (BulkSetChildCompanyStatusHandler Handler, ICompanyWriteRepository Repo, ICompanyHierarchyRepository Hier) Build()
    {
        var hier = Substitute.For<ICompanyHierarchyRepository>();
        var repo = Substitute.For<ICompanyWriteRepository>();
        return (new BulkSetChildCompanyStatusHandler(hier, repo), repo, hier);
    }

    private static void IsChild(ICompanyHierarchyRepository hier, Guid id, Guid? parent) =>
        hier.GetHierarchyInfoAsync(id, Arg.Any<CancellationToken>())
            .Returns(new CompanyHierarchyInfo(id, "CONCESIONARIO", false, parent));

    [Fact]
    public async Task AC1_Lote_DesactivaTodasEnUnaSolaLlamadaAtomica()
    {
        var (handler, repo, hier) = Build();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        IsChild(hier, a, Head);
        IsChild(hier, b, Head);
        var items = new List<CompanyListItem> { new() { Id = a }, new() { Id = b } };
        repo.SetActiveManyAsync(Arg.Any<IReadOnlyList<Guid>>(), false, null, Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<CompanyListItem>)items);

        var result = await handler.HandleAsync(new BulkSetChildCompanyStatusCommand
        {
            HeadTenantId = Head, ChildTenantIds = [a, b, a], EstadoActivo = false,
        });

        result.Outcome.Should().Be(BulkSetChildCompanyStatusOutcome.Updated);
        result.Companies.Should().HaveCount(2);
        await repo.Received(1).SetActiveManyAsync(
            Arg.Is<IReadOnlyList<Guid>>(l => l.Count == 2), false, null, Arg.Any<CancellationToken>());
        await repo.DidNotReceiveWithAnyArgs().SetActiveAsync(default, default, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC2_UnaFalla_NoSeCambiaNada_RepoDevuelveNull404()
    {
        var (handler, repo, hier) = Build();
        var a = Guid.NewGuid();
        IsChild(hier, a, Head);
        repo.SetActiveManyAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<CompanyListItem>?)null);

        var result = await handler.HandleAsync(new BulkSetChildCompanyStatusCommand
        {
            HeadTenantId = Head, ChildTenantIds = [a], EstadoActivo = false,
        });

        result.Outcome.Should().Be(BulkSetChildCompanyStatusOutcome.NotFound);
    }

    [Fact]
    public async Task AC3_HijaAjena_Rechazada_SinEscribirNada()
    {
        var (handler, repo, hier) = Build();
        var mine = Guid.NewGuid();
        var foreign = Guid.NewGuid();
        IsChild(hier, mine, Head);
        IsChild(hier, foreign, Guid.NewGuid());

        var result = await handler.HandleAsync(new BulkSetChildCompanyStatusCommand
        {
            HeadTenantId = Head, ChildTenantIds = [mine, foreign], EstadoActivo = false,
        });

        result.Outcome.Should().Be(BulkSetChildCompanyStatusOutcome.Forbidden);
        await repo.DidNotReceiveWithAnyArgs().SetActiveManyAsync(default!, default, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Tope_ListaVaciaOExcedida_422()
    {
        var (handler, repo, _) = Build();

        var empty = await handler.HandleAsync(new BulkSetChildCompanyStatusCommand
        {
            HeadTenantId = Head, ChildTenantIds = [], EstadoActivo = false,
        });
        var many = await handler.HandleAsync(new BulkSetChildCompanyStatusCommand
        {
            HeadTenantId = Head,
            ChildTenantIds = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToList(),
            EstadoActivo = false,
        });

        empty.Outcome.Should().Be(BulkSetChildCompanyStatusOutcome.Invalid);
        empty.Error.Should().Be(BulkSetChildCompanyStatusHandler.EmptyCode);
        many.Error.Should().Be(BulkSetChildCompanyStatusHandler.TooManyCode);
        await repo.DidNotReceiveWithAnyArgs().SetActiveManyAsync(default!, default, default, TestContext.Current.CancellationToken);
    }
}

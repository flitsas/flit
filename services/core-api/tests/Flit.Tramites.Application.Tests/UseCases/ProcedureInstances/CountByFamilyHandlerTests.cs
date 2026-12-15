using Flit.Queries.Domain;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Conteo por familia de las pestañas del listado (mejora sin HU, Épica #14676): agrupación, familia sin permiso Ver
/// excluida, cero para una familia vacía y filtro de familia del cuerpo ignorado.
/// <para>Uso de ejemplo: <c>new CountProcedureInstancesByFamilyHandler(repo).HandleAsync(new() { AllowedFamilies = ["OTROS"] })</c>.</para>
/// </summary>
public sealed class CountByFamilyHandlerTests
{
    private static readonly Guid Cabeza = Guid.NewGuid();
    private static readonly Guid Hijo = Guid.NewGuid();
    private static readonly TenantScope Grupo = TenantScope.Group(Cabeza, [Hijo], GroupKind.Concesion);

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private ProcedureInstanceListFilter? _filtro;

    private void ConteoDelRepo(params (string familia, int total)[] filas)
    {
        var dic = filas.ToDictionary(f => f.familia, f => f.total);
        _repo.CountByFamilyFilteredAsync(Arg.Any<Guid?>(), Arg.Do<ProcedureInstanceListFilter>(f => _filtro = f), Arg.Any<CancellationToken>())
            .Returns(dic);
        _repo.CountByFamilyFilteredAsync(Arg.Any<TenantScope>(), Arg.Do<ProcedureInstanceListFilter>(f => _filtro = f), Arg.Any<CancellationToken>())
            .Returns(dic);
        _repo.ListTenantIdsWithMatchesAsync(Arg.Any<TenantScope>(), Arg.Any<ProcedureInstanceListFilter>(), Arg.Any<CancellationToken>())
            .Returns(new List<Guid> { Hijo });
    }

    [Fact]
    public async Task Agrupa_por_familia_y_el_total_es_la_suma_de_las_visibles()
    {
        ConteoDelRepo(("MATRICULAS", 5), ("TRASPASO", 7), ("OTROS", 2));

        var r = await new CountProcedureInstancesByFamilyHandler(_repo).HandleAsync(
            new ProcedureInstanceListRequest(), TestContext.Current.CancellationToken);

        r.PorFamilia.Should().BeEquivalentTo(new Dictionary<string, int> { ["MATRICULAS"] = 5, ["TRASPASO"] = 7, ["OTROS"] = 2 });
        r.Total.Should().Be(14);
    }

    [Fact]
    public async Task Familia_sin_permiso_Ver_no_aparece_ni_suma()
    {
        ConteoDelRepo(("MATRICULAS", 5), ("TRASPASO", 7), ("OTROS", 2));

        var r = await new CountProcedureInstancesByFamilyHandler(_repo).HandleAsync(
            new ProcedureInstanceListRequest { AllowedFamilies = ["MATRICULAS", "TRASPASO"] }, TestContext.Current.CancellationToken);

        r.PorFamilia.Keys.Should().BeEquivalentTo("MATRICULAS", "TRASPASO");
        r.Total.Should().Be(12);
        _filtro!.AllowedFamilies.Should().Equal("MATRICULAS", "TRASPASO");
    }

    [Fact]
    public async Task Familia_permitida_sin_tramites_va_con_cero()
    {
        ConteoDelRepo(("TRASPASO", 3));

        var r = await new CountProcedureInstancesByFamilyHandler(_repo).HandleAsync(
            new ProcedureInstanceListRequest { AllowedFamilies = ["otros", "TRASPASO"] }, TestContext.Current.CancellationToken);

        r.PorFamilia.Should().BeEquivalentTo(new Dictionary<string, int> { ["OTROS"] = 0, ["TRASPASO"] = 3 });
        r.Total.Should().Be(3);
    }

    [Fact]
    public async Task Sin_ninguna_familia_permitida_el_diccionario_va_vacio()
    {
        ConteoDelRepo(("MATRICULAS", 5));

        var r = await new CountProcedureInstancesByFamilyHandler(_repo).HandleAsync(
            new ProcedureInstanceListRequest { AllowedFamilies = [] }, TestContext.Current.CancellationToken);

        r.PorFamilia.Should().BeEmpty();
        r.Total.Should().Be(0);
    }

    [Fact]
    public async Task El_filtro_de_familia_del_cuerpo_se_ignora_pero_el_resto_se_respeta()
    {
        ConteoDelRepo(("MATRICULAS", 1));

        await new CountProcedureInstancesByFamilyHandler(_repo).HandleAsync(
            new ProcedureInstanceListRequest { Modalidad = "OTROS", Placa = "ABC123", Estados = ["borrador"] },
            TestContext.Current.CancellationToken);

        _filtro!.Modalidad.Should().BeNull();
        _filtro.Placa.Should().Be("ABC123");
        _filtro.Estados.Should().Equal("borrador");
    }

    [Fact]
    public async Task Red_ignora_la_familia_del_cuerpo_y_respeta_las_permitidas()
    {
        ConteoDelRepo(("MATRICULAS", 4), ("OTROS", 9));

        var (r, alcanzados, error) = await new NetworkCountProcedureInstancesByFamilyHandler(_repo).HandleAsync(
            Grupo, null, new ProcedureInstanceListRequest { Modalidad = "OTROS", AllowedFamilies = ["MATRICULAS"] },
            TestContext.Current.CancellationToken);

        error.Should().BeNull();
        r!.PorFamilia.Should().BeEquivalentTo(new Dictionary<string, int> { ["MATRICULAS"] = 4 });
        r.Total.Should().Be(4);
        alcanzados.Should().Equal(Hijo);
        _filtro!.Modalidad.Should().BeNull();
    }

    [Fact]
    public async Task Red_sin_alcance_devuelve_el_error_sin_consultar()
    {
        var (r, _, error) = await new NetworkCountProcedureInstancesByFamilyHandler(_repo).HandleAsync(
            null, null, new ProcedureInstanceListRequest(), TestContext.Current.CancellationToken);

        r.Should().BeNull();
        error.Should().NotBeNull();
        await _repo.DidNotReceive().CountByFamilyFilteredAsync(
            Arg.Any<TenantScope>(), Arg.Any<ProcedureInstanceListFilter>(), Arg.Any<CancellationToken>());
    }
}

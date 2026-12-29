using Flit.Admin.Application.Plataforma.VehicleTariff;
using Flit.Admin.Domain.Plataforma.VehicleTariff;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15290 — cadena RUNT → canónico de plataforma → mapa del organismo.
/// No usa <c>tramites.vehicle_classification_fur</c> ni <c>admin.persona_natural_tariffs</c>.
/// </summary>
public sealed class VehicleTariffClassResolverTests
{
    private static readonly Guid CarroId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1");
    private static readonly Guid MotoId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2");
    private static readonly Guid OfficeId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1");

    // ── AC1 positivo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_CadenaRuntLuegoMapaOt_TarifarioUsaCanonicoResultante()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = CatalogWithChain(
            runtClass: "AUTOMOVIL",
            runtCanonicalId: CarroId,
            runtCanonicalCode: "CARRO",
            otClass: "LIVIANO",
            otCanonicalId: CarroId,
            otCanonicalCode: "CARRO");

        var resolver = new VehicleTariffClassResolver(catalog);
        var result = await resolver.ResolveAsync(
            new VehicleTariffClassResolveRequest(
                RuntClass: "  Automóvil ",
                TransitOfficeId: OfficeId,
                OtClass: "  Liviano "),
            ct);

        result.HasUsableCanonicalClass.Should().BeTrue();
        result.VehicleTariffClassId.Should().Be(CarroId);
        result.CanonicalClassCode.Should().Be("CARRO");
        result.OrganismRubroUnavailable.Should().BeFalse();
        result.CanonicalClassCode.Should().NotBe("AUTOMOVIL");
        result.CanonicalClassCode.Should().NotBe("LIVIANO");
        result.CanonicalClassCode.Should().NotBe("CAR");

        Received.InOrder(() =>
        {
            catalog.ListRuntMapsAsync(Arg.Any<CancellationToken>());
            catalog.ListOfficeMapsAsync(OfficeId, Arg.Any<CancellationToken>());
        });
    }

    // ── AC2 negativo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_RuntSinMapeo_NoHayClaseUsable_NoInventaClase()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = CatalogWithChain(
            runtClass: "AUTOMOVIL",
            runtCanonicalId: CarroId,
            runtCanonicalCode: "CARRO",
            otClass: "LIVIANO",
            otCanonicalId: CarroId,
            otCanonicalCode: "CARRO");

        var resolver = new VehicleTariffClassResolver(catalog);
        var result = await resolver.ResolveAsync(
            new VehicleTariffClassResolveRequest(
                RuntClass: "CLASE DESCONOCIDA",
                TransitOfficeId: OfficeId,
                OtClass: "LIVIANO"),
            ct);

        AssertUnavailableWithoutInventedClass(result, forbiddenCodes: ["CLASE DESCONOCIDA", "CARRO", "LIVIANO", "CAR"]);
        result.VehicleTariffClassId.Should().BeNull();
    }

    [Fact]
    public async Task AC2_OtNombraDistintoSinMapeo_NoHayClaseUsable_NoInventaClase()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = CatalogWithChain(
            runtClass: "AUTOMOVIL",
            runtCanonicalId: CarroId,
            runtCanonicalCode: "CARRO",
            otClass: "OTRA ETIQUETA",
            otCanonicalId: MotoId,
            otCanonicalCode: "MOTO");

        var resolver = new VehicleTariffClassResolver(catalog);
        var result = await resolver.ResolveAsync(
            new VehicleTariffClassResolveRequest(
                RuntClass: "AUTOMOVIL",
                TransitOfficeId: OfficeId,
                OtClass: "LIVIANO"),
            ct);

        AssertUnavailableWithoutInventedClass(result, forbiddenCodes: ["AUTOMOVIL", "LIVIANO", "CARRO", "MOTO", "CAR"]);
        result.VehicleTariffClassId.Should().BeNull();
    }

    // ── D-7: el mapa del organismo solo traduce etiquetas ───────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task D7_SinDenominacionDelOt_DevuelveLaCanonicaRunt_AunqueElOtSoloMapeeOtraClase(string? otClass)
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = CatalogWithChain(
            runtClass: "AUTOMOVIL",
            runtCanonicalId: CarroId,
            runtCanonicalCode: "CARRO",
            otClass: "MOTOCICLETA LIVIANA",
            otCanonicalId: MotoId,
            otCanonicalCode: "MOTO");

        var result = await new VehicleTariffClassResolver(catalog).ResolveAsync(
            new VehicleTariffClassResolveRequest(RuntClass: "AUTOMOVIL", TransitOfficeId: OfficeId, OtClass: otClass),
            ct);

        result.HasUsableCanonicalClass.Should().BeTrue("D-7: la existencia de tarifa la decide el lookup, no el mapa");
        result.VehicleTariffClassId.Should().Be(CarroId);
        result.CanonicalClassCode.Should().Be("CARRO");
        result.OrganismRubroUnavailable.Should().BeFalse();
    }

    private static void AssertUnavailableWithoutInventedClass(
        VehicleTariffClassResolution result,
        string[] forbiddenCodes)
    {
        result.HasUsableCanonicalClass.Should().BeFalse();
        result.OrganismRubroUnavailable.Should().BeTrue();
        result.CanonicalClassCode.Should().BeNull();
        foreach (var code in forbiddenCodes)
            result.CanonicalClassCode.Should().NotBe(code);
    }

    private static IVehicleTariffCatalogRepository CatalogWithChain(
        string runtClass,
        Guid runtCanonicalId,
        string runtCanonicalCode,
        string otClass,
        Guid otCanonicalId,
        string otCanonicalCode)
    {
        var catalog = Substitute.For<IVehicleTariffCatalogRepository>();

        catalog.ListRuntMapsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new RuntVehicleClassMapItem
            {
                Id = Guid.Parse("cccccccc-cccc-cccc-cccc-ccccccccccc1"),
                RuntClassNormalized = runtClass,
                VehicleTariffClassId = runtCanonicalId,
                VehicleTariffClassCode = runtCanonicalCode,
                IsActive = true,
            },
        ]);

        catalog.GetClassByIdAsync(CarroId, Arg.Any<CancellationToken>()).Returns(
            new VehicleTariffClassItem { Id = CarroId, Code = "CARRO", Name = "Carro", IsActive = true });
        catalog.GetClassByIdAsync(MotoId, Arg.Any<CancellationToken>()).Returns(
            new VehicleTariffClassItem { Id = MotoId, Code = "MOTO", Name = "Moto", IsActive = true });
        catalog.GetClassByIdAsync(runtCanonicalId, Arg.Any<CancellationToken>()).Returns(
            new VehicleTariffClassItem
            {
                Id = runtCanonicalId,
                Code = runtCanonicalCode,
                Name = runtCanonicalCode,
                IsActive = true,
            });
        catalog.GetClassByIdAsync(otCanonicalId, Arg.Any<CancellationToken>()).Returns(
            new VehicleTariffClassItem
            {
                Id = otCanonicalId,
                Code = otCanonicalCode,
                Name = otCanonicalCode,
                IsActive = true,
            });

        catalog.ListOfficeMapsAsync(OfficeId, Arg.Any<CancellationToken>()).Returns(
        [
            new TransitOfficeVehicleClassMapItem
            {
                Id = Guid.Parse("dddddddd-dddd-dddd-dddd-ddddddddddd1"),
                TransitOfficeId = OfficeId,
                OtClassNormalized = otClass,
                VehicleTariffClassId = otCanonicalId,
                VehicleTariffClassCode = otCanonicalCode,
                IsActive = true,
            },
        ]);

        catalog.ListClassesAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new VehicleTariffClassItem { Id = CarroId, Code = "CARRO", Name = "Carro", IsActive = true },
            new VehicleTariffClassItem { Id = MotoId, Code = "MOTO", Name = "Moto", IsActive = true },
        ]);

        return catalog;
    }
}

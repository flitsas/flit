using System.Net;
using Flit.Infrastructure.Consultations;
using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Flit.Infrastructure.Tests.Consultations;

/// <summary>
/// Matrícula Inicial con número de serie (maquinaria, p. ej. montacargas serie A5AD01144): el campo
/// <c>vin</c> admite VIN (17) o serie (6 a 16 alfanuméricos). La serie salta Kyverum y va a Verifik.
/// Sin red: HttpClient con handler doble.
/// </summary>
public sealed class SerieVehiculoConsultaTests
{
    private const string Vin17 = "LRWYGCEKXTC564524";
    private const string Serie = "A5AD01144";

    [Theory]
    [InlineData(Vin17, VehicleIdentifier.Kind.Vin)]
    [InlineData(Serie, VehicleIdentifier.Kind.Serie)]
    [InlineData("a5ad01144", VehicleIdentifier.Kind.Serie)]
    [InlineData("ABC123", VehicleIdentifier.Kind.Serie)]            // 6: mínimo
    [InlineData("ABCDEFGH12345678", VehicleIdentifier.Kind.Serie)]  // 16: máximo
    [InlineData("SERIE-IO-Q12", VehicleIdentifier.Kind.None)]       // guion: no alfanumérico
    [InlineData("AB1OQI", VehicleIdentifier.Kind.Serie)]            // las series pueden traer I/O/Q
    [InlineData("A5AD0", VehicleIdentifier.Kind.None)]              // 5: corto
    [InlineData("A5AD01144A5AD01144", VehicleIdentifier.Kind.None)] // 18: largo
    [InlineData("", VehicleIdentifier.Kind.None)]
    [InlineData(null, VehicleIdentifier.Kind.None)]
    public void Classify_SeparaVinDeSerie(string? valor, VehicleIdentifier.Kind esperado) =>
        VehicleIdentifier.Classify(valor).Should().Be(esperado);

    [Fact]
    public async Task Verifik_ConVin17_ConsultaPorVinComoSiempre()
    {
        var handler = new RecordingHandler();

        await Verifik(handler).ConsultAsync(Ctx(Vin17), TestContext.Current.CancellationToken);

        handler.Urls.Should().ContainSingle().Which.Should().Be($"/v2/co/runt/vehicle-by-vin?vin={Vin17}");
    }

    [Fact]
    public async Task Verifik_ConSerie_LlegaAlEndpointDeVinEnMayusculas()
    {
        var handler = new RecordingHandler();

        await Verifik(handler).ConsultAsync(Ctx("a5ad01144"), TestContext.Current.CancellationToken);

        handler.Urls.Should().ContainSingle().Which.Should().Be($"/v2/co/runt/vehicle-by-vin?vin={Serie}");
    }

    [Theory]
    [InlineData("A5AD0")]
    [InlineData("A5AD01144A5AD01144")]
    public async Task Verifik_ConValorInvalido_NoLlamaYPideVinOPlaca(string valor)
    {
        var handler = new RecordingHandler();

        var result = await Verifik(handler).ConsultAsync(Ctx(valor), TestContext.Current.CancellationToken);

        handler.Urls.Should().BeEmpty();
        result.Checks.Should().ContainSingle(c => c.Key == "input" && c.Status == "unknown");
    }

    [Fact]
    public void Kyverum_NoSoportaSerieSinPlaca_PeroSiVinOPlaca()
    {
        var kyverum = new KyverumRuntVehicleConsultationProvider(null!);

        kyverum.Supports(Ctx(Serie)).Should().BeFalse();
        kyverum.Supports(Ctx(Vin17)).Should().BeTrue();
        kyverum.Supports(Ctx(Serie, plate: "MC025491")).Should().BeTrue();
    }

    [Fact]
    public async Task Cadena_ConSerie_SaltaKyverumYLlegaAVerifik()
    {
        var handler = new RecordingHandler();
        // El cliente de Kyverum es null: si la cadena lo invocara, reventaría. Se espera que ni lo toque.
        var cadena = new ConsultationProviderChainResolver(
            new Registry(new KyverumRuntVehicleConsultationProvider(null!), Verifik(handler)),
            new ConsultationChainOptions());

        var result = await cadena.ConsultAsync(
            ConsultationKind.VehicleVin, Ctx(Serie), tenantOverride: null, TestContext.Current.CancellationToken);

        handler.Urls.Should().ContainSingle().Which.Should().Be($"/v2/co/runt/vehicle-by-vin?vin={Serie}");
        result.Provider.Should().Be("verifik");
    }

    private static ConsultationContext Ctx(string vin, string? plate = null)
    {
        var fv = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["vin"] = vin };
        if (plate is not null) fv["plate"] = plate;
        return new ConsultationContext(Guid.Empty, Guid.Empty, "vehiculo", fv);
    }

    private static VerifikConsultationProvider Verifik(HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://stub.example.com/") },
            Options.Create(new VerifikOptions()),
            Options.Create(new ConsultationProviderModeOptions()));

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class Registry(params IConsultationProvider[] providers) : IConsultationProviderRegistry
    {
        public IConsultationProvider? Resolve(string providerKey) =>
            providers.FirstOrDefault(p => p.Key == providerKey);
    }
}

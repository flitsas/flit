using System.Net;
using System.Text;
using Flit.Infrastructure.Consultations;
using Flit.Infrastructure.Consultations.Brain;
using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Flit.Infrastructure.Tests.Consultations;

/// <summary>
/// ADR-0104 — SIMIT a través de Brain: mismos checks y semáforo que <c>verifik_simit</c>, el desvío es una bandera
/// (<c>BRAIN_PROVIDERS</c>) y los errores de Brain llegan al Diagnóstico con su clase. Datos ficticios (TST###, 99999…).
/// </summary>
public sealed class BrainSimitConsultationProviderTests
{
    private const string ConPendientes = """
        {"success":true,"service":"person_simit","contractVersion":2,"data":{
          "summary":{"finesCount":3},
          "fines":[
            {"ticketNumber":"99999000001","ticketDate":"2025-01-26T00:00:00","status":"Pendiente","amount":604100,"amountToPay":604100,"transitAuthority":"Bogotá","infractions":[{"code":"C29","description":"Exceso de velocidad"}],"offenderName":"NO DEBE SALIR"},
            {"ticketNumber":"99999000002","status":null,"portfolioStatus":"Pendiente de pago","amountToPay":100000,"infractions":[{"code":"D02"}]},
            {"ticketNumber":"99999000003","status":"Pendiente Curso","amountToPay":0}
          ],
          "paymentAgreements":[{"resolution":"1","pendingAmount":250000}]
        },"meta":{"traceId":"t-1","provider":"verifik"}}
        """;

    [Fact]
    public async Task Maps_pending_fines_like_verifik()
    {
        var (provider, handler) = Build(HttpStatusCode.OK, ConPendientes);

        var r = await provider.ConsultAsync(Ctx(("documentType", "CC"), ("documentNumber", "99999999")), TestContext.Current.CancellationToken);

        handler.LastUri!.PathAndQuery.Should().Be("/api/v1/query/person_simit?documentType=CC&documentNumber=99999999");
        handler.LastApiKey.Should().Be("tst-key");
        r.Provider.Should().Be("verifik_simit");
        r.Overall.Should().Be("yellow");
        var multas = r.Checks.Single(c => c.Key == FinesCheckFactory.KeyMultas);
        multas.Status.Should().Be("warn");
        multas.Message.Should().Contain("2 multa(s)");
        multas.Details!.Select(f => f.Numero).Should().Equal("99999000001", "99999000002");
        multas.Details![0].Fecha.Should().Be("26/01/2025");
        multas.Details![0].Infraccion.Should().Be("Exceso de velocidad");
        multas.Details![1].Estado.Should().Be("Pendiente de pago");
        multas.Details![1].Infraccion.Should().Be("D02");
        r.Checks.Single(c => c.Key == FinesCheckFactory.KeyAcuerdos).Status.Should().Be("warn");
        r.RawPayload!.ProviderKey.Should().Be(BrainSimitConsultationProvider.ProviderKey);
    }

    [Fact]
    public async Task Plate_goes_to_vehicle_simit_and_clean_is_green()
    {
        var (provider, handler) = Build(HttpStatusCode.OK, """{"success":true,"data":{"summary":{},"fines":[],"paymentAgreements":[]},"meta":{}}""");

        var r = await provider.ConsultAsync(Ctx(("plate", "TST123")), TestContext.Current.CancellationToken);

        handler.LastUri!.PathAndQuery.Should().Be("/api/v1/query/vehicle_simit?plate=TST123");
        r.Overall.Should().Be("green");
        r.Checks.Should().OnlyContain(c => c.Status == "ok");
    }

    [Fact]
    public async Task Not_found_is_no_records()
    {
        var (provider, _) = Build(HttpStatusCode.NotFound, """{"success":false,"error":{"code":"NOT_FOUND","message":"x"},"meta":{}}""");

        var r = await provider.ConsultAsync(Ctx(("plate", "TST123")), TestContext.Current.CancellationToken);

        r.Overall.Should().Be("green");
        r.Checks.Single().Message.Should().Be("Sin registros SIMIT");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "UNAUTHORIZED", ClaseFalloProveedor.Credenciales)]
    [InlineData(HttpStatusCode.BadGateway, "UPSTREAM_AUTH_ERROR", ClaseFalloProveedor.Credenciales)]
    [InlineData(HttpStatusCode.GatewayTimeout, "UPSTREAM_TIMEOUT", ClaseFalloProveedor.Timeout)]
    [InlineData(HttpStatusCode.BadGateway, "UPSTREAM_UNREACHABLE", ClaseFalloProveedor.Red)]
    [InlineData(HttpStatusCode.BadGateway, "ALL_PROVIDERS_FAILED", ClaseFalloProveedor.Caida)]
    [InlineData(HttpStatusCode.BadRequest, "VALIDATION_ERROR", ClaseFalloProveedor.Rechazo)]
    [InlineData(HttpStatusCode.TooManyRequests, "RATE_LIMITED", ClaseFalloProveedor.Limite)]
    public async Task Errors_are_warn_with_failure_class(HttpStatusCode status, string code, ClaseFalloProveedor clase)
    {
        var (provider, _) = Build(status, $$$"""{"success":false,"error":{"code":"{{{code}}}","message":"x"},"meta":{}}""");

        var r = await provider.ConsultAsync(Ctx(("plate", "TST123")), TestContext.Current.CancellationToken);

        r.Overall.Should().Be("yellow");
        r.Checks.Single().Key.Should().Be("provider");
        r.Checks.Single().Status.Should().Be("warn");
        r.Fallo!.Clase.Should().Be(clase);
    }

    [Fact]
    public async Task Without_subject_is_input_error()
    {
        var (provider, handler) = Build(HttpStatusCode.OK, "{}");

        var r = await provider.ConsultAsync(Ctx(), TestContext.Current.CancellationToken);

        handler.LastUri.Should().BeNull();
        r.Checks.Single().Key.Should().Be("input");
    }

    [Theory]
    [InlineData("verifik_simit", "https://brain.test", "k", true)]
    [InlineData("verifik_rnmc, VERIFIK_SIMIT", "https://brain.test", "k", true)]
    [InlineData("", "https://brain.test", "k", false)]
    [InlineData("verifik_simit", "", "k", false)]
    [InlineData("verifik_simit", "https://brain.test", "", false)]
    public void Registry_routes_only_when_flagged_and_configured(string routed, string baseUrl, string apiKey, bool viaBrain)
    {
        var direct = new FakeProvider("verifik_simit");
        var brain = new BrainSimitConsultationProvider(new BrainQueryClient(new HttpClient()));
        var registry = new ConsultationProviderRegistry([direct, brain],
            Options.Create(new BrainOptions { BaseUrl = baseUrl, ApiKey = apiKey, RoutedProviders = routed }));

        registry.Resolve("verifik_simit").Should().BeSameAs(viaBrain ? brain : direct);
        registry.Resolve("brain_simit").Should().BeSameAs(brain);
    }

    private static ConsultationContext Ctx(params (string Key, string? Value)[] values) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "TST", values.ToDictionary(v => v.Key, v => v.Value));

    private static (BrainSimitConsultationProvider Provider, StubHandler Handler) Build(HttpStatusCode status, string body)
    {
        var handler = new StubHandler(status, body);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://brain.test/") };
        http.DefaultRequestHeaders.Add("X-Api-Key", "tst-key");
        return (new BrainSimitConsultationProvider(new BrainQueryClient(http)), handler);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }
        public string? LastApiKey { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastApiKey = request.Headers.TryGetValues("X-Api-Key", out var v) ? v.Single() : null;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class FakeProvider(string key) : IConsultationProvider
    {
        public string Key => key;

        public Task<ConsultationResult> ConsultAsync(ConsultationContext ctx, CancellationToken ct) => throw new NotSupportedException();
    }
}

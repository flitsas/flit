using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Application.Auditing;
using Flit.Admin.Application.Plataforma.CargaDocumentosOcr;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// Épica #14676, HU #15009 — <c>/api/v1/admin/platform/carga-documentos-ocr</c>: interruptor de OCR y límite de zip de la carga masiva.
/// Solo con el permiso <c>carga_documentos_ocr.manage</c> (sembrado únicamente para el Super Admin FLIT). El almacén y la auditoría se
/// sustituyen por dobles.
/// </summary>
public sealed class AdminCargaDocumentosOcrEndpointsTests : IClassFixture<AdminCargaDocumentosOcrEndpointsTests.OcrFactory>
{
    private const string BaseUrl = "/api/v1/admin/platform/carga-documentos-ocr";
    private static readonly Guid SuperAdminUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly OcrFactory _factory;

    public AdminCargaDocumentosOcrEndpointsTests(OcrFactory factory)
    {
        _factory = factory;
        _factory.Reset();
    }

    [Fact]
    public async Task AC1_AC4_SinValorGuardado_EstaEncendido_YElZipEs200Mb()
    {
        using var client = ClientWith(TokenWith("SuperAdmin"));

        var response = await client.GetAsync(BaseUrl, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        doc.RootElement.GetProperty("habilitado").GetBoolean().Should().BeTrue();
        doc.RootElement.GetProperty("maxZipMb").GetInt32().Should().Be(200);
        doc.RootElement.GetProperty("motivo").ValueKind.Should().Be(JsonValueKind.Null);
        doc.RootElement.GetProperty("actualizadoEn").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task AC2_ApagarConMotivo_Persiste_YLoDevuelve()
    {
        using var client = ClientWith(TokenWith("SuperAdmin"));

        var put = await client.PutAsJsonAsync(BaseUrl, new { habilitado = false, motivo = "  Proveedor de OCR caído  " }, TestContext.Current.CancellationToken);

        put.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await put.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        doc.RootElement.GetProperty("habilitado").GetBoolean().Should().BeFalse();
        doc.RootElement.GetProperty("motivo").GetString().Should().Be("Proveedor de OCR caído", "el motivo se guarda recortado");
        doc.RootElement.GetProperty("maxZipMb").GetInt32().Should().Be(200, "el límite no se tocó");

        var get = await client.GetFromJsonAsync<JsonElement>(BaseUrl, TestContext.Current.CancellationToken);
        get.GetProperty("habilitado").GetBoolean().Should().BeFalse();
        get.GetProperty("actualizadoPorNombre").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AC3_SinMotivo_Returns400ConMensaje_YElValorNoCambia(string? motivo)
    {
        using var client = ClientWith(TokenWith("SuperAdmin"));

        var response = await client.PutAsJsonAsync(BaseUrl, new { habilitado = false, motivo }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        doc.RootElement.GetProperty("errors").GetProperty("motivo")[0].GetString().Should().Be("Escribe el motivo del cambio.");
        _factory.Store.Current.Enabled.Should().BeTrue();
        _factory.Store.Saves.Should().Be(0);
    }

    [Fact]
    public async Task AC3_MotivoDeMasDe500Caracteres_Returns400()
    {
        using var client = ClientWith(TokenWith("SuperAdmin"));

        var response = await client.PutAsJsonAsync(BaseUrl, new { habilitado = false, motivo = new string('x', 501) }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _factory.Store.Saves.Should().Be(0);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(500)]
    [InlineData(1024)]
    public async Task AC5_ZipDentroDelRango_Persiste(int mb)
    {
        using var client = ClientWith(TokenWith("SuperAdmin"));

        var response = await client.PutAsJsonAsync(BaseUrl, new { maxZipMb = mb, motivo = "Ajuste de capacidad" }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.Store.Current.MaxZipMb.Should().Be(mb);
        _factory.Store.Current.Enabled.Should().BeTrue("solo cambió el límite");
    }

    [Theory]
    [InlineData(19)]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1025)]
    public async Task AC5_ZipFueraDelRango_Returns400_YNoCambia(int mb)
    {
        using var client = ClientWith(TokenWith("SuperAdmin"));

        var response = await client.PutAsJsonAsync(BaseUrl, new { maxZipMb = mb, motivo = "Ajuste" }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        doc.RootElement.GetProperty("errors").GetProperty("maxZipMb")[0].GetString().Should().Contain("entre 20 MB y 1024 MB");
        _factory.Store.Current.MaxZipMb.Should().Be(200);
        _factory.Store.Saves.Should().Be(0);
    }

    [Fact]
    public async Task Put_SinNadaQueCambiar_Returns400()
    {
        using var client = ClientWith(TokenWith("SuperAdmin"));

        var response = await client.PutAsJsonAsync(BaseUrl, new { motivo = "Motivo" }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _factory.Store.Saves.Should().Be(0);
    }

    [Fact]
    public async Task AC6_SinSesion_401_YSinElPermiso_403_AunSiendoAdminCompanyGestorOT()
    {
        using var anonimo = _factory.CreateClient();
        (await anonimo.GetAsync(BaseUrl, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        foreach (var rol in new[] { "AdminCompany", "Gestor", "AdminOT", "Operador" })
        {
            using var client = ClientWith(TokenWith(rol));
            (await client.GetAsync(BaseUrl, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden, rol);
            (await client.PutAsJsonAsync(BaseUrl, new { habilitado = false, motivo = "x" }, TestContext.Current.CancellationToken))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden, rol);
        }

        _factory.Store.Saves.Should().Be(0);
        _factory.Store.Current.Enabled.Should().BeTrue();
    }

    [Fact]
    public async Task AC8_Put_QuedaEnLaAuditoriaDePlataforma_SinEmpresa_ConAnteriorNuevoYMotivo()
    {
        _factory.Store.Current = new CargaDocumentosOcrSettings(true, 300, "Antes", "Ana", DateTimeOffset.UtcNow);
        using var client = ClientWith(TokenWith("SuperAdmin"));

        var response = await client.PutAsJsonAsync(BaseUrl, new { habilitado = false, maxZipMb = 400, motivo = "Costo del proveedor" }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var entry = _factory.AuditWriter.ReceivedCalls().Single().GetArguments()[0].Should().BeOfType<AdminAuditEntry>().Subject;
        entry.TenantId.Should().BeNull("la auditoría es de Plataforma: ningún historial de empresa registra nada");
        entry.ActorUserId.Should().Be(SuperAdminUserId);
        entry.EntityName.Should().Be("carga_documentos_ocr");
        entry.Result.Should().Be(AuditVocabulary.Results.Success);
        using var anterior = JsonDocument.Parse(entry.OldValue!);
        anterior.RootElement.GetProperty("habilitado").GetBoolean().Should().BeTrue();
        anterior.RootElement.GetProperty("maxZipMb").GetInt32().Should().Be(300);
        anterior.RootElement.GetProperty("motivo").GetString().Should().Be("Antes");
        using var nuevo = JsonDocument.Parse(entry.NewValue!);
        nuevo.RootElement.GetProperty("habilitado").GetBoolean().Should().BeFalse();
        nuevo.RootElement.GetProperty("maxZipMb").GetInt32().Should().Be(400);
        nuevo.RootElement.GetProperty("motivo").GetString().Should().Be("Costo del proveedor");
    }

    [Fact]
    public async Task AC8_ConValidacionFallida_NoAudita()
    {
        using var client = ClientWith(TokenWith("SuperAdmin"));

        await client.PutAsJsonAsync(BaseUrl, new { habilitado = false, motivo = "" }, TestContext.Current.CancellationToken);

        _factory.AuditWriter.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task AC8_SiLaAuditoriaFalla_ElCambioSigueValido_YElLogNoLlevaElMotivo()
    {
        _factory.AuditWriter.WriteAsync(Arg.Any<AdminAuditEntry>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("caída")));
        using var client = ClientWith(TokenWith("SuperAdmin"));
        (await client.PutAsJsonAsync(BaseUrl, new { habilitado = false, motivo = "Motivo" }, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.Store.Current.Enabled.Should().BeFalse();

        var logs = new RegistroLogs();
        var handler = new SaveCargaDocumentosOcrHandler(_factory.Store, _factory.AuditWriter, logs);
        var result = await handler.HandleAsync(new SaveCargaDocumentosOcrCommand(true, null, "Motivo confidencial del cambio", SuperAdminUserId, "Ana"), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SaveCargaDocumentosOcrOutcome.Ok);
        logs.Advertencias.Should().ContainSingle().Which.Should().NotContain("Motivo confidencial");
    }

    private sealed class RegistroLogs : Microsoft.Extensions.Logging.ILogger<SaveCargaDocumentosOcrHandler>
    {
        public List<string> Advertencias { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning)
                Advertencias.Add(formatter(state, exception));
        }
    }

    private HttpClient ClientWith(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Token con <c>role</c> y <c>role_code</c>, como los emite el emisor real (el bypass de SuperAdmin lee <c>role_code</c>).</summary>
    private static string TokenWith(string role, params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new("sub", SuperAdminUserId.ToString()),
            new("email", "super@flit.test"),
            new("role", role),
            new("role_code", role),
        };
        claims.AddRange(permissions.Select(p => new Claim("permissions", p)));

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))),
                SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>Almacén en memoria: sin valor guardado vale el de por defecto.</summary>
    public sealed class FakeStore : ICargaDocumentosOcrSettingsStore
    {
        public CargaDocumentosOcrSettings Current { get; set; } = CargaDocumentosOcrSettings.Default;

        public int Saves { get; private set; }

        public void Reset()
        {
            Current = CargaDocumentosOcrSettings.Default;
            Saves = 0;
        }

        public Task<CargaDocumentosOcrSettings> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Current);

        public Task<CargaDocumentosOcrSettings> SaveAsync(bool? enabled, int? maxZipMb, string reason, string actorName, Guid? actorUserId, CancellationToken cancellationToken)
        {
            Saves++;
            return Task.FromResult(Current = new CargaDocumentosOcrSettings(enabled ?? Current.Enabled, maxZipMb ?? Current.MaxZipMb, reason, actorName, DateTimeOffset.UtcNow));
        }
    }

    public sealed class OcrFactory : WebApplicationFactory<Program>
    {
        public FakeStore Store { get; } = new();

        public IAdminAuditWriter AuditWriter { get; } = Substitute.For<IAdminAuditWriter>();

        public void Reset()
        {
            Store.Reset();
            AuditWriter.ClearReceivedCalls();
            AuditWriter.WriteAsync(Arg.Any<AdminAuditEntry>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            AuditWriter.ClearReceivedCalls();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);

            builder.ConfigureTestServices(services =>
            {
                services.AddScoped<ICargaDocumentosOcrSettingsStore>(_ => Store);
                services.AddScoped(_ => AuditWriter);
            });
        }
    }
}

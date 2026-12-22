using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flit.Consultas.Api;
using Flit.Consultas.Api.Comparendos;
using Flit.Consultas.Api.Persistence;
using Flit.Consultas.Grpc.V1;
using Flit.Platform.Sdk.Authentication;
using FluentAssertions;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Flit.Consultas.Tests;

/// <summary>
/// HU #13520 — <c>flit.consultas.v1.FuentesComparendosService</c>: el registro completo de cada comparendo por el
/// proveedor que pida Comparendos, vacío distinto de error, y los proveedores sin contrato como no conectados.
/// Verifik es falso (no sale a la red): responde según el documento consultado.
/// </summary>
public sealed class FuentesComparendosTests : IAsyncLifetime
{
    private const int GrpcPort = 5997;
    private const string Issuer = "https://hub.prueba/";
    private const string ClaveSmartCloud = "CLAVE123";
    private readonly SimitFalso _simit = new();
    private readonly MunicipalFalsa _municipal = new();
    private readonly ContratosRentingTests.RentingFalsa _renting = new();
    private readonly string _pfx = Path.Combine(Path.GetTempPath(), $"renting-prueba-{Guid.NewGuid():N}.pfx");
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "prueba" };
    private readonly Guid _empresa = Guid.NewGuid();
    private string _database = string.Empty;
    private string? _skip;
    private WebApplication? _app;

    public async ValueTask InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__Core") ?? $"Host=127.0.0.1;Port=5432;Username={Environment.UserName}";
        _database = new NpgsqlConnectionStringBuilder(server) { Database = $"flit_svc_{Guid.NewGuid():N}"[..30] }.ConnectionString;
        try
        {
            await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{new NpgsqlConnectionStringBuilder(_database).Database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
        catch (NpgsqlException ex) when (!string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            _skip = $"Postgres no alcanzable: {ex.Message}";
            return;
        }

        // Certificado de usar y botar: Renting es falsa y nunca valida el mTLS.
        using (var rsa = RSA.Create(2048))
        using (var cert = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=prueba", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                   .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1)))
            await File.WriteAllBytesAsync(_pfx, cert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, "x"));
        var renting = ContratosRentingTests.Config();
        renting["RENTING_API_PFX_CERTIFICATE_PATH"] = _pfx;

        _app = Program.Build([], b =>
        {
            b.Configuration.AddInMemoryCollection(renting);
            b.WebHost.UseTestServer();
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Servicio"] = _database,
                ["Platform:ServiceClient:ClientSecret"] = "secreto",
                ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
                ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
                ["Platform:Auth:Issuers:0"] = Issuer,
                ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
                ["ImprontaRunt:ApiKey"] = "llave-de-prueba",
                ["Consultations:VerifikSimitMode"] = "real",
                ["Verifik:BearerToken"] = "llave-verifik-de-prueba",
                ["Verifik:BaseUrl"] = "https://verifik.prueba",
                ["Consultations:ComparendosSimulados"] = "true",
                ["SMARTCLOUD_ACCESS_KEY"] = ClaveSmartCloud,
                ["SMARTCLOUD_URL_IDENTIFICACION"] = "https://www3.simit.org.co/ServiciosSimit/EstadoCuentaIdentificacion",
            ["SMARTCLOUD_URL_PLACA"] = "https://www3.simit.org.co/ServiciosSimit/EstadoCuentaPlaca",
            ["MUNICIPAL_INFRACCIONES_BASE_URL"] = "http://municipal.prueba",
            ["MUNICIPAL_INFRACCIONES_PATH"] = "/infraction/api/Infraccion/EntregarInfraccion",
                [ServicioSettings.GrpcPortKey] = GrpcPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
            b.Services.AddHttpClient(PlatformAuthenticationExtensions.JwksHttpClientName).ConfigurePrimaryHttpMessageHandler(() => new Jwks(_key));
        }, s =>
        {
            s.AddHttpClient(ProveedorVerifikSimit.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new VerifikFalsa());
            s.AddHttpClient(ProveedorSmartCloud.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _simit);
            s.AddHttpClient(ProveedorMunicipal.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _municipal);
            s.AddHttpClient(ProveedorContratosRenting.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _renting);
        });
        await Program.MigrateAsync(_app);
        await _app.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        File.Delete(_pfx);
        if (_app is not null)
            await _app.DisposeAsync();
        if (_skip is null)
        {
            NpgsqlConnection.ClearAllPools();
            await using var db = new ConsultasDb(new DbContextOptionsBuilder<ConsultasDb>().UseNpgsql(_database).Options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    private Task<ConsultarComparendosResponse> Consultar(string proveedor, CanalComparendos canal, string numero = "", string placa = "", string scope = "platform.consultas", string tipo = "NIT") =>
        Cliente(scope).ConsultarComparendosAsync(new ConsultarComparendosRequest { Canal = canal, Proveedor = proveedor, TipoDocumento = tipo, NumeroDocumento = numero, Placa = placa },
            new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync;

    [Fact]
    public async Task Fcm_ApareceDesconectadoEnAmbosCanales_YElRpcRechazaLaConsulta()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var lista = await Cliente("platform.consultas").ListarProveedoresComparendosAsync(new ListarProveedoresComparendosRequest(),
            new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken);
        var fcm = lista.Proveedores.Should().ContainSingle(p => p.Clave == "fcm_simit").Subject;
        fcm.Canales.Should().BeEquivalentTo([CanalComparendos.SimitIdentificacion, CanalComparendos.SimitPlaca]);
        fcm.Conectado.Should().BeFalse();
        fcm.Motivo.Should().Be("La fuente no está conectada en este ambiente.");

        (await Assert.ThrowsAsync<RpcException>(() => Consultar(fcm.Clave, CanalComparendos.SimitPlaca, placa: "ABC123")))
            .StatusCode.Should().Be(StatusCode.FailedPrecondition);
        (await Assert.ThrowsAsync<RpcException>(() => Consultar(fcm.Clave, CanalComparendos.SimitIdentificacion, "900123456")))
            .StatusCode.Should().Be(StatusCode.FailedPrecondition);
    }

    [Fact]
    public async Task Fcm_ComparacionPorPlaca_ConRespuestasGuardadasYErroresSeparados()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var pedido = new ConsultarComparendosRequest { Canal = CanalComparendos.SimitPlaca, Placa = "ABC123" };
        var fcm = await new ProveedorFcmSimit(new ConexionFcmDePrueba(ProveedorFcmSimitTests.Fixture("placa-con-datos")), habilitado: true)
            .ConsultarAsync(pedido, TestContext.Current.CancellationToken);
        var verifik = await Consultar("verifik_simit", pedido.Canal, placa: pedido.Placa);
        var smartcloud = await Consultar("smartcloud", pedido.Canal, placa: pedido.Placa);
        var conVerifik = ComparacionSimitDePrueba.Comparar(fcm, verifik);
        var conSmartCloud = ComparacionSimitDePrueba.Comparar(fcm, smartcloud);

        conVerifik.EstadoFcm.Should().Be(ResultadoFuente.ExitosaConDatos);
        conVerifik.EstadoReferencia.Should().Be(ResultadoFuente.ExitosaConDatos);
        conVerifik.SoloFcm.Should().BeEmpty();
        conVerifik.SoloReferencia.Should().BeEmpty();
        conVerifik.ConDatosDistintos.Should().BeEmpty();
        conSmartCloud.EstadoReferencia.Should().Be(ResultadoFuente.ExitosaConDatos);
        conSmartCloud.ConDatosDistintos.Should().Equal("11001000000041234567");

        var error = Fuente.Error("fcm_simit", TipoErrorFuente.Red, "Fuente no disponible.", null, 0);
        var comparacionFallida = ComparacionSimitDePrueba.Comparar(error, verifik);
        comparacionFallida.EstadoFcm.Should().Be(ResultadoFuente.Error);
        comparacionFallida.SoloReferencia.Should().BeEmpty("un fallo no acredita una ausencia");
    }

    [Fact]
    public async Task AC1_Verifik_DevuelveElRegistroCompleto_YMideElConsumo()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var r = await Consultar("verifik_simit", CanalComparendos.SimitIdentificacion, "900123456");
        r.Proveedor.Should().Be("verifik_simit");
        var parcial = r.Parciales.Should().ContainSingle().Subject;
        parcial.Resultado.Should().Be(ResultadoFuente.ExitosaConDatos);
        var c = parcial.Comparendos.Should().ContainSingle().Subject;
        (c.Numero, c.Placa, c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NombreInfractor).Should().Be(("11001000000041234567", "ABC123", "NIT", "900123456", "EMPRESA DE PRUEBA S.A.S."));
        (c.CodigoInfraccion, c.FechaImposicion, c.Secretaria, c.ValorTotal, c.ValorCapital, c.EstadoFuente)
            .Should().Be(("C29", "2026-09-28", "BOGOTA D.C.", "604100.00", "580000.00", "Pendiente de pago"));
        c.HasFechaNotificacion.Should().BeFalse("lo que la fuente no trae va ausente, no vacío");
        r.RespuestaCruda.Should().Contain("multas");

        await using var scope = _app!.Services.CreateAsyncScope();
        var consumo = await scope.ServiceProvider.GetRequiredService<ConsultasDb>().Consumos.AsNoTracking().SingleAsync(x => x.Fuente == "comparendos", TestContext.Current.CancellationToken);
        (consumo.Proveedor, consumo.Resultado, consumo.TenantId).Should().Be(("verifik_simit", "con_datos", _empresa));
    }

    [Fact]
    public async Task Frente7_ConsultarResoluciones_DevuelveLasDeVerifik_Vacia404_YErrorSinInventarVacio()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        Task<ConsultarResolucionesResponse> Pedir(string doc, string proveedor = "verifik") =>
            Cliente("platform.consultas").ConsultarResolucionesAsync(new ConsultarResolucionesRequest { Proveedor = proveedor, TipoDocumento = "NIT", NumeroDocumento = doc },
                new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync;

        var r = (await Pedir("900123456")).Resoluciones.Should().ContainSingle().Subject;
        (r.NumeroResolucion, r.NumeroComparendo, r.FechaResolucion, r.Fotodeteccion, r.ValorTotal).Should().Be(("R-9", "11001000000041234567", "2026-10-01", true, "604100.00"));
        var vacia = await Pedir("800000404");
        (vacia.Resoluciones.Count, vacia.HasError).Should().Be((0, false), "404 = sin resoluciones");
        var caida = await Pedir("800000500");
        (caida.Resoluciones.Count, caida.HasError).Should().Be((0, true), "un error de la fuente no se confunde con «sin resoluciones»");
        (await Assert.ThrowsAsync<RpcException>(() => Pedir("900123456", "otro"))).StatusCode.Should().Be(StatusCode.FailedPrecondition);
    }

    [Fact]
    public async Task HU14756_AC1_MultaConResolucion_ExponeNumeroTipoFechaYElId()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var parcial = (await Consultar("verifik_simit", CanalComparendos.SimitIdentificacion, "800000701")).Parciales.Should().ContainSingle().Subject;
        var c = parcial.Comparendos.Should().ContainSingle().Subject;
        (c.NumeroResolucion, c.TipoResolucion, c.FechaResolucion, c.IdResolucion).Should().Be(("9485", "1", "2016-08-07", "72318935"));
        (c.EstadoFuente, c.ValorTotal, c.Secretaria).Should().Be(("Cobro coactivo", "922115.00", "Cisneros"), "el resto del comparendo se mapea como siempre");
    }

    [Fact]
    public async Task HU14756_AC2_MultaSinResolucion_DejaLosCamposAusentes_YElRestoIgual()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var c = (await Consultar("verifik_simit", CanalComparendos.SimitIdentificacion, "900123456")).Parciales.Single().Comparendos.Should().ContainSingle().Subject;
        (c.HasNumeroResolucion, c.HasIdResolucion, c.HasTipoResolucion, c.HasFechaResolucion).Should().Be((false, false, false, false));
        (c.Numero, c.Placa, c.ValorTotal, c.EstadoFuente).Should().Be(("11001000000041234567", "ABC123", "604100.00", "Pendiente de pago"));
    }

    [Fact]
    public void HU14756_AC3_ContratoCompatible_CamposAditivosOpcionales_QueUnConsumidorAnteriorIgnora()
    {
        var campos = ComparendoDeFuente.Descriptor.Fields.InFieldNumberOrder().ToDictionary(f => f.Name);
        foreach (var (nombre, numero) in new[] { ("numero_resolucion", 21), ("id_resolucion", 22), ("tipo_resolucion", 23), ("fecha_resolucion", 24) })
        {
            campos[nombre].FieldNumber.Should().Be(numero);
            campos[nombre].ContainingOneof?.IsSynthetic.Should().BeTrue($"{nombre} es optional: ausente no viaja");
        }

        campos.Where(f => f.Value.FieldNumber <= 20).Should().HaveCount(20, "los campos anteriores no cambian de número");

        // Un mensaje sin los campos nuevos (productor anterior) se lee igual, y uno con ellos conserva lo anterior.
        var anterior = new ComparendoDeFuente { Numero = "X1", ValorTotal = "10.00" };
        var leido = ComparendoDeFuente.Parser.ParseFrom(anterior.ToByteArray());
        (leido.Numero, leido.ValorTotal, leido.HasNumeroResolucion).Should().Be(("X1", "10.00", false));
        var nuevo = new ComparendoDeFuente { Numero = "X2", ValorTotal = "20.00", NumeroResolucion = "9" };
        var porAnterior = ComparendoDeFuente.Parser.ParseFrom(nuevo.ToByteArray());
        (porAnterior.Numero, porAnterior.ValorTotal, porAnterior.NumeroResolucion).Should().Be(("X2", "20.00", "9"));
    }

    [Fact]
    public async Task HU14756_AC4_ResolucionConEstadoDeCarteraDistintoDePendiente_SeConserva()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var lista = (await Consultar("verifik_simit", CanalComparendos.SimitIdentificacion, "800000702")).Parciales.Single().Comparendos.ToDictionary(c => c.Numero);
        lista.Should().HaveCount(3, "ninguna multa se filtra por su estado de cartera");
        (lista["05001000000000000702"].EstadoFuente, lista["05001000000000000702"].NumeroResolucion, lista["05001000000000000702"].TipoResolucion, lista["05001000000000000702"].FechaResolucion)
            .Should().Be(("Pagada", "111", "2", "2020-02-01"));
        (lista["05001000000000000703"].EstadoFuente, lista["05001000000000000703"].NumeroResolucion, lista["05001000000000000703"].HasFechaResolucion)
            .Should().Be(("Acuerdo de pago", "222", false));
        var vacia = lista["05001000000000000704"];
        (vacia.HasNumeroResolucion, vacia.HasIdResolucion, vacia.HasTipoResolucion, vacia.HasFechaResolucion).Should().Be((false, false, false, false), "texto en blanco o fecha ilegible es «sin resolución»");
    }

    [Theory]
    [InlineData("800000404", ResultadoFuente.ExitosaVacia, TipoErrorFuente.Unspecified)]
    [InlineData("800000200", ResultadoFuente.ExitosaVacia, TipoErrorFuente.Unspecified)]
    [InlineData("800000500", ResultadoFuente.Error, TipoErrorFuente.HttpNoExitoso)]
    [InlineData("800000401", ResultadoFuente.Error, TipoErrorFuente.Autenticacion)]
    [InlineData("800000999", ResultadoFuente.Error, TipoErrorFuente.RespuestaInvalida)]
    public async Task AC2_VacioDistintoDeError(string numero, ResultadoFuente esperado, TipoErrorFuente tipo)
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var parcial = (await Consultar("verifik_simit", CanalComparendos.SimitIdentificacion, numero)).Parciales.Single();
        (parcial.Resultado, parcial.TipoError).Should().Be((esperado, tipo));
        parcial.Comparendos.Should().BeEmpty();
    }

    [Fact]
    public async Task AC3_Canales_YValidaciones()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var lista = await Cliente("platform.consultas").ListarProveedoresComparendosAsync(new ListarProveedoresComparendosRequest(),
            new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken);
        lista.Proveedores.Single(p => p.Clave == "verifik_simit").Conectado.Should().BeTrue();
        lista.Proveedores.Single(p => p.Clave == "smartcloud").Conectado.Should().BeTrue("hay clave de acceso");
        lista.Proveedores.Single(p => p.Clave == "municipal").Canales.Should().Equal([CanalComparendos.MunicipalIdentificacion], "V1 nunca consultó la fuente municipal por placa");

        (await FluentActions.Awaiting(() => Consultar("municipal", CanalComparendos.MunicipalPlaca, placa: "ABC123")).Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should().Be(StatusCode.FailedPrecondition);
        (await FluentActions.Awaiting(() => Consultar("verifik_simit", CanalComparendos.MunicipalIdentificacion, "900123456")).Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should().Be(StatusCode.FailedPrecondition, "Verifik no atiende la fuente municipal");
        (await FluentActions.Awaiting(() => Consultar("verifik_simit", CanalComparendos.SimitPlaca)).Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await FluentActions.Awaiting(() => Consultar("verifik_simit", CanalComparendos.SimitIdentificacion, "900123456", scope: "platform.identidad.read")).Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should().Be(StatusCode.PermissionDenied);
    }

    [Fact]
    public async Task Simulado_PorPlaca_DevuelveDatosDePrueba()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var r = await Consultar("simulado", CanalComparendos.SimitPlaca, placa: "XYZ987");
        r.Parciales.Single().Comparendos.Should().OnlyContain(c => c.Placa == "XYZ987");
        // Como el SIMIT: número nacional de 20 dígitos que empieza con el código del organismo, para que Comparendos lo ubique.
        string[] codigos = ["11001000", "05001000", "76001000", "08001000", "25754000"];
        r.Parciales.Single().Comparendos.Should().OnlyContain(c => c.Numero.Length == 20 && c.Numero.All(char.IsAsciiDigit) && codigos.Contains(c.Numero.Substring(0, 8)));
        (await Consultar("simulado", CanalComparendos.SimitPlaca, placa: "ABC000")).Parciales.Single().Resultado.Should().Be(ResultadoFuente.Error);
    }

    [Fact]
    public async Task HU13465_SmartCloud_PorIdentificacion_ArmaElSoapDeV1_YMapeaLaFila()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var r = await Consultar("smartcloud", CanalComparendos.SimitIdentificacion, "900123456");

        var pedido = _simit.Ultimo;
        pedido.Url.Should().Be("https://www3.simit.org.co/ServiciosSimit/EstadoCuentaIdentificacion");
        pedido.Cuerpo.Should().Contain("<Documento>CLAVE123900123456</Documento>").And.Contain("<TipoDocumento>4</TipoDocumento>").And.Contain("WsEstadoCuentaIdentificacion");

        var c = r.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.ExitosaConDatos).Subject.Comparendos.Should().ContainSingle().Subject;
        (c.Numero, c.Placa, c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NombreInfractor, c.CodigoInfraccion).Should()
            .Be(("11001000000041234567", "ABC123", "NIT", "900123456", "EMPRESA DE PRUEBA SAS", "C29"));
        (c.FechaImposicion, c.HoraImposicion, c.FechaNotificacion, c.EsFotomulta, c.Secretaria, c.ValorTotal, c.EstadoFuente).Should()
            .Be(("2026-09-28", "14:35", "2026-10-02", true, "BOGOTA D.C.", "604100.00", "Pendiente"));
        r.RespuestaCruda.Should().NotContain(ClaveSmartCloud, "la clave de acceso nunca queda en la evidencia").And.Contain("***900123456");
        r.ContentType.Should().Be("text/xml");
    }

    [Fact]
    public async Task HU13466_SmartCloud_PorPlaca_UsaElServicioDePlaca()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var r = await Consultar("smartcloud", CanalComparendos.SimitPlaca, placa: "abc123");
        _simit.Ultimo.Url.Should().Be("https://www3.simit.org.co/ServiciosSimit/EstadoCuentaPlaca");
        _simit.Ultimo.Cuerpo.Should().Contain("<Placa>CLAVE123ABC123</Placa>").And.Contain("WsEstadoCuentaPlaca");
        r.Parciales.Single().Comparendos.Should().ContainSingle(c => c.Placa == "ABC123");
    }

    [Theory]
    [InlineData("800000200", ResultadoFuente.ExitosaVacia, TipoErrorFuente.Unspecified)]
    [InlineData("800000777", ResultadoFuente.Error, TipoErrorFuente.EstadoNoOk)]
    [InlineData("800000401", ResultadoFuente.Error, TipoErrorFuente.Autenticacion)]
    [InlineData("800000666", ResultadoFuente.Error, TipoErrorFuente.SoapFault)]
    [InlineData("800000500", ResultadoFuente.Error, TipoErrorFuente.HttpNoExitoso)]
    [InlineData("800000999", ResultadoFuente.Error, TipoErrorFuente.RespuestaInvalida)]
    public async Task HU13465_SmartCloud_VacioDistintoDeError(string numero, ResultadoFuente esperado, TipoErrorFuente tipo)
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var parcial = (await Consultar("smartcloud", CanalComparendos.SimitIdentificacion, numero)).Parciales.Single();
        (parcial.Resultado, parcial.TipoError).Should().Be((esperado, tipo));
        if (parcial.HasMensajeError)
            parcial.MensajeError.Should().NotContain(ClaveSmartCloud);
    }

    [Fact]
    public void HU13465_DireccionesSoloDelEnv_SinElLasElProveedorQuedaNoConectado()
    {
        var vacia = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["SMARTCLOUD_ACCESS_KEY"] = "X" }).Build();
        new ProveedorSmartCloud(null!, SmartCloudOpciones.Desde(vacia)).NoConectado.Should()
            .Be("Falta configurar SmartCloud: SMARTCLOUD_URL_IDENTIFICACION, SMARTCLOUD_URL_PLACA.", "las direcciones del SIMIT no van quemadas en el código");
        new ProveedorMunicipal(null!, MunicipalOpciones.Desde(vacia)).NoConectado.Should()
            .Be("La API municipal no está configurada en este ambiente.");
    }

    [Fact]
    public async Task HU13465_SmartCloud_TipoDeDocumentoDesconocido_EsError_SinSalirALaRed()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var antes = _simit.Llamadas;
        var parcial = (await Consultar("smartcloud", CanalComparendos.SimitIdentificacion, "900123456", tipo: "XX")).Parciales.Single();
        parcial.Resultado.Should().Be(ResultadoFuente.Error);
        _simit.Llamadas.Should().Be(antes);
    }

    [Fact]
    public async Task HU13467_Municipal_UnParcialPorMunicipio_ConLasFechasEnEspanol()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var r = await Consultar("municipal", CanalComparendos.MunicipalIdentificacion, "900123456");
        _municipal.Ultima!.ToString().Should().Be("http://municipal.prueba/infraction/api/Infraccion/EntregarInfraccion?nit=900123456");

        r.Parciales.Select(p => (p.Municipio, p.Resultado)).Should().BeEquivalentTo(new[]
        {
            ("CHIA", ResultadoFuente.ExitosaConDatos), ("ZIPAQUIRA", ResultadoFuente.ExitosaVacia), ("SOACHA", ResultadoFuente.Error),
        });
        var c = r.Parciales.Single(p => p.Municipio == "CHIA").Comparendos.Should().ContainSingle().Subject;
        (c.Numero, c.Placa, c.CodigoInfraccion, c.FechaImposicion, c.FechaNotificacion, c.EsFotomulta, c.Secretaria, c.ValorTotal).Should()
            .Be(("25175000000012345", "XYZ987", "C14", "2025-03-05", "2025-03-20", false, "CHIA", "604100.00"));
        r.Parciales.Single(p => p.Municipio == "SOACHA").TipoError.Should().Be(TipoErrorFuente.EstadoNoOk);
        r.Parciales.Single(p => p.Municipio == "CHIA").Comparendos.Should().NotContain(x => x.Numero == "OTRODOC", "solo las filas del documento consultado");
    }

    [Fact]
    public async Task HU13467_Municipal_FiltraLosMunicipiosPedidos()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var r = await Cliente("platform.consultas").ConsultarComparendosAsync(new ConsultarComparendosRequest
        {
            Canal = CanalComparendos.MunicipalIdentificacion, Proveedor = "municipal", TipoDocumento = "NIT", NumeroDocumento = "900123456", Municipios = { "chia" },
        }, new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken);
        r.Parciales.Should().ContainSingle().Which.Municipio.Should().Be("CHIA");
    }

    [Theory]
    [InlineData("800000500", TipoErrorFuente.HttpNoExitoso)]
    [InlineData("800000999", TipoErrorFuente.RespuestaInvalida)]
    [InlineData("800000888", TipoErrorFuente.DocumentoNoRegistrado)]
    [InlineData("800000777", TipoErrorFuente.RespuestaInvalida)]
    [InlineData("800000666", TipoErrorFuente.RespuestaInvalida)]
    public async Task HU13467_Municipal_ErrorNuncaEsVacio(string numero, TipoErrorFuente tipo)
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var parcial = (await Consultar("municipal", CanalComparendos.MunicipalIdentificacion, numero)).Parciales.Single();
        (parcial.Resultado, parcial.TipoError).Should().Be((ResultadoFuente.Error, tipo));
    }

    [Fact]
    public async Task HU13712_ContratoRenting_PorGrpc_YMideElConsumo()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var r = await Cliente("platform.consultas").ConsultarContratoConductorAsync(
            new ConsultarContratoConductorRequest { Proveedor = "renting", Placa = "LZO227", Fecha = "2026-10-18" },
            new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken);
        (r.Resultado, r.Conductor.NumeroDocumento, r.Conductor.Correo, r.ContactoDesviado).Should()
            .Be((ResultadoContratoConductor.Encontrado, "1020304050", "buzon.pruebas@flitsas.com", true));

        await using var scope = _app!.Services.CreateAsyncScope();
        var consumo = await scope.ServiceProvider.GetRequiredService<ConsultasDb>().Consumos.AsNoTracking().SingleAsync(x => x.Fuente == "contratos", TestContext.Current.CancellationToken);
        (consumo.Proveedor, consumo.Resultado, consumo.TenantId).Should().Be(("renting", "con_datos", _empresa));
    }

    [Fact]
    public async Task GDC19_ContratoRenting_PorGrpc_LlevaLaHoraSinConvertir()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        await Cliente("platform.consultas").ConsultarContratoConductorAsync(
            new ConsultarContratoConductorRequest { Proveedor = "renting", Placa = "LZO227", Fecha = "2026-10-18", Hora = "06:17" },
            new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken);
        _renting.Pedidos[^1].Url.Should().EndWith("offenseDate=2026-10-18T06%3A17%3A00.000Z");
    }

    [Theory]
    [InlineData("6:17")]
    [InlineData("25:00")]
    [InlineData("06:17:00")]
    public async Task GDC19_ContratoRenting_HoraInvalida_NoSaleALaRed(string hora)
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var antes = _renting.Pedidos.Count;
        (await FluentActions.Awaiting(() => Cliente("platform.consultas").ConsultarContratoConductorAsync(
                new ConsultarContratoConductorRequest { Proveedor = "renting", Placa = "LZO227", Fecha = "2026-10-18", Hora = hora },
                new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync)
            .Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
        _renting.Pedidos.Count.Should().Be(antes);
    }

    [Theory]
    [InlineData("otro", "LZO227", "2026-10-18", StatusCode.FailedPrecondition)]
    [InlineData("renting", "", "2026-10-18", StatusCode.InvalidArgument)]
    [InlineData("renting", "LZO227", "18/10/2026", StatusCode.InvalidArgument)]
    public async Task HU13712_ContratoRenting_Validaciones(string proveedor, string placa, string fecha, StatusCode esperado)
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var antes = _renting.Pedidos.Count;
        (await FluentActions.Awaiting(() => Cliente("platform.consultas").ConsultarContratoConductorAsync(
                new ConsultarContratoConductorRequest { Proveedor = proveedor, Placa = placa, Fecha = fecha },
                new Metadata { { "x-flit-tenant-id", _empresa.ToString() } }, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync)
            .Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(esperado);
        _renting.Pedidos.Count.Should().Be(antes, "una petición inválida no sale a la red");
    }

    [Theory]
    [InlineData("5 de Marzo de 2025", "2025-03-05")]
    [InlineData("12 de setiembre del 2024", "2024-09-12")]
    [InlineData("2025-03-05T10:20:00", "2025-03-05")]
    [InlineData("05/03/2025", "2025-03-05")]
    [InlineData("2025-03-05 00:00:00.0", "2025-03-05")]
    [InlineData("31 de Febrero de 2025", null)]
    [InlineData("01/01/2000", null)]
    [InlineData("2000-01-01T00:00:00", null)]
    [InlineData("1 de Enero de 2000", null)]
    [InlineData("02/01/2000", "2000-01-02")]
    [InlineData("ayer", null)]
    public void S9_FechasDeLasFuentes(string texto, string? esperada) => Fuente.Fecha(texto).Should().Be(esperada);

    [Theory]
    [InlineData("604100", "604100.00")]
    [InlineData("604100.00", "604100.00")]
    [InlineData("604.100", "604100.00")]
    [InlineData("$ 1.208.200,50", "1208200.50")]
    [InlineData("abc", null)]
    public void ValoresEnPesos(string texto, string? esperado) => Fuente.PesosDeTexto(texto).Should().Be(esperado);

    private FuentesComparendosService.FuentesComparendosServiceClient Cliente(string scope)
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "consultas",
            Subject = new ClaimsIdentity([new Claim("sub", "svc-comparendos"), new Claim("scope", scope)]),
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });
        var channel = GrpcChannel.ForAddress($"http://localhost:{GrpcPort}", new GrpcChannelOptions { HttpHandler = _app!.GetTestServer().CreateHandler() });
        return new(channel.CreateCallInvoker().Intercept(m =>
        {
            m.Add("authorization", $"Bearer {token}");
            return m;
        }));
    }

    /// <summary>Verifik falsa: el documento decide la respuesta (404, 500, 401, sin lista, vacía o una multa).</summary>
    private sealed class VerifikFalsa : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization!.Parameter.Should().Be("llave-verifik-de-prueba");
            var q = request.RequestUri!.Query;
            static HttpResponseMessage R(HttpStatusCode s, string body) => new(s) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (request.RequestUri.AbsolutePath.EndsWith("/simit/resoluciones", StringComparison.Ordinal))
                return Task.FromResult(q switch
                {
                    _ when q.Contains("800000404", StringComparison.Ordinal) => R(HttpStatusCode.NotFound, "{}"),
                    _ when q.Contains("800000500", StringComparison.Ordinal) => R(HttpStatusCode.InternalServerError, "caído"),
                    _ when q.Contains("800000200", StringComparison.Ordinal) => R(HttpStatusCode.OK, """{"data":{"resoluciones":[]}}"""),
                    _ => R(HttpStatusCode.OK, """
                        {"data":{"resoluciones":[{"estadosResoluciones":"Vigente","fechaComparendo":"28/09/2026","fechaResolucion":"01/10/2026","numeroComparendo":"11001000000041234567",
                          "resoluciones":"R-9","secretarias":"Bogota","fotodeteccion":"S","total":604100,"nombresInfractores":"EMPRESA DE PRUEBA"}]}}
                        """),
                });
            return Task.FromResult(q switch
            {
                _ when q.Contains("800000404", StringComparison.Ordinal) => R(HttpStatusCode.NotFound, "{}"),
                _ when q.Contains("800000500", StringComparison.Ordinal) => R(HttpStatusCode.InternalServerError, "caído"),
                _ when q.Contains("800000401", StringComparison.Ordinal) => R(HttpStatusCode.Unauthorized, "{}"),
                _ when q.Contains("800000999", StringComparison.Ordinal) => R(HttpStatusCode.OK, """{"data":{"otra":1}}"""),
                _ when q.Contains("800000200", StringComparison.Ordinal) => R(HttpStatusCode.OK, """{"data":{"multas":[]}}"""),
                // HU #14756: multa escalada a resolución (cobro coactivo, sin estadoComparendo); idResolucion como número y los demás como texto.
                _ when q.Contains("800000701", StringComparison.Ordinal) => R(HttpStatusCode.OK, """
                    {"data":{"multas":[{"numeroComparendo":"05001000000000000701","placa":"TST201","valor":"344728","valorPagar":"922115","organismoTransito":"Cisneros",
                      "fechaComparendo":"31/07/2016 00:00:00","estadoComparendo":null,"estadoCartera":"Cobro coactivo",
                      "numeroResolucion":"9485","idResolucion":72318935,"idTipoResolucion":"1","fechaResolucion":"07/08/2016 00:00:00"}]}}
                    """),
                // Con resolución y un estado de cartera distinto de «Pendiente»: la resolución no se pierde.
                _ when q.Contains("800000702", StringComparison.Ordinal) => R(HttpStatusCode.OK, """
                    {"data":{"multas":[
                      {"numeroComparendo":"05001000000000000702","valorPagar":100,"estadoCartera":"Pagada","numeroResolucion":"111","idTipoResolucion":2,"fechaResolucion":"01/02/2020"},
                      {"numeroComparendo":"05001000000000000703","valorPagar":200,"estadoCartera":"Acuerdo de pago","numeroResolucion":"222","idTipoResolucion":"3"},
                      {"numeroComparendo":"05001000000000000704","valorPagar":300,"estadoCartera":"Pendiente de pago","numeroResolucion":"  ","idResolucion":null,"idTipoResolucion":"","fechaResolucion":"sin fecha"}]}}
                    """),
                _ => R(HttpStatusCode.OK, """
                    {"data":{"multas":[{"numeroComparendo":"11001000000041234567","placa":"ABC123","valor":580000,"valorPagar":604100,
                      "organismoTransito":"BOGOTA D.C.","fechaComparendo":"28/09/2026","estadoComparendo":null,"estadoCartera":"Pendiente de pago",
                      "infractor":{"tipoDocumento":"NIT","numeroDocumento":"900123456","nombre":"EMPRESA DE PRUEBA","apellido":"S.A.S."},
                      "infracciones":[{"codigoInfraccion":"C29","descripcionInfraccion":"Velocidad","valorInfraccion":604100}]}]}}
                    """),
            });
        }
    }

    /// <summary>SIMIT falso: responde según el documento, con el sobre SOAP que publica el XSD del SIMIT.</summary>
    private sealed class SimitFalso : HttpMessageHandler
    {
        public (string Url, string Cuerpo) Ultimo { get; private set; }

        public int Llamadas { get; private set; }

        private const string Fila = """
            <comparendo>11001000000041234567</comparendo><descInfraccion>Velocidad</descInfraccion><direccionComparendo>CALLE 80</direccionComparendo>
            <documentoIdentidad>900123456</documentoIdentidad><estado>Pendiente</estado><fechaComparendo>2026-09-28 14:35:00.0</fechaComparendo>
            <fechaNotificacion>02/10/2026</fechaNotificacion><fotodeteccion>S</fotodeteccion><infraccion>C29</infraccion><nombre>EMPRESA DE PRUEBA SAS</nombre>
            <placa>abc123</placa><secretaria>Bogota D.C.</secretaria><servicioVehiculo>PARTICULAR</servicioVehiculo><tipoDocumento>4</tipoDocumento>
            <tipoVehiculo>AUTOMOVIL</tipoVehiculo><valor>604100</valor>
            """;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Llamadas++;
            var cuerpo = await request.Content!.ReadAsStringAsync(cancellationToken);
            Ultimo = (request.RequestUri!.ToString(), cuerpo);
            var placa = cuerpo.Contains("WsEstadoCuentaPlaca", StringComparison.Ordinal);
            var op = placa ? "WsEstadoCuentaPlacaResponse" : "WsEstadoCuentaIdentificacionResponse";
            var lista = placa ? "estadoCuentaPlaca" : "estadoCuentaIdentificacion";
            string Sobre(string ret) => $"""<?xml version="1.0"?><S:Envelope xmlns:S="http://schemas.xmlsoap.org/soap/envelope/"><S:Body><ns2:{op} xmlns:ns2="http://Servicios/"><return>{ret}</return></ns2:{op}></S:Body></S:Envelope>""";
            static HttpResponseMessage R(HttpStatusCode s, string body) => new(s) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
            return cuerpo switch
            {
                _ when cuerpo.Contains("800000200", StringComparison.Ordinal) => R(HttpStatusCode.OK, Sobre("<error_Cod>0</error_Cod><error_Desc>SIN ERRORES</error_Desc><estadoCuentaSuspensionLicencia/>")),
                _ when cuerpo.Contains("800000401", StringComparison.Ordinal) => R(HttpStatusCode.OK, Sobre("<error_Cod>1</error_Cod><error_Desc>Usuario no permitido</error_Desc><estadoCuentaSuspensionLicencia/>")),
                _ when cuerpo.Contains("800000777", StringComparison.Ordinal) => R(HttpStatusCode.OK, Sobre("<error_Cod>99</error_Cod><error_Desc>Documento CLAVE123800000777 no autorizado</error_Desc>")),
                _ when cuerpo.Contains("800000666", StringComparison.Ordinal) => R(HttpStatusCode.InternalServerError,
                    """<S:Envelope xmlns:S="http://schemas.xmlsoap.org/soap/envelope/"><S:Body><S:Fault><faultcode>S:Server</faultcode><faultstring>Clave CLAVE123 inválida</faultstring></S:Fault></S:Body></S:Envelope>"""),
                _ when cuerpo.Contains("800000500", StringComparison.Ordinal) => R(HttpStatusCode.BadGateway, "caído"),
                _ when cuerpo.Contains("800000999", StringComparison.Ordinal) => R(HttpStatusCode.OK, "<html>mantenimiento</html>"),
                _ => R(HttpStatusCode.OK, Sobre($"<error_Cod>0</error_Cod><{lista}>{Fila}</{lista}><documento>CLAVE123900123456</documento>")),
            };
        }
    }

    /// <summary>API municipal falsa con el formato de V1: tres municipios (con datos, vacío y caído).</summary>
    private sealed class MunicipalFalsa : HttpMessageHandler
    {
        public Uri? Ultima { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Ultima = request.RequestUri;
            var q = request.RequestUri!.Query;
            static HttpResponseMessage R(HttpStatusCode s, string body) => new(s) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            return Task.FromResult(q switch
            {
                _ when q.Contains("800000500", StringComparison.Ordinal) => R(HttpStatusCode.InternalServerError, "caído"),
                _ when q.Contains("800000999", StringComparison.Ordinal) => R(HttpStatusCode.OK, """{"otra":1}"""),
                _ when q.Contains("800000888", StringComparison.Ordinal) => R(HttpStatusCode.OK, """{"base":[],"detalle":[]}"""),
                _ when q.Contains("800000666", StringComparison.Ordinal) => R(HttpStatusCode.OK, """{"base":[],"error":"caído"}"""),
                _ when q.Contains("800000777", StringComparison.Ordinal) => R(HttpStatusCode.OK, """{"base":[],"detalle":[{"comparendo":"1"}]}"""),
                _ => R(HttpStatusCode.OK, """
                    {"base":[{"documento":"900123456","fuente":"CHIA","estadoRespuesta":"OK"},{"documento":"900123456","fuente":"ZIPAQUIRA","estadoRespuesta":"ok"},
                             {"documento":"900123456","fuente":"SOACHA","estadoRespuesta":"ERROR CONEXION"}],
                     "detalle":[{"documentoConsulta":"900123456","fuenteConsulta":"CHIA","comparendo":"25175000000012345","infraccion":"C14","descInfraccion":"Pico y placa",
                                 "direccionComparendo":"CRA 7","estado":"PENDIENTE","fechaComparendo":"5 de Marzo de 2025","fechaNotificacion":"2025-03-20T00:00:00",
                                 "fotodeteccion":"NO","placa":"xyz987","servicioVehiculo":"PARTICULAR","tipoVehiculo":"AUTOMOVIL","valor":604100},
                                {"documentoConsulta":"111","fuenteConsulta":"CHIA","comparendo":"OTRODOC"}]}
                    """),
            });
        }
    }

    private sealed class Jwks(RsaSecurityKey key) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(key.Rsa.ExportParameters(false)) { KeyId = key.KeyId });
            jwk.Use = "sig";
            jwk.Alg = SecurityAlgorithms.RsaSha256;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { keys = new[] { jwk } })) });
        }
    }
}

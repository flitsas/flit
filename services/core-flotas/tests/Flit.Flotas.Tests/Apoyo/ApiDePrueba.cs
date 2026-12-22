using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Alertas;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Modulos.SoloFlotas;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Flit.Platform.Sdk.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Flit.Flotas.Tests.Apoyo;

/// <summary>
/// La API de Flotas de verdad (<c>Program.Build</c>) con tokens de producto firmados con una llave propia servida como JWKS. Con
/// base: una base efímera en el Postgres de <c>ConnectionStrings__Core</c>, migrada como al arrancar; sin Postgres se omite en
/// local y falla en CI. La suscripción es un doble que la prueba enciende o apaga (por defecto, todas las compañías la tienen).
/// </summary>
public sealed class ApiDePrueba : IAsyncDisposable
{
    public const string Issuer = "https://hub.prueba/";
    public const int GrpcPort = 5995;

    private readonly RsaSecurityKey _llave = new(RSA.Create(2048)) { KeyId = "prueba-flotas" };
    private bool _baseCreada;

    private ApiDePrueba(string baseDeDatos) => BaseDeDatos = baseDeDatos;

    /// <summary>Suscripción de prueba: toda compañía con Flotas activo salvo que la prueba la apague.</summary>
    public ProductosDePrueba Productos { get; } = new(todas: true);

    /// <summary>Comparendos que informa el producto Comparendos (doble de la fuente real, F5).</summary>
    public ComparendosDePrueba Comparendos { get; } = new();

    /// <summary>RUNT que informa core-consultas (doble de la fuente real).</summary>
    public RuntDePrueba Runt { get; } = new();

    public MultasDePrueba Multas { get; } = new();

    public DatosRuntDePrueba DatosRunt { get; } = new();

    public ImpuestoExternoDePrueba ImpuestoExterno { get; } = new();

    /// <summary>Situación del impuesto que informa core-impuestos (doble de la fuente real).</summary>
    public ImpuestosDePrueba Impuestos { get; } = new();

    /// <summary>Señales de comparendos e impuesto que informan los otros productos (doble de la fuente real, F5).</summary>
    public SenalesDePrueba Senales { get; } = new();

    /// <summary>Motivo para omitir la prueba (sin Postgres en local); null si la API está arriba.</summary>
    public string? Omitir { get; private set; }

    public WebApplication App { get; private set; } = null!;

    public string BaseDeDatos { get; }

    public static async Task<ApiDePrueba> ConBaseAsync()
    {
        var enCi = string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__Core");
        if (server is null && enCi)
            throw new InvalidOperationException("CI=true sin ConnectionStrings__Core: en CI las pruebas con base no se omiten.");
        server ??= $"Host=127.0.0.1;Port=5432;Username={Environment.UserName}";
        var api = new ApiDePrueba(new NpgsqlConnectionStringBuilder(server) { Database = $"flit_flo_{Guid.NewGuid():N}"[..30] }.ConnectionString);
        try
        {
            await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync();
            await using var crear = new NpgsqlCommand($"CREATE DATABASE \"{new NpgsqlConnectionStringBuilder(api.BaseDeDatos).Database}\"", admin);
            await crear.ExecuteNonQueryAsync();
            api._baseCreada = true;
        }
        catch (NpgsqlException ex) when (!enCi)
        {
            api.Omitir = $"Postgres no alcanzable: {ex.Message}";
            return api;
        }

        api.App = api.Construir();
        await Program.MigrateAsync(api.App);
        await api.App.StartAsync();
        return api;
    }

    public static Dictionary<string, string?> Configuracion(string baseDeDatos) => new()
    {
        ["ConnectionStrings:Servicio"] = baseDeDatos,
        ["Servicio:MigrateOnStartup"] = "true",
        ["Platform:ServiceClient:ClientSecret"] = "secreto-de-prueba",
        ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
        ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
        ["Platform:Auth:Issuers:0"] = Issuer,
        ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
        [ServicioSettings.GrpcPortKey] = GrpcPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Flotas:Plataforma:RegistrarManifiesto"] = "false",
        ["Flotas:Pilares:Habilitado"] = "true",
            ["Flotas:SoloFlotas:Habilitado"] = "true",
            ["Flotas:Webhooks:Habilitado"] = "true",
            ["Flotas:Webhooks:SondeoSegundos"] = "600",
        // La corrida nocturna se prueba llamándola a mano: el trabajador de fondo no compite por el día.
        [TrabajadorVerificacionNocturna.ClaveTrabajador] = "false",
        // La verificación automática al dar de alta placas consulta el RUNT en segundo plano y alteraría los conteos de estas pruebas.
        [TrabajadorVerificacionInicial.ClaveTrabajador] = "false",
        [TrabajadorAlertasVencimientos.ClaveTrabajador] = "false",
    };

    public HttpClient Anonimo() => App.GetTestClient();

    public HttpClient Cliente(string token)
    {
        var client = App.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Token de producto firmado con la llave del JWKS de prueba: permisos como arreglo JSON y un <c>role_code</c> por rol.</summary>
    public string Token(Guid? empresa = null, IReadOnlyList<string>? permisos = null, string audiencia = ServicioSettings.Codigo, bool superAdmin = false)
    {
        var claims = new List<Claim>
        {
            new("sub", Guid.NewGuid().ToString()),
            new("email", "operador@empresa.test"),
            new("tenant_id", (empresa ?? Guid.NewGuid()).ToString()),
            new("company_name", "Empresa de prueba"),
            new("permissions", JsonSerializer.Serialize(permisos ?? []), JsonClaimValueTypes.JsonArray),
            new("role_code", "admin_flotas"),
        };
        if (superAdmin)
            claims.Add(new Claim("role_code", "SuperAdmin"));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audiencia,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(30),
            SigningCredentials = new SigningCredentials(_llave, SecurityAlgorithms.RsaSha256),
        });
    }

    /// <summary>Contexto de la base efímera con la empresa fijada, para sembrar y leer filas de una compañía.</summary>
    public FlotasDb Contexto(Guid? empresa) =>
        new(new DbContextOptionsBuilder<FlotasDb>().UseNpgsql(BaseDeDatos).Options, new EmpresaDePrueba(empresa));

    public async ValueTask DisposeAsync()
    {
        if (App is not null)
            await App.DisposeAsync();
        if (!_baseCreada)
            return;

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(BaseDeDatos) { Database = "postgres" }.ConnectionString);
        await admin.OpenAsync();
        await using var borrar = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{new NpgsqlConnectionStringBuilder(BaseDeDatos).Database}\" WITH (FORCE)", admin);
        await borrar.ExecuteNonQueryAsync();
    }

    private WebApplication Construir() => Program.Build([], b =>
    {
        b.WebHost.UseTestServer();
        b.Configuration.AddInMemoryCollection(Configuracion(BaseDeDatos));
        b.Services.AddHttpClient(PlatformAuthenticationExtensions.JwksHttpClientName).ConfigurePrimaryHttpMessageHandler(() => new Jwks(_llave));
        b.Services.AddSingleton<IProductosHabilitados>(Productos);
        b.Services.AddSingleton<IFuenteDeComparendos>(Comparendos);
        b.Services.AddSingleton<IFuenteRunt>(Runt);
        b.Services.AddSingleton<IFuenteMultas>(Multas);
        b.Services.AddSingleton<IFuenteDatosRunt>(DatosRunt);
        b.Services.AddSingleton<IFuenteImpuestoExterno>(ImpuestoExterno);
        b.Services.AddSingleton<IFuenteDeImpuestos>(Impuestos);
        b.Services.AddSingleton<IFuentesDeSenales>(Senales);
    });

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

/// <summary>Doble de la suscripción: por defecto toda compañía tiene Flotas activo; <see cref="Apagar"/> suspende una.</summary>
public sealed class ProductosDePrueba(bool todas) : IProductosHabilitados
{
    private readonly HashSet<Guid> _apagadas = [];
    private readonly Dictionary<Guid, IReadOnlySet<string>> _productos = [];

    public void Apagar(Guid empresa) => _apagadas.Add(empresa);

    /// <summary>Los productos que Identidad dice que tiene la compañía (por defecto, solo Flotas); null = Identidad no responde.</summary>
    public void Poner(Guid empresa, params string[] productos) => _productos[empresa] = new HashSet<string>(productos, StringComparer.Ordinal);

    public Task<bool> FlotasHabilitadoAsync(Guid tenant, CancellationToken ct) => Task.FromResult(todas && !_apagadas.Contains(tenant));

    public Task<IReadOnlySet<string>?> ProductosActivosAsync(Guid tenant, CancellationToken ct) =>
        Task.FromResult<IReadOnlySet<string>?>(_productos.TryGetValue(tenant, out var p) ? p : new HashSet<string>(["flotas"], StringComparer.Ordinal));
}

/// <summary>Doble de core-comparendos: los comparendos de las placas que la prueba le cargue.</summary>
public sealed class ComparendosDePrueba : IFuenteDeComparendos
{
    private readonly List<ComparendoDeFlota> _lista = [];

    public void Agregar(string numero, string placa, DateOnly fecha, decimal valor) => _lista.Add(new ComparendoDeFlota(numero, placa, fecha, valor, "Pendiente"));

    /// <summary>Un comparendo que Comparendos marca como pendiente (por pagar) con la situación que informa la fuente, p. ej. «Cobro coactivo».</summary>
    public void AgregarPendiente(string numero, string placa, DateOnly fecha, decimal valor, string situacion) =>
        _lista.Add(new ComparendoDeFlota(numero, placa, fecha, valor, situacion, PendienteSegunFuente: true));

    public void Agregar(string numero, string placa, DateOnly fecha, decimal valor, string situacion, string codigoInfraccion) =>
        _lista.Add(new ComparendoDeFlota(numero, placa, fecha, valor, situacion, codigoInfraccion, "Descripción " + codigoInfraccion));

    /// <summary>La fuente no responde (como core-comparendos caído).</summary>
    public bool Fallo { get; set; }

    /// <summary>Cuántas veces se le preguntó (para probar la caché y el cortacircuitos).</summary>
    public int Llamadas { get; private set; }

    public Task<IReadOnlyList<ComparendoDeFlota>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ComparendoDeFlota>>([.. _lista.Where(k => placas.Contains(k.Placa))]);

    public Task<LecturaDeFuente<ComparendoDeFlota>> LeerAsync(IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        Llamadas++;
        return Task.FromResult(Fallo ? new LecturaDeFuente<ComparendoDeFlota>(true, []) : new LecturaDeFuente<ComparendoDeFlota>(false, [.. _lista.Where(k => placas.Contains(k.Placa))]));
    }
}

/// <summary>Doble de las señales de otros productos: lo que la prueba diga de cada placa.</summary>
public sealed class SenalesDePrueba : IFuentesDeSenales
{
    private readonly Dictionary<string, SenalesDePlaca> _porPlaca = new(StringComparer.Ordinal);

    public void Poner(string placa, SenalesDePlaca senales) => _porPlaca[placa] = senales;

    public Task<IReadOnlyDictionary<string, SenalesDePlaca>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, SenalesDePlaca>>(_porPlaca.Where(p => placas.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));
}

/// <summary>Doble de la verificación en el RUNT: lo que la prueba diga de cada placa; una placa sin respuesta cargada falla como el proveedor caído.</summary>
public sealed class DatosRuntDePrueba : IFuenteDatosRunt
{
    private readonly Dictionary<string, DatosRunt> _porPlaca = new(StringComparer.Ordinal);
    private int _llamadas;

    public bool Disponible => true;

    public int Llamadas => _llamadas;

    public void Poner(string placa, DatosRunt datos) => _porPlaca[placa] = datos;

    public Task<DatosRunt?> ConsultarAsync(string placa, CancellationToken ct)
    {
        Interlocked.Increment(ref _llamadas);
        return Task.FromResult(_porPlaca.GetValueOrDefault(placa));
    }
}

public sealed class ImpuestoExternoDePrueba : IFuenteImpuestoExterno
{
    private readonly List<SolicitudImpuesto> _pedidas = [];

    public bool Disponible => true;

    public IReadOnlySet<string> Soportados { get; set; } = new HashSet<string>(["11"]);

    public ImpuestoExterno Respuesta { get; set; } = new(false, "AL_DIA");

    public IReadOnlyList<SolicitudImpuesto> Pedidas { get { lock (_pedidas) return [.. _pedidas]; } }

    public Task<IReadOnlySet<string>?> DepartamentosSoportadosAsync(CancellationToken ct) => Task.FromResult<IReadOnlySet<string>?>(Soportados);

    public Task<ImpuestoExterno> ConsultarAsync(SolicitudImpuesto solicitud, CancellationToken ct)
    {
        lock (_pedidas)
            _pedidas.Add(solicitud);
        return Task.FromResult(Respuesta);
    }
}

public sealed class MultasDePrueba : IFuenteMultas
{
    private readonly Dictionary<string, MultasDePlaca> _porPlaca = new(StringComparer.Ordinal);
    private int _llamadas;

    public bool Disponible => true;

    public int Llamadas => _llamadas;

    public void Poner(string placa, MultasDePlaca multas) => _porPlaca[placa] = multas;

    public Task<MultasDePlaca> ConsultarAsync(string placa, CancellationToken ct)
    {
        Interlocked.Increment(ref _llamadas);
        return Task.FromResult(_porPlaca.GetValueOrDefault(placa, new MultasDePlaca(false)));
    }
}

public sealed class RuntDePrueba : IFuenteRunt
{
    private readonly Dictionary<string, DocumentosRunt> _porPlaca = new(StringComparer.Ordinal);

    public bool Disponible { get; set; } = true;

    public int Consultas { get; private set; }

    public void Poner(string placa, DocumentosRunt documentos) => _porPlaca[placa] = documentos;

    public Task<DocumentosRunt> ConsultarAsync(string placa, CancellationToken ct)
    {
        Consultas++;
        return Task.FromResult(_porPlaca.GetValueOrDefault(placa) ?? new DocumentosRunt(ResultadosVerificacion.Error, null, null));
    }
}

/// <summary>Doble de core-impuestos: lo que la prueba diga de cada placa.</summary>
public sealed class ImpuestosDePrueba : IFuenteDeImpuestos
{
    private readonly List<ImpuestoDePlaca> _lista = [];

    public void Poner(ImpuestoDePlaca impuesto) => _lista.Add(impuesto);

    public bool Fallo { get; set; }

    public int Llamadas { get; private set; }

    public Task<IReadOnlyList<ImpuestoDePlaca>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ImpuestoDePlaca>>([.. _lista.Where(i => placas.Contains(i.Placa))]);

    public Task<LecturaDeFuente<ImpuestoDePlaca>> LeerAsync(IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        Llamadas++;
        return Task.FromResult(Fallo ? new LecturaDeFuente<ImpuestoDePlaca>(true, []) : new LecturaDeFuente<ImpuestoDePlaca>(false, [.. _lista.Where(i => placas.Contains(i.Placa))]));
    }
}

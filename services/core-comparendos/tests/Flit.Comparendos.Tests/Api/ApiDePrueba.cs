using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Flit.Comparendos.Api;
using Flit.Comparendos.Api.Persistence;
using Flit.Platform.Sdk.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>Quién llama en una prueba: empresa, permisos y si es SuperAdmin. Se arma un token de producto con eso.</summary>
public sealed record UsuarioDePrueba(Guid Empresa, IReadOnlyList<string> Permisos, bool SuperAdmin = false, string Email = "operador@empresa.test")
{
    public Guid Id { get; init; } = Guid.NewGuid();
}

/// <summary>Reloj fijo que las pruebas mueven a voluntad (hoy en Colombia = la fecha dada a las 9:00).</summary>
public sealed class RelojDePrueba : TimeProvider
{
    public DateTimeOffset Ahora { get; set; } = new(2026, 10, 9, 14, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Ahora;

    public void Hoy(DateOnly dia) => Ahora = new DateTimeOffset(dia.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromHours(-5)).ToUniversalTime();

    /// <summary>Fija un instante exacto (p. ej. cerca de la medianoche de Colombia, UTC-5).</summary>
    public void En(DateTimeOffset momento) => Ahora = momento.ToUniversalTime();
}

/// <summary>
/// La API de Comparendos de verdad (Program.Build) sobre un Postgres real con una base efímera, tokens de producto
/// firmados con una llave propia servida como JWKS, y los reemplazos que pida cada clase de prueba. Sin Postgres la
/// prueba se omite en local y falla en CI (mismo criterio que los demás servicios).
/// </summary>
public class ApiDePrueba : IAsyncLifetime
{
    public const string Issuer = "https://hub.prueba/";
    private const int GrpcPort = 5998;
    private readonly RsaSecurityKey _llave = new(RSA.Create(2048)) { KeyId = "prueba-comparendos" };
    private string _database = string.Empty;

    public string? Omitir { get; private set; }
    public WebApplication App { get; private set; } = null!;
    public RelojDePrueba Reloj { get; } = new();

    /// <summary>Fotos de fotomulta por URL; una URL que no esté aquí falla (el aviso sale sin foto).</summary>
    public FotosDePrueba Fotos { get; } = new();

    /// <summary>Empresas de la plataforma con Comparendos encendido (lo que respondería Identidad).</summary>
    public EmpresasDePrueba Empresas { get; } = new();

    /// <summary>La pone en la lista de la plataforma y la registra como la registraría el SuperAdmin.</summary>
    public Task<HttpResponseMessage> RegistrarEmpresaAsync(HttpClient super, Guid id, string nombre, string? nit = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(super);
        Empresas.Agregar(id, nombre, nit);
        return super.PostAsJsonAsync("/api/v1/comparendos/admin/empresas", new { id }, ct);
    }

    /// <summary>Reemplazos de servicios que agregan las clases derivadas (fuentes simuladas, correo, etc.).</summary>
    protected virtual void Reemplazar(IServiceCollection services)
    {
    }

    protected virtual IDictionary<string, string?> Configuracion() => new Dictionary<string, string?>();

    /// <summary>Kestrel real en un puerto libre en vez del TestServer: solo para lo que el TestServer no aplica (límites
    /// de tamaño del cuerpo).</summary>
    protected virtual bool ConKestrel => false;

    public async ValueTask InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__Core") ?? $"Host=127.0.0.1;Port=5432;Username={Environment.UserName}";
        _database = new NpgsqlConnectionStringBuilder(server) { Database = $"flit_cmp_{Guid.NewGuid():N}"[..30] }.ConnectionString;
        try
        {
            await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{new NpgsqlConnectionStringBuilder(_database).Database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
        catch (NpgsqlException ex) when (!string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Omitir = $"Postgres no alcanzable: {ex.Message}";
            return;
        }

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Servicio"] = _database,
            ["Platform:ServiceClient:ClientSecret"] = "secreto",
            ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
            ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
            ["Platform:Auth:Issuers:0"] = Issuer,
            ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
            ["Comparendos:Plataforma:RegistrarManifiesto"] = "false",
            ["Comparendos:Trabajos:Habilitados"] = "false",
            ["Comparendos:Simulacion:Habilitada"] = "true",
            ["Comparendos:DerechosPeticion:UsarCorreosDelDirectorio"] = "true",
            ["Comparendos:Archivos:GuardarEnBase"] = "true",
            [ServicioSettings.GrpcPortKey] = GrpcPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        foreach (var (k, v) in Configuracion())
            settings[k] = v;

        App = Program.Build([], b =>
        {
            if (ConKestrel)
            {
                settings[WebHostDefaults.ServerUrlsKey] = "http://127.0.0.1:0";
                settings[ServicioSettings.GrpcPortKey] = PuertoLibre().ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else
                b.WebHost.UseTestServer();
            b.Configuration.AddInMemoryCollection(settings);
            b.Services.AddHttpClient(PlatformAuthenticationExtensions.JwksHttpClientName).ConfigurePrimaryHttpMessageHandler(() => new Jwks(_llave));
        }, s =>
        {
            s.AddSingleton<TimeProvider>(Reloj);
            s.AddSingleton<Flit.Comparendos.Api.Modulos.Avisos.IDescargaFoto>(Fotos);
            s.AddSingleton<Flit.Comparendos.Api.Plataforma.IEmpresasPlataforma>(Empresas);
            Reemplazar(s);
        });
        await Program.MigrateAsync(App);
        await App.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (Omitir is not null)
            return;

        await App.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        var server = new NpgsqlConnectionStringBuilder(_database) { Database = "postgres" }.ConnectionString;
        await using var admin = new NpgsqlConnection(server);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{new NpgsqlConnectionStringBuilder(_database).Database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    public HttpClient Cliente(UsuarioDePrueba usuario)
    {
        ArgumentNullException.ThrowIfNull(usuario);
        var client = ConKestrel ? ClienteKestrel() : App.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(usuario));
        return client;
    }

    /// <summary>
    /// Token de servicio como el que firmaría Identidad para <c>svc-tramites</c>: <c>sub</c> con prefijo <c>svc-</c>, la audiencia del
    /// servicio y los scopes separados por espacios (HU #14761). Nulos en <paramref name="sub"/> arman un token sin sujeto de servicio.
    /// </summary>
    public string TokenServicio(string scope = "platform.comparendos.metricas", string audiencia = "comparendos", string sub = "svc-tramites") =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audiencia,
            Subject = new ClaimsIdentity([new Claim("sub", sub), new Claim("scope", scope)]),
            Expires = DateTime.UtcNow.AddMinutes(30),
            SigningCredentials = new SigningCredentials(_llave, SecurityAlgorithms.RsaSha256),
        });

    /// <summary>Cliente gRPC de <c>ComparendosService</c> sobre el puerto interno del TestServer.</summary>
    public Flit.Comparendos.Grpc.V1.ComparendosService.ComparendosServiceClient ClienteGrpc() =>
        new(global::Grpc.Net.Client.GrpcChannel.ForAddress($"http://localhost:{GrpcPort}", new global::Grpc.Net.Client.GrpcChannelOptions { HttpHandler = App.GetTestServer().CreateHandler() }));

    /// <summary>Cliente gRPC de <c>ComparendosPlacasService</c> (Flotas, ADR-0102) sobre el puerto interno del TestServer.</summary>
    public Flit.Comparendos.Grpc.V1.ComparendosPlacasService.ComparendosPlacasServiceClient ClienteGrpcPlacas() =>
        new(global::Grpc.Net.Client.GrpcChannel.ForAddress($"http://localhost:{GrpcPort}", new global::Grpc.Net.Client.GrpcChannelOptions { HttpHandler = App.GetTestServer().CreateHandler() }));

    /// <summary>Cliente gRPC de <c>ComparendosAdminService</c> (HU #14778) sobre el puerto interno del TestServer.</summary>
    public Flit.Comparendos.Grpc.V1.ComparendosAdminService.ComparendosAdminServiceClient ClienteGrpcAdmin() =>
        new(global::Grpc.Net.Client.GrpcChannel.ForAddress($"http://localhost:{GrpcPort}", new global::Grpc.Net.Client.GrpcChannelOptions { HttpHandler = App.GetTestServer().CreateHandler() }));

    public HttpClient Anonimo() => ConKestrel ? ClienteKestrel() : App.GetTestClient();

    private static int PuertoLibre()
    {
        using var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    /// <remarks>
    /// Con <c>Expect: 100-continue</c> el cliente espera un segundo por defecto y luego manda el cuerpo igual. Con la máquina ocupada ese
    /// segundo no alcanza: la prueba del tope de carga chocaba con la conexión cerrada en vez de leer el 413.
    /// </remarks>
    private HttpClient ClienteKestrel() => new(new SocketsHttpHandler { Expect100ContinueTimeout = TimeSpan.FromSeconds(60) })
    {
        // Program.Build escucha en todas las interfaces ([::]:puerto): se llama por 127.0.0.1 al puerto asignado.
        BaseAddress = new Uri($"http://127.0.0.1:{new Uri(App.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First().Replace("[::]", "localhost", StringComparison.Ordinal)).Port}"),
        Timeout = TimeSpan.FromMinutes(2),
    };

    public async Task EnDbAsync(Func<ComparendosDb, Task> accion)
    {
        ArgumentNullException.ThrowIfNull(accion);
        await using var scope = App.Services.CreateAsyncScope();
        await accion(scope.ServiceProvider.GetRequiredService<ComparendosDb>());
    }

    public async Task<T> EnDbAsync<T>(Func<ComparendosDb, Task<T>> consulta)
    {
        ArgumentNullException.ThrowIfNull(consulta);
        await using var scope = App.Services.CreateAsyncScope();
        return await consulta(scope.ServiceProvider.GetRequiredService<ComparendosDb>());
    }

    public string Token(UsuarioDePrueba usuario)
    {
        ArgumentNullException.ThrowIfNull(usuario);
        var claims = new List<Claim>
        {
            new("sub", usuario.Id.ToString()),
            new("email", usuario.Email),
            new("role_code", usuario.SuperAdmin ? "SuperAdmin" : "admin_comparendos"),
            new("permissions", JsonSerializer.Serialize(usuario.Permisos), JsonClaimValueTypes.JsonArray),
        };
        // Guid.Empty = usuario sin empresa asignada: el token no lleva tenant_id.
        if (usuario.Empresa != Guid.Empty)
        {
            claims.Add(new("tenant_id", usuario.Empresa.ToString()));
            claims.Add(new("company_name", "Empresa de prueba"));
        }
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "comparendos",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(30),
            SigningCredentials = new SigningCredentials(_llave, SecurityAlgorithms.RsaSha256),
        });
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

public sealed class FotosDePrueba : Flit.Comparendos.Api.Modulos.Avisos.IDescargaFoto
{
    public System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> PorUrl { get; } = new(StringComparer.Ordinal);

    public Task<Flit.Comparendos.Api.Modulos.Correo.AdjuntoCorreo?> DescargarAsync(string url, CancellationToken ct) =>
        Task.FromResult(PorUrl.TryGetValue(url, out var b) ? new Flit.Comparendos.Api.Modulos.Correo.AdjuntoCorreo("foto.jpg", "image/jpeg", b) : null);
}

/// <summary>La lista de empresas de la plataforma, en memoria. <see cref="Caida"/> simula que Identidad no responde.</summary>
public sealed class EmpresasDePrueba : Flit.Comparendos.Api.Plataforma.IEmpresasPlataforma
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Flit.Comparendos.Api.Plataforma.EmpresaPlataforma> _empresas = new();

    public bool Caida { get; set; }

    public void Agregar(Guid id, string nombre, string? nit = null, Flit.Comparendos.Domain.Modelo.CanalCorreo? canal = null) => _empresas[id] = new(id, nombre, nit, canal);

    public Task<IReadOnlyList<Flit.Comparendos.Api.Plataforma.EmpresaPlataforma>?> ListarAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Flit.Comparendos.Api.Plataforma.EmpresaPlataforma>?>(Caida ? null : [.. _empresas.Values]);
}

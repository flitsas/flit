using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Flit.Iruc.Api;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Api.Seguridad;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HU #14839 — alta de servicio: con proveedor existente queda publicado; con proveedor nuevo sin credencial válida no se
/// guarda nada y se informa el motivo. Persistencia contra Postgres real; la credencial se guarda cifrada (HU #14864).
/// </summary>
public sealed class AltaServicioTests : BaseEfimera
{
    private const string Credencial = "k-ALTA-123456-credencial-prueba";
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static AltaServicioHandler Handler(IrucDb db) => new(
        new CatalogoRepositorio(db),
        new CredencialesProveedor(new CifradorCredenciales(CredencialesProveedorTests.Llaves((1, 5)))),
        new FakeTime(Ahora),
        NullLogger<AltaServicioHandler>.Instance);

    private async Task<Guid> ProveedorExistenteAsync()
    {
        await using var db = NuevoContexto();
        var p = Proveedor.Crear("Proveedor existente", "https://api.existente.test", TipoAutenticacion.Bearer, null, "sistema", Ahora);
        await new CatalogoRepositorio(db).AgregarProveedorAsync(p, TestContext.Current.CancellationToken);
        return p.Id;
    }

    private static AltaServicioSolicitud ConProveedorNuevo(string? tipo = "ApiKey", string? credencial = Credencial, string codigo = "NUEVO-1", string nombreProveedor = "Proveedor nuevo") => new()
    {
        Codigo = codigo,
        Nombre = "Servicio nuevo",
        Categoria = "Consultas",
        ProveedorNuevo = new ProveedorNuevoSolicitud { Nombre = nombreProveedor, UrlBase = "https://api.nuevo.test", TipoAutenticacion = tipo, Credencial = credencial },
    };

    [Fact]
    public async Task ProveedorExistente_AlPublicar_ElServicioQuedaEnElCatalogo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var proveedorId = await ProveedorExistenteAsync();

        await using (var db = NuevoContexto())
        {
            var r = await Handler(db).EjecutarAsync(
                new AltaServicioSolicitud { Codigo = "consulta-x", Nombre = "Consulta X", Categoria = "Consultas", ProveedorId = proveedorId }, "admin-1", ct);
            r.Tipo.Should().Be(ResultadoAltaTipo.Publicado);
        }

        await using var lectura = NuevoContexto();
        var guardado = await new CatalogoRepositorio(lectura).ObtenerServicioPorCodigoAsync("CONSULTA-X", ct);
        guardado.Should().NotBeNull();
        guardado!.Estado.Should().Be(EstadoServicio.Activo);
        guardado.ProveedorId.Should().Be(proveedorId);
        guardado.CreadoPor.Should().Be("admin-1");
    }

    [Fact]
    public async Task ProveedorNuevoConCredencialValida_SeGuardaCifrada_YElServicioQuedaPublicado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;

        await using (var db = NuevoContexto())
        {
            var r = await Handler(db).EjecutarAsync(ConProveedorNuevo(), "admin-1", ct);
            r.Tipo.Should().Be(ResultadoAltaTipo.Publicado);
            ServicioRespuestaNoLlevaCredencial(r);
        }

        await using var conexion = new NpgsqlConnection(ConexionBase);
        await conexion.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT p::text FROM iruc.providers p WHERE p.name = 'Proveedor nuevo'", conexion);
        var fila = (string)(await cmd.ExecuteScalarAsync(ct))!;
        fila.Should().NotContain(Credencial);

        await using var lectura = NuevoContexto();
        var servicio = await new CatalogoRepositorio(lectura).ObtenerServicioPorCodigoAsync("NUEVO-1", ct);
        servicio!.Proveedor!.CredencialCifrada.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("ApiKey", null, "proveedorNuevo.credencial", "obligatoria")]
    [InlineData("ApiKey", "   ", "proveedorNuevo.credencial", "obligatoria")]
    [InlineData("Bearer", "corta", "proveedorNuevo.credencial", "corta")]
    [InlineData("Basic", "usuario-sin-dos-puntos-123", "proveedorNuevo.credencial", "usuario:clave")]
    [InlineData("ApiKey", "con\nsalto-de-linea-12345", "proveedorNuevo.credencial", "no permitidos")]
    [InlineData("Ninguna", "algo-que-sobra-1234", "proveedorNuevo.credencial", "no lleva credencial")]
    [InlineData("Inventado", "k-ALTA-123456-credencial-prueba", "proveedorNuevo.tipoAutenticacion", "no válido")]
    public async Task ProveedorNuevoSinCredencialValida_NoSeGuardaNada_YInformaElMotivo(string tipo, string? credencial, string campo, string fragmento)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;

        await using (var db = NuevoContexto())
        {
            var r = await Handler(db).EjecutarAsync(ConProveedorNuevo(tipo, credencial), "admin-1", ct);

            r.Tipo.Should().Be(ResultadoAltaTipo.Invalido);
            r.Errores.Should().ContainKey(campo);
            r.Errores[campo].Should().ContainSingle(m => m.Contains(fragmento, StringComparison.OrdinalIgnoreCase));
            if (credencial is { Length: > 5 })
                string.Join(' ', r.Errores.SelectMany(e => e.Value)).Should().NotContain(credencial.Trim(), "el motivo nunca repite la credencial");
        }

        await using var lectura = NuevoContexto();
        (await lectura.Proveedores.CountAsync(ct)).Should().Be(0, "no se guarda el proveedor");
        (await lectura.Servicios.CountAsync(ct)).Should().Be(0, "no se guarda el servicio");
    }

    [Fact]
    public async Task SinProveedorOConAmbos_SeRechaza()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();

        var ninguno = await Handler(db).EjecutarAsync(new AltaServicioSolicitud { Codigo = "SIN-PROV", Nombre = "n", Categoria = "c" }, "admin-1", ct);
        var ambos = await Handler(db).EjecutarAsync(new AltaServicioSolicitud
        {
            Codigo = "AMBOS", Nombre = "n", Categoria = "c", ProveedorId = Guid.NewGuid(),
            ProveedorNuevo = new ProveedorNuevoSolicitud { Nombre = "x", UrlBase = "https://x.test", TipoAutenticacion = "Ninguna" },
        }, "admin-1", ct);

        ninguno.Errores.Should().ContainKey(AltaServicioHandler.CampoProveedor);
        ambos.Errores.Should().ContainKey(AltaServicioHandler.CampoProveedor);
    }

    [Fact]
    public async Task ProveedorInexistente_NoSePublica()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await using var db = NuevoContexto();

        var r = await Handler(db).EjecutarAsync(
            new AltaServicioSolicitud { Codigo = "X-1", Nombre = "n", Categoria = "c", ProveedorId = Guid.NewGuid() }, "admin-1", TestContext.Current.CancellationToken);

        r.Tipo.Should().Be(ResultadoAltaTipo.Invalido);
        r.Errores.Should().ContainKey("proveedorId");
    }

    [Fact]
    public async Task CodigoDuplicadoConProveedorNuevo_NoDejaElProveedorHuerfano()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using (var db = NuevoContexto())
            (await Handler(db).EjecutarAsync(ConProveedorNuevo(codigo: "REPE", nombreProveedor: "Primero"), "admin-1", ct)).Tipo.Should().Be(ResultadoAltaTipo.Publicado);

        await using (var db = NuevoContexto())
        {
            var r = await Handler(db).EjecutarAsync(ConProveedorNuevo(codigo: "repe", nombreProveedor: "Segundo"), "admin-1", ct);
            r.Tipo.Should().Be(ResultadoAltaTipo.CodigoDuplicado);
            r.Errores.Should().ContainKey("codigo");
        }

        await using var lectura = NuevoContexto();
        (await lectura.Proveedores.Select(p => p.Nombre).ToListAsync(ct)).Should().BeEquivalentTo(["Primero"], "el proveedor Segundo se revirtió con el servicio");
    }

    [Fact]
    public async Task NombreDeProveedorRepetido_SeInformaYNoSeGuarda()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using (var db = NuevoContexto())
            await Handler(db).EjecutarAsync(ConProveedorNuevo(codigo: "UNO", nombreProveedor: "Mismo"), "admin-1", ct);

        await using var db2 = NuevoContexto();
        var r = await Handler(db2).EjecutarAsync(ConProveedorNuevo(codigo: "DOS", nombreProveedor: "Mismo"), "admin-1", ct);

        r.Tipo.Should().Be(ResultadoAltaTipo.ProveedorDuplicado);
        r.Errores.Should().ContainKey("proveedorNuevo.nombre");
    }

    [Fact]
    public void LaSolicitud_NoMuestraLaCredencialAlConvertirseEnTexto()
    {
        var s = ConProveedorNuevo();

        (s.ToString() + s.ProveedorNuevo).Should().NotContain(Credencial);
    }

    private static void ServicioRespuestaNoLlevaCredencial(ResultadoAlta r)
    {
        var json = JsonSerializer.Serialize(CatalogoEndpoints.Respuesta(r.Servicio!, r.Proveedor!));
        json.Should().NotContain(Credencial).And.Contain("\"TieneCredencial\":true");
    }

    private sealed class FakeTime(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }
}

/// <summary>HU #14839 — la política de Super Admin y el 401 anónimo del endpoint de alta (sin base).</summary>
public sealed class PoliticaSuperAdminTests
{
    private static ClaimsPrincipal Usuario(params Claim[] claims) => new(new ClaimsIdentity(claims, "test"));

    [Fact]
    public void SoloUnUsuarioSuperAdmin_Cumple()
    {
        PoliticaSuperAdmin.Cumple(Usuario(new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", "SuperAdmin"))).Should().BeTrue();
        PoliticaSuperAdmin.Cumple(Usuario(new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", "AdminCompany"))).Should().BeFalse();
        PoliticaSuperAdmin.Cumple(Usuario(new Claim("sub", "svc-otro"), new Claim("role", "SuperAdmin"))).Should().BeFalse("un token de servicio no administra el catálogo");
        PoliticaSuperAdmin.Cumple(new ClaimsPrincipal(new ClaimsIdentity())).Should().BeFalse();
    }

    [Fact]
    public async Task SinToken_ElAltaResponde401()
    {
        await using var app = Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Servicio"] = "Host=127.0.0.1;Database=no_se_usa",
                ["Platform:ServiceClient:ClientSecret"] = "secreto-de-prueba",
                ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
                ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
                ["Platform:Auth:Issuers:0"] = "https://hub.prueba/",
                ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
                [ServicioSettings.GrpcPortKey] = "5998",
            });
        });
        await app.StartAsync(TestContext.Current.CancellationToken);

        var r = await app.GetTestClient().PostAsJsonAsync("/api/v1/iruc/catalogo/servicios", new { codigo = "X" }, TestContext.Current.CancellationToken);

        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}

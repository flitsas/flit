using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Integration;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15304 a #15306 — <c>/api/v1/tramites/instances/{id}/quote</c> por HTTP con base real y proveedores de prueba.
/// Uso de ejemplo: <c>POST …/quote { "currentQuoteId": null }</c>.
/// </summary>
[Trait("Feature", "15284")]
public sealed class CotizacionTramiteHttpTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Empresa = HierarchyScenario.X;
    private static readonly Guid Tramite = HierarchyScenario.DraftProcedureOf(Empresa);
    private static readonly string[] Centinelas = ["CENTINELAPLACA", "CENTINELAVIN", "CENTINELANUMERO"];

    private readonly IConsultationProviderChainResolver _vehiculos = Substitute.For<IConsultationProviderChainResolver>();
    private Func<Task<ConsultationResult>> _runt = () => Task.FromResult(Vehiculo());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ConsultationResult Vehiculo() => new(
        "kyverum_runt", "green", [new ConsultationCheck("soat", "SOAT", "ok", "prueba", null)],
        [new HydratedField("vehicle_class", "AUTOMOVIL", null), new HydratedField("plate", "CENTINELAPLACA", null), new HydratedField("vin", "CENTINELAVIN", null)]);

    private WebApplicationFactory<Program> ConProveedoresDePrueba(WebApplicationFactory<Program> original, bool habilitada = true)
    {
        _vehiculos.ConsultAsync(default, null!, null, default).ReturnsForAnyArgs(_ => _runt());
        var multas = Substitute.For<IConsultationProvider>();
        multas.ConsultAsync(null!, default).ReturnsForAnyArgs(new ConsultationResult(
            "verifik_simit", "yellow",
            [new ConsultationCheck("multas", "Multas", "warn", "prueba", null, [new FineDetail("CENTINELANUMERO", null, 10_000m, null, null, null)])], []));
        var proveedores = Substitute.For<IConsultationProviderRegistry>();
        proveedores.Resolve(null!).ReturnsForAnyArgs(multas);
        var avaluos = Substitute.For<IAvaluoSugeridor>();
        avaluos.SugerirAsync(default, default, null!, default).ReturnsForAnyArgs(
            new SuggestedCommercialValue(null, null, [AvaluoResult.Ok("fasecolda", 50_000_000)]));
        return original.WithWebHostBuilder(b => b
            .UseSetting("Cotizacion:Habilitada", habilitada ? "true" : "false")
            .ConfigureTestServices(s =>
            {
                s.AddScoped(_ => _vehiculos);
                s.AddScoped(_ => proveedores);
                s.AddScoped(_ => avaluos);
            }));
    }

    private async Task PrepararAsync()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Core", Fixture.ConnectionString);
        Environment.SetEnvironmentVariable("Database__AutoMigrate", "false");
        Environment.SetEnvironmentVariable("Smtp__Host", string.Empty);
        // Nada de servicios externos: cualquier destino configurado apunta a un puerto local cerrado.
        Environment.SetEnvironmentVariable("FileManager__BaseUrl", "http://127.0.0.1:1/");
        Environment.SetEnvironmentVariable("Kyverum__BaseUrl", "http://127.0.0.1:1/");
        await HierarchyScenario.SeedAsync(Fixture);
        await EjecutarAsync(
            $"""
            INSERT INTO tramites.procedure_instance_commercial (tenant_id, procedure_instance_id, valor_venta) VALUES ('{Empresa}', '{Tramite}', 40000000);
            INSERT INTO tramites.procedure_instance_field_values (tenant_id, procedure_instance_id, field_key, value_text) VALUES ('{Empresa}', '{Tramite}', 'vin', 'VINDEPRUEBA0000001');
            UPDATE tramites.procedure_instances SET consolidado_wizard_vigente = true, consolidado_maestro_vigente = true WHERE id = '{Tramite}';
            """);
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task<T> EscalarAsync<T>(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static HttpClient Cliente(WebApplicationFactory<Program> host, Guid empresa, string rol = "AdminCompany", Guid? cabecera = null, bool conCabecera = true)
    {
        var cliente = host.CreateClient();
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
            [new Claim("sub", HierarchyScenario.UserOf(empresa).ToString()), new Claim("role", rol), new Claim("tenant_id", empresa.ToString())]),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (conCabecera)
            cliente.DefaultRequestHeaders.Add("X-Tenant-Id", (cabecera ?? empresa).ToString());
        return cliente;
    }

    private static string Ruta(Guid tramite) => $"/api/v1/tramites/instances/{tramite}/quote";

    private static async Task<(int Estado, JsonNode? Cuerpo, HttpResponseMessage Respuesta)> LeerAsync(Task<HttpResponseMessage> peticion)
    {
        var respuesta = await peticion;
        var texto = await respuesta.Content.ReadAsStringAsync(Ct);
        return ((int)respuesta.StatusCode, texto.StartsWith('{') ? JsonNode.Parse(texto) : null, respuesta);
    }

    private static Task<(int Estado, JsonNode? Cuerpo, HttpResponseMessage Respuesta)> CotizarAsync(HttpClient cliente, object cuerpo, Guid? tramite = null) =>
        LeerAsync(cliente.PostAsJsonAsync(Ruta(tramite ?? Tramite), cuerpo, Ct));

    [PostgresFact]
    public async Task HU15304_15305_15306_CotizarRecotizarYLeer_SinTocarElTramite()
    {
        await PrepararAsync();
        await using var original = new WebApplicationFactory<Program>();
        await using var host = ConProveedoresDePrueba(original);
        using var cliente = Cliente(host, Empresa);
        var antes = await HuellaDelTramiteAsync();
        var abiertas = new List<long>();
        _runt = async () =>
        {
            abiertas.Add(await TransaccionesAbiertasAsync());
            return Vehiculo();
        };

        var nunca = await LeerAsync(cliente.GetAsync(Ruta(Tramite), Ct));
        nunca.Estado.Should().Be(404);
        nunca.Cuerpo!["error"]!.GetValue<string>().Should().Be("cotizacion_no_encontrada");
        abiertas.Should().BeEmpty("leer no recalcula");

        var primera = await CotizarAsync(cliente, new { currentQuoteId = (Guid?)null, totalCop = 1, tenantId = HierarchyScenario.S, tariffYear = 2020 });
        primera.Estado.Should().Be(200, "respuesta: {0}", primera.Cuerpo);
        primera.Respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();
        primera.Cuerpo!["procedureInstanceId"]!.GetValue<Guid>().Should().Be(Tramite);
        primera.Cuerpo["totalCop"]!.GetValue<long>().Should().NotBe(1, "nada del cuerpo sustituye lo calculado");
        primera.Cuerpo["saleCop"]!.GetValue<long>().Should().Be(40_000_000);
        primera.Cuerpo["lines"]!.AsArray().Should().HaveCount(5);
        primera.Cuerpo["canRequote"]!.GetValue<bool>().Should().BeTrue();

        var leida = await LeerAsync(cliente.GetAsync(Ruta(Tramite), Ct));
        leida.Estado.Should().Be(200);
        leida.Respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();
        JsonNode.DeepEquals(leida.Cuerpo, primera.Cuerpo).Should().BeTrue("se devuelve lo guardado");

        var id = primera.Cuerpo["id"]!.GetValue<Guid>();
        (await CotizarAsync(cliente, new { })).Cuerpo!["error"]!.GetValue<string>().Should().Be("conflicto_concurrencia");
        var segunda = await CotizarAsync(cliente, new { currentQuoteId = id });
        segunda.Estado.Should().Be(200);
        segunda.Cuerpo!["id"]!.GetValue<Guid>().Should().NotBe(id);

        abiertas.Should().Equal([0, 0], "ninguna transacción queda abierta mientras responde el proveedor");
        (await HuellaDelTramiteAsync()).Should().Be(antes, "ni el trámite, ni la venta, ni los campos, ni los consolidados cambian");

        _runt = () => throw new InvalidOperationException("sin servicio");
        var caida = await CotizarAsync(cliente, new { currentQuoteId = segunda.Cuerpo["id"]!.GetValue<Guid>() });
        caida.Estado.Should().Be(503);
        caida.Cuerpo!["error"]!.GetValue<string>().Should().Be("runt_no_disponible");
        caida.Respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();

        await EjecutarAsync($"UPDATE tramites.procedure_instances SET status = 'preparado' WHERE id = '{Tramite}'");
        var congelada = (await LeerAsync(cliente.GetAsync(Ruta(Tramite), Ct))).Cuerpo!;
        congelada["id"]!.GetValue<Guid>().Should().Be(segunda.Cuerpo["id"]!.GetValue<Guid>(), "la caída conservó la vigente");
        congelada["frozenAt"].Should().NotBeNull();
        congelada["canRequote"]!.GetValue<bool>().Should().BeFalse();
        var fuera = await CotizarAsync(cliente, new { currentQuoteId = congelada["id"]!.GetValue<Guid>() });
        fuera.Estado.Should().Be(409);
        fuera.Cuerpo!["error"]!.GetValue<string>().Should().Be("cotizacion_solo_borrador");

        foreach (var centinela in Centinelas)
        {
            (await EscalarAsync<long>(
                $"SELECT count(*) FROM audit.audit_logs WHERE table_name LIKE 'procedure_instance_quote%' AND new_data::text LIKE '%{centinela}%'")).Should().Be(0);
        }
    }

    [PostgresFact]
    public async Task SF14_EnCursoYLimite_ConLaEsperaEnLaCabeceraYEnElCuerpo()
    {
        await PrepararAsync();
        await using var original = new WebApplicationFactory<Program>();
        await using var host = ConProveedoresDePrueba(original);
        using var cliente = Cliente(host, Empresa);
        var espera = new TaskCompletionSource<ConsultationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consultando = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _runt = () =>
        {
            consultando.TrySetResult();
            return espera.Task;
        };

        var enVuelo = CotizarAsync(cliente, new { });
        await consultando.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        var otra = await CotizarAsync(cliente, new { });
        otra.Estado.Should().Be(409);
        otra.Cuerpo!["error"]!.GetValue<string>().Should().Be("cotizacion_en_curso");
        espera.SetResult(Vehiculo());
        var ultima = await enVuelo;
        ultima.Estado.Should().Be(200);

        for (var i = 1; i < 10; i++)
            ultima = await CotizarAsync(cliente, new { currentQuoteId = ultima.Cuerpo!["id"]!.GetValue<Guid>() });
        ultima.Estado.Should().Be(200);
        var once = await CotizarAsync(cliente, new { currentQuoteId = ultima.Cuerpo!["id"]!.GetValue<Guid>() });

        once.Estado.Should().Be(429);
        once.Cuerpo!["error"]!.GetValue<string>().Should().Be("limite_cotizaciones");
        var segundos = once.Cuerpo["retryAfterSeconds"]!.GetValue<int>();
        segundos.Should().BeInRange(1, 3600);
        once.Respuesta.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(segundos));
    }

    [PostgresFact]
    public async Task Accesos_YApagada()
    {
        await PrepararAsync();
        await using var original = new WebApplicationFactory<Program>();
        await using var host = ConProveedoresDePrueba(original);

        using (var anonimo = host.CreateClient())
        {
            (await anonimo.GetAsync(Ruta(Tramite), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await anonimo.PostAsJsonAsync(Ruta(Tramite), new { }, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var ajeno = Cliente(host, HierarchyScenario.S))
        {
            (await LeerAsync(ajeno.GetAsync(Ruta(Tramite), Ct))).Cuerpo!["error"]!.GetValue<string>().Should().Be("tramite_no_encontrado");
            var cotizar = await CotizarAsync(ajeno, new { });
            cotizar.Estado.Should().Be(404);
            cotizar.Cuerpo!["error"]!.GetValue<string>().Should().Be("tramite_no_encontrado");
        }

        using (var superAdmin = Cliente(host, HierarchyScenario.S, "SuperAdmin", conCabecera: false))
        {
            (await LeerAsync(superAdmin.GetAsync(Ruta(Tramite), Ct))).Estado.Should().Be(400);
            (await CotizarAsync(superAdmin, new { })).Estado.Should().Be(400);
        }

        var deLaHija = HierarchyScenario.DraftProcedureOf(HierarchyScenario.C1);
        using (var cabeza = Cliente(host, HierarchyScenario.P))
        {
            (await LeerAsync(cabeza.GetAsync(Ruta(deLaHija), Ct))).Estado.Should().Be(404);
            var cotizar = await CotizarAsync(cabeza, new { }, deLaHija);
            cotizar.Estado.Should().Be(403);
            cotizar.Cuerpo!["error"]!.GetValue<string>().Should().Be("network_write_forbidden");
        }

        _vehiculos.ReceivedCalls().Should().BeEmpty();
        using (var superAdmin = Cliente(host, HierarchyScenario.S, "SuperAdmin", cabecera: Empresa))
            (await CotizarAsync(superAdmin, new { })).Estado.Should().Be(200, "elige la empresa en la cabecera");

        await using var apagado = ConProveedoresDePrueba(original, habilitada: false);
        using var cliente = Cliente(apagado, Empresa);
        var apagada = await CotizarAsync(cliente, new { });
        apagada.Estado.Should().Be(503);
        apagada.Cuerpo!["error"]!.GetValue<string>().Should().Be("cotizacion_no_habilitada");
        (await LeerAsync(cliente.GetAsync(Ruta(Tramite), Ct))).Estado.Should().Be(200, "apagar no oculta lo ya cotizado");
    }

    private Task<string> HuellaDelTramiteAsync() => EscalarAsync<string>(
        $"""
        SELECT (SELECT to_jsonb(i)::text FROM tramites.procedure_instances i WHERE id = '{Tramite}')
            || (SELECT jsonb_agg(c ORDER BY c.id)::text FROM tramites.procedure_instance_commercial c WHERE procedure_instance_id = '{Tramite}')
            || (SELECT jsonb_agg(f ORDER BY f.id)::text FROM tramites.procedure_instance_field_values f WHERE procedure_instance_id = '{Tramite}')
        """);

    /// <summary>Otros procesos del API abren transacciones cortas: solo cuenta la que sigue abierta.</summary>
    private async Task<long> TransaccionesAbiertasAsync()
    {
        long abiertas = 1;
        for (var i = 0; i < 20 && abiertas > 0; i++)
        {
            await Task.Delay(50, Ct);
            abiertas = await EscalarAsync<long>(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid() AND state LIKE 'idle in transaction%'");
        }

        return abiertas;
    }
}

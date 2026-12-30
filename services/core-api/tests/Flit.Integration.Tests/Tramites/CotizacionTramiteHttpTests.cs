using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Flit.Integration.Tests.MarcaBlanca;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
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
public sealed class CotizacionTramiteHttpTests(PostgresDatabaseFixture fixture, HostsPorClase hosts, CotizacionTramiteHttpTests.Dobles dobles)
    : PostgresTestBase(fixture), IClassFixture<HostsPorClase>, IClassFixture<CotizacionTramiteHttpTests.Dobles>
{
    private static readonly Guid Empresa = HierarchyScenario.X;
    private static readonly Guid Tramite = HierarchyScenario.DraftProcedureOf(Empresa);
    private static readonly string[] Centinelas = ["CENTINELAPLACA", "CENTINELAVIN", "CENTINELANUMERO"];

    private readonly Dobles _dobles = dobles.Reiniciar();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ConsultationResult Vehiculo(string clase = "AUTOMOVIL") => new(
        "kyverum_runt", "green", [new ConsultationCheck("soat", "SOAT", "ok", "prueba", null)],
        [new HydratedField("vehicle_class", clase, null), new HydratedField("plate", "CENTINELAPLACA", null), new HydratedField("vin", "CENTINELAVIN", null)]);

    /// <summary>Uno por configuración para toda la clase. Se pide después de <see cref="PrepararAsync"/>, que fija la conexión.</summary>
    private WebApplicationFactory<Program> Host(bool habilitada = true, bool exigirPermisos = false) => hosts.Obtener(
        Fixture,
        new Dictionary<string, string?>
        {
            ["Cotizacion:Habilitada"] = habilitada ? "true" : "false",
            ["Security:ModulePermissionEnforcement:Enabled"] = exigirPermisos ? "true" : "false",
        },
        _dobles.Registrar,
        "cotizacion");

    /// <summary>Proveedores de prueba del host compartido. Cada prueba empieza con las respuestas, las llamadas y los cupos en cero.</summary>
    public sealed class Dobles
    {
        private readonly LimitadoresPorPrueba _limitadores = new();
        private readonly IConsultationProviderRegistry _proveedores = Substitute.For<IConsultationProviderRegistry>();
        private readonly IAvaluoSugeridor _avaluos = Substitute.For<IAvaluoSugeridor>();

        public Dobles()
        {
            Vehiculos.ConsultAsync(default, null!, null, default).ReturnsForAnyArgs(_ => Runt());
            var multas = Substitute.For<IConsultationProvider>();
            multas.ConsultAsync(null!, default).ReturnsForAnyArgs(_ => ResponderAsync(new ConsultationResult(
                "verifik_simit", "yellow",
                [new ConsultationCheck("multas", "Multas", "warn", "prueba", null, [new FineDetail("CENTINELANUMERO", null, 10_000m, null, null, null)])], [])));
            _proveedores.Resolve(null!).ReturnsForAnyArgs(multas);
            _avaluos.SugerirAsync(default, default, null!, default).ReturnsForAnyArgs(
                _ => ResponderAsync(new SuggestedCommercialValue(null, null, [AvaluoResult.Ok("fasecolda", 50_000_000)])));
            Reiniciar();
        }

        public IConsultationProviderChainResolver Vehiculos { get; } = Substitute.For<IConsultationProviderChainResolver>();

        public Func<Task<ConsultationResult>> Runt { get; set; } = null!;

        public Func<Task> AlConsultarLoDemas { get; set; } = null!;

        public Dobles Reiniciar()
        {
            Runt = () => Task.FromResult(Vehiculo());
            AlConsultarLoDemas = () => Task.CompletedTask;
            Vehiculos.ClearReceivedCalls();
            _limitadores.Reiniciar();
            return this;
        }

        public void Registrar(IServiceCollection servicios)
        {
            servicios.AddScoped(_ => Vehiculos);
            servicios.AddScoped(_ => _proveedores);
            servicios.AddScoped(_ => _avaluos);
            _limitadores.Registrar(servicios);
        }

        private async Task<T> ResponderAsync<T>(T respuesta)
        {
            await AlConsultarLoDemas();
            return respuesta;
        }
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

    private static HttpClient Cliente(WebApplicationFactory<Program> host, Guid empresa, string rol = "AdminCompany", Guid? cabecera = null, bool conCabecera = true,
        string? usuario = null, params Claim[] otros)
    {
        var cliente = host.CreateClient();
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", usuario ?? HierarchyScenario.UserOf(empresa).ToString()), new Claim("role", rol),
                new Claim("tenant_id", empresa.ToString()), .. otros,
            ]),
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
        var host = Host();
        using var cliente = Cliente(host, Empresa);
        var antes = await HuellaDelTramiteAsync();
        var abiertas = new System.Collections.Concurrent.ConcurrentQueue<long>();
        _dobles.AlConsultarLoDemas = async () => abiertas.Enqueue(await TransaccionesAbiertasAsync());
        _dobles.Runt = async () =>
        {
            abiertas.Enqueue(await TransaccionesAbiertasAsync());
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

        abiertas.Should().Equal(
            [0, 0, 0, 0, 0, 0], "ninguna transacción queda abierta mientras responden el RUNT, el avalúo y los comparendos, en las dos");
        (await HuellaDelTramiteAsync()).Should().Be(antes, "ni el trámite, ni la venta, ni los campos, ni los consolidados cambian");

        _dobles.Runt = () => throw new InvalidOperationException("sin servicio");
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
    public async Task HU15306_AC1_CambiarLasTarifasYRetirarLaClase_NoCambiaLoCotizado()
    {
        await PrepararAsync();
        var organismo = HierarchyScenario.Ot2;
        var anio = CotizadorCompaniaCalculator.AnioTarifario(DateTimeOffset.UtcNow);
        var clase = Guid.NewGuid();
        const string borrarClase = "DELETE FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized = 'CLASE 15306'; DELETE FROM catalogs.vehicle_tariff_classes WHERE code = 'C15306';";
        await EjecutarAsync(
            $"""
            INSERT INTO catalogs.vehicle_tariff_classes (id, code, name) VALUES ('{clase}', 'C15306', 'Clase 15306');
            INSERT INTO catalogs.runt_vehicle_class_maps (runt_class_normalized, vehicle_tariff_class_id) VALUES ('CLASE 15306', '{clase}');
            INSERT INTO catalogs.ot_tariff_procedure_codes (code, name) VALUES ('P15306', 'x') ON CONFLICT (code) DO NOTHING;
            INSERT INTO admin.company_tariff_years (year) VALUES ({anio});
            INSERT INTO admin.transit_office_tariff_rows (tariff_year, transit_office_id, template_procedure_code, vehicle_tariff_class_id, flit_type_raw,
                procedure_type_id, organism_rights_cop, total_cop, control_status)
                SELECT {anio}, '{organismo}', 'P15306', '{clase}', 'T', procedure_type_id, 300000, 350000, 'OK' FROM tramites.procedure_instances WHERE id = '{Tramite}';
            INSERT INTO admin.transit_office_additional_charges (tariff_year, transit_office_id, concept, concept_normalized, applies, procedures_text, value_type, amount_cop)
                VALUES ({anio}, '{organismo}', 'Estampilla', 'ESTAMPILLA', 'SI', 'MATRICULA', 'FIJO', 25000);
            INSERT INTO admin.company_flit_service_tariffs (tenant_id, tariff_year, procedure_type_id, amount_cop)
                SELECT '{Empresa}', {anio}, procedure_type_id, 80000 FROM tramites.procedure_instances WHERE id = '{Tramite}';
            UPDATE tramites.procedure_instances SET transit_office_id = '{organismo}' WHERE id = '{Tramite}';
            """);
        _dobles.Runt = () => Task.FromResult(Vehiculo("CLASE 15306"));
        try
        {
            var host = Host();
            using var cliente = Cliente(host, Empresa);

            var cotizada = await CotizarAsync(cliente, new { });
            cotizada.Estado.Should().Be(200, "respuesta: {0}", cotizada.Cuerpo);
            cotizada.Cuerpo!["totalCop"]!.GetValue<long>().Should().Be(350_000 + 80_000, "sin comprador, los comparendos quedan no disponibles");
            cotizada.Cuerpo["transitOffice"]!["id"]!.GetValue<Guid>().Should().Be(organismo);
            cotizada.Cuerpo["canonicalClass"]!["code"]!.GetValue<string>().Should().Be("C15306");
            cotizada.Cuerpo["matrix"]!["rows"]!.AsArray().Should().ContainSingle();
            cotizada.Cuerpo["additionalCharges"]!.AsArray().Should().ContainSingle();

            await EjecutarAsync(
                """
                UPDATE admin.transit_office_tariff_rows SET total_cop = 999000, organism_rights_cop = 999000;
                UPDATE admin.transit_office_additional_charges SET amount_cop = 999000, concept = 'Otro';
                UPDATE admin.company_flit_service_tariffs SET amount_cop = 999000;
                UPDATE catalogs.vehicle_tariff_classes SET is_active = false, deleted_at = now() WHERE code = 'C15306';
                """);

            var leida = await LeerAsync(cliente.GetAsync(Ruta(Tramite), Ct));
            leida.Estado.Should().Be(200);
            JsonNode.DeepEquals(leida.Cuerpo, cotizada.Cuerpo).Should().BeTrue("{0} debe ser igual a {1}", leida.Cuerpo, cotizada.Cuerpo);
            _dobles.Vehiculos.ReceivedCalls().Should().ContainSingle("leer no consulta");
        }
        finally
        {
            // Las clases se conservan entre pruebas: esta no puede dejar la suya.
            await Fixture.ResetAsync();
            await EjecutarAsync(borrarClase + " DELETE FROM catalogs.ot_tariff_procedure_codes WHERE code = 'P15306';");
        }
    }

    [PostgresFact]
    public async Task SF14_EnCursoYLimite_ConLaEsperaEnLaCabeceraYEnElCuerpo()
    {
        await PrepararAsync();
        var host = Host();
        using var cliente = Cliente(host, Empresa);
        var espera = new TaskCompletionSource<ConsultationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consultando = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dobles.Runt = () =>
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
        var host = Host();

        using (var anonimo = host.CreateClient())
        {
            (await anonimo.GetAsync(Ruta(Tramite), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await anonimo.PostAsJsonAsync(Ruta(Tramite), new { }, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var ajeno = Cliente(host, HierarchyScenario.S))
            await DebeSer404Async(ajeno, Tramite);
        using (var ajenoConLaCabecera = Cliente(host, HierarchyScenario.S, cabecera: Empresa))
            await DebeSer404Async(ajenoConLaCabecera, Tramite);
        using (var superAdmin = Cliente(host, HierarchyScenario.S, "SuperAdmin"))
            await DebeSer404Async(superAdmin, Tramite);
        using (var organismo = Cliente(host, HierarchyScenario.O, "gestor_tramites_ot", otros: new Claim("entity_type", "TRANSIT_OFFICE")))
            await DebeSer404Async(organismo, HierarchyScenario.DeliveredProcedureOf(HierarchyScenario.C1));

        using (var sinPersona = Cliente(host, Empresa, usuario: "no-es-un-guid"))
        {
            var cotizar = await CotizarAsync(sinPersona, new { });
            cotizar.Estado.Should().Be(401);
            cotizar.Cuerpo!["error"]!.GetValue<string>().Should().Be("actor_requerido");
        }

        using (var cliente = Cliente(host, Empresa))
            (await CotizarAsync(cliente, new { currentQuoteId = "no-es-un-uuid" })).Estado.Should().Be(400);
        using (var superAdmin = Cliente(host, HierarchyScenario.S, "SuperAdmin", conCabecera: false))
        {
            superAdmin.DefaultRequestHeaders.Add("X-Tenant-Id", "no-es-un-uuid");
            (await LeerAsync(superAdmin.GetAsync(Ruta(Tramite), Ct))).Estado.Should().Be(400);
            (await CotizarAsync(superAdmin, new { })).Estado.Should().Be(400);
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

        _dobles.Vehiculos.ReceivedCalls().Should().BeEmpty();
        (await EscalarAsync<long>("SELECT count(*) FROM tramites.procedure_instance_quotes")).Should().Be(0);
        using (var superAdmin = Cliente(host, HierarchyScenario.S, "SuperAdmin", cabecera: Empresa))
            (await CotizarAsync(superAdmin, new { })).Estado.Should().Be(200, "elige la empresa en la cabecera");

        var apagado = Host(habilitada: false, exigirPermisos: true);
        using (var sinVer = Cliente(apagado, Empresa, otros: new Claim("permissions", "traspasos.read")))
        {
            foreach (var negada in new[] { await LeerAsync(sinVer.GetAsync(Ruta(Tramite), Ct)), await CotizarAsync(sinVer, new { }) })
            {
                negada.Estado.Should().Be(403);
                negada.Cuerpo!["code"]!.GetValue<string>().Should().Be("family_permission_denied");
            }
        }

        using var conVer = Cliente(apagado, Empresa, otros: new Claim("permissions", "matriculas.read"));
        var apagada = await CotizarAsync(conVer, new { });
        apagada.Estado.Should().Be(503);
        apagada.Cuerpo!["error"]!.GetValue<string>().Should().Be("cotizacion_no_habilitada");
        (await LeerAsync(conVer.GetAsync(Ruta(Tramite), Ct))).Estado.Should().Be(200, "apagar no oculta lo ya cotizado");
    }

    private static async Task DebeSer404Async(HttpClient cliente, Guid tramite)
    {
        foreach (var respuesta in new[] { await LeerAsync(cliente.GetAsync(Ruta(tramite), Ct)), await CotizarAsync(cliente, new { }, tramite) })
        {
            respuesta.Estado.Should().Be(404);
            respuesta.Cuerpo!["error"]!.GetValue<string>().Should().Be("tramite_no_encontrado");
        }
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

using System.Collections.Concurrent;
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
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15310 — <c>POST /api/v1/admin/plataforma/quote-simulations</c> con base real y proveedores de prueba. Uso de
/// ejemplo: <c>{ "plate": "ABC123", "procedureTypeId": "…", "companyTenantId": "…" }</c>.
/// </summary>
[Trait("Feature", "15286")]
public sealed class SimulacionCotizacionHttpTests(PostgresDatabaseFixture fixture, HostsPorClase hosts, SimulacionCotizacionHttpTests.Dobles dobles)
    : PostgresTestBase(fixture), IClassFixture<HostsPorClase>, IClassFixture<SimulacionCotizacionHttpTests.Dobles>
{
    private const string Ruta = "/api/v1/admin/plataforma/quote-simulations";
    private const string Placa = "ZZC987";
    private const string DocComprador = "CENTINELACOMPRADOR";
    private const string DocVendedor = "CENTINELAVENDEDOR";
    private static readonly Guid Gestora = HierarchyScenario.X;
    private static readonly string[] Centinelas = [Placa, DocComprador, DocVendedor, "CENTINELAVIN", "CENTINELAMULTA", "CENTINELAERROR"];

    private readonly Dobles _dobles = dobles.Reiniciar();
    private Guid _tipo;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ConsultationResult Vehiculo() => new(
        "kyverum_runt", "green", [new ConsultationCheck("soat", "SOAT", "ok", "prueba", null)],
        [
            new HydratedField("vehicle_class", "CLASE 15310", null), new HydratedField("plate", Placa, null),
            new HydratedField("vin", "CENTINELAVIN", null), new HydratedField("transit_office_name", "SECRETARIA DE MOVILIDAD DE MEDELLIN", null),
        ]);

    /// <summary>Uno por configuración para toda la clase. Se pide después de <see cref="PrepararAsync"/>, que fija la conexión.</summary>
    private WebApplicationFactory<Program> Host(bool encendido = true) => hosts.Obtener(
        Fixture,
        new Dictionary<string, string?> { ["Cotizacion:SimuladorHabilitado"] = encendido ? "true" : "false" },
        _dobles.Registrar,
        "simulador");

    /// <summary>
    /// Proveedores de prueba y registro del host compartido. Cada prueba empieza con las respuestas, las llamadas, el registro
    /// y los cupos en cero.
    /// </summary>
    public sealed class Dobles : ILoggerProvider, ILogger
    {
        private readonly LimitadoresPorPrueba _limitadores = new();
        private readonly IConsultationProviderRegistry _proveedores = Substitute.For<IConsultationProviderRegistry>();
        private readonly IAvaluoSugeridor _avaluos = Substitute.For<IAvaluoSugeridor>();
        private readonly ConcurrentQueue<string> _log = new();

        public Dobles()
        {
            Vehiculos.ConsultAsync(default, null!, null, default).ReturnsForAnyArgs(c => Runt(c.ArgAt<CancellationToken>(3)));
            var multas = Substitute.For<IConsultationProvider>();
            multas.ConsultAsync(null!, default).ReturnsForAnyArgs(_ => new ConsultationResult(
                "verifik_simit", "yellow",
                [new ConsultationCheck("multas", "Multas", "warn", "prueba", null, [new FineDetail("CENTINELAMULTA", null, 10_000m, null, null, null)])], []));
            _proveedores.Resolve(null!).ReturnsForAnyArgs(multas);
            _avaluos.SugerirAsync(default, default, null!, default).ReturnsForAnyArgs(
                new SuggestedCommercialValue(null, null, [AvaluoResult.Ok("fasecolda", 50_000_000)]));
            Reiniciar();
        }

        public IConsultationProviderChainResolver Vehiculos { get; } = Substitute.For<IConsultationProviderChainResolver>();

        public Func<CancellationToken, Task<ConsultationResult>> Runt { get; set; } = null!;

        public IReadOnlyCollection<string> Log => _log;

        public Dobles Reiniciar()
        {
            Runt = _ => Task.FromResult(Vehiculo());
            Vehiculos.ClearReceivedCalls();
            _log.Clear();
            _limitadores.Reiniciar();
            return this;
        }

        public void Registrar(IServiceCollection servicios)
        {
            servicios.AddScoped(_ => Vehiculos);
            servicios.AddScoped(_ => _proveedores);
            servicios.AddScoped(_ => _avaluos);
            servicios.AddSingleton<ILoggerProvider>(this);
            _limitadores.Registrar(servicios);
        }

        ILogger ILoggerProvider.CreateLogger(string categoryName) => this;

        void IDisposable.Dispose()
        {
        }

        IDisposable? ILogger.BeginScope<TState>(TState state) => null;

        bool ILogger.IsEnabled(LogLevel logLevel) => true;

        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _log.Enqueue($"[{eventId.Id}] {formatter(state, exception)} {exception}");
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
        _tipo = await EscalarAsync<Guid>("SELECT id FROM tramites.procedure_types WHERE family = 'TRASPASO' AND is_active ORDER BY code LIMIT 1");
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

    private static HttpClient Cliente(WebApplicationFactory<Program> host, Guid empresa, string rol, string? usuario = null, params Claim[] otros)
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
        return cliente;
    }

    private static HttpClient SuperAdmin(WebApplicationFactory<Program> host) => Cliente(host, HierarchyScenario.S, "SuperAdmin");

    private object Cuerpo(string? placa = Placa, object? vin = null) => new
    {
        plate = placa,
        vin,
        procedureTypeId = _tipo,
        companyTenantId = Gestora,
        saleCop = 40_000_000,
        sellerIsNaturalPerson = true,
        buyerDocument = new { type = "PAS", number = DocComprador },
        sellerDocument = new { type = "PAS", number = DocVendedor },
    };

    private static async Task<(int Estado, JsonNode? Cuerpo, string Texto, HttpResponseMessage Respuesta)> SimularAsync(
        HttpClient cliente, object cuerpo, CancellationToken? ct = null)
    {
        var respuesta = await cliente.PostAsJsonAsync(Ruta, cuerpo, ct ?? Ct);
        var texto = await respuesta.Content.ReadAsStringAsync(Ct);
        return ((int)respuesta.StatusCode, texto.StartsWith('{') ? JsonNode.Parse(texto) : null, texto, respuesta);
    }

    private Task<long> RastrosAsync() => EscalarAsync<long>(
        "SELECT count(*) FROM admin.tenant_config_audit_logs WHERE entity_name = 'quote_simulation' AND operation = 'simulate'");

    /// <summary>Filas de todas las tablas de la base.</summary>
    private async Task<Dictionary<string, long>> ConteosAsync()
    {
        var tablas = await EscalarAsync<string[]>(
            "SELECT array_agg(format('%I.%I', schemaname, tablename) ORDER BY 1) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog', 'information_schema')");
        var conteos = new Dictionary<string, long>();
        foreach (var tabla in tablas)
            conteos[tabla] = await EscalarAsync<long>($"SELECT count(*) FROM {tabla}");
        return conteos;
    }

    [PostgresFact]
    public async Task AC1_SG2_CalculaConLasTarifasDeLaGestora_YSoloEscribeElRastro()
    {
        await PrepararAsync();
        var anio = CotizadorCompaniaCalculator.AnioTarifario(DateTimeOffset.UtcNow);
        var clase = Guid.NewGuid();
        const string borrarClase = "DELETE FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized = 'CLASE 15310'; DELETE FROM catalogs.vehicle_tariff_classes WHERE code = 'C15310';";
        await EjecutarAsync(
            $"""
            INSERT INTO catalogs.vehicle_tariff_classes (id, code, name) VALUES ('{clase}', 'C15310', 'Clase 15310');
            INSERT INTO catalogs.runt_vehicle_class_maps (runt_class_normalized, vehicle_tariff_class_id) VALUES ('CLASE 15310', '{clase}');
            INSERT INTO catalogs.ot_tariff_procedure_codes (code, name) VALUES ('P15310', 'x') ON CONFLICT (code) DO NOTHING;
            INSERT INTO admin.company_tariff_years (year) VALUES ({anio});
            INSERT INTO admin.transit_office_tariff_rows (tariff_year, transit_office_id, template_procedure_code, vehicle_tariff_class_id, flit_type_raw,
                procedure_type_id, organism_rights_cop, total_cop, control_status)
                VALUES ({anio}, '{HierarchyScenario.Ot2}', 'P15310', '{clase}', 'T', '{_tipo}', 300000, 350000, 'OK');
            INSERT INTO admin.company_flit_service_tariffs (tenant_id, tariff_year, procedure_type_id, amount_cop) VALUES ('{Gestora}', {anio}, '{_tipo}', 80000);
            """);
        try
        {
            var host = Host();
            using var cliente = SuperAdmin(host);
            var habilitado = await EstaHabilitadoAsync(host);
            var tramite = await SembrarTramiteCotizadoAsync();
            var (antes, tramiteAntes) = (await ConteosAsync(), await HuellaDelTramiteAsync(tramite));

            var (estado, cuerpo, texto, respuesta) = await SimularAsync(cliente, Cuerpo());

            estado.Should().Be(200, "respuesta: {0}", texto);
            respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();
            habilitado.Should().BeTrue("la gestora de la prueba tiene habilitado el organismo del RUNT");
            cuerpo!["totalCop"]!.GetValue<long>().Should().Be(350_000 + 500_000 + 80_000 + 10_000);
            cuerpo["transitOffice"]!["id"]!.GetValue<Guid>().Should().Be(HierarchyScenario.Ot2);
            cuerpo["transitOffice"]!["name"]!.GetValue<string>().Should().NotBeNullOrEmpty();
            cuerpo["canonicalClass"]!["code"]!.GetValue<string>().Should().Be("C15310");
            cuerpo["matrix"]!["rows"]![0]!["cells"]![0]!["used"]!.GetValue<bool>().Should().BeTrue();
            cuerpo["procedureType"]!["id"]!.GetValue<Guid>().Should().Be(_tipo);
            cuerpo["company"]!["id"]!.GetValue<Guid>().Should().Be(Gestora);
            cuerpo["company"]!["name"]!.GetValue<string>().Should().NotBeNullOrEmpty();
            cuerpo["simulatedAt"].Should().NotBeNull();
            foreach (var ausente in new[] { "id", "quotedAt", "frozenAt", "canRequote", "reconciliation", "fines", "procedureInstanceId" })
                cuerpo.AsObject().ContainsKey(ausente).Should().BeFalse(ausente);

            (await HuellaDelTramiteAsync(tramite)).Should().Be(tramiteAntes, "el trámite con la misma placa no cambia, ni su cotización");
            var despues = await ConteosAsync();
            // Del servidor, no de la simulación: su clave de firma al arrancar y el contador de uso de toda la API, que no lleva datos.
            string[] delServidor = ["security.jwt_signing_keys", "analytics.app_usage_events"];
            despues.Where(t => t.Value != antes[t.Key] && !delServidor.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Value - antes[t.Key]).Should().BeEquivalentTo(
                new Dictionary<string, long> { ["admin.tenant_config_audit_logs"] = 1, ["audit.audit_logs"] = 1 },
                "ni trámite, ni radicado, ni cotización, ni campos, ni caché: solo el rastro y la copia que hace su trigger");
        }
        finally
        {
            // Las clases se conservan entre pruebas: esta no puede dejar la suya.
            await Fixture.ResetAsync();
            await EjecutarAsync(borrarClase + " DELETE FROM catalogs.ot_tariff_procedure_codes WHERE code = 'P15310';");
        }
    }

    /// <summary>Un borrador de la misma gestora y con la misma placa, ya cotizado.</summary>
    private async Task<Guid> SembrarTramiteCotizadoAsync()
    {
        var (tramite, cotizacion) = (HierarchyScenario.DraftProcedureOf(Gestora), Guid.NewGuid());
        await EjecutarAsync(
            $"""
            UPDATE tramites.procedure_instances SET plate = '{Placa}' WHERE id = '{tramite}';
            INSERT INTO tramites.procedure_instance_field_values (tenant_id, procedure_instance_id, field_key, value_text) VALUES ('{Gestora}', '{tramite}', 'plate', '{Placa}');
            INSERT INTO tramites.procedure_instance_commercial (tenant_id, procedure_instance_id, valor_venta) VALUES ('{Gestora}', '{tramite}', 1000);
            INSERT INTO tramites.procedure_instance_quotes (id, tenant_id, procedure_instance_id, tariff_year, quoted_at, total_cop)
                VALUES ('{cotizacion}', '{Gestora}', '{tramite}', 2026, now(), 1000);
            INSERT INTO tramites.procedure_instance_quote_lines (tenant_id, quote_id, concept, status, amount_cop, label, sort_order)
                VALUES ('{Gestora}', '{cotizacion}', 'soat', 'calculated', 1000, 'SOAT', 4);
            """);
        (await EscalarAsync<bool>($"SELECT is_current FROM tramites.procedure_instance_quotes WHERE id = '{cotizacion}'")).Should().BeTrue();
        return tramite;
    }

    private Task<string> HuellaDelTramiteAsync(Guid tramite) => EscalarAsync<string>(
        $"""
        SELECT concat_ws('|',
            (SELECT to_jsonb(t) FROM tramites.procedure_instances t WHERE id = '{tramite}'),
            (SELECT jsonb_agg(to_jsonb(f) ORDER BY f.id) FROM tramites.procedure_instance_field_values f WHERE procedure_instance_id = '{tramite}'),
            (SELECT jsonb_agg(to_jsonb(c)) FROM tramites.procedure_instance_commercial c WHERE procedure_instance_id = '{tramite}'),
            (SELECT jsonb_agg(to_jsonb(q) ORDER BY q.id) FROM tramites.procedure_instance_quotes q WHERE procedure_instance_id = '{tramite}'),
            (SELECT jsonb_agg(to_jsonb(l) ORDER BY l.id) FROM tramites.procedure_instance_quote_lines l
                JOIN tramites.procedure_instance_quotes q ON q.id = l.quote_id WHERE q.procedure_instance_id = '{tramite}'))
        """);

    private static async Task<bool> EstaHabilitadoAsync(WebApplicationFactory<Program> host)
    {
        using var alcance = host.Services.CreateScope();
        return await alcance.ServiceProvider.GetRequiredService<ITransitOfficeResolver>().ResolveEnabledByNameAsync(Gestora, "SECRETARIA DE MOVILIDAD DE MEDELLIN", Ct) is not null;
    }

    [PostgresFact]
    public async Task CG2_SG3_SG4_ElRastroDiceQuienYCuando_SinPlacaNiDocumentos_AunqueFalleOSeCorte()
    {
        await PrepararAsync();
        var host = Host();
        using var cliente = SuperAdmin(host);
        cliente.DefaultRequestHeaders.Add("X-Correlation-Id", "correlacion-15310");
        cliente.DefaultRequestHeaders.Add("User-Agent", "navegador-15310");

        var exito = await SimularAsync(cliente, Cuerpo());
        exito.Estado.Should().Be(200, "respuesta: {0}", exito.Texto);
        (await EscalarAsync<string>(
            """
            SELECT concat_ws('|', tenant_id, module, entity_name, operation, result, changed_by, target_entity_type, target_entity_id, user_agent,
                new_value->>'procedureTypeId', new_value->>'buyerDocument', new_value->>'sellerDocument', new_value->>'correlationId',
                (SELECT count(*) FROM jsonb_object_keys(new_value)), old_value)
            FROM admin.tenant_config_audit_logs WHERE entity_name = 'quote_simulation'
            """)).Should().Be(
            $"{Gestora}|tramites|quote_simulation|simulate|success|{HierarchyScenario.UserOf(HierarchyScenario.S)}|COMPANY|{Gestora}|navegador-15310|{_tipo}|true|true|correlacion-15310|4");

        _dobles.Runt = _ => throw new InvalidOperationException($"CENTINELAERROR {Placa}");
        var caida = await SimularAsync(cliente, Cuerpo());
        caida.Estado.Should().Be(503);
        caida.Cuerpo!["error"]!.GetValue<string>().Should().Be("runt_no_disponible");
        (await RastrosAsync()).Should().Be(2);

        using var corte = new CancellationTokenSource();
        var termino = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dobles.Runt = async ct =>
        {
            await corte.CancelAsync();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            finally
            {
                termino.TrySetResult();
            }

            return Vehiculo();
        };
        await FluentActions.Awaiting(() => SimularAsync(cliente, Cuerpo(), corte.Token)).Should().ThrowAsync<OperationCanceledException>();
        await termino.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        (await RastrosAsync()).Should().Be(3, "cortar la petición no borra que se consultó");

        var auditado = await EscalarAsync<string>(
            "SELECT coalesce(string_agg(new_data::text, ' '), '') || (SELECT string_agg(to_jsonb(a)::text, ' ') FROM admin.tenant_config_audit_logs a) FROM audit.audit_logs");
        foreach (var centinela in Centinelas)
        {
            (exito.Texto + caida.Texto).Should().NotContain(centinela);
            auditado.Should().NotContain(centinela);
            _dobles.Log.Where(l => l.Contains(centinela, StringComparison.Ordinal)).Should().BeEmpty();
        }

        _dobles.Log.Should().Contain(l => l.Contains(HierarchyScenario.UserOf(HierarchyScenario.S).ToString(), StringComparison.Ordinal)
            && l.Contains(_tipo.ToString(), StringComparison.Ordinal));
    }

    [PostgresFact]
    public async Task SG4_SiElRastroNoSePuedeGuardar_LaSimulacionSigue_YQuedaElError()
    {
        await PrepararAsync();
        var host = Host();
        using var cliente = SuperAdmin(host);
        const string restriccion = "ck_falla_15310";
        await EjecutarAsync($"ALTER TABLE admin.tenant_config_audit_logs ADD CONSTRAINT {restriccion} CHECK (entity_name <> 'quote_simulation')");
        try
        {
            var respuesta = await SimularAsync(cliente, Cuerpo());

            respuesta.Estado.Should().Be(200, "respuesta: {0}", respuesta.Texto);
            (await RastrosAsync()).Should().Be(0);
            _dobles.Log.Where(l => l.StartsWith("[10678]", StringComparison.Ordinal)).Should().ContainSingle()
                .Which.Should().Contain("quote_simulation").And.Contain(HierarchyScenario.UserOf(HierarchyScenario.S).ToString());
            _dobles.Log.Where(l => Centinelas.Any(c => l.Contains(c, StringComparison.Ordinal))).Should().BeEmpty();
        }
        finally
        {
            await EjecutarAsync($"ALTER TABLE admin.tenant_config_audit_logs DROP CONSTRAINT {restriccion}");
        }
    }

    [PostgresFact]
    public async Task Enmienda3_RastroBloqueado_SigueALosCincoSegundos_YQuedaElErrorConLaGestora()
    {
        await PrepararAsync();
        var host = Host();
        using var cliente = SuperAdmin(host);
        (await SimularAsync(cliente, Cuerpo())).Estado.Should().Be(200, "deja el servidor caliente antes de medir");
        await using var otra = await Fixture.OpenConnectionAsync();
        await using (var bloqueo = await BloquearRastroAsync(otra))
        {
            var reloj = System.Diagnostics.Stopwatch.StartNew();

            var respuesta = await SimularAsync(cliente, Cuerpo()).WaitAsync(TimeSpan.FromSeconds(20), Ct);

            respuesta.Estado.Should().Be(200, "respuesta: {0}", respuesta.Texto);
            reloj.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(4));
        }

        (await RastrosAsync()).Should().Be(1, "el de la primera simulación");
        _dobles.Log.Where(l => l.StartsWith("[15312]", StringComparison.Ordinal)).Should().ContainSingle()
            .Which.Should().Contain(Gestora.ToString()).And.Contain(HierarchyScenario.UserOf(HierarchyScenario.S).ToString());
        _dobles.Log.Where(l => Centinelas.Any(c => l.Contains(c, StringComparison.Ordinal))).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task SG4_CortarMientrasSeGuardaElRastro_NoLoEvita()
    {
        await PrepararAsync();
        var host = Host();
        using var cliente = SuperAdmin(host);
        (await SimularAsync(cliente, Cuerpo())).Estado.Should().Be(200, "deja el servidor caliente antes de medir");
        await using var otra = await Fixture.OpenConnectionAsync();
        using var corte = new CancellationTokenSource();
        await using (var bloqueo = await BloquearRastroAsync(otra))
        {
            var enVuelo = SimularAsync(cliente, Cuerpo(), corte.Token);
            await EsperarAsync(() => EscalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM pg_locks WHERE relation = 'admin.tenant_config_audit_logs'::regclass AND NOT granted)"));
            await corte.CancelAsync();
            // El cliente de prueba no vuelve hasta que el servidor termina: primero se libera la tabla.
            await bloqueo.RollbackAsync(Ct);
            await FluentActions.Awaiting(() => enVuelo).Should().ThrowAsync<OperationCanceledException>();
        }

        (await RastrosAsync()).Should().Be(2, "la petición cortada también queda");
    }

    /// <summary>Otra sesión retiene la tabla del rastro hasta que se libera la transacción.</summary>
    private static async Task<NpgsqlTransaction> BloquearRastroAsync(NpgsqlConnection otra)
    {
        var transaccion = await otra.BeginTransactionAsync(Ct);
        await using var cmd = new NpgsqlCommand("LOCK TABLE admin.tenant_config_audit_logs IN ACCESS EXCLUSIVE MODE", otra, transaccion);
        await cmd.ExecuteNonQueryAsync(Ct);
        return transaccion;
    }

    private static async Task EsperarAsync(Func<Task<bool>> condicion)
    {
        for (var i = 0; i < 100 && !await condicion(); i++)
            await Task.Delay(100, Ct);
        (await condicion()).Should().BeTrue();
    }

    [PostgresFact]
    public async Task SG1_SG6_Accesos_YApagado()
    {
        await PrepararAsync();
        var host = Host();

        using (var anonimo = host.CreateClient())
            (await SimularAsync(anonimo, Cuerpo())).Estado.Should().Be(401);
        foreach (var (empresa, rol, otros) in new (Guid, string, Claim[])[]
                 {
                     (Gestora, "AdminCompany", []), (Gestora, "gestor_tramites", []), (HierarchyScenario.P, "AdminCompany", []),
                     (HierarchyScenario.O, "gestor_tramites_ot", [new Claim("entity_type", "TRANSIT_OFFICE")]),
                 })
        {
            using var cliente = Cliente(host, empresa, rol, otros: otros);
            (await SimularAsync(cliente, Cuerpo())).Estado.Should().Be(403, rol);
            (await SimularAsync(cliente, new { })).Estado.Should().Be(403, "el acceso va antes que la validación");
        }

        using (var sinPersona = Cliente(host, HierarchyScenario.S, "SuperAdmin", usuario: "no-es-un-guid"))
        {
            var respuesta = await SimularAsync(sinPersona, Cuerpo());
            respuesta.Estado.Should().Be(401);
            respuesta.Cuerpo!["error"]!.GetValue<string>().Should().Be("actor_requerido");
        }

        var apagado = Host(encendido: false);
        using (var admin = Cliente(apagado, Gestora, "AdminCompany"))
            (await SimularAsync(admin, Cuerpo())).Estado.Should().Be(403, "el interruptor no dice nada a quien no tiene acceso");
        using (var superAdmin = SuperAdmin(apagado))
        {
            var respuesta = await SimularAsync(superAdmin, Cuerpo());
            respuesta.Estado.Should().Be(503);
            respuesta.Cuerpo!["error"]!.GetValue<string>().Should().Be("cotizacion_no_habilitada");
            respuesta.Respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();
        }

        _dobles.Vehiculos.ReceivedCalls().Should().BeEmpty();
        (await RastrosAsync()).Should().Be(0);

        using var conCabeceraAjena = SuperAdmin(host);
        conCabeceraAjena.DefaultRequestHeaders.Add("X-Tenant-Id", HierarchyScenario.C1.ToString());
        var ignorada = await SimularAsync(conCabeceraAjena, Cuerpo());
        ignorada.Estado.Should().Be(200, "respuesta: {0}", ignorada.Texto);
        ignorada.Cuerpo!["company"]!["id"]!.GetValue<Guid>().Should().Be(Gestora, "manda la gestora del cuerpo, no la cabecera");
    }

    [PostgresFact]
    public async Task SG8_Errores_ConSuCodigoYSuEstado_SinRepetirLoRecibido()
    {
        await PrepararAsync();
        var host = Host();
        using var cliente = SuperAdmin(host);
        var personaNatural = new Guid("00000000-0000-0000-0000-0000000f1171");
        await EjecutarAsync(
            $"INSERT INTO identity.tenants (id, code, legal_name, tax_id, tenant_type, created_at) VALUES ('{personaNatural}', 'IT-PN', 'Persona Natural', '900000001', 'FLIT', now()) ON CONFLICT DO NOTHING;");
        var documento = new { type = "CC", number = "CENTINELA 1" };

        foreach (var (cuerpo, error, campo) in new (object, string, string?)[]
                 {
                     (new { }, "simulacion_requiere_placa", null),
                     (Cuerpo(vin: "CENTINELAVIN"), "simulacion_requiere_placa", null),
                     (Cuerpo("ZZC987\n"), "placa_invalida", null),
                     (Cuerpo("ZZC\u0000987"), "placa_invalida", null),
                     (new { plate = Placa, procedureTypeId = Guid.NewGuid(), companyTenantId = Gestora }, "tipo_no_encontrado", null),
                     (new { plate = Placa, procedureTypeId = _tipo, companyTenantId = Guid.NewGuid() }, "compania_no_encontrada", null),
                     (new { plate = Placa, procedureTypeId = _tipo, companyTenantId = personaNatural }, "compania_no_aplica", null),
                     (new { plate = Placa, procedureTypeId = _tipo, companyTenantId = HierarchyScenario.O }, "compania_no_aplica", null),
                     (new { plate = Placa, procedureTypeId = _tipo, companyTenantId = Gestora, buyerDocument = documento }, "documento_invalido", "buyerDocument"),
                     (new { plate = Placa, procedureTypeId = _tipo, companyTenantId = Gestora, sellerDocument = documento }, "documento_invalido", "sellerDocument"),
                     (new { plate = Placa, procedureTypeId = _tipo, companyTenantId = Gestora, saleCop = long.MaxValue }, "monto_invalido", null),
                 })
        {
            var respuesta = await SimularAsync(cliente, cuerpo);
            respuesta.Estado.Should().Be(422, "{0}: {1}", error, respuesta.Texto);
            respuesta.Cuerpo!["error"]!.GetValue<string>().Should().Be(error);
            respuesta.Cuerpo["field"]?.GetValue<string>().Should().Be(campo);
            respuesta.Cuerpo.AsObject().Should().HaveCount(campo is null ? 1 : 2);
            respuesta.Respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();
        }

        var malTipado = await SimularAsync(cliente, new { plate = Placa, procedureTypeId = "CENTINELAVIN" });
        malTipado.Estado.Should().Be(400);
        malTipado.Texto.Should().NotContain("CENTINELA");
        var ventaEnorme = await SimularAsync(cliente, new { plate = Placa, procedureTypeId = _tipo, companyTenantId = Gestora, saleCop = 1e30 });
        ventaEnorme.Estado.Should().Be(400, "ningún decimal la representa");
        ventaEnorme.Respuesta.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        ventaEnorme.Cuerpo!.AsObject().Select(p => p.Key).Should().Equal("error");
        ventaEnorme.Texto.Should().NotContainEquivalentOf("1E+30").And.NotContain(Placa);
        _dobles.Vehiculos.ReceivedCalls().Should().BeEmpty();
        (await RastrosAsync()).Should().Be(0);

        foreach (var (check, estadoCheck, estado, error) in new[]
                 {
                     ("input", "warn", 422, "documento_propietario_requerido"), ("vehiculo", "fail", 422, "vehiculo_no_encontrado"),
                     ("provider", "error", 503, "runt_no_disponible"),
                 })
        {
            _dobles.Runt = _ => Task.FromResult(new ConsultationResult("x", "red", [new ConsultationCheck(check, check, estadoCheck, "x", null)], []));
            var respuesta = await SimularAsync(cliente, Cuerpo());
            respuesta.Estado.Should().Be(estado);
            respuesta.Cuerpo!["error"]!.GetValue<string>().Should().Be(error);
        }

        _dobles.Log.Where(l => Centinelas.Any(c => l.Contains(c, StringComparison.Ordinal))).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task CG3_SG5_EnCursoYLimite_ConLaEsperaEnLaCabeceraYEnElCuerpo()
    {
        await PrepararAsync();
        var host = Host();
        using var cliente = SuperAdmin(host);
        var espera = new TaskCompletionSource<ConsultationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consultando = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dobles.Runt = _ =>
        {
            consultando.TrySetResult();
            return espera.Task;
        };

        var enVuelo = SimularAsync(cliente, Cuerpo());
        await consultando.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        var otra = await SimularAsync(cliente, Cuerpo());
        otra.Estado.Should().Be(409);
        otra.Cuerpo!["error"]!.GetValue<string>().Should().Be("cotizacion_en_curso");
        espera.SetResult(Vehiculo());
        (await enVuelo).Estado.Should().Be(200);

        for (var i = 1; i < 10; i++)
            (await SimularAsync(cliente, Cuerpo())).Estado.Should().Be(200);
        var once = await SimularAsync(cliente, Cuerpo());

        once.Estado.Should().Be(429);
        once.Cuerpo!["error"]!.GetValue<string>().Should().Be("limite_cotizaciones");
        var segundos = once.Cuerpo["retryAfterSeconds"]!.GetValue<int>();
        segundos.Should().BeInRange(1, 60);
        once.Respuesta.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(segundos));
        (await RastrosAsync()).Should().Be(10);
    }

    [PostgresFact]
    public async Task LaPlantilla_EsLaDelGateway_SinBarraFinal()
    {
        await PrepararAsync();
        var host = Host();

        host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.Contains("quote-simulations", StringComparison.Ordinal))
            .Select(e => e.RoutePattern.RawText).Should().Equal(Ruta);
    }
}

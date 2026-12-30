using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Admin.Domain.Plataforma.FlitService;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Admin.Tests.Plataforma.MontosAnualesTestSupport;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15297 — Super Admin mantiene el servicio FLIT por compañía, tipo y año. Uso de ejemplo:
/// <c>PUT /api/v1/admin/companies/{id}/flit-service-tariffs/2026 { "items": [{ "procedureTypeId": "…", "amountCop": 1, "rowVersion": null }] }</c>.
/// </summary>
public sealed class CompanyFlitServiceTariffTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    /// <summary>Año reservado de esta clase. 2089 no lo crea nadie.</summary>
    private const short Anio = 2091;
    private const short AnioSinCabecera = 2089;
    private const long Maximo = 999_999_999_999;
    private const string PersonaNatural = "00000000-0000-0000-0000-0000000f1171";
    private const string Tabla = "admin.company_flit_service_tariffs";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── AC1 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_AnioNuevoNaceVacio_YSuperAdminCargaPorCompaniaTipoYAnio()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);

        var vacio = await OkAsync(await client.GetAsync(Ruta(e.A), Ct), Ct);
        vacio.GetProperty("tenantId").GetGuid().Should().Be(e.A);
        vacio.GetProperty("companyName").GetString().Should().Be("Gestora A 15297");
        vacio.GetProperty("year").GetInt32().Should().Be(Anio);
        vacio.GetProperty("items").EnumerateArray().Should().NotBeEmpty()
            .And.OnlyContain(i => i.GetProperty("amountCop").ValueKind == JsonValueKind.Null
                && i.GetProperty("rowVersion").ValueKind == JsonValueKind.Null
                && i.GetProperty("updatedAt").ValueKind == JsonValueKind.Null);
        var tipo = Item(vacio, e.Tipo1)!.Value;
        tipo.GetProperty("family").GetString().Should().Be("OTROS");
        tipo.GetProperty("isActive").GetBoolean().Should().BeTrue();
        Item(vacio, e.Inactivo).Should().BeNull("un tipo inactivo sin valor no se ofrece");

        var guardado = await OkAsync(
            await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo1, 85_000, null), (e.Tipo2, 0, null)), Ct), Ct);

        Monto(guardado, e.Tipo1).Should().Be(85_000);
        Monto(guardado, e.Tipo2).Should().Be(0, "0 significa sin costo");
        var releido = await OkAsync(await client.GetAsync(Ruta(e.A), Ct), Ct);
        foreach (var propio in new[] { e.Tipo1, e.Tipo2 })
        {
            Item(releido, propio)!.Value.GetRawText().Should().Be(Item(guardado, propio)!.Value.GetRawText());
            Fecha(guardado, propio).Should().Be(
                await e.Sql.EscalarAsync<DateTime>(
                    $"SELECT created_at FROM {Tabla} WHERE tenant_id = '{e.A}' AND procedure_type_id = '{propio}'", Ct),
                "la creación también es un cambio");
        }

        Item(releido, e.Tipo1)!.Value.GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.String);
        Monto(await OkAsync(await client.GetAsync(Ruta(e.B), Ct), Ct), e.Tipo1).Should().BeNull();
        (await e.Sql.EscalarAsync<long>(
                $"SELECT count(*) FROM {Tabla} WHERE tenant_id = '{e.A}' AND tariff_year = {Anio}", Ct))
            .Should().Be(2);
        (await e.Sql.EscalarAsync<long>(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_schema = 'admin' AND table_name = 'company_flit_service_tariffs' AND column_name LIKE '%transit%'
                """,
                Ct))
            .Should().Be(0, "no depende del organismo");
    }

    [Fact]
    public async Task AC1_CorregirYRetirar_ConLaVersionDeLaRespuesta_YVolverACargar()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);

        var v0 = Version(await PutOkAsync(client, e.A, (e.Tipo1, 1, null)), e.Tipo1);
        var corregido = await PutOkAsync(client, e.A, (e.Tipo1, Maximo, v0));
        Monto(corregido, e.Tipo1).Should().Be(Maximo);
        Fecha(corregido, e.Tipo1).Should().Be(
            await e.Sql.EscalarAsync<DateTime>($"SELECT updated_at FROM {Tabla} WHERE tenant_id = '{e.A}'", Ct));
        var v1 = Version(corregido, e.Tipo1);
        v1.Should().Be(await e.Sql.EscalarAsync<long>($"SELECT row_version FROM {Tabla} WHERE tenant_id = '{e.A}'", Ct));

        var retirado = await PutOkAsync(client, e.A, (e.Tipo1, null, v1));
        Monto(retirado, e.Tipo1).Should().BeNull();
        Monto(await PutOkAsync(client, e.A, (e.Tipo1, 7, null)), e.Tipo1).Should().Be(7);
        (await e.Sql.EscalarAsync<long>($"SELECT count(*) FROM {Tabla} WHERE tenant_id = '{e.A}'", Ct))
            .Should().Be(2, "retirar es borrado lógico");
    }

    [Fact]
    public async Task AC1_TipoInactivo_SeVeSiConservaValor_YSoloSePuedeRetirar()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        await ErrorAsync(await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo1, 1, null), (e.Inactivo, 1, null)), Ct),
            HttpStatusCode.UnprocessableEntity, "tipo_inactivo", 1, Ct);
        await e.Sql.EjecutarAsync(
            $"INSERT INTO {Tabla} (tenant_id, tariff_year, procedure_type_id, amount_cop) VALUES ('{e.A}', {Anio}, '{e.Inactivo}', 5)", Ct);

        var lista = await OkAsync(await client.GetAsync(Ruta(e.A), Ct), Ct);
        Item(lista, e.Inactivo)!.Value.GetProperty("isActive").GetBoolean().Should().BeFalse();
        await ErrorAsync(await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Inactivo, 6, 0)), Ct),
            HttpStatusCode.UnprocessableEntity, "tipo_inactivo", 0, Ct);
        Item(await PutOkAsync(client, e.A, (e.Inactivo, null, 0)), e.Inactivo).Should().BeNull();
    }

    // ── AC2 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_ElMotorRecibeAusencia_SiFaltaElValorDeEsaGestoraTipoOAnio()
    {
        var captura = new CapturaSql();
        await using var conCaptura = CotizacionTestSupport.ConInterceptores(factory, captura);
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(conCaptura);
        var guardado = await PutOkAsync(client, e.A, (e.Tipo1, 85_000, null), (e.Tipo2, 0, null));
        using var scope = conCaptura.Services.CreateScope();
        var motor = scope.ServiceProvider.GetRequiredService<ICompanyFlitServiceTariffRepository>();

        (await motor.FindAmountAsync(e.A, Anio, e.Tipo1, Ct)).Should().Be(new FlitServiceAmount(await FilaAsync(e.Tipo1), 85_000));
        (await motor.FindAmountAsync(e.A, Anio, e.Tipo2, Ct))
            .Should().Be(new FlitServiceAmount(await FilaAsync(e.Tipo2), 0), "0 cargado no es ausencia");
        (await motor.FindAmountAsync(e.A, Anio, e.Inactivo, Ct)).Should().BeNull("sin valor para ese tipo");
        (await motor.FindAmountAsync(e.A, AnioSinCabecera, e.Tipo1, Ct)).Should().BeNull("sin valor para ese año");
        (await motor.FindAmountAsync(e.B, Anio, e.Tipo1, Ct)).Should().BeNull("sin valor para esa compañía");
        await PutOkAsync(client, e.A, (e.Tipo1, null, Version(guardado, e.Tipo1)));
        (await motor.FindAmountAsync(e.A, Anio, e.Tipo1, Ct)).Should().BeNull("retirado");

        captura.Sql.Should().Contain(q => q.Contains("company_flit_service_tariffs", StringComparison.Ordinal))
            .And.NotContain(q => q.Contains("persona_natural", StringComparison.Ordinal));

        Task<Guid> FilaAsync(Guid tipo) =>
            e.Sql.EscalarAsync<Guid>($"SELECT id FROM {Tabla} WHERE tenant_id = '{e.A}' AND procedure_type_id = '{tipo}'", Ct);
    }

    [Fact]
    public async Task AC2_SF1_SoloSuperAdmin_LeeOEscribe()
    {
        await using var e = await Escenario.CrearAsync(factory);
        await SoloSuperAdminAsync(
            factory,
            r => r.Contains("/flit-service-tariffs/", StringComparison.Ordinal),
            2,
            [(HttpMethod.Get, Ruta(e.A), null), (HttpMethod.Put, Ruta(e.A), Lote((e.Tipo1, 1, null)))],
            Ct);
        (await FilasAsync(e, e.A)).Should().Be(0);
    }

    // ── Seguridad ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SF2_SoloCuentaLaCompaniaDeLaRuta()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        await PutOkAsync(client, e.B, (e.Tipo1, 10, null));
        var versionDeB = Version(await PutOkAsync(client, e.B, (e.Tipo1, 11, 0)), e.Tipo1);

        await ErrorAsync(await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo1, 99, versionDeB)), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", 0, Ct);
        await ErrorAsync(await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo1, null, versionDeB)), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", 0, Ct);
        Monto(await OkAsync(await client.GetAsync(Ruta(e.A), Ct), Ct), e.Tipo1).Should().BeNull();

        client.DefaultRequestHeaders.Add("X-Tenant-Id", e.B.ToString());
        await PutOkAsync(client, e.A, (e.Tipo1, 20, null));
        Monto(await OkAsync(await client.GetAsync(Ruta(e.A), Ct), Ct), e.Tipo1).Should().Be(20);
        Monto(await OkAsync(await client.GetAsync(Ruta(e.B), Ct), Ct), e.Tipo1).Should().Be(11);
    }

    [Fact]
    public async Task SF3_SinActorNoEscribe_YCadaPasoDejaSuAutor()
    {
        await using var e = await Escenario.CrearAsync(factory);
        foreach (var sub in CotizacionTestSupport.SubsSinActor)
        {
            using var anonimo = CotizacionTestSupport.Cliente(factory, CotizacionTestSupport.TokenConSub("SuperAdmin", sub));
            await ErrorAsync(await anonimo.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo1, 1, null)), Ct),
                HttpStatusCode.Unauthorized, "actor_requerido", null, Ct);
        }

        (await FilasAsync(e, e.A)).Should().Be(0);

        Guid crea = Guid.NewGuid(), edita = Guid.NewGuid(), retira = Guid.NewGuid();
        long? version = null;
        foreach (var (usuario, monto) in new (Guid, long?)[] { (crea, 1), (edita, 2), (retira, null) })
        {
            using var client = ClienteAdmin(factory, usuario);
            var r = await PutOkAsync(client, e.A, (e.Tipo1, monto, version));
            version = monto is null ? null : Version(r, e.Tipo1);
        }

        var id = await e.Sql.EscalarAsync<Guid>($"SELECT id FROM {Tabla} WHERE tenant_id = '{e.A}'", Ct);
        (await e.Sql.EscalarAsync<string>(
                $"""
                SELECT string_agg(concat_ws('/', new_data->>'created_by', new_data->>'updated_by', new_data->>'deleted_by'), ' ' ORDER BY changed_at)
                FROM audit.audit_logs WHERE table_name = 'company_flit_service_tariffs' AND record_id = '{id}'
                """,
                Ct))
            .Should().Be($"{crea} {crea}/{edita} {crea}/{edita}/{retira}");
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("1000000000000")]
    [InlineData("9223372036854775807")]
    [InlineData("1e40")]
    [InlineData("\"85000\"")]
    [InlineData("true")]
    public async Task SF4_MontoInvalido_422_YNoGuardaNadaDelLote(string monto)
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);

        await ErrorAsync(
            await PutJsonAsync(client, Ruta(e.A),
                $$"""{"items":[{"procedureTypeId":"{{e.Tipo2}}","amountCop":1},{"procedureTypeId":"{{e.Tipo1}}","amountCop":{{monto}}}]}""", Ct),
            HttpStatusCode.UnprocessableEntity, "monto_invalido", 1, Ct);
        (await FilasAsync(e, e.A)).Should().Be(0);
    }

    [Fact]
    public async Task SF4_OmitirElMonto_NoRetiraElValor()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        await PutOkAsync(client, e.A, (e.Tipo1, 5, null));

        await ErrorAsync(
            await PutJsonAsync(client, Ruta(e.A), $$"""{"items":[{"procedureTypeId":"{{e.Tipo1}}","rowVersion":0}]}""", Ct),
            HttpStatusCode.UnprocessableEntity, "monto_invalido", 0, Ct);
        (await FilasAsync(e, e.A)).Should().Be(1);
    }

    [Fact]
    public async Task SF4_LoteVacioExcesivoRepetidoODesconocido_422()
    {
        var captura = new CapturaSql();
        await using var conCaptura = CotizacionTestSupport.ConInterceptores(factory, captura);
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(conCaptura);
        captura.Reiniciar();

        foreach (var vacio in new[] { """{"items":[]}""", "{}" })
            await ErrorAsync(await PutJsonAsync(client, Ruta(e.A), vacio, Ct),
                HttpStatusCode.UnprocessableEntity, "sin_cambios", null, Ct);
        var excesivo = Enumerable.Range(0, 201).Select(_ => (Guid.NewGuid(), (long?)1, (long?)null)).ToArray();
        await ErrorAsync(await client.PutAsJsonAsync(Ruta(e.A), Lote(excesivo), Ct),
            HttpStatusCode.UnprocessableEntity, "limite_elementos", null, Ct);
        captura.Sql.Should().NotContain(q => q.Contains("company_tariff_years", StringComparison.Ordinal)
            || q.Contains("company_flit_service_tariffs", StringComparison.Ordinal), "el tope se revisa antes de tocar la base");

        await ErrorAsync(await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo1, 1, null), (e.Tipo1, 2, null)), Ct),
            HttpStatusCode.UnprocessableEntity, "tipo_duplicado", 1, Ct);
        await ErrorAsync(await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo1, 1, null), (Guid.NewGuid(), 2, null)), Ct),
            HttpStatusCode.UnprocessableEntity, "tipo_no_encontrado", 1, Ct);
        await ErrorAsync(await PutJsonAsync(client, Ruta(e.A), """{"items":[null]}""", Ct),
            HttpStatusCode.UnprocessableEntity, "tipo_no_encontrado", 0, Ct);
        (await FilasAsync(e, e.A)).Should().Be(0);
    }

    [Fact]
    public async Task SF4_LosCamposQueNoSonDelCuerpo_SeIgnoran()
    {
        await using var e = await Escenario.CrearAsync(factory);
        var usuario = Guid.NewGuid();
        using var client = ClienteAdmin(factory, usuario);

        await OkAsync(
            await PutJsonAsync(client, Ruta(e.A),
                $$"""
                {"tenantId":"{{e.B}}","year":2020,"items":[{"procedureTypeId":"{{e.Tipo1}}","amountCop":3,"tenantId":"{{e.B}}",
                 "year":2020,"createdBy":"{{e.B}}","deletedAt":"2020-01-01T00:00:00Z","isCurrent":false}]}
                """, Ct),
            Ct);

        (await FilasAsync(e, e.B)).Should().Be(0);
        (await e.Sql.EscalarAsync<Guid>(
                $"SELECT created_by FROM {Tabla} WHERE tenant_id = '{e.A}' AND tariff_year = {Anio} AND deleted_at IS NULL", Ct))
            .Should().Be(usuario);
    }

    [Fact]
    public async Task SF5_FalloTransitorio_200SoloPorqueLaBaseCambio()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var previo = ClienteAdmin(factory);
        await PutOkAsync(previo, e.A, (e.Tipo1, 1, null));
        var corte = new AccionAntesDeGuardar(
            "company_flit_service_tariffs", EntityState.Modified, AccionAntesDeGuardar.CorteTransitorio);
        await using var conCorte = CotizacionTestSupport.ConInterceptores(factory, corte);
        using var client = ClienteAdmin(conCorte);

        var r = await PutOkAsync(client, e.A, (e.Tipo1, 2, 0), (e.Tipo2, 3, null));

        corte.Disparos.Should().Be(1);
        Monto(r, e.Tipo1).Should().Be(2);
        (await e.Sql.EscalarAsync<decimal>($"SELECT sum(amount_cop) FROM {Tabla} WHERE tenant_id = '{e.A}'", Ct))
            .Should().Be(5);
    }

    [Fact]
    public async Task SF5_DosPutIguales_200Y409_YElLoteEsTodoONada()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        await PutOkAsync(client, e.A, (e.Tipo1, 1, null));

        await ErrorAsync(await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo2, 9, null), (e.Tipo1, 1, null)), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", 1, Ct);
        (await FilasAsync(e, e.A)).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SF5_CarreraConOtraPersona_409SinTextoDePostgres(bool existe)
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var previo = ClienteAdmin(factory);
        if (existe)
            await PutOkAsync(previo, e.A, (e.Tipo1, 1, null));
        var carrera = new AccionAntesDeGuardar(
            "company_flit_service_tariffs",
            existe ? EntityState.Modified : EntityState.Added,
            AccionAntesDeGuardar.CambioAjeno(existe
                ? $"UPDATE {Tabla} SET amount_cop = 50 WHERE tenant_id = '{e.A}'"
                : $"INSERT INTO {Tabla} (tenant_id, tariff_year, procedure_type_id, amount_cop) VALUES ('{e.A}', {Anio}, '{e.Tipo1}', 25), ('{e.A}', {Anio}, '{e.Tipo2}', 25)"));
        await using var conCarrera = CotizacionTestSupport.ConInterceptores(factory, carrera);
        using var client = ClienteAdmin(conCarrera);

        await ErrorAsync(
            await client.PutAsJsonAsync(Ruta(e.A), Lote((e.Tipo2, 2, null), (e.Tipo1, 3, existe ? 0 : null)), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", existe ? 1 : 0, Ct);
        (await e.Sql.EscalarAsync<decimal>($"SELECT sum(amount_cop) FROM {Tabla} WHERE tenant_id = '{e.A}'", Ct))
            .Should().Be(50);
    }

    [Fact]
    public async Task Contrato_CompaniaOAnioQueNoAplican()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var lote = Lote((e.Tipo1, 1, null));

        foreach (var (ruta, status, error) in new[]
                 {
                     (Ruta(Guid.NewGuid()), HttpStatusCode.NotFound, "compania_no_encontrada"),
                     (Ruta(Guid.Parse(PersonaNatural)), HttpStatusCode.UnprocessableEntity, "compania_no_aplica"),
                     (Ruta(e.A, AnioSinCabecera), HttpStatusCode.NotFound, "anio_no_encontrado"),
                     (Ruta(e.A, 2019), HttpStatusCode.UnprocessableEntity, "anio_invalido"),
                     (Ruta(e.A, 2101), HttpStatusCode.UnprocessableEntity, "anio_invalido"),
                 })
        {
            await ErrorAsync(await client.GetAsync(ruta, Ct), status, error, null, Ct);
            await ErrorAsync(await client.PutAsJsonAsync(ruta, lote, Ct), status, error, null, Ct);
        }
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private static string Ruta(Guid tenant, int anio = Anio) => $"/api/v1/admin/companies/{tenant}/flit-service-tariffs/{anio}";

    private static object Lote(params (Guid Tipo, long? Monto, long? Version)[] items) =>
        new { items = items.Select(i => new { procedureTypeId = i.Tipo, amountCop = i.Monto, rowVersion = i.Version }) };

    private static async Task<JsonElement> PutOkAsync(
        HttpClient client, Guid tenant, params (Guid Tipo, long? Monto, long? Version)[] items) =>
        await OkAsync(await client.PutAsJsonAsync(Ruta(tenant), Lote(items), Ct), Ct);

    private static JsonElement? Item(JsonElement year, Guid tipo) =>
        year.GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("procedureTypeId").GetGuid() == tipo)
            .Select(i => (JsonElement?)i)
            .SingleOrDefault();

    private static long? Monto(JsonElement year, Guid tipo) =>
        Item(year, tipo)!.Value.GetProperty("amountCop") is { ValueKind: JsonValueKind.Number } m ? m.GetInt64() : null;

    private static DateTime Fecha(JsonElement year, Guid tipo) =>
        Item(year, tipo)!.Value.GetProperty("updatedAt").GetDateTimeOffset().UtcDateTime;

    private static long Version(JsonElement year, Guid tipo) => Item(year, tipo)!.Value.GetProperty("rowVersion").GetInt64();

    private static Task<long> FilasAsync(Escenario e, Guid tenant) =>
        e.Sql.EscalarAsync<long>($"SELECT count(*) FROM {Tabla} WHERE tenant_id = '{tenant}'", Ct);

    /// <summary>Dos compañías, dos tipos activos y uno inactivo propios de la prueba; se borran al terminar.</summary>
    private sealed class Escenario(SqlDirecto sql) : IAsyncDisposable
    {
        public SqlDirecto Sql { get; } = sql;
        public Guid A { get; } = Guid.NewGuid();
        public Guid B { get; } = Guid.NewGuid();
        public Guid Tipo1 { get; } = Guid.NewGuid();
        public Guid Tipo2 { get; } = Guid.NewGuid();
        public Guid Inactivo { get; } = Guid.NewGuid();

        public static async Task<Escenario> CrearAsync(WebApplicationFactory<Program> factory)
        {
            var e = new Escenario(SqlDirecto.De(factory));
            var sufijo = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            await e.Sql.EjecutarAsync(
                $"""
                INSERT INTO admin.company_tariff_years (year) VALUES ({Anio}) ON CONFLICT (year) DO NOTHING;
                INSERT INTO identity.tenants (id, legal_name, tax_id, tenant_type, is_active, created_at) VALUES
                    ('{e.A}', 'Gestora A 15297', 'A{sufijo}', 'RENTING', true, now()),
                    ('{e.B}', 'Gestora B 15297', 'B{sufijo}', 'RENTING', true, now());
                INSERT INTO tramites.procedure_types (id, code, name, family, is_active) VALUES
                    ('{e.Tipo1}', 'T1_{sufijo}', 'Tipo 1 15297', 'OTROS', true),
                    ('{e.Tipo2}', 'T2_{sufijo}', 'Tipo 2 15297', 'OTROS', true),
                    ('{e.Inactivo}', 'T3_{sufijo}', 'Tipo 3 15297', 'OTROS', false);
                """,
                Ct);
            return e;
        }

        public async ValueTask DisposeAsync() =>
            await Sql.EjecutarAsync(
                $"""
                DELETE FROM {Tabla} WHERE tenant_id IN ('{A}', '{B}');
                DELETE FROM tramites.procedure_types WHERE id IN ('{Tipo1}', '{Tipo2}', '{Inactivo}');
                DELETE FROM identity.tenants WHERE id IN ('{A}', '{B}');
                DELETE FROM admin.company_tariff_years WHERE year = {Anio};
                """,
                CancellationToken.None);
    }
}

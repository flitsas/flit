using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Admin.Tests.Companies;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Admin.Tests.Plataforma.OrganismoDePrueba;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15316 — crear, editar y retirar a mano los cobros adicionales de un organismo y año
/// (contrato §2.4). Año reservado: 2082. Uso de ejemplo: POST
/// <c>/api/v1/admin/transit-offices/{id}/tariffs/2082/additional-charges</c>.
/// </summary>
public sealed class OtAdditionalChargesTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const short Anio = 2082;

    private readonly WebApplicationFactory<Program> _factory;

    public OtAdditionalChargesTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient SuperAdmin(Guid? usuario = null) => CotizacionTestSupport.Cliente(
        _factory,
        usuario is { } id ? TestTokenFactory.CreateSuperAdminToken(id) : TestTokenFactory.CreateToken("SuperAdmin"));

    private Task<OrganismoDePrueba> OrganismoAsync() => CrearAsync(_factory, Anio, Ct);

    private static string Ruta(OrganismoDePrueba ot, JsonElement cobro) => $"{ot.Cobros}/{cobro.GetProperty("id").GetGuid()}";

    private static long Version(JsonElement cobro) => cobro.GetProperty("rowVersion").GetInt64();

    [Fact]
    public async Task AC3_CrearEditarYRetirar_ConQuienYCuando_YElRetiradoQuedaEnHistorial()
    {
        await using var ot = await OrganismoAsync();
        var (crea, edita, retira) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        using var creador = SuperAdmin(crea);
        using var editor = SuperAdmin(edita);
        using var retirador = SuperAdmin(retira);

        var alta = await creador.PostAsJsonAsync(ot.Cobros, Cobro(("concept", "  Derechos   municipales "), ("applies", " si ")), Ct);
        var creado = await JsonAsync(alta, HttpStatusCode.Created, Ct);
        alta.Headers.Location!.ToString().Should().Be(Ruta(ot, creado));
        creado.GetProperty("concept").GetString().Should().Be("Derechos municipales");
        creado.GetProperty("applies").GetString().Should().Be("SI");
        creado.GetProperty("amountCop").GetInt64().Should().Be(58_600);
        creado.GetProperty("vehicleClassCode").GetString().Should().Be("TODAS");
        creado.GetProperty("isNotice").GetBoolean().Should().BeTrue();
        creado.GetProperty("origin").GetString().Should().Be("manual");

        var editado = await JsonAsync(
            await editor.PutAsJsonAsync(Ruta(ot, creado), Cobro(("amountCop", 60_000), ("rowVersion", Version(creado))), Ct),
            HttpStatusCode.OK, Ct);
        editado.GetProperty("amountCop").GetInt64().Should().Be(60_000);
        Version(editado).Should().BeGreaterThan(Version(creado));

        var lista = await JsonAsync(await creador.GetAsync(ot.Cobros, Ct), HttpStatusCode.OK, Ct);
        lista.GetProperty("transitOfficeId").GetGuid().Should().Be(ot.Id);
        lista.GetProperty("transitOfficeName").GetString().Should().Be(ot.Nombre);
        lista.GetProperty("transitOfficeCode").GetString().Should().Be(ot.Codigo);
        lista.GetProperty("year").GetInt32().Should().Be(Anio);
        lista.GetProperty("items").EnumerateArray().Single().GetRawText().Should().Be(editado.GetRawText());

        (await retirador.DeleteAsync($"{Ruta(ot, editado)}?rowVersion={Version(editado)}", Ct))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ot.CobrosVigentesAsync(creador, Ct)).Should().BeEmpty();
        (await ot.EscalarAsync<long>(
                """
                SELECT COUNT(*) FROM admin.transit_office_additional_charges
                WHERE id = @p0 AND NOT is_current AND created_by = @p1 AND updated_at IS NOT NULL
                  AND retired_at IS NOT NULL AND retired_by = @p2 AND retired_by_import_id IS NULL AND amount_cop = 60000
                """,
                Ct, creado.GetProperty("id").GetGuid(), crea, retira))
            .Should().Be(1, "se retira, no se borra");
        (await ot.EscalarAsync<string>(
                """
                SELECT string_agg(action::text || ':' || COALESCE(new_data->>'updated_by', '-') || ':' || (new_data->>'amount_cop'), ' ' ORDER BY changed_at)
                FROM audit.audit_logs WHERE table_name = 'transit_office_additional_charges' AND record_id = @p0
                """,
                Ct, creado.GetProperty("id").GetGuid()))
            .Should().Be($"I:-:58600 U:{edita}:60000 U:{retira}:60000", "SP-18: la auditoría conserva el valor anterior y quién lo cambió");
    }

    [Fact]
    public async Task AC3_ElCobroRetirado_LiberaSuIdentidad_YNoSePuedeVolverATocar()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var primero = await ot.CrearCobroAsync(client, Cobro(), Ct);
        await client.DeleteAsync($"{Ruta(ot, primero)}?rowVersion={Version(primero)}", Ct);
        await ot.CrearCobroAsync(client, Cobro(), Ct);

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, primero), Cobro(("rowVersion", 1)), Ct),
            HttpStatusCode.NotFound, "cobro_no_encontrado", Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.DeleteAsync($"{Ruta(ot, primero)}?rowVersion=1", Ct),
            HttpStatusCode.NotFound, "cobro_no_encontrado", Ct);
    }

    [Fact]
    public async Task ConversionesDelCobro_TasaClaseYNoAplica()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var carro = await ot.EscalarAsync<Guid>("SELECT id FROM catalogs.vehicle_tariff_classes WHERE code = 'CARRO'", Ct);

        var tasa = await ot.CrearCobroAsync(client, Cobro(
            ("valueType", "PORCENTAJE_AVALUO"), ("amountCop", null), ("rate", 0.015m), ("vehicleTariffClassId", carro)), Ct);
        tasa.GetProperty("rate").GetDecimal().Should().Be(0.015m);
        tasa.GetProperty("vehicleClassCode").GetString().Should().Be("CARRO");

        var noAplica = await ot.CrearCobroAsync(client, Cobro(("concept", "Papelería"), ("applies", "NO_APLICA"), ("amountCop", 500)), Ct);
        noAplica.GetProperty("amountCop").ValueKind.Should().Be(JsonValueKind.Null);
        noAplica.GetProperty("isNotice").GetBoolean().Should().BeFalse();

        var sinValor = await ot.CrearCobroAsync(client, Cobro(("concept", "Facturación"), ("amountCop", null), ("proceduresText", null)), Ct);
        sinValor.GetProperty("amountCop").ValueKind.Should().Be(JsonValueKind.Null, "AC2: sin valor, no en cero");
        sinValor.GetProperty("isNotice").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task CobroQueAplicaConImporteOTasaEnCero_ConservaElCero()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CrearCobroAsync(client, Cobro(("concept", "Importe"), ("amountCop", 0)), Ct);
        await ot.CrearCobroAsync(
            client, Cobro(("concept", "Tasa"), ("valueType", "PORCENTAJE_AVALUO"), ("amountCop", null), ("rate", 0)), Ct);

        var cobros = (await ot.CobrosVigentesAsync(client, Ct)).ToDictionary(c => c.GetProperty("concept").GetString()!);
        cobros["Importe"].GetProperty("amountCop").GetInt64().Should().Be(0, "cero es un valor, no una ausencia");
        cobros["Tasa"].GetProperty("rate").GetDecimal().Should().Be(0);
        cobros.Values.Should().OnlyContain(c => c.GetProperty("isNotice").GetBoolean());
    }

    public static TheoryData<string, string, object?> Invalidos => new()
    {
        { "concepto_obligatorio", "concept", "  " },
        { "concepto_obligatorio", "concept", null },
        { "concepto_reservado", "concept", "retencion  EN la Fuente (1%)" },
        { "aplica_invalido", "applies", "QUIZAS" },
        { "aplica_invalido", "applies", null },
        { "tipo_valor_invalido", "valueType", "GRATIS" },
        { "tipo_valor_invalido", "valueType", null },
        { "valor_invalido", "amountCop", -1 },
        { "valor_invalido", "amountCop", 1_000_000_000_000 },
        { "valor_invalido", "rate", 0.5 },
        { "clase_desconocida", "vehicleTariffClassId", "3f9f8f2e-0000-4000-8000-000000000001" },
        { "texto_demasiado_largo", "concept", new string('a', 121) },
        { "texto_demasiado_largo", "proceduresText", new string('a', 301) },
        { "texto_demasiado_largo", "observation", new string('a', 501) },
    };

    [Theory]
    [MemberData(nameof(Invalidos))]
    public async Task AC7_DatosInvalidos_422ConSuCodigo_AlCrearYAlEditar(string error, string campo, object? valor)
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var creado = await ot.CrearCobroAsync(client, Cobro(), Ct);
        var antes = await ot.VigenteAsync(Ct);

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PostAsJsonAsync(ot.Cobros, Cobro((campo, valor)), Ct), HttpStatusCode.UnprocessableEntity, error, Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, creado), Cobro((campo, valor), ("rowVersion", Version(creado))), Ct),
            HttpStatusCode.UnprocessableEntity, error, Ct);
        (await ot.VigenteAsync(Ct)).Should().Be(antes);
    }

    [Theory]
    [InlineData("PORCENTAJE_AVALUO", null, 1.01)]
    [InlineData("PORCENTAJE_AVALUO", null, -0.1)]
    [InlineData("PORCENTAJE_AVALUO", null, 0.0000001)]
    [InlineData("PORCENTAJE_AVALUO", 5000, null)]
    [InlineData("SEGUN_LIQUIDACION", 5000, null)]
    [InlineData("SEGUN_LIQUIDACION", null, 0.1)]
    [InlineData("POR_ANIO", null, 0.1)]
    public async Task AC7_ValorQueNoCorrespondeAlTipo_422(string tipo, int? importe, double? tasa)
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PostAsJsonAsync(ot.Cobros, Cobro(("valueType", tipo), ("amountCop", importe), ("rate", tasa)), Ct),
            HttpStatusCode.UnprocessableEntity, "valor_invalido", Ct);
    }

    [Fact]
    public async Task AC7_CobroRepetido_409_AunqueCambienTildesYMayusculas_YTambienAlEditar()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CrearCobroAsync(client, Cobro(("concept", "Señalización")), Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PostAsJsonAsync(ot.Cobros, Cobro(("concept", "SENALIZACION"), ("proceduresText", "TRASPASOS")), Ct),
            HttpStatusCode.Conflict, "cobro_duplicado", Ct);

        var otro = await ot.CrearCobroAsync(client, Cobro(("concept", "Papelería")), Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, otro), Cobro(("concept", "señalizacion"), ("rowVersion", Version(otro))), Ct),
            HttpStatusCode.Conflict, "cobro_duplicado", Ct);
    }

    [Fact]
    public async Task VersionAusenteOVieja_422Y409_SinCambiarNada()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var creado = await ot.CrearCobroAsync(client, Cobro(), Ct);
        var ruta = Ruta(ot, creado);
        var antes = await ot.VigenteAsync(Ct);

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(ruta, Cobro(), Ct), HttpStatusCode.UnprocessableEntity, "row_version_obligatorio", Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.DeleteAsync(ruta, Ct), HttpStatusCode.UnprocessableEntity, "row_version_obligatorio", Ct);
        var vieja = Version(creado) + 7;
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(ruta, Cobro(("amountCop", 1), ("rowVersion", vieja)), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(ruta, Cobro(("rowVersion", vieja)), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.DeleteAsync($"{ruta}?rowVersion={vieja}", Ct), HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
        (await ot.VigenteAsync(Ct)).Should().Be(antes);

        // Guardar lo mismo no escribe: ni versión nueva ni origen editado.
        (await JsonAsync(await client.PutAsJsonAsync(ruta, Cobro(("rowVersion", Version(creado))), Ct), HttpStatusCode.OK, Ct))
            .GetRawText().Should().Be(creado.GetRawText());
        (await ot.VigenteAsync(Ct)).Should().Be(antes);
    }

    [Fact]
    public async Task EditarUnCobroImportado_LoMarcaImportEdited()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(
            client,
            OtTariffXlsxBuilder.VariasHojas(
                OtTariffXlsxBuilder.HojaOrganismo(
                    OtTariffXlsxBuilder.Texto(ot.Codigo), OtTariffXlsxBuilder.Numero("2082"), OtTariffXlsxBuilder.Texto("SI")),
                OtTariffXlsxBuilder.HojaTarifas(OtTariffXlsxBuilder.Fila()),
                OtTariffXlsxBuilder.HojaCobros(OtTariffXlsxBuilder.Cobro(
                    "Papelería", "SI", "", "TODAS", "FIJO", OtTariffXlsxBuilder.Numero("1000")))),
            Ct);
        var importado = (await ot.CobrosVigentesAsync(client, Ct)).Single();
        importado.GetProperty("origin").GetString().Should().Be("import");
        var editado = await JsonAsync(
            await client.PutAsJsonAsync(
                Ruta(ot, importado), Cobro(("concept", "Papelería"), ("amountCop", 2_000), ("rowVersion", Version(importado))), Ct),
            HttpStatusCode.OK, Ct);
        editado.GetProperty("origin").GetString().Should().Be("import_edited");
    }

    [Fact]
    public async Task SP4_DosAltasSimultaneasCon199_SoloEntraUna()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.SqlAsync(
            """
            INSERT INTO admin.transit_office_additional_charges
                (id, tariff_year, transit_office_id, concept, concept_normalized, applies, procedures_text, value_type, origin)
            SELECT gen_random_uuid(), @p0, @p1, 'COBRO ' || g, 'COBRO ' || g, 'SI', '', 'FIJO', 'manual' FROM generate_series(1, 199) g
            """,
            Ct, ot.Anio, ot.Id);

        var respuestas = await Task.WhenAll(
            client.PostAsJsonAsync(ot.Cobros, Cobro(("concept", "Uno")), Ct),
            client.PostAsJsonAsync(ot.Cobros, Cobro(("concept", "Dos")), Ct));
        respuestas.Select(r => r.StatusCode).Should()
            .BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity]);
        await CotizacionTestSupport.EsperarErrorAsync(
            respuestas.Single(r => r.StatusCode != HttpStatusCode.Created), HttpStatusCode.UnprocessableEntity, "limite_cobros", Ct);
        (await ot.ContarAsync("transit_office_additional_charges", "is_current", Ct)).Should().Be(200);
    }

    [Fact]
    public async Task SP10_CobroDeOtroOrganismoODeOtroAnio_404_YQuedaIgual()
    {
        await using var ot = await OrganismoAsync();
        await using var otro = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.SqlAsync("INSERT INTO admin.company_tariff_years (year) VALUES (2083) ON CONFLICT (year) DO NOTHING", Ct);
        var creado = await ot.CrearCobroAsync(client, Cobro(), Ct);
        var antes = await ot.VigenteAsync(Ct);
        var id = creado.GetProperty("id").GetGuid();

        foreach (var ajena in new[] { otro.Cobros, ot.RutaDe(2083) + "/additional-charges" })
        {
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PutAsJsonAsync($"{ajena}/{id}", Cobro(("amountCop", 1), ("rowVersion", Version(creado))), Ct),
                HttpStatusCode.NotFound, "cobro_no_encontrado", Ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.DeleteAsync($"{ajena}/{id}?rowVersion={Version(creado)}", Ct),
                HttpStatusCode.NotFound, "cobro_no_encontrado", Ct);
        }

        (await ot.VigenteAsync(Ct)).Should().Be(antes);

        // Un cobro de una vista previa todavía no existe para la edición.
        await ot.SqlAsync(
            "UPDATE admin.transit_office_additional_charges SET is_current = false WHERE transit_office_id = @p0", Ct, ot.Id);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, creado), Cobro(("amountCop", 1), ("rowVersion", Version(creado) + 1)), Ct),
            HttpStatusCode.NotFound, "cobro_no_encontrado", Ct);
    }

    [Fact]
    public async Task OrganismoOAnioInexistentes_404_YAnioFueraDeRango_422()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var sinOrganismo = $"/api/v1/admin/transit-offices/{Guid.NewGuid()}/tariffs/{Anio}/additional-charges";
        foreach (var (ruta, estado, error) in new[]
                 {
                     (sinOrganismo, HttpStatusCode.NotFound, "organismo_no_encontrado"),
                     (ot.RutaDe(2081) + "/additional-charges", HttpStatusCode.NotFound, "anio_no_encontrado"),
                     (ot.RutaDe(1999) + "/additional-charges", HttpStatusCode.UnprocessableEntity, "anio_invalido"),
                     (ot.RutaDe(70_000) + "/additional-charges", HttpStatusCode.UnprocessableEntity, "anio_invalido"),
                 })
        {
            await CotizacionTestSupport.EsperarErrorAsync(await client.GetAsync(ruta, Ct), estado, error, Ct);
            await CotizacionTestSupport.EsperarErrorAsync(await client.PostAsJsonAsync(ruta, Cobro(), Ct), estado, error, Ct);
        }
    }

    [Fact]
    public async Task SP14_LosCamposCalculadosDelCliente_SeIgnoran()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var intruso = Guid.NewGuid();
        var creado = await ot.CrearCobroAsync(client, Cobro(
            ("id", intruso), ("origin", "import"), ("importId", intruso), ("isCurrent", false), ("isNotice", false),
            ("transitOfficeId", intruso), ("createdBy", intruso)), Ct);
        creado.GetProperty("id").GetGuid().Should().NotBe(intruso);
        creado.GetProperty("origin").GetString().Should().Be("manual");
        (await ot.ContarAsync("transit_office_additional_charges", $"is_current AND import_id IS NULL AND created_by <> '{intruso}'", Ct)).Should().Be(1);
    }

    [Fact]
    public async Task SP15_TextosConFormulasYHtml_SeGuardanTalCual_YSinCaracteresNulos()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var cobro = await ot.CrearCobroAsync(client, Cobro(
            ("concept", "=HYPERLINK(\"x\")\0"), ("proceduresText", "<b>x</b>"), ("observation", "@SUM(1)\0")), Ct);
        cobro.GetProperty("concept").GetString().Should().Be("=HYPERLINK(\"x\")");
        cobro.GetProperty("proceduresText").GetString().Should().Be("<b>x</b>");
        cobro.GetProperty("observation").GetString().Should().Be("@SUM(1)");
    }

    [Fact]
    public async Task SP18_SinActorValido_401YNoEscribe()
    {
        await using var ot = await OrganismoAsync();
        using var superAdmin = SuperAdmin();
        var creado = await ot.CrearCobroAsync(superAdmin, Cobro(), Ct);
        var antes = await ot.VigenteAsync(Ct);
        foreach (var sub in CotizacionTestSupport.SubsSinActor)
        {
            using var client = CotizacionTestSupport.Cliente(_factory, CotizacionTestSupport.TokenConSub("SuperAdmin", sub));
            HttpResponseMessage[] respuestas =
            [
                await client.PostAsJsonAsync(ot.Cobros, Cobro(("concept", "Otro")), Ct),
                await client.PutAsJsonAsync(Ruta(ot, creado), Cobro(("amountCop", 1), ("rowVersion", Version(creado))), Ct),
                await client.DeleteAsync($"{Ruta(ot, creado)}?rowVersion={Version(creado)}", Ct),
            ];
            foreach (var respuesta in respuestas)
                await CotizacionTestSupport.EsperarErrorAsync(respuesta, HttpStatusCode.Unauthorized, "actor_requerido", Ct);
        }

        (await ot.VigenteAsync(Ct)).Should().Be(antes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorteTransitorioAlCrear_ReintentaSinDuplicarNiFallar(bool despuesDeAplicado)
    {
        await using var ot = await OrganismoAsync();
        var corte = new CorteEnElCommit(despuesDeAplicado, "transit_office_additional_charges");
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, corte);
        using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
        await ot.CrearCobroAsync(client, Cobro(), Ct);
        corte.Disparos.Should().Be(1, "el corte debe haber ocurrido");
        (await ot.ContarAsync("transit_office_additional_charges", "is_current", Ct)).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorteTransitorioAlEditarYRetirar_NoRespondeUnConflictoFalso(bool despuesDeAplicado)
    {
        await using var ot = await OrganismoAsync();
        using var sinCortes = SuperAdmin();
        var creado = await ot.CrearCobroAsync(sinCortes, Cobro(), Ct);

        var corte = new CorteEnElCommit(despuesDeAplicado, "transit_office_additional_charges");
        await using (var factory = CotizacionTestSupport.ConInterceptores(_factory, corte))
        {
            using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
            creado = await JsonAsync(
                await client.PutAsJsonAsync(Ruta(ot, creado), Cobro(("amountCop", 7), ("rowVersion", Version(creado))), Ct),
                HttpStatusCode.OK, Ct);
            corte.Disparos.Should().Be(1);
        }

        corte = new CorteEnElCommit(despuesDeAplicado, "transit_office_additional_charges");
        await using (var factory = CotizacionTestSupport.ConInterceptores(_factory, corte))
        {
            using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
            (await client.DeleteAsync($"{Ruta(ot, creado)}?rowVersion={Version(creado)}", Ct))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            corte.Disparos.Should().Be(1);
        }
    }

    [Fact]
    public async Task DosAltasIgualesALaVez_201Y409()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var respuestas = await Task.WhenAll(
            client.PostAsJsonAsync(ot.Cobros, Cobro(), Ct), client.PostAsJsonAsync(ot.Cobros, Cobro(), Ct));
        respuestas.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);
    }

    [Fact]
    public async Task EdicionAjenaEntreLeerYGuardar_409()
    {
        await using var ot = await OrganismoAsync();
        using var superAdmin = SuperAdmin();
        var creado = await ot.CrearCobroAsync(superAdmin, Cobro(), Ct);
        var carrera = new AccionAntesDeGuardar(
            "transit_office_additional_charges",
            EntityState.Modified,
            AccionAntesDeGuardar.CambioAjeno(
                $"UPDATE admin.transit_office_additional_charges SET observation = 'ajena' WHERE transit_office_id = '{ot.Id}'"));
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, carrera);
        using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, creado), Cobro(("amountCop", 1), ("rowVersion", Version(creado))), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
    }
}

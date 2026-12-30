using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Admin.Tests.Companies;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static Flit.Admin.Tests.Plataforma.OrganismoDePrueba;
using Libro = Flit.Admin.Tests.Plataforma.OtTariffXlsxBuilder;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15317 — crear, editar y retirar a mano filas del tarifario de un organismo y año (contrato §2.2) y
/// vista previa obsoleta (§3.7). Año reservado: 2085. Uso de ejemplo: POST
/// <c>/api/v1/admin/transit-offices/{id}/tariffs/2085/rows</c>.
/// </summary>
public sealed class OtTariffRowWriteTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const short Anio = 2085;
    private const string Opciones = "/api/v1/admin/plataforma/ot-tariff-options";
    private const string Tabla = "transit_office_tariff_rows";

    private readonly WebApplicationFactory<Program> _factory;

    public OtTariffRowWriteTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient SuperAdmin(Guid? usuario = null) => CotizacionTestSupport.Cliente(
        _factory,
        usuario is { } id ? TestTokenFactory.CreateSuperAdminToken(id) : TestTokenFactory.CreateToken("SuperAdmin"));

    private Task<OrganismoDePrueba> OrganismoAsync() => CrearAsync(_factory, Anio, Ct);

    // ── AC1 crear ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_CrearEnUnAnioSinFilas_QuedaVigenteManualConSumaYControl_YCotiza()
    {
        await using var ot = await OrganismoAsync();
        var quien = Guid.NewGuid();
        using var client = SuperAdmin(quien);

        var alta = await client.PostAsJsonAsync(Filas(ot), await FilaAsync(ot, ("procedureName", " ")), Ct);
        var creada = await JsonAsync(alta, HttpStatusCode.Created, Ct);

        alta.Headers.Location!.ToString().Should().Be(Ruta(ot, creada));
        Texto(creada, "templateProcedureCode").Should().Be("TRASPASO");
        Texto(creada, "procedureName").Should().Be("Traspaso", "vacío = nombre del catálogo");
        Texto(creada, "variant").Should().BeEmpty();
        Texto(creada, "vehicleClassCode").Should().Be("CARRO");
        Texto(creada, "origin").Should().Be("manual");
        Texto(creada, "controlStatus").Should().Be("OK");
        creada.GetProperty("conceptsSumCop").GetInt64().Should().Be(120_000);
        creada.GetProperty("cuplCop").ValueKind.Should().Be(JsonValueKind.Null, "sin enviar = NO APLICA");
        creada.GetProperty("procedureTypeId").ValueKind.Should().Be(JsonValueKind.String);
        creada.GetProperty("isQuotable").GetBoolean().Should().BeTrue();
        creada.GetProperty("flitTypeRecognized").GetBoolean().Should().BeTrue();
        creada.GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.Null);
        (await CotizarAsync(ot)).Should().Be(120_000);

        var lista = await JsonAsync(await client.GetAsync(ot.Base, Ct), HttpStatusCode.OK, Ct);
        Texto(lista, "transitOfficeName").Should().Be(ot.Nombre);
        Texto(lista, "transitOfficeCode").Should().Be(ot.Codigo);
        lista.GetProperty("items").EnumerateArray().Single().GetRawText().Should().Be(creada.GetRawText());
        (await ot.ContarAsync(Tabla, $"is_current AND created_by = '{quien}' AND import_id IS NULL", Ct)).Should().Be(1);
    }

    [Theory]
    [InlineData("  Bloque 1 ", "TRASPASO_STANDARD", 120_000L, "VARIANTE", "OK")]
    [InlineData("Bloque 1", null, 120_000L, "VARIANTE", "OK")]
    [InlineData(null, "SIN TIPO ACTIVO", 120_000L, "SIN TIPO ACTIVO", "OK")]
    [InlineData("", "TRASPASO_STANDARD", 0L, "TRASPASO_STANDARD", "TOTAL EN CERO")]
    [InlineData("", "TRASPASO_STANDARD", null, "TRASPASO_STANDARD", "FALTA TOTAL")]
    public async Task AC1_SinTipoActivoVarianteOSinTotal_SeGuarda_YNoCotiza(
        string? variante, string? tipo, long? total, string tipoGuardado, string control)
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var creada = await CrearFilaAsync(client, ot, ("variant", variante), ("flitTypeRaw", tipo), ("totalCop", total));
        Texto(creada, "variant").Should().Be((variante ?? string.Empty).Trim());
        Texto(creada, "flitTypeRaw").Should().Be(tipoGuardado);
        Texto(creada, "controlStatus").Should().Be(control);
        creada.GetProperty("isQuotable").GetBoolean().Should().BeFalse();
        creada.GetProperty("flitTypeRecognized").GetBoolean().Should().BeTrue();
        (await CotizarAsync(ot)).Should().BeNull();
    }

    [Fact]
    public async Task AC1_ConDiferenciaDeMasDe2Pesos_QuedaEnRevisar_YCotizaConSuTotal()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var creada = await CrearFilaAsync(client, ot, ("totalCop", 200_000));
        Texto(creada, "controlStatus").Should().Be("REVISAR");
        creada.GetProperty("isQuotable").GetBoolean().Should().BeTrue();
        (await CotizarAsync(ot)).Should().Be(200_000);
    }

    // ── AC2 editar ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_EditarTodosLosCampos_RecalculaYDejaRegistro_YLaImportadaQuedaEditada()
    {
        await using var ot = await OrganismoAsync();
        var quien = Guid.NewGuid();
        using var client = SuperAdmin();
        using var editor = SuperAdmin(quien);
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        var importada = (await VigentesAsync(client, ot)).Single();
        Texto(importada, "origin").Should().Be("import");
        var moto = await ClaseAsync(ot, "MOTO");

        var editada = await JsonAsync(
            await editor.PutAsJsonAsync(
                Ruta(ot, importada),
                await FilaAsync(
                    ot,
                    ("vehicleTariffClassId", moto), ("procedureName", "Traspaso de moto"), ("documentName", "Doc"),
                    ("sourcePage", "7"), ("observation", "Corregida"), ("cuplCop", 1_000), ("operationCardCop", 2_000),
                    ("totalCop", 123_002), ("rowVersion", Version(importada))),
                Ct),
            HttpStatusCode.OK, Ct);

        editada.GetProperty("id").GetGuid().Should().Be(importada.GetProperty("id").GetGuid());
        Texto(editada, "templateProcedureCode").Should().Be("TRASPASO");
        Texto(editada, "procedureName").Should().Be("Traspaso de moto");
        Texto(editada, "vehicleClassCode").Should().Be("MOTO");
        Texto(editada, "documentName").Should().Be("Doc");
        Texto(editada, "sourcePage").Should().Be("7");
        Texto(editada, "observation").Should().Be("Corregida");
        editada.GetProperty("runtRightsCop").ValueKind.Should().Be(JsonValueKind.Null, "PUT reemplaza: lo ausente queda vacío");
        editada.GetProperty("conceptsSumCop").GetInt64().Should().Be(123_000);
        Texto(editada, "controlStatus").Should().Be("OK", "2 pesos son redondeo");
        Texto(editada, "origin").Should().Be("import_edited");
        editada.GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.String);
        Version(editada).Should().BeGreaterThan(Version(importada));
        (await VigentesAsync(client, ot)).Single().GetRawText().Should().Be(editada.GetRawText());

        // Quién, el valor anterior y el nuevo quedan en la auditoría.
        (await ot.EscalarAsync<string>(
                """
                SELECT string_agg((old_data->>'total_cop') || '>' || (new_data->>'total_cop') || ':' || (new_data->>'updated_by'), ' ')
                FROM audit.audit_logs
                WHERE table_name = 'transit_office_tariff_rows' AND record_id = @p0 AND action = 'U'
                  AND old_data->>'total_cop' <> new_data->>'total_cop'
                """,
                Ct, importada.GetProperty("id").GetGuid()))
            .Should().Be($"179000>123002:{quien}");
    }

    [Fact]
    public async Task AC2_LaFilaManualEditada_SigueManual_YGuardarSinCambiosNoEscribe()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var creada = await CrearFilaAsync(client, ot);
        var editada = await EditarAsync(client, ot, creada, ("totalCop", 5));
        Texto(editada, "origin").Should().Be("manual");
        (await EditarAsync(client, ot, editada, ("totalCop", 5))).GetRawText().Should().Be(editada.GetRawText());

        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        var importada = (await VigentesAsync(client, ot)).Single();
        var igual = await JsonAsync(
            await client.PutAsJsonAsync(
                Ruta(ot, importada),
                await FilaAsync(
                    ot,
                    ("templateProcedureCode", "MATRICULA_INICIAL"), ("procedureName", "Matricula"),
                    ("documentName", "Documento"), ("flitTypeRaw", "MATRICULA_NUEVA"), ("ministryRightsCop", 50_000),
                    ("runtRightsCop", 29_000), ("totalCop", 179_000), ("sourcePage", "1"), ("rowVersion", Version(importada))),
                Ct),
            HttpStatusCode.OK, Ct);
        igual.GetRawText().Should().Be(importada.GetRawText(), "sigue siendo importada");
    }

    [Fact]
    public async Task AC2_ElTipoNoReconocidoQueLaFilaYaTenia_SeConserva_YNoSePuedePonerEnOtra()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila(("F", Libro.Texto("TRASPASO_X")))), Ct);
        var fila = (await VigentesAsync(client, ot)).Single();
        fila.GetProperty("flitTypeRecognized").GetBoolean().Should().BeFalse();
        fila.GetProperty("isQuotable").GetBoolean().Should().BeFalse();

        fila = await EditarAsync(client, ot, fila, ("flitTypeRaw", "TRASPASO_X"), ("totalCop", 7));
        Texto(fila, "flitTypeRaw").Should().Be("TRASPASO_X");
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, fila), await FilaAsync(ot, ("flitTypeRaw", "TRASPASO_Y"), ("rowVersion", Version(fila))), Ct),
            HttpStatusCode.UnprocessableEntity, "tipo_flit_invalido", Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PostAsJsonAsync(Filas(ot), await FilaAsync(ot, ("flitTypeRaw", "TRASPASO_X"), ("templateProcedureCode", "CAMBIO_COLOR")), Ct),
            HttpStatusCode.UnprocessableEntity, "tipo_flit_invalido", Ct);

        fila = await EditarAsync(client, ot, fila);
        fila.GetProperty("isQuotable").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task AC2_LoRecienImportado_NoSaleComoEditado_HastaQueAlguienLoEdita()
    {
        await using var ot = await OrganismoAsync();
        var quien = Guid.NewGuid();
        using var client = SuperAdmin(quien);
        await ot.CargarAsync(
            client,
            Libro.VariasHojas(
                Libro.HojaOrganismo(Libro.Texto(ot.Codigo), Libro.Numero("2085"), Libro.Texto("SI")),
                Libro.HojaTarifas(Libro.Fila()),
                Libro.HojaCobros(Libro.Cobro("Papelería", "SI", "", "TODAS", "FIJO", Libro.Numero("1000")))),
            Ct);

        var fila = (await VigentesAsync(client, ot)).Single();
        var cobro = (await ot.CobrosVigentesAsync(client, Ct)).Single();
        fila.GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.Null, "confirmar un archivo no es editar la fila");
        cobro.GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.Null, "confirmar un archivo no es editar el cobro");
        foreach (var tabla in new[] { Tabla, "transit_office_additional_charges" })
            (await ot.ContarAsync(tabla, $"is_current AND updated_at IS NOT NULL AND updated_by = '{quien}'", Ct))
                .Should().Be(1, "quién publicó sigue guardado");

        fila = await EditarAsync(client, ot, fila);
        fila.GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.String);
        cobro = await JsonAsync(
            await client.PutAsJsonAsync(
                $"{ot.Cobros}/{cobro.GetProperty("id").GetGuid()}", Cobro(("rowVersion", Version(cobro))), Ct),
            HttpStatusCode.OK, Ct);
        cobro.GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.String);
    }

    // ── AC3 retirar ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC3_Retirar_DejaDeListarseYDeCotizar_YSeConservaEnHistorial()
    {
        await using var ot = await OrganismoAsync();
        var quien = Guid.NewGuid();
        using var client = SuperAdmin(quien);
        var creada = await CrearFilaAsync(client, ot);

        (await client.DeleteAsync(ConVersion(ot, creada), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await VigentesAsync(client, ot)).Should().BeEmpty();
        (await CotizarAsync(ot)).Should().BeNull();
        (await ot.ContarAsync(
                Tabla,
                $"NOT is_current AND retired_at IS NOT NULL AND retired_by = '{quien}' AND retired_by_import_id IS NULL AND total_cop = 120000",
                Ct))
            .Should().Be(1, "se retira, no se borra");

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.DeleteAsync($"{Ruta(ot, creada)}?rowVersion={Version(creada) + 1}", Ct),
            HttpStatusCode.NotFound, "fila_no_encontrada", Ct);
        await CrearFilaAsync(client, ot);
        (await CotizarAsync(ot)).Should().Be(120_000, "la retirada libera su lugar");
    }

    // ── AC4 reimportar sobre filas creadas a mano ───────────────────────────────────────────────

    [Fact]
    public async Task AC4_LasFilasCreadasAMano_SeAvisanSiCambianOSeRetiran_YAlConfirmarMandaElArchivo()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var cambia = await CrearFilaAsync(client, ot, ("procedureName", "Matricula"), ("documentName", "Documento"),
            ("templateProcedureCode", "MATRICULA_INICIAL"), ("flitTypeRaw", "MATRICULA_NUEVA"),
            ("ministryRightsCop", 50_000), ("runtRightsCop", 29_000), ("totalCop", 170_000), ("sourcePage", "1"));
        var seRetira = await CrearFilaAsync(client, ot);
        await CrearFilaAsync(client, ot, ("templateProcedureCode", "CAMBIO_COLOR"), ("flitTypeRaw", "CAMBIO_COLOR"),
            ("procedureName", "Matricula"), ("documentName", "Documento"),
            ("ministryRightsCop", 50_000), ("runtRightsCop", 29_000), ("totalCop", 179_000), ("sourcePage", "1"));

        var preview = await ot.PrevisualizarAsync(
            client,
            UnaHoja(ot, Libro.Fila(), Libro.Fila(("A", Libro.Texto("CAMBIO_COLOR")), ("F", Libro.Texto("CAMBIO_COLOR")))),
            Ct);
        preview.GetProperty("manualUpdatedCount").GetInt32().Should().Be(1);
        preview.GetProperty("manualRetiredCount").GetInt32().Should().Be(1);
        var avisos = preview.GetProperty("manualChanges").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetGuid());
        avisos.Should().HaveCount(2, "la que no cambia no se avisa");
        var cambio = avisos[cambia.GetProperty("id").GetGuid()];
        Texto(cambio, "action").Should().Be("update");
        Texto(cambio, "origin").Should().Be("manual");
        cambio.GetProperty("changedFields").EnumerateArray().Select(x => x.GetString()).Should().Equal("totalCop");
        cambio.GetProperty("currentTotalCop").GetInt64().Should().Be(170_000);
        cambio.GetProperty("newTotalCop").GetInt64().Should().Be(179_000);
        Texto(avisos[seRetira.GetProperty("id").GetGuid()], "action").Should().Be("retire");

        await ot.ConfirmarAsync(client, preview, Ct);
        var vigentes = await VigentesAsync(client, ot);
        vigentes.Should().HaveCount(2)
            .And.OnlyContain(f => f.GetProperty("origin").GetString() == "import" && f.GetProperty("totalCop").GetInt64() == 179_000);
        (await ot.ContarAsync(Tabla, "NOT is_current AND origin = 'manual' AND retired_by_import_id IS NOT NULL", Ct)).Should().Be(3);
    }

    // ── AC5 rechazos ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("codigo_tramite_obligatorio", "templateProcedureCode", " ")]
    [InlineData("codigo_tramite_obligatorio", "templateProcedureCode", null)]
    [InlineData("codigo_tramite_desconocido", "templateProcedureCode", "NO_EXISTE")]
    [InlineData("clase_obligatoria", "vehicleTariffClassId", null)]
    [InlineData("clase_desconocida", "vehicleTariffClassId", "0a0b0c0d-0000-4000-8000-000000000001")]
    [InlineData("tipo_flit_obligatorio", "flitTypeRaw", "")]
    [InlineData("tipo_flit_invalido", "flitTypeRaw", "VARIANTE")]
    [InlineData("tipo_flit_invalido", "flitTypeRaw", "NO_EXISTE")]
    [InlineData("tipo_flit_invalido", "flitTypeRaw", "CAMBIO_ACREEDOR")]
    [InlineData("texto_demasiado_largo", "variant", 121)]
    [InlineData("texto_demasiado_largo", "procedureName", 151)]
    [InlineData("texto_demasiado_largo", "documentName", 201)]
    [InlineData("texto_demasiado_largo", "sourcePage", 41)]
    [InlineData("texto_demasiado_largo", "observation", 501)]
    [InlineData("concepto_invalido", "taxiStickersCop", -1L)]
    [InlineData("concepto_invalido", "organismRightsCop", 1_000_000_000_000L)]
    [InlineData("concepto_invalido", "cuplCop", long.MaxValue)]
    [InlineData("total_invalido", "totalCop", -1L)]
    [InlineData("total_invalido", "totalCop", 1_000_000_000_000L)]
    public async Task AC5_DatosInvalidos_422ConSuCodigo_AlCrearYAlEditar_SinCambiarNada(string error, string campo, object? valor)
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var creada = await CrearFilaAsync(client, ot);
        var antes = await ot.VigenteAsync(Ct);
        var malo = valor is int largo ? new string('x', largo) : valor;

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PostAsJsonAsync(
                Filas(ot),
                await FilaAsync(ot, ("templateProcedureCode", "CAMBIO_COLOR"), ("flitTypeRaw", "CAMBIO_COLOR"), (campo, malo)), Ct),
            HttpStatusCode.UnprocessableEntity, error, Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, creada), await FilaAsync(ot, (campo, malo), ("rowVersion", Version(creada))), Ct),
            HttpStatusCode.UnprocessableEntity, error, Ct);
        (await ot.VigenteAsync(Ct)).Should().Be(antes);
    }

    [Fact]
    public async Task AC5_MismoTramiteVarianteYClase_OMismoTipoYClase_409_SinCambiarNada()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await CrearFilaAsync(client, ot);
        var otra = await CrearFilaAsync(client, ot, ("templateProcedureCode", "CAMBIO_COLOR"), ("flitTypeRaw", "CAMBIO_COLOR"));
        var antes = await ot.VigenteAsync(Ct);

        var mismoGrano = await FilaAsync(ot, ("flitTypeRaw", "SIN TIPO ACTIVO"), ("rowVersion", Version(otra)));
        var mismoTipo = await FilaAsync(ot, ("templateProcedureCode", "CAMBIO_SERVICIO"), ("rowVersion", Version(otra)));
        foreach (var (cuerpo, error) in new[] { (mismoGrano, "grano_duplicado"), (mismoTipo, "tipo_flit_duplicado") })
        {
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PostAsJsonAsync(Filas(ot), cuerpo, Ct), HttpStatusCode.Conflict, error, Ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PutAsJsonAsync(Ruta(ot, otra), cuerpo, Ct), HttpStatusCode.Conflict, error, Ct);
        }

        (await ot.VigenteAsync(Ct)).Should().Be(antes);
        await CrearFilaAsync(client, ot, ("variant", "Bloque 1"));
    }

    [Fact]
    public async Task SP14_LosCamposCalculadosDelCliente_SeIgnoran()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var intruso = Guid.NewGuid();
        (string, object?)[] falsos =
        [
            ("id", intruso), ("procedureTypeId", intruso), ("conceptsSumCop", 1), ("controlStatus", "TOTAL EN CERO"),
            ("origin", "import"), ("isCurrent", false), ("importId", intruso), ("transitOfficeId", intruso), ("year", 2020),
            ("createdBy", intruso), ("retiredAt", "2020-01-01T00:00:00Z"), ("retiredBy", intruso), ("isQuotable", false),
        ];
        var creada = await CrearFilaAsync(client, ot, falsos);
        var editada = await EditarAsync(client, ot, creada, [.. falsos, ("observation", "x")]);
        foreach (var fila in new[] { creada, editada })
        {
            fila.GetProperty("id").GetGuid().Should().NotBe(intruso);
            fila.GetProperty("procedureTypeId").GetGuid().Should().NotBe(intruso);
            fila.GetProperty("conceptsSumCop").GetInt64().Should().Be(120_000);
            Texto(fila, "controlStatus").Should().Be("OK");
            Texto(fila, "origin").Should().Be("manual");
            fila.GetProperty("transitOfficeId").GetGuid().Should().Be(ot.Id);
            fila.GetProperty("year").GetInt32().Should().Be(Anio);
        }

        (await ot.ContarAsync(Tabla, $"is_current AND import_id IS NULL AND retired_at IS NULL AND created_by <> '{intruso}'", Ct)).Should().Be(1);
    }

    [Fact]
    public async Task SP16_TextosConNulosFormulasYEmoji_SeGuardanSinError500()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var emoji = new string('x', 118) + "\U0001F697";
        var fila = await CrearFilaAsync(client, ot, ("variant", emoji + "\0"), ("observation", "=HYPERLINK(\"x\")\0"));
        Texto(fila, "variant").Should().Be(emoji);
        Texto(fila, "observation").Should().Be("=HYPERLINK(\"x\")");
    }

    [Fact]
    public async Task SP4_DosAltasSimultaneasCon1999_SoloEntraUna()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.SqlAsync(
            $"""
            INSERT INTO admin.{Tabla}
                (id, tariff_year, transit_office_id, template_procedure_code, variant, vehicle_tariff_class_id, flit_type_raw,
                 control_status, origin, is_current)
            SELECT gen_random_uuid(), @p0, @p1, 'TRASPASO', 'V' || g, @p2, 'VARIANTE', 'FALTA TOTAL', 'manual', true
            FROM generate_series(1, 1999) g
            """,
            Ct, ot.Anio, ot.Id, await ClaseAsync(ot, "CARRO"));

        var respuestas = await Task.WhenAll(
            client.PostAsJsonAsync(Filas(ot), await FilaAsync(ot, ("variant", "Uno")), Ct),
            client.PostAsJsonAsync(Filas(ot), await FilaAsync(ot, ("variant", "Dos")), Ct));
        respuestas.Select(r => r.StatusCode).Should()
            .BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity]);
        await CotizacionTestSupport.EsperarErrorAsync(
            respuestas.Single(r => r.StatusCode != HttpStatusCode.Created), HttpStatusCode.UnprocessableEntity, "limite_filas", Ct);
        (await ot.ContarAsync(Tabla, "is_current", Ct)).Should().Be(2000);
    }

    // ── AC6 concurrencia ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC6_VersionAusenteOVieja_422Y409_YLaDeLaRespuestaSirveParaSeguir()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var creada = await CrearFilaAsync(client, ot);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, creada), await FilaAsync(ot, ("totalCop", 1)), Ct),
            HttpStatusCode.UnprocessableEntity, "row_version_obligatorio", Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.DeleteAsync(Ruta(ot, creada), Ct), HttpStatusCode.UnprocessableEntity, "row_version_obligatorio", Ct);

        var corregida = await JsonAsync(
            await client.PatchAsJsonAsync(Ruta(ot, creada), new { totalCop = 10, rowVersion = Version(creada) }, Ct), HttpStatusCode.OK, Ct);
        var editada = await EditarAsync(client, ot, corregida, ("totalCop", 20));
        var antes = await ot.VigenteAsync(Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(Ruta(ot, creada), await FilaAsync(ot, ("totalCop", 30), ("rowVersion", Version(corregida))), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.DeleteAsync(ConVersion(ot, corregida), Ct), HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
        (await ot.VigenteAsync(Ct)).Should().Be(antes);
        (await client.DeleteAsync(ConVersion(ot, editada), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AC6_VersionViejaConUnTipoQueYaNoEsElDeLaFila_409_YNo422()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila(("F", Libro.Texto("TRASPASO_X")))), Ct);
        var vista = (await VigentesAsync(client, ot)).Single();
        await EditarAsync(client, ot, vista);
        var antes = await ot.VigenteAsync(Ct);

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(
                Ruta(ot, vista), await FilaAsync(ot, ("flitTypeRaw", "TRASPASO_X"), ("rowVersion", Version(vista))), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
        (await ot.VigenteAsync(Ct)).Should().Be(antes);
    }

    [Theory]
    [InlineData("crear fila")]
    [InlineData("editar fila")]
    [InlineData("retirar fila")]
    [InlineData("corregir total")]
    [InlineData("crear cobro")]
    [InlineData("retirar cobro")]
    [InlineData("marca de impuesto")]
    [InlineData("otra carga")]
    [InlineData("lote sin huella")]
    public async Task AC6_ElTarifarioCambioDespuesDelPreview_409LoteObsoleto_YNoPublicaNada(string cambio)
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var fila = await CrearFilaAsync(client, ot);
        var cobro = await ot.CrearCobroAsync(client, Cobro(("concept", "Previo")), Ct);
        var preview = await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        var importId = preview.GetProperty("importId").GetGuid();
        preview.GetProperty("isStale").GetBoolean().Should().BeFalse();
        (await EnHistorialAsync(client, ot, importId)).GetProperty("isStale").GetBoolean().Should().BeFalse();

        switch (cambio)
        {
            case "crear fila":
                await CrearFilaAsync(client, ot, ("variant", "Nueva"));
                break;
            case "editar fila":
                await EditarAsync(client, ot, fila, ("observation", "otra"));
                break;
            case "retirar fila":
                (await client.DeleteAsync(ConVersion(ot, fila), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
                break;
            case "corregir total":
                await JsonAsync(
                    await client.PatchAsJsonAsync(Ruta(ot, fila), new { totalCop = 9, rowVersion = Version(fila) }, Ct), HttpStatusCode.OK, Ct);
                break;
            case "crear cobro":
                await ot.CrearCobroAsync(client, Cobro(), Ct);
                break;
            case "retirar cobro":
                (await client.DeleteAsync($"{ot.Cobros}/{cobro.GetProperty("id").GetGuid()}?rowVersion={Version(cobro)}", Ct))
                    .StatusCode.Should().Be(HttpStatusCode.NoContent);
                break;
            case "marca de impuesto":
                await JsonAsync(
                    await client.PutAsJsonAsync(ot.Base + "/settings", new { chargesTaxOrSemaforizacion = true }, Ct), HttpStatusCode.OK, Ct);
                break;
            case "otra carga":
                await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila(("Q", Libro.Numero("5")))), Ct);
                break;
            default:
                await ot.SqlAsync("UPDATE admin.transit_office_tariff_imports SET base_fingerprint = NULL WHERE id = @p0", Ct, importId);
                break;
        }

        var antes = await ot.VigenteAsync(Ct);
        (await JsonAsync(await client.GetAsync(Lote(ot, importId), Ct), HttpStatusCode.OK, Ct))
            .GetProperty("isStale").GetBoolean().Should().BeTrue();
        (await EnHistorialAsync(client, ot, importId)).GetProperty("isStale").GetBoolean().Should().BeTrue();
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PostAsync(Lote(ot, importId) + "/confirm", null, Ct), HttpStatusCode.Conflict, "lote_obsoleto", Ct);

        (await ot.VigenteAsync(Ct)).Should().Be(antes);
        Texto(await EnHistorialAsync(client, ot, importId), "status").Should().Be("preview", "el lote sigue sin confirmar");
    }

    [Fact]
    public async Task CR5_ReconfirmarElLoteVigente_200_YUnoReemplazado_409ConCodigoPropio()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var primero = (await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila()), Ct)).GetProperty("importId").GetGuid();
        await EditarAsync(client, ot, (await VigentesAsync(client, ot)).Single(), ("totalCop", 3));
        await JsonAsync(await client.PostAsync(Lote(ot, primero) + "/confirm", null, Ct), HttpStatusCode.OK, Ct);

        var segundo = await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila(("Q", Libro.Numero("5")))), Ct);
        segundo.GetProperty("isStale").GetBoolean().Should().BeFalse();
        var antes = await ot.VigenteAsync(Ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PostAsync(Lote(ot, primero) + "/confirm", null, Ct), HttpStatusCode.Conflict, "importacion_reemplazada", Ct);
        await JsonAsync(
            await client.PostAsync(Lote(ot, segundo.GetProperty("importId").GetGuid()) + "/confirm", null, Ct), HttpStatusCode.OK, Ct);
        (await ot.VigenteAsync(Ct)).Should().Be(antes);
        (await EnHistorialAsync(client, ot, primero)).GetProperty("isStale").GetBoolean().Should().BeFalse("solo una vista previa caduca");
    }

    [Fact]
    public async Task DosAltasIgualesALaVez_201Y409()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var cuerpo = await FilaAsync(ot);
        var respuestas = await Task.WhenAll(
            client.PostAsJsonAsync(Filas(ot), cuerpo, Ct), client.PostAsJsonAsync(Filas(ot), cuerpo, Ct));
        respuestas.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        await CotizacionTestSupport.EsperarErrorAsync(
            respuestas.Single(r => r.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict, "grano_duplicado", Ct);
    }

    [Fact]
    public async Task ChoqueDesconocidoAlCrear_YEdicionAjenaAlGuardar_409ConflictoConcurrencia()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var choque = new AccionAntesDeGuardar(
            Tabla, EntityState.Added,
            _ => throw new DbUpdateException(
                "choque simulado", new PostgresException("fk", "ERROR", "ERROR", PostgresErrorCodes.ForeignKeyViolation)));
        await using (var factory = CotizacionTestSupport.ConInterceptores(_factory, choque))
        {
            using var otro = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
            await CotizacionTestSupport.EsperarErrorAsync(
                await otro.PostAsJsonAsync(Filas(ot), await FilaAsync(ot), Ct), HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
        }

        var creada = await CrearFilaAsync(client, ot);
        var carrera = new AccionAntesDeGuardar(
            Tabla, EntityState.Modified,
            AccionAntesDeGuardar.CambioAjeno($"UPDATE admin.{Tabla} SET observation = 'ajena' WHERE transit_office_id = '{ot.Id}'"));
        await using var conCarrera = CotizacionTestSupport.ConInterceptores(_factory, carrera);
        using var tercero = CotizacionTestSupport.Cliente(conCarrera, TestTokenFactory.CreateToken("SuperAdmin"));
        await CotizacionTestSupport.EsperarErrorAsync(
            await tercero.PutAsJsonAsync(Ruta(ot, creada), await FilaAsync(ot, ("totalCop", 1), ("rowVersion", Version(creada))), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);
        Texto((await VigentesAsync(client, ot)).Single(), "observation").Should().Be("ajena");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorteTransitorioEnElCommit_CrearEditarYRetirar_SeAplicanUnaSolaVez(bool despuesDeAplicado)
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var creada = await ConCorteAsync(async c => await CrearFilaAsync(c, ot));
        (await ot.ContarAsync(Tabla, "true", Ct)).Should().Be(1);
        var editada = await ConCorteAsync(async c => await EditarAsync(c, ot, creada, ("totalCop", 7)));
        editada.GetProperty("totalCop").GetInt64().Should().Be(7);
        await ConCorteAsync(async c =>
        {
            (await c.DeleteAsync(ConVersion(ot, editada), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
            return editada;
        });
        (await VigentesAsync(client, ot)).Should().BeEmpty();

        async Task<JsonElement> ConCorteAsync(Func<HttpClient, Task<JsonElement>> accion)
        {
            var corte = new CorteEnElCommit(despuesDeAplicado, Tabla);
            await using var factory = CotizacionTestSupport.ConInterceptores(_factory, corte);
            using var conCorte = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
            var resultado = await accion(conCorte);
            corte.Disparos.Should().Be(1, "el corte debe haber ocurrido");
            return resultado;
        }
    }

    // ── AC7 permisos y alcance ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC7_SinSuperAdmin403_SinSesion401_YSinActor401_SinCambiarNada()
    {
        await using var ot = await OrganismoAsync();
        using var superAdmin = SuperAdmin();
        var creada = await CrearFilaAsync(superAdmin, ot);
        var antes = await ot.VigenteAsync(Ct);

        foreach (var rol in new[] { "Gerente", "Operador", "AdminCompany", "ot_admin" })
        {
            using var client = CotizacionTestSupport.Cliente(_factory, TestTokenFactory.CreateToken(rol));
            foreach (var respuesta in await EscribirAsync(client))
                respuesta.StatusCode.Should().Be(HttpStatusCode.Forbidden, rol);
            (await client.GetAsync(Opciones, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, rol);
        }

        using (var anonimo = CotizacionTestSupport.Cliente(_factory, null))
        {
            foreach (var respuesta in await EscribirAsync(anonimo))
                respuesta.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await anonimo.GetAsync(Opciones, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        foreach (var sub in CotizacionTestSupport.SubsSinActor)
        {
            using var client = CotizacionTestSupport.Cliente(_factory, CotizacionTestSupport.TokenConSub("SuperAdmin", sub));
            foreach (var respuesta in await EscribirAsync(client))
                await CotizacionTestSupport.EsperarErrorAsync(respuesta, HttpStatusCode.Unauthorized, "actor_requerido", Ct);
        }

        (await ot.VigenteAsync(Ct)).Should().Be(antes);

        async Task<HttpResponseMessage[]> EscribirAsync(HttpClient client) =>
        [
            await client.PostAsJsonAsync(Filas(ot), await FilaAsync(ot, ("variant", "Otra")), Ct),
            await client.PutAsJsonAsync(Ruta(ot, creada), await FilaAsync(ot, ("totalCop", 1), ("rowVersion", Version(creada))), Ct),
            await client.DeleteAsync(ConVersion(ot, creada), Ct),
        ];
    }

    [Fact]
    public async Task SP10_FilaDeOtroOrganismoDeOtroAnioODeUnPreview_404_YQuedaIgual()
    {
        await using var ot = await OrganismoAsync();
        await using var otro = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.SqlAsync("INSERT INTO admin.company_tariff_years (year) VALUES (2083) ON CONFLICT (year) DO NOTHING", Ct);
        var creada = await CrearFilaAsync(client, ot);
        await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        var dePreview = await ot.EscalarAsync<Guid>($"SELECT id FROM admin.{Tabla} WHERE transit_office_id = @p0 AND NOT is_current", Ct, ot.Id);
        var id = creada.GetProperty("id").GetGuid();
        var antes = await ot.VigenteAsync(Ct);

        foreach (var ajena in new[] { $"{Filas(otro)}/{id}", $"{ot.RutaDe(2083)}/rows/{id}", $"{Filas(ot)}/{dePreview}" })
        {
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PutAsJsonAsync(ajena, await FilaAsync(ot, ("totalCop", 1), ("rowVersion", Version(creada))), Ct),
                HttpStatusCode.NotFound, "fila_no_encontrada", Ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.DeleteAsync($"{ajena}?rowVersion={Version(creada)}", Ct),
                HttpStatusCode.NotFound, "fila_no_encontrada", Ct);
        }

        (await ot.VigenteAsync(Ct)).Should().Be(antes);
    }

    [Fact]
    public async Task OrganismoOAnioInexistentes_404_YAnioFueraDeRango_422()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        foreach (var (ruta, estado, error) in new[]
                 {
                     ($"/api/v1/admin/transit-offices/{Guid.NewGuid()}/tariffs/{Anio}", HttpStatusCode.NotFound, "organismo_no_encontrado"),
                     (ot.RutaDe(2081), HttpStatusCode.NotFound, "anio_no_encontrado"),
                     (ot.RutaDe(1999), HttpStatusCode.UnprocessableEntity, "anio_invalido"),
                     (ot.RutaDe(70_000), HttpStatusCode.UnprocessableEntity, "anio_invalido"),
                 })
        {
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PostAsJsonAsync(ruta + "/rows", await FilaAsync(ot), Ct), estado, error, Ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PutAsJsonAsync($"{ruta}/rows/{Guid.NewGuid()}", await FilaAsync(ot, ("rowVersion", 1)), Ct), estado, error, Ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.DeleteAsync($"{ruta}/rows/{Guid.NewGuid()}?rowVersion=1", Ct), estado, error, Ct);
        }
    }

    // ── Opciones del formulario ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Opciones_SoloActivos_MasLosDosValoresEspeciales()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var opciones = await JsonAsync(await client.GetAsync(Opciones, Ct), HttpStatusCode.OK, Ct);
        var codigos = opciones.GetProperty("procedureCodes").EnumerateArray().ToDictionary(o => Texto(o, "code")!, o => Texto(o, "name"));
        codigos["TRASPASO"].Should().Be("Traspaso");
        codigos.Should().HaveCount((int)await ot.EscalarAsync<long>("SELECT COUNT(*) FROM catalogs.ot_tariff_procedure_codes WHERE is_active", Ct));

        var carro = opciones.GetProperty("vehicleClasses").EnumerateArray().Single(o => Texto(o, "code") == "CARRO");
        carro.GetProperty("id").GetGuid().Should().Be(await ClaseAsync(ot, "CARRO"));
        Texto(carro, "name").Should().NotBeNullOrEmpty();

        var tipos = opciones.GetProperty("flitTypes").EnumerateArray().Select(o => (Codigo: Texto(o, "code"), Nombre: Texto(o, "name"))).ToList();
        tipos.Should().Contain(("SIN TIPO ACTIVO", "SIN TIPO ACTIVO")).And.Contain(("VARIANTE", "VARIANTE"));
        tipos.Select(t => t.Codigo).Should().Contain("TRASPASO_STANDARD").And.NotContain("CAMBIO_ACREEDOR", "está inactivo").And.OnlyHaveUniqueItems();
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private static string Filas(OrganismoDePrueba ot) => ot.Base + "/rows";

    private static string Ruta(OrganismoDePrueba ot, JsonElement fila) => $"{Filas(ot)}/{fila.GetProperty("id").GetGuid()}";

    private static string ConVersion(OrganismoDePrueba ot, JsonElement fila) => $"{Ruta(ot, fila)}?rowVersion={Version(fila)}";

    private static string Lote(OrganismoDePrueba ot, Guid importId) => $"{ot.Base}/imports/{importId}";

    private static long Version(JsonElement fila) => fila.GetProperty("rowVersion").GetInt64();

    private static string? Texto(JsonElement objeto, string campo) => objeto.GetProperty(campo).GetString();

    private static byte[] UnaHoja(OrganismoDePrueba ot, params Cell[][] filas) => Libro.Libro(ot.Titulo, filas);

    private static Task<Guid> ClaseAsync(OrganismoDePrueba ot, string codigo) =>
        ot.EscalarAsync<Guid>("SELECT id FROM catalogs.vehicle_tariff_classes WHERE code = @p0", Ct, codigo);

    /// <summary>Cuerpo de una fila base cotizable de TRASPASO y CARRO, con cambios encima.</summary>
    private static async Task<Dictionary<string, object?>> FilaAsync(OrganismoDePrueba ot, params (string Campo, object? Valor)[] cambios)
    {
        var fila = new Dictionary<string, object?>
        {
            ["templateProcedureCode"] = "TRASPASO",
            ["vehicleTariffClassId"] = await ClaseAsync(ot, "CARRO"),
            ["flitTypeRaw"] = "TRASPASO_STANDARD",
            ["organismRightsCop"] = 100_000,
            ["ministryRightsCop"] = 20_000,
            ["totalCop"] = 120_000,
        };
        foreach (var (campo, valor) in cambios)
            fila[campo] = valor;
        return fila;
    }

    private static async Task<JsonElement> CrearFilaAsync(
        HttpClient client, OrganismoDePrueba ot, params (string Campo, object? Valor)[] cambios) =>
        await JsonAsync(await client.PostAsJsonAsync(Filas(ot), await FilaAsync(ot, cambios), Ct), HttpStatusCode.Created, Ct);

    private static async Task<JsonElement> EditarAsync(
        HttpClient client, OrganismoDePrueba ot, JsonElement fila, params (string Campo, object? Valor)[] cambios) =>
        await JsonAsync(
            await client.PutAsJsonAsync(Ruta(ot, fila), await FilaAsync(ot, [.. cambios, ("rowVersion", Version(fila))]), Ct),
            HttpStatusCode.OK, Ct);

    private static async Task<List<JsonElement>> VigentesAsync(HttpClient client, OrganismoDePrueba ot) =>
        (await JsonAsync(await client.GetAsync(ot.Base, Ct), HttpStatusCode.OK, Ct)).GetProperty("items").EnumerateArray().ToList();

    private static async Task<JsonElement> EnHistorialAsync(HttpClient client, OrganismoDePrueba ot, Guid importId) =>
        (await JsonAsync(await client.GetAsync(ot.Base + "/imports", Ct), HttpStatusCode.OK, Ct))
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == importId);

    private async Task<long?> CotizarAsync(OrganismoDePrueba ot)
    {
        var tipo = await ot.EscalarAsync<Guid>("SELECT id FROM tramites.procedure_types WHERE code = 'TRASPASO_STANDARD'", Ct);
        using var scope = _factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IOtTariffQuoteLookup>()
            .FindQuotableAsync(ot.Id, ot.Anio, tipo, await ClaseAsync(ot, "CARRO"), Ct))?.TotalCop;
    }
}

using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Reportes;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Flota;

/// <summary>Fase 2: exporte .xlsx con los filtros de la vista, lectura de .xlsx para las cargas y constancias PDF; solo ven lo suyo.</summary>
public sealed class ReportesFlotaTests
{
    private const string Base = Program.Prefijo + "/flota";
    private static readonly string[] Ver = [Permisos.FlotaVer];
    private static readonly string[] Gestionar = [Permisos.FlotaVer, Permisos.FlotaGestionar];

    private static async Task<ApiDePrueba> ApiAsync()
    {
        var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
        {
            await api.DisposeAsync();
            Assert.Skip(api.Omitir);
        }

        return api;
    }

    private static string HojaComoTexto(byte[] xlsx)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx));
        using var lector = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        return lector.ReadToEnd();
    }

    [Fact]
    public async Task Exporta_solo_la_flota_de_la_empresa_y_respeta_el_filtro_de_la_vista()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var mia = Guid.NewGuid();
        using var c = api.Cliente(api.Token(mia, Gestionar));
        using var otra = api.Cliente(api.Token(Guid.NewGuid(), Gestionar));
        (await c.PostAsJsonAsync(Base + "/vehiculos", new { placas = "AAA111 BBB222" }, ct)).EnsureSuccessStatusCode();
        (await otra.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ZZZ999" }, ct)).EnsureSuccessStatusCode();

        var todo = await c.GetAsync(Base + "/exportar", ct);
        todo.StatusCode.Should().Be(HttpStatusCode.OK);
        todo.Content.Headers.ContentType!.MediaType.Should().Be(LibroXlsx.ContentType);
        var hoja = HojaComoTexto(await todo.Content.ReadAsByteArrayAsync(ct));
        hoja.Should().Contain("AAA111").And.Contain("BBB222").And.NotContain("ZZZ999");

        var filtrado = HojaComoTexto(await (await c.GetAsync(Base + "/exportar?q=AAA", ct)).Content.ReadAsByteArrayAsync(ct));
        filtrado.Should().Contain("AAA111").And.NotContain("BBB222");
    }

    [Fact]
    public async Task Un_filtro_invalido_se_rechaza_y_exportar_pide_permiso()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Ver));
        (await c.GetAsync(Base + "/exportar?doc=raro", ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var sin = api.Cliente(api.Token(Guid.NewGuid(), []));
        (await sin.GetAsync(Base + "/exportar", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Las_constancias_salen_en_pdf_y_la_de_otra_empresa_no_existe()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Gestionar));
        using var otra = api.Cliente(api.Token(Guid.NewGuid(), Gestionar));
        (await c.PostAsJsonAsync(Base + "/vehiculos", new { placas = "AAA111" }, ct)).EnsureSuccessStatusCode();
        (await otra.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ZZZ999" }, ct)).EnsureSuccessStatusCode();

        var flota = await c.GetAsync(Base + "/constancia", ct);
        flota.StatusCode.Should().Be(HttpStatusCode.OK);
        (await flota.Content.ReadAsByteArrayAsync(ct)).Take(5).Should().Equal("%PDF-"u8.ToArray());
        var placa = await c.GetAsync(Base + "/vehiculos/aaa-111/constancia", ct);
        placa.StatusCode.Should().Be(HttpStatusCode.OK);
        (await placa.Content.ReadAsByteArrayAsync(ct)).Take(5).Should().Equal("%PDF-"u8.ToArray());
        (await c.GetAsync(Base + "/vehiculos/ZZZ999/constancia", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void Un_libro_escrito_se_lee_de_vuelta_y_el_texto_no_se_ejecuta_como_formula()
    {
        var libro = LibroXlsx.Escribir("Prueba", ["Placa", "Nota"], [["AAA111", "=1+1"], ["BBB222", "hola, \"mundo\""]]);
        var csv = LibroXlsx.LeerComoCsv(new MemoryStream(libro));
        csv.Should().Contain("AAA111,'=1+1").And.Contain("\"hola, \"\"mundo\"\"\"");
        Encoding.UTF8.GetString(libro).Should().NotBeNull();
    }

    [Fact]
    public async Task La_conversion_de_xlsx_pide_gestionar_y_rechaza_lo_que_no_es_un_libro()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var libro = LibroXlsx.Escribir("Hoja", ["Placa", "SOAT"], [["AAA111", "2027-01-31"]]);
        using var ver = api.Cliente(api.Token(Guid.NewGuid(), Ver));
        (await ver.PostAsync(Program.Prefijo + "/archivos/xlsx-a-csv", new ByteArrayContent(libro), ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var c = api.Cliente(api.Token(Guid.NewGuid(), Gestionar));
        var ok = await c.PostAsync(Program.Prefijo + "/archivos/xlsx-a-csv", new ByteArrayContent(libro), ct);
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ok.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("texto").GetString().Should().Contain("AAA111,2027-01-31");

        var malo = await c.PostAsync(Program.Prefijo + "/archivos/xlsx-a-csv", new ByteArrayContent("no soy un excel"u8.ToArray()), ct);
        malo.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }
}

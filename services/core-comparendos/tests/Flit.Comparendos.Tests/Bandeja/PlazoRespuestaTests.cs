using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Bandeja;

public sealed class PlazoRespuestaTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Base = "/api/v1/comparendos/comparendos";

    [Theory]
    [InlineData("", null)]
    [InlineData("?sinRespuestaFueraDePlazo=true", true)]
    [InlineData("?sinRespuestaFueraDePlazo=false", false)]
    public void FiltroOpcional_SeLeeSinActivarloPorDefecto(string query, bool? esperado)
    {
        var contexto = new DefaultHttpContext();
        contexto.Request.QueryString = new QueryString(query);
        FiltrosBandeja.Desde(contexto.Request).SinRespuestaFueraDePlazo.Should().Be(esperado);
    }

    [Fact]
    public async Task PlazoYFiltro_RespetanFechaEstadoBusquedaPaginacionContadoresYExcel()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        // Sábado: el viernes vencido lleva un día calendario, aun sin días hábiles transcurridos.
        var hoy = new DateOnly(2026, 10, 10);
        api.Reloj.Hoy(hoy);
        var empresa = await EmpresaAsync(api, dp: true);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.BandejaExportar]));
        var casos = new (string Numero, DateOnly? Limite, EstadoDp Estado, SentidoRespuestaOt? Respuesta)[]
        {
            ("P-01", hoy.AddDays(-1), EstadoDp.Enviado, null),
            ("P-02", hoy, EstadoDp.Enviado, null),
            ("P-03", hoy.AddDays(1), EstadoDp.Enviado, null),
            ("P-04", null, EstadoDp.Enviado, null),
            ("P-05", hoy.AddDays(-3), EstadoDp.Respondido, SentidoRespuestaOt.Favorable),
            ("P-06", hoy.AddDays(-3), EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar),
            ("P-07", hoy.AddDays(-3), EstadoDp.Enviando, null),
            ("P-08", hoy.AddDays(-3), EstadoDp.Enviado, SentidoRespuestaOt.Desfavorable),
            ("P-09", hoy.AddDays(-7), EstadoDp.Enviado, null),
            // Pagado: aunque el organismo nunca respondió, ya no hay nada que hacer con él.
            ("P-10", hoy.AddDays(-7), EstadoDp.Enviado, null),
            // DP 2.0: contestó sin resolver de fondo; sigue debiendo la respuesta.
            ("P-11", hoy.AddDays(-5), EstadoDp.Enviado, SentidoRespuestaOt.SinFondo),
        };
        await api.EnDbAsync(async db =>
        {
            foreach (var (numero, limite, estado, respuesta) in casos)
            {
                var id = Guid.NewGuid();
                db.Comparendos.Add(new Comparendo
                {
                    Id = id, TenantId = empresa, Numero = numero, NumeroNormalizado = numero.Replace("-", string.Empty, StringComparison.Ordinal),
                    Activo = true, TieneDp = true, Pagado = numero == "P-10", Placa = "AAA123", CreadoEn = DateTimeOffset.UtcNow, UltimoEventoEn = DateTimeOffset.UtcNow,
                });
                db.DerechosPeticion.Add(new DerechoPeticion
                {
                    Id = Guid.NewGuid(), TenantId = empresa, ComparendoId = id, TipologiaId = Guid.NewGuid(), PlantillaVersionId = Guid.NewGuid(),
                    Radicado = $"DP-{id}", OrganismoTransitoId = Guid.NewGuid(), DocumentoArchivoId = Guid.NewGuid(), EstadoLegalAlRadicar = "EnTiempo",
                    Estado = estado, RespuestaSentido = respuesta, FechaLimiteRespuestaOt = limite, EnviadoPor = Guid.NewGuid(), CreadoEn = DateTimeOffset.UtcNow,
                });
            }
            await db.SaveChangesAsync(ct);
        });

        async Task<JsonElement> Lista(string query) => await cliente.GetFromJsonAsync<JsonElement>($"{Base}?{query}", ct);
        var todos = (await Lista("orden=numero")).GetProperty("items").EnumerateArray().ToList();
        todos[0].GetProperty("plazoRespuesta").GetProperty("fechaLimite").GetString().Should().Be("2026-10-09");
        todos[0].GetProperty("plazoRespuesta").GetProperty("diasVencidos").GetInt32().Should().Be(1);
        todos.Skip(1).Take(7).Should().OnlyContain(f => f.GetProperty("plazoRespuesta").ValueKind == JsonValueKind.Null);
        todos[8].GetProperty("plazoRespuesta").GetProperty("diasVencidos").GetInt32().Should().Be(7);
        todos[9].GetProperty("plazoRespuesta").ValueKind.Should().Be(JsonValueKind.Null, "un pagado no sale como vencido");
        todos[10].GetProperty("plazoRespuesta").GetProperty("diasVencidos").GetInt32().Should().Be(5, "una respuesta que no resuelve no detiene el plazo");

        const string filtro = "sinRespuestaFueraDePlazo=true&buscar=AAA123&orden=numero";
        var pagina = await Lista($"{filtro}&tamano=1&pagina=2");
        pagina.GetProperty("total").GetInt32().Should().Be(3);
        pagina.GetProperty("items").GetArrayLength().Should().Be(1);
        pagina.GetProperty("items")[0].GetProperty("numero").GetString().Should().Be("P-09");
        (await Lista("sinRespuestaFueraDePlazo=false")).GetProperty("total").GetInt32().Should().Be(casos.Length);
        (await Lista("sinRespuestaFueraDePlazo=true&buscar=zzz")).GetProperty("total").GetInt32().Should().Be(0);
        var contadores = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/contadores?{filtro}", ct);
        contadores.GetProperty("total").GetInt32().Should().Be(3);
        var ajeno = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.BandejaVer]));
        (await ajeno.GetFromJsonAsync<JsonElement>($"{Base}?{filtro}", ct)).GetProperty("total").GetInt32().Should().Be(0);

        var excel = await cliente.GetAsync($"{Base}/excel?{filtro}&columnas=numero,plazoRespuesta", ct);
        excel.EnsureSuccessStatusCode();
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await excel.Content.ReadAsByteArrayAsync(ct)));
        await using var hoja = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml = System.Xml.Linq.XDocument.Load(hoja);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var filas = xml.Descendants(ns + "row").ToList();
        filas.Should().HaveCount(4);
        filas[0].Elements(ns + "c").Select(c => c.Value).Should().Equal("Número", "Fecha límite de respuesta", "Días vencidos");
        filas[1].Elements(ns + "c").Last().Value.Should().Be("1");
        filas[2].Elements(ns + "c").Last().Value.Should().Be("7");
    }
}

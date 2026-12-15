using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;
using static Flit.Comparendos.Tests.Reportes.EscenarioGerente;

namespace Flit.Comparendos.Tests.Bandeja;

/// <summary>
/// Frente 4: el siguiente paso en el detalle, la bandeja y el Excel. Lo que importa aquí es lo que el calculador puro no ve:
/// que el correo confirmable se resuelva por empresa, y que detalle, bandeja y Excel digan lo mismo.
/// </summary>
public sealed class SiguientePasoTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private async Task<Guid> CorreoAsync(Guid tenant, Guid comparendo, Guid dp, ClasificacionCorreo clasificacion, SentidoRespuestaOt? sentido, bool conAdjunto, CancellationToken ct)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>();
        var archivos = scope.ServiceProvider.GetRequiredService<RegistroArchivos>();
        var correo = new CorreoEntrante
        {
            Id = Guid.CreateVersion7(), MessageId = $"<{Guid.NewGuid():N}@organismo.prueba>", Remitente = "respuestas@movilidad.test", Asunto = "Respuesta", RecibidoEn = DateTimeOffset.UtcNow,
            CreadoEn = DateTimeOffset.UtcNow, Clasificacion = clasificacion, Estado = EstadoCorreoEntrante.Asociado, TenantId = tenant, ComparendoId = comparendo,
            DerechoPeticionId = dp, SentidoSugerido = sentido,
        };
        db.CorreosEntrantes.Add(correo);
        if (conAdjunto)
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes($"%PDF-1.4 {correo.Id}");
            var archivoId = await archivos.GuardarAsync(null, "correo_entrante", "respuesta.pdf", "application/pdf", bytes, ct);
            db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto
            {
                Id = Guid.CreateVersion7(), CorreoId = correo.Id, ArchivoId = archivoId, Nombre = "respuesta.pdf", ContentType = "application/pdf", TamanoBytes = bytes.Length,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            });
        }

        await db.SaveChangesAsync(ct);
        return correo.Id;
    }

    private static async Task<JsonElement> DetalleAsync(HttpClient c, Guid id, CancellationToken ct) => await c.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{id}", ct);

    private static async Task<List<JsonElement>> FilasAsync(HttpClient c, CancellationToken ct) =>
        (await c.GetFromJsonAsync<JsonElement>($"{Base}/comparendos?tamano=200", ct)).GetProperty("items").EnumerateArray().ToList();

    private static async Task<List<string>> ExcelAsync(HttpClient c, CancellationToken ct)
    {
        var r = await c.GetAsync($"{Base}/comparendos/excel?columnas=siguientePaso", ct);
        r.EnsureSuccessStatusCode();
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await r.Content.ReadAsByteArrayAsync(ct)));
        await using var hoja = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        return System.Xml.Linq.XDocument.Load(hoja).Descendants(ns + "row").Select(x => x.Value).ToList();
    }

    [Fact]
    public async Task ElSiguientePaso_EsElMismoEnDetalleBandejaYExcel_YElCorreoConfirmableNoCruzaEmpresas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (a, clienteA, daA) = await EmpresaConDpAsync(api, ct);
        var (b, clienteB, daB) = await EmpresaConDpAsync(api, ct);
        var idA = (await IngresarAsync(api, a, Item("SP-A")))["SPA"];
        var idB = (await IngresarAsync(api, b, Item("SP-B")))["SPB"];
        await DpAsync(clienteA, idA, daA, null, "2026-10-09", ct);
        await DpAsync(clienteB, idB, daB, null, "2026-10-09", ct);
        var dpA = await api.EnDbAsync(db => Task.FromResult(db.DerechosPeticion.Where(d => d.ComparendoId == idA).Select(d => d.Id).Single()));
        var dpB = await api.EnDbAsync(db => Task.FromResult(db.DerechosPeticion.Where(d => d.ComparendoId == idB).Select(d => d.Id).Single()));

        // Sin correo: ninguno de los dos tiene «revisar la respuesta».
        (await DetalleAsync(clienteA, idA, ct)).GetProperty("correoConfirmable").GetBoolean().Should().BeFalse();

        // A recibe una respuesta de fondo con adjunto. Otros correos NO cuentan: sin adjunto, un acuse, «otro» sin sentido,
        // y uno cruzado (del DP de B pero con la empresa de A).
        await CorreoAsync(a, idA, dpA, ClasificacionCorreo.AcuseEntrega, null, true, ct);
        await CorreoAsync(a, idA, dpA, ClasificacionCorreo.Otro, null, true, ct);
        await CorreoAsync(a, idA, dpA, ClasificacionCorreo.RespuestaFondo, null, false, ct);
        await CorreoAsync(a, idB, dpB, ClasificacionCorreo.RespuestaFondo, null, true, ct);
        (await DetalleAsync(clienteA, idA, ct)).GetProperty("correoConfirmable").GetBoolean().Should().BeFalse("ningún correo de A sirve todavía");
        (await DetalleAsync(clienteB, idB, ct)).GetProperty("correoConfirmable").GetBoolean().Should().BeFalse("el correo es de la empresa A, no de B");
        await CorreoAsync(a, idA, dpA, ClasificacionCorreo.Otro, SentidoRespuestaOt.Favorable, true, ct);

        var detalleA = await DetalleAsync(clienteA, idA, ct);
        detalleA.GetProperty("correoConfirmable").GetBoolean().Should().BeTrue();
        var pasoA = detalleA.GetProperty("siguientePaso");
        pasoA.GetProperty("codigo").GetString().Should().Be("RevisarRespuestaCorreo");
        pasoA.GetProperty("texto").GetString().Should().Be("El organismo respondió por correo: revise y confirme");
        detalleA.GetProperty("dp").GetProperty("valorAlRadicar").GetDecimal().Should().BeGreaterThan(0);
        var detalleB = await DetalleAsync(clienteB, idB, ct);
        detalleB.GetProperty("correoConfirmable").GetBoolean().Should().BeFalse();
        detalleB.GetProperty("siguientePaso").GetProperty("codigo").GetString().Should().NotBe("RevisarRespuestaCorreo");

        // La bandeja dice lo mismo que el detalle y solo trae lo de la empresa.
        var filasA = await FilasAsync(clienteA, ct);
        var filaA = filasA.Should().ContainSingle().Which;
        filaA.GetProperty("id").GetGuid().Should().Be(idA);
        filaA.GetProperty("siguientePaso").GetProperty("texto").GetString().Should().Be(pasoA.GetProperty("texto").GetString());
        filaA.GetProperty("habilesDescuento").ValueKind.Should().BeOneOf(JsonValueKind.Number, JsonValueKind.Null);
        var filaB = (await FilasAsync(clienteB, ct)).Should().ContainSingle().Which;
        filaB.GetProperty("id").GetGuid().Should().Be(idB);
        filaB.GetProperty("siguientePaso").GetProperty("codigo").GetString().Should().NotBe("RevisarRespuestaCorreo");

        // El Excel: encabezado «Siguiente paso» y una fila por comparendo de la empresa, con el mismo texto.
        var excelA = await ExcelAsync(clienteA, ct);
        excelA.Should().Equal("Siguiente paso", pasoA.GetProperty("texto").GetString());
        var excelB = await ExcelAsync(clienteB, ct);
        excelB.Should().HaveCount(2);
        excelB[1].Should().Be(filaB.GetProperty("siguientePaso").GetProperty("texto").GetString()).And.NotContain("correo");
    }
}

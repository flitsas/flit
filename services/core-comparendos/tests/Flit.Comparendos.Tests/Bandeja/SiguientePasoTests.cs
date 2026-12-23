using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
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
    private async Task<Guid> CorreoAsync(Guid tenant, Guid comparendo, Guid dp, ClasificacionCorreo clasificacion, SentidoRespuestaOt? sentido, bool conAdjunto, CancellationToken ct, EstadoCorreoEntrante estado = EstadoCorreoEntrante.Asociado)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>();
        var archivos = scope.ServiceProvider.GetRequiredService<RegistroArchivos>();
        var correo = new CorreoEntrante
        {
            Id = Guid.CreateVersion7(), MessageId = $"<{Guid.NewGuid():N}@organismo.prueba>", Remitente = "respuestas@movilidad.test", Asunto = "Respuesta", RecibidoEn = DateTimeOffset.UtcNow,
            CreadoEn = DateTimeOffset.UtcNow, Clasificacion = clasificacion, Estado = estado, TenantId = tenant, ComparendoId = comparendo,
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

    /// <summary>El «Siguiente paso» de cada fila del Excel, por número de comparendo (así se compara en la fila de ESE comparendo).</summary>
    private static async Task<Dictionary<string, string>> ExcelAsync(HttpClient c, CancellationToken ct)
    {
        var r = await c.GetAsync($"{Base}/comparendos/excel?columnas=numero,siguientePaso", ct);
        r.EnsureSuccessStatusCode();
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await r.Content.ReadAsByteArrayAsync(ct)));
        await using var hoja = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var filas = System.Xml.Linq.XDocument.Load(hoja).Descendants(ns + "row").Select(x => x.Elements(ns + "c").Select(k => k.Value).ToList()).ToList();
        filas[0].Should().Equal("Número", "Siguiente paso");
        return filas.Skip(1).ToDictionary(f => f[0], f => f[1]);
    }

    private static async Task<string> NumeroAsync(HttpClient c, Guid id, CancellationToken ct) => (await DetalleAsync(c, id, ct)).GetProperty("numero").GetString()!;

    private async Task<(Guid Empresa, HttpClient Cliente, Guid Id, Guid Dp)> EmpresaConDpEnviadoAsync(string numero, CancellationToken ct)
    {
        var (empresa, cliente, da) = await EmpresaConDpAsync(api, ct);
        var id = (await IngresarAsync(api, empresa, Item(numero)))[numero.Replace("-", "")];
        await DpAsync(api, cliente, id, da, null, "2026-10-09", ct);
        var dp = await api.EnDbAsync(db => Task.FromResult(db.DerechosPeticion.Where(d => d.ComparendoId == id).Select(d => d.Id).Single()));
        return (empresa, cliente, id, dp);
    }

    [Fact]
    public async Task ConConductorConCorreoYAviso_DetalleBandejaYExcelDicenLoMismo_YLosUltimosDiasDelCincuentaPidenElCambio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        // Notificado el 1-oct: el 50 % vence el 19-oct; el 14-oct quedan 3 hábiles (15, 16 y 19).
        api.Reloj.Hoy(new DateOnly(2026, 10, 14));
        var empresa = await EmpresaAsync(api, cambio: true);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Operador));
        var ids = await IngresarAsync(api, empresa, Item("CC-1", notificacion: new DateOnly(2026, 10, 1)), Item("CC-2", notificacion: new DateOnly(2026, 7, 1)), Item("CC-3", notificacion: new DateOnly(2026, 7, 1)));
        foreach (var n in new[] { "CC1", "CC2" })
        {
            await ConductorAsync(api, empresa, ids[n], TipoDocumento.CC, "79123456", "Juan Pérez");
            await api.EnDbAsync(async db =>
            {
                await db.Contraventores.Where(k => k.ComparendoId == ids[n]).ExecuteUpdateAsync(u => u.SetProperty(k => k.Correo, "juan@gestora.test"), ct);
                await db.Comparendos.Where(c => c.Id == ids[n]).ExecuteUpdateAsync(u => u.SetProperty(c => c.EstadoNotificacionConductor, EstadoNotificacionConductor.Aviso1), ct);
            });
        }

        var filas = await FilasAsync(cliente, ct);
        var excel = await ExcelAsync(cliente, ct);
        foreach (var (n, codigo, texto) in new[]
                 {
                     ("CC1", "SolicitarCambioDescuento", "Quedan 3 días del 50 %: solicite el cambio de contraventor"),
                     ("CC2", "SinPendientes", "Sin acciones pendientes"),
                     ("CC3", "AsignarConductor", "Falta el conductor responsable"),
                 })
        {
            var detalle = (await DetalleAsync(cliente, ids[n], ct)).GetProperty("siguientePaso");
            var fila = filas.Single(f => f.GetProperty("id").GetGuid() == ids[n]).GetProperty("siguientePaso");
            detalle.GetProperty("codigo").GetString().Should().Be(codigo, n);
            detalle.GetProperty("texto").GetString().Should().Be(texto, n);
            fila.GetProperty("codigo").GetString().Should().Be(codigo, "la bandeja dice lo mismo que el detalle: " + n);
            fila.GetProperty("texto").GetString().Should().Be(texto);
            excel[await NumeroAsync(cliente, ids[n], ct)].Should().Be(texto, "el Excel, en la fila de ese comparendo: " + n);
        }
    }

    /// <summary>R2 (REX): si la bandeja pierde el CORREO del conductor, «Avise al conductor» desaparece; esta prueba lo vigila.</summary>
    [Fact]
    public async Task ConductorConCorreoSinAviso_FueraDelCincuenta_PideAvisarEnDetalleBandejaYExcel()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 14));
        var empresa = await EmpresaAsync(api);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Operador));
        var id = (await IngresarAsync(api, empresa, Item("AV-1", notificacion: new DateOnly(2026, 7, 1))))["AV1"];
        await ConductorAsync(api, empresa, id, TipoDocumento.CC, "79123456", "Juan Pérez");
        await api.EnDbAsync(db => db.Contraventores.Where(k => k.ComparendoId == id).ExecuteUpdateAsync(u => u.SetProperty(k => k.Correo, "juan@gestora.test"), ct));

        var detalle = (await DetalleAsync(cliente, id, ct)).GetProperty("siguientePaso");
        detalle.GetProperty("codigo").GetString().Should().Be("EnviarAviso");
        detalle.GetProperty("texto").GetString().Should().Be("Avise al conductor");
        var fila = (await FilasAsync(cliente, ct)).Single().GetProperty("siguientePaso");
        fila.GetProperty("codigo").GetString().Should().Be("EnviarAviso", "la bandeja conoce el correo del conductor");
        (await ExcelAsync(cliente, ct))[await NumeroAsync(cliente, id, ct)].Should().Be("Avise al conductor");
    }

    [Fact]
    public async Task CorreoConfirmable_SoloCuentanLasRespuestasDelOrganismoConAdjunto_EnDetalleYBandeja()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (e, cliente, id, dp) = await EmpresaConDpEnviadoAsync("CF-1", ct);

        await CorreoAsync(e, id, dp, ClasificacionCorreo.AcuseEntrega, null, true, ct);
        await CorreoAsync(e, id, dp, ClasificacionCorreo.Otro, null, true, ct);
        await CorreoAsync(e, id, dp, ClasificacionCorreo.RespuestaFondo, null, false, ct);
        (await DetalleAsync(cliente, id, ct)).GetProperty("correoConfirmable").GetBoolean().Should().BeFalse("acuse, «otro» sin sentido y sin adjunto no son la respuesta");

        await CorreoAsync(e, id, dp, ClasificacionCorreo.Otro, SentidoRespuestaOt.Favorable, true, ct);
        var detalle = await DetalleAsync(cliente, id, ct);
        detalle.GetProperty("correoConfirmable").GetBoolean().Should().BeTrue();
        detalle.GetProperty("siguientePaso").GetProperty("codigo").GetString().Should().Be("RevisarRespuestaCorreo");
        (await FilasAsync(cliente, ct)).Single().GetProperty("siguientePaso").GetProperty("codigo").GetString().Should().Be("RevisarRespuestaCorreo");
        (await ExcelAsync(cliente, ct))[await NumeroAsync(cliente, id, ct)].Should().Be("El organismo respondió por correo: revise y confirme");
    }

    [Fact]
    public async Task CorreoConfirmable_NoCruzaEmpresas_NiEnDetalleNiEnBandejaNiEnExcel()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (a, _, idA, dpA) = await EmpresaConDpEnviadoAsync("AE-A", ct);
        var (_, clienteB, idB, dpB) = await EmpresaConDpEnviadoAsync("AE-B", ct);

        // Respuesta de fondo válida, pero de la empresa A: ni con el comparendo ni con el DP de B debe contar para B.
        await CorreoAsync(a, idB, dpB, ClasificacionCorreo.RespuestaFondo, null, true, ct);
        await CorreoAsync(a, idA, dpB, ClasificacionCorreo.RespuestaFondo, null, true, ct);

        (await DetalleAsync(clienteB, idB, ct)).GetProperty("correoConfirmable").GetBoolean().Should().BeFalse();
        var filas = await FilasAsync(clienteB, ct);
        filas.Should().ContainSingle().Which.GetProperty("id").GetGuid().Should().Be(idB);
        filas[0].GetProperty("siguientePaso").GetProperty("codigo").GetString().Should().NotBe("RevisarRespuestaCorreo");
        (await ExcelAsync(clienteB, ct)).Should().ContainSingle().Which.Value.Should().NotBe("El organismo respondió por correo: revise y confirme");
    }

    [Fact]
    public async Task ConConfirmableAsync_ConListaVacia_NoConsultaYDevuelveVacio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        (await api.EnDbAsync(db => Flit.Comparendos.Api.Modulos.Comparendos.SiguientePasoServicio.ConConfirmableAsync(db, [], ct))).Should().BeEmpty();
    }

    [Theory]
    [InlineData(EstadoCorreoEntrante.Pendiente)]
    [InlineData(EstadoCorreoEntrante.SinAsociar)]
    [InlineData(EstadoCorreoEntrante.Descartado)]
    public async Task ConConfirmableAsync_UnCorreoQueNoEstaAsociado_NoCuenta(EstadoCorreoEntrante estado)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (e, cliente, id, dp) = await EmpresaConDpEnviadoAsync("NA-1", ct);
        await CorreoAsync(e, id, dp, ClasificacionCorreo.RespuestaFondo, null, true, ct, estado);

        (await api.EnDbAsync(db => Flit.Comparendos.Api.Modulos.Comparendos.SiguientePasoServicio.ConConfirmableAsync(db, [id], ct))).Should().BeEmpty();
        (await DetalleAsync(cliente, id, ct)).GetProperty("correoConfirmable").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Detalle_TraeElValorAlRadicarDelDp_DelQueDependeElAhorro()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (_, cliente, id, _) = await EmpresaConDpEnviadoAsync("VR-1", ct);
        // Item(...) trae 604.100 de valor total: es el valor del comparendo cuando se radicó el DP.
        (await DetalleAsync(cliente, id, ct)).GetProperty("dp").GetProperty("valorAlRadicar").GetDecimal().Should().Be(604100m);
        // Sin DP el detalle no trae el bloque (no hay valor que mostrar).
        var sinDp = (await IngresarAsync(api, (await api.EnDbAsync(db => Task.FromResult(db.Comparendos.Where(c => c.Id == id).Select(c => c.TenantId).Single()))), Item("VR-2")))["VR2"];
        (await DetalleAsync(cliente, sinDp, ct)).GetProperty("dp").ValueKind.Should().Be(JsonValueKind.Null);
    }
}

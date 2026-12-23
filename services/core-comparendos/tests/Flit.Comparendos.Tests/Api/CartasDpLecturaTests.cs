using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0: lo que la lista y la ficha de las cartas no deben deducir por su cuenta (plazo que cuenta, valor completo, si se reintenta, qué alega).</summary>
public sealed class CartasDpLecturaTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Raiz = "/api/v1/comparendos";
    private static readonly DateOnly DeLaCarta = new(2026, 11, 3);
    private static readonly DateOnly DeLaInsistencia = new(2026, 11, 25);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ElPlazoQueCuenta_EsElMasProximoDeLosQueEsperan_YNoElDeLaCarta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, carta) = await CartaAsync("PLAZO", 3);
        (await FilaAsync(cliente)).GetProperty("limiteVigente").GetString().Should().Be("2026-11-03");

        // Al 1 ya le resolvieron de fondo; la insistencia llevó al 2 (sin fondo) y al 3.
        await RenglonAsync(carta, 1, d => (d.Estado, d.RespuestaSentido) = (EstadoDp.Respondido, SentidoRespuestaOt.Favorable));
        await RenglonAsync(carta, 2, d => (d.RespuestaSentido, d.FechaLimiteRespuestaOt) = (SentidoRespuestaOt.SinFondo, DeLaInsistencia));
        await RenglonAsync(carta, 3, d => d.FechaLimiteRespuestaOt = DeLaInsistencia.AddDays(5));
        await api.EnDbAsync(async db =>
        {
            db.CartaDpInsistencias.AddRange(Insistencia(empresa, carta, 1, EstadoCartaDp.Descartada), Insistencia(empresa, carta, 2, EstadoCartaDp.Enviada));
            return await db.SaveChangesAsync(Ct);
        });

        var fila = await FilaAsync(cliente);
        fila.GetProperty("limiteVigente").GetString().Should().Be("2026-11-25");
        fila.GetProperty("fechaLimiteRespuesta").GetString().Should().Be("2026-11-03", "la de la carta es historia: no se mueve");
        fila.GetProperty("insistencias").GetInt32().Should().Be(1, "la descartada nunca salió");

        foreach (var orden in new[] { 2, 3 })
            await RenglonAsync(carta, orden, d => (d.Estado, d.RespuestaSentido) = (EstadoDp.Respondido, SentidoRespuestaOt.Desfavorable));
        (await FilaAsync(cliente)).GetProperty("limiteVigente").ValueKind.Should().Be(JsonValueKind.Null, "nadie espera respuesta");
    }

    [Fact]
    public async Task DiceCuantosNoTraenValor_ParaQueNadieLeaUnTotalQueNoEs()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente, carta) = await CartaAsync("VALOR", 3);
        (await FilaAsync(cliente)).GetProperty("sinValor").GetInt32().Should().Be(0);

        await RenglonAsync(carta, 2, d => d.ValorAlRadicar = null);

        (await FilaAsync(cliente)).GetProperty("sinValor").GetInt32().Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SiSePuedeReintentar_LoDiceLaApi_AunqueElMotivoNoQuepa(bool reintentable)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, carta) = await CartaAsync(reintentable ? "SIRVE" : "NOSIRVE", 1);
        (await DetalleAsync(cliente, carta)).GetProperty("reintentable").GetBoolean().Should().BeFalse("no ha fallado");
        await RenglonAsync(carta, 1, d => d.Estado = EstadoDp.Enviando);
        await api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == carta).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCartaDp.EnPreparacion).SetProperty(c => c.DatosDocumento, "{}"), Ct));

        await using (var scope = api.App.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<EnvioCartas>().FallarAsync(carta, new string('m', 700), reintentable, Ct);

        var d = await DetalleAsync(cliente, carta);
        d.GetProperty("reintentable").GetBoolean().Should().Be(reintentable);
        d.GetProperty("motivoFallo").GetString()!.Length.Should().Be(500);
        if (!reintentable)
            d.GetProperty("motivoFallo").GetString().Should().EndWith("Descarta esta carta y ármala de nuevo");

        // Una carta de antes, sin lo que hace falta para volver a armarla, tampoco.
        await api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == carta).ExecuteUpdateAsync(u => u.SetProperty(c => c.DatosDocumento, (string?)null), Ct));
        (await DetalleAsync(cliente, carta)).GetProperty("reintentable").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task LosArgumentos_VanConElNombreDelTextoConQueSalioLaCarta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, carta) = await CartaAsync("NOMBRES", 2);
        await RenglonAsync(carta, 1, d => d.Argumentos = ["F", "C"]);
        await RenglonAsync(carta, 2, d => d.Argumentos = ["C"]);
        (await NombresAsync(cliente, carta)).Should().Equal(("C", "Caducidad"), ("F", "Notificación"));

        var (vieja, vigente) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await api.EnDbAsync(async db =>
        {
            db.TextosDpVersion.AddRange(Texto(empresa, vieja, 1, EstadoTextoDp.Retirada, "Pérdida de competencia"), Texto(empresa, vigente, 2, EstadoTextoDp.Aprobada, "Vencimiento del término"));
            await db.SaveChangesAsync(Ct);
            return await db.CartasDp.Where(c => c.Id == carta).ExecuteUpdateAsync(u => u.SetProperty(c => c.TextoVersionId, vieja), Ct);
        });

        (await NombresAsync(cliente, carta)).Should().Equal(("C", "Pérdida de competencia"), ("F", "Notificación"));
    }

    [Fact]
    public async Task ElDetalleDelComparendo_DiceEnQueCartaVa_YSoloLoSuyo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, carta) = await CartaAsync("DETALLE", 3);
        await RenglonAsync(carta, 1, d => d.Argumentos = ["F", "C"]);
        await RenglonAsync(carta, 2, d => d.Argumentos = ["A"]);
        // La insistencia enviada llevó solo al 1; la descartada y la que llevó al 2 no son suyas.
        await RenglonAsync(carta, 1, d => (d.RespuestaSentido, d.FechaLimiteRespuestaOt) = (SentidoRespuestaOt.SinFondo, DeLaInsistencia));
        await api.EnDbAsync(async db =>
        {
            var dps = await db.DerechosPeticion.Where(d => d.CartaId == carta).OrderBy(d => d.Orden).Select(d => d.Id).ToListAsync(Ct);
            foreach (var (numero, estado, dp) in new[] { (1, EstadoCartaDp.Descartada, dps[0]), (2, EstadoCartaDp.Enviada, dps[0]), (3, EstadoCartaDp.Enviada, dps[1]) })
            {
                var i = Insistencia(empresa, carta, (short)numero, estado);
                db.CartaDpInsistencias.Add(i);
                db.CartaDpInsistenciaItems.Add(new CartaDpInsistenciaItem { InsistenciaId = i.Id, DerechoPeticionId = dp });
            }

            return await db.SaveChangesAsync(Ct);
        });

        var suya = await DelComparendoAsync(cliente, carta, 1);
        suya.GetProperty("id").GetGuid().Should().Be(carta);
        (suya.GetProperty("estado").GetString(), suya.GetProperty("canal").GetString(), suya.GetProperty("total").GetInt32()).Should().Be(("Enviada", "Correo", 3));
        suya.GetProperty("argumentos").EnumerateArray().Select(a => a.GetProperty("letra").GetString()).Should().Equal("C", "F");
        suya.GetProperty("argumentos")[0].GetProperty("nombre").GetString().Should().Be("Caducidad");
        suya.GetProperty("limiteVigente").GetString().Should().Be("2026-11-25", "la insistencia movió su plazo, no el de los demás");
        suya.GetProperty("insistencias").GetInt32().Should().Be(1);

        (await DelComparendoAsync(cliente, carta, 3)).GetProperty("limiteVigente").GetString().Should().Be("2026-11-03");
        (await DelComparendoAsync(cliente, carta, 3)).GetProperty("insistencias").GetInt32().Should().Be(0);
        await RenglonAsync(carta, 3, d => (d.Estado, d.RespuestaSentido) = (EstadoDp.Respondido, SentidoRespuestaOt.Favorable));
        (await DelComparendoAsync(cliente, carta, 3)).GetProperty("limiteVigente").ValueKind.Should().Be(JsonValueKind.Null, "ya le respondieron");
    }

    private TextoDpVersion Texto(Guid empresa, Guid id, int numero, EstadoTextoDp estado, string caducidad)
    {
        var flit = TextosDpSemilla.Contenido();
        return new TextoDpVersion
        {
            Id = id, TenantId = empresa, NumeroVersion = numero, Estado = estado, CreadoEn = api.Reloj.Ahora,
            Contenido = (flit with { Argumentos = [.. flit.Argumentos.Select(a => a.Letra == LetraArgumento.C ? a with { Corto = caducidad } : a)] }).AJson(),
        };
    }

    private CartaDpInsistencia Insistencia(Guid empresa, Guid carta, short numero, EstadoCartaDp estado) => new()
    {
        Id = Guid.CreateVersion7(), TenantId = empresa, CartaId = carta, Numero = numero, Estado = estado, Radicado = $"IDP-{Guid.NewGuid():N}"[..30], Total = 2, CreadoEn = api.Reloj.Ahora,
    };

    private async Task<(Guid Empresa, HttpClient Cliente, Guid Carta)> CartaAsync(string numero, int cuantos)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaAsync(api, dp: true);
        var ids = (await IngresarAsync(api, empresa, [.. Enumerable.Range(1, cuantos).Select(i => Item($"{numero}-{i}"))])).Values.ToList();
        var carta = await api.EnDbAsync(async db =>
        {
            var ot = await db.Comparendos.Where(c => c.Id == ids[0]).Select(c => c.OrganismoTransitoId!.Value).SingleAsync(Ct);
            var k = new CartaDp
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, Radicado = $"DP-{Guid.NewGuid():N}"[..30], PropietarioDocumento = NitGestora, OrganismoTransitoId = ot, Total = cuantos, ValorTotal = 1000m * cuantos,
                Estado = EstadoCartaDp.Enviada, FechaRadicacion = new DateOnly(2026, 10, 9), FechaLimiteRespuestaOt = DeLaCarta, CreadoEn = api.Reloj.Ahora,
            };
            db.CartasDp.Add(k);
            db.DerechosPeticion.AddRange(ids.Select((id, i) => new DerechoPeticion
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, ComparendoId = id, CartaId = k.Id, Orden = i + 1, Radicado = k.Radicado, OrganismoTransitoId = ot, ValorAlRadicar = 1000m,
                Estado = EstadoDp.Enviado, FechaRadicacion = k.FechaRadicacion, FechaLimiteRespuestaOt = DeLaCarta, CreadoEn = api.Reloj.Ahora,
            }));
            await db.SaveChangesAsync(Ct);
            return k.Id;
        });
        return (empresa, api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer])), carta);
    }

    private Task<int> RenglonAsync(Guid carta, int orden, Action<DerechoPeticion> cambio) => api.EnDbAsync(async db =>
    {
        cambio(await db.DerechosPeticion.SingleAsync(d => d.CartaId == carta && d.Orden == orden, Ct));
        return await db.SaveChangesAsync(Ct);
    });

    private static async Task<JsonElement> FilaAsync(HttpClient cliente) =>
        (await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/cartas-dp", Ct)).GetProperty("items").EnumerateArray().Single();

    private static Task<JsonElement> DetalleAsync(HttpClient cliente, Guid carta) => cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/cartas-dp/{carta}", Ct);

    private async Task<JsonElement> DelComparendoAsync(HttpClient cliente, Guid carta, int orden)
    {
        var comparendo = await api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.CartaId == carta && d.Orden == orden).Select(d => d.ComparendoId).SingleAsync(Ct));
        return (await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/comparendos/{comparendo}", Ct)).GetProperty("dp").GetProperty("carta");
    }

    private static async Task<List<(string, string)>> NombresAsync(HttpClient cliente, Guid carta) =>
        [.. (await DetalleAsync(cliente, carta)).GetProperty("argumentos").EnumerateArray().Select(a => (a.GetProperty("letra").GetString()!, a.GetProperty("nombre").GetString()!))];
}

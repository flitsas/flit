using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// DP 2.0: un correo sale cinco minutos antes de medianoche y se anota al otro día. El organismo lo tiene desde que salió: de ese día son la
/// radicación y el plazo.
/// </summary>
public sealed class CartasDpHoraDeEnvioTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>, IAsyncLifetime
{
    private const string Otro = "otro@movilidad.test";
    private static readonly DateOnly Dia = new(2026, 10, 14), Limite = new(2026, 11, 5);
    private static readonly DateTimeOffset Salio = new(2026, 10, 15, 4, 55, 0, TimeSpan.Zero), AlOtroDia = Salio.AddMinutes(11);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        (Api.AlEnviar, Api.Corte.Siempre) = (null, false);
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task LaCarta_QuedaRadicadaElDiaEnQueSalio()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("HORACARTA", 2);
        Api.Reloj.Ahora = Salio;
        var (id, radicado) = await CrearAsync(cliente, ids);
        await SaleSinAnotarseAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviando);

        await AnotarAsync(AlOtroDia);

        Api.Enviados.Count(c => c.Asunto.Contains(radicado, StringComparison.Ordinal)).Should().Be(1);
        var (carta, dps, _) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, EnviadaEn = Salio, FechaRadicacion = Dia, FechaLimiteRespuestaOt = Limite });
        dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaRadicacion == Dia && d.FechaLimiteRespuestaOt == Limite);
        (await HorasAsync(ids, TipoEventoTimeline.DpEnviado)).Should().Equal(Salio, Salio);
        (await ResponderAsync(cliente, ids[0], Dia)).StatusCode.Should().Be(HttpStatusCode.NoContent, "contestaron el mismo día en que salió");
    }

    [Fact]
    public async Task LaInsistencia_QuedaRadicadaElDiaEnQueSalio()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("HORAINSISTE", 2);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        DateTimeOffset salio = new(2026, 11, 5, 4, 55, 0, TimeSpan.Zero);
        Api.Reloj.Ahora = salio;
        var r = await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{id}/insistencias", new { claveSolicitud = Guid.NewGuid() }, Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        await SaleSinAnotarseAsync();

        await AnotarAsync(salio.AddMinutes(11));

        DateOnly dia = new(2026, 11, 4), limite = new(2026, 11, 26);
        (await Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleAsync(i => i.CartaId == id, Ct))).Should()
            .BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, EnviadaEn = salio, FechaRadicacion = dia, FechaLimiteRespuestaOt = limite });
        (await LeerAsync(id)).Dps.Should().HaveCount(2).And.OnlyContain(d => d.FechaRadicacion == dia && d.FechaLimiteRespuestaOt == limite);
        (await HorasAsync(ids, TipoEventoTimeline.DpInsistenciaEnviada)).Should().Equal(salio, salio);
    }

    /// <summary>Con dos buzones se decide cuando terminan los dos, y el segundo puede terminar al otro día.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConDosBuzones_CuentaElPrimeroQueLaRecibio(bool elOtroTambien)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync($"HORADOS{elOtroTambien}", 1);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Otro, "Peticiones"));
        Api.Reloj.Ahora = Salio;
        Api.Fallan[Otro] = "TIEMPO_AGOTADO";
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviando, "falta un buzón");

        if (elOtroTambien)
            Api.Fallan.Clear();
        else
            Api.Fallan[Otro] = "ERROR";
        await AnotarAsync(AlOtroDia);

        (await LeerAsync(id)).Carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, EnviadaEn = Salio, FechaRadicacion = Dia, FechaLimiteRespuestaOt = Limite });
    }

    [Fact]
    public async Task ElQueDejoDeAparecerEseMismoDia_QuedaPorConfirmar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("HORASALIO", 2);
        Api.Reloj.Ahora = Salio;
        var (id, _) = await CrearAsync(cliente, ids);
        await SaleSinAnotarseAsync();
        Api.Reloj.Ahora = Salio.AddMinutes(3);
        var nit = await Api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa).Select(n => n.NumeroBase).SingleAsync(Ct));
        Api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("HORASALIO-2")]);
        await Api.CicloAsync(CanalIngesta.SimitNit, empresa);

        await AnotarAsync(AlOtroDia);

        var dps = (await LeerAsync(id)).Dps;
        dps.Single(d => d.ComparendoId == ids[0]).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);
        dps.Single(d => d.ComparendoId == ids[1]).RespuestaSentido.Should().BeNull();
    }

    /// <summary>Uno de antes de las cartas que estaba saliendo al desplegar.</summary>
    [Fact]
    public async Task ElQueNoTieneCarta_TambienQuedaRadicadoElDiaEnQueSalio()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, ids) = await FallidaAsync("HORASINCARTA", 1);
        var correo = await Api.EnDbAsync(async db =>
        {
            var suyo = await db.Comunicaciones.Where(m => m.CartaId == id).Select(m => m.Id).SingleAsync(Ct);
            await db.Comunicaciones.Where(m => m.Id == suyo).ExecuteUpdateAsync(u => u.SetProperty(m => m.CartaId, (Guid?)null).SetProperty(m => m.Estado, EstadoComunicacion.Pendiente).SetProperty(m => m.EnviadoEn, Salio), Ct);
            var dci = await db.Tipologias.Where(t => t.Codigo == "DCI").Select(t => t.Id).SingleAsync(Ct);
            await db.DerechosPeticion.Where(d => d.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.CartaId, (Guid?)null).SetProperty(d => d.Estado, EstadoDp.Enviando).SetProperty(d => d.TipologiaId, dci), Ct);
            return suyo;
        });
        Api.Reloj.Ahora = AlOtroDia;

        await TerminarAsync(correo, () => Task.CompletedTask);

        (await Api.EnDbAsync(db => db.DerechosPeticion.AsNoTracking().SingleAsync(d => d.ComparendoId == ids[0], Ct))).Should()
            .BeEquivalentTo(new { Estado = EstadoDp.Enviado, FechaRadicacion = Dia, FechaLimiteRespuestaOt = Limite });
        (await HorasAsync(ids, TipoEventoTimeline.DpEnviado)).Should().Equal(Salio);
    }

    // ── Ayudas ──

    /// <summary>El correo sale, y la base no deja anotarlo.</summary>
    private async Task SaleSinAnotarseAsync()
    {
        Api.AlEnviar = () => Api.Corte.Siempre = true;
        await FluentActions.Awaiting(ProcesarAsync).Should().ThrowAsync<InvalidOperationException>();
        (Api.AlEnviar, Api.Corte.Siempre) = (null, false);
    }

    private async Task AnotarAsync(DateTimeOffset cuando)
    {
        Api.Reloj.Ahora = cuando;
        await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharPendientesAsync(Ct);
    }

    private Task<List<DateTimeOffset>> HorasAsync(Guid[] comparendos, TipoEventoTimeline tipo) =>
        Api.EnDbAsync(db => db.Timeline.Where(e => comparendos.Contains(e.ComparendoId) && e.Tipo == tipo).Select(e => e.OcurridoEn).ToListAsync(Ct));

    private static async Task<HttpResponseMessage> ResponderAsync(HttpClient cliente, Guid comparendo, DateOnly fecha)
    {
        using var pdf = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 respuesta")) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } };
        using var form = new MultipartFormDataContent { { new StringContent($"{fecha:yyyy-MM-dd}"), "fecha" }, { new StringContent("OT-1"), "radicadoOt" }, { new StringContent("Desfavorable"), "sentido" }, { pdf, "archivo", "respuesta.pdf" } };
        return await cliente.PostAsync($"{Raiz}/comparendos/{comparendo}/dp/respuesta", form, Ct);
    }
}

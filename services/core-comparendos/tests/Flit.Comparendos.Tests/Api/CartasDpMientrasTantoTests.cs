using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0: mientras se guarda un archivo o se arma una carta, nadie espera por ella, y si algo cambió no sale lo viejo.</summary>
public sealed class CartasDpMientrasTantoTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>, IAsyncLifetime
{
    private const string Segundo = "segundo@movilidad.test", Nuevo = "nuevo@movilidad.test";
    private static readonly DateOnly Vencida = new(2026, 11, 4);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        (Api.AlGuardar, Api.AlLeerTexto) = (null, null);
        return ValueTask.CompletedTask;
    }

    // ── Guardar archivos ──

    [Fact]
    public async Task AlResponderDeAUno_ElPdfSeSubeSinBloquearNada_YSoloSiSePuedeResponder()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await EnviadaAsync("SUBE", 1);
        var guardados = Vigilar(id, 1);

        (await ResponderAsync(cliente, ids[0])).StatusCode.Should().Be(HttpStatusCode.NoContent);

        guardados.Should().Equal(("respuesta_ot", true));
        var dp = (await LeerAsync(id)).Dps.Single();
        dp.RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable);
        (await Api.EnDbAsync(db => db.Archivos.Where(a => a.Id == dp.RespuestaArchivoId).Select(a => a.Dominio).SingleAsync(Ct))).Should().Be("respuesta_ot");

        (await CodigoAsync(await ResponderAsync(cliente, ids[0]))).Should().Be("RESPUESTA_REGISTRADA");
        guardados.Should().HaveCount(1, "un PDF subido no se puede borrar");
    }

    [Fact]
    public async Task SiOtroRespondeMientrasSeSubeElPdf_QuedaLaPrimera()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await EnviadaAsync("DOSALAVEZ", 1);
        Api.AlGuardar = async _ =>
        {
            Api.AlGuardar = null;
            (await ResponderAsync(cliente, ids[0], "Desfavorable")).EnsureSuccessStatusCode();
        };

        (await CodigoAsync(await ResponderAsync(cliente, ids[0]))).Should().Be("RESPUESTA_REGISTRADA");

        (await LeerAsync(id)).Dps.Single().RespuestaSentido.Should().Be(SentidoRespuestaOt.Desfavorable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ElPdfYLosCorreos_SeGuardanSinBloquearLaCarta(bool insistencia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync($"HTML{insistencia}", 2);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, "Otro"));
        var (id, _) = await CrearAsync(cliente, ids);
        if (insistencia)
        {
            await ProcesarAsync();
            Api.Reloj.Hoy(Vencida);
            (await InsistirAsync(cliente, id)).EnsureSuccessStatusCode();
        }

        var guardados = Vigilar(id, 2);

        await ProcesarAsync();

        guardados.Should().Equal(("derecho_peticion", true), ("correo_html", true), ("correo_html", true));
        var correos = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id && m.CartaInsistenciaId != null == insistencia).Select(m => new { m.Estado, Adjuntos = db.ComunicacionAdjuntos.Count(a => a.ComunicacionId == m.Id) }).ToListAsync(Ct));
        correos.Should().HaveCount(2).And.OnlyContain(m => m.Estado == EstadoComunicacion.Enviado && m.Adjuntos == (insistencia ? 2 : 1));
    }

    // ── Reintentar ──

    [Fact]
    public async Task SiPaganUnComparendoJustoAlReintentar_LaCartaNoSale()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync("JUSTO", 2);
        // La primera revisión ya leyó los comparendos.
        Api.AlLeerTexto = () => Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));

        var r = await ReintentarAsync(cliente, id);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await JsonAsync(r)).GetProperty("error").GetString().Should().Contain("JUSTO-1: El comparendo está marcado como pagado.");
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
    }

    [Fact]
    public async Task MientrasSeRevisaPorUltimaVez_NadieCambiaSusComparendos()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _) = await FallidaAsync("REVISA", 2);
        int? libres = null;
        Api.AlLeerTexto = () =>
        {
            Api.AlLeerTexto = async () => libres = await ComparendosLibresAsync(id);
            return Task.CompletedTask;
        };

        (await ReintentarAsync(cliente, id)).EnsureSuccessStatusCode();

        libres.Should().Be(0);
    }

    // ── Un armado que se demora más de diez minutos ──

    [Theory]
    [InlineData("primero")]
    [InlineData("segundo")]
    [InlineData("copia")]
    [InlineData("portal")]
    public async Task SiLaReintentanAOtroLadoMientrasSeArma_LoViejoNoSale(string cambio)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync($"DEMORA{cambio}", 1);
        await BuzonesAsync(string.Empty);
        var (id, radicado) = await CrearAsync(cliente, ids);
        MientrasSeArma(radicado, async () =>
        {
            await BuzonesAsync(cambio);
            (await ReintentarAsync(cliente, id)).EnsureSuccessStatusCode();
        });

        await ProcesarAsync();

        (await LeerAsync(id)).Carta.Estado.Should().Be(cambio == "portal" ? EstadoCartaDp.PorRadicar : EstadoCartaDp.Enviada);
        Destinos(radicado).Should().BeEquivalentTo(cambio == "portal" ? [] : Buzones(cambio));
    }

    [Theory]
    [InlineData("otro buzón")]
    [InlineData("contestaron por uno")]
    public async Task SiReintentanLaInsistenciaCambiadaMientrasSeArma_LoViejoNoSale(string caso)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var buzones = caso == "otro buzón" ? "segundo" : string.Empty;
        var (id, cliente, ids) = await EnviadaAsync($"DEMORAINS{buzones}", 2);
        await BuzonesAsync(string.Empty);
        Api.Reloj.Hoy(Vencida);
        (await InsistirAsync(cliente, id)).EnsureSuccessStatusCode();
        var insistencia = await Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleAsync(i => i.CartaId == id, Ct));
        MientrasSeArma(insistencia.Radicado, async () =>
        {
            await BuzonesAsync(buzones);
            if (caso == "contestaron por uno")
                (await ResponderAsync(cliente, ids[0])).EnsureSuccessStatusCode();
            (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/insistencias/{insistencia.Id}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        });

        await ProcesarAsync();

        Destinos(insistencia.Radicado).Should().BeEquivalentTo(Buzones(buzones));
        Api.Insistidas.Last(s => s.Radicado == insistencia.Radicado).Original.Renglones.Select(r => r.ComparendoId).Should()
            .BeEquivalentTo(caso == "contestaron por uno" ? [ids[1]] : ids, "el documento que salió es el que se armó después de reintentarla");
    }

    // ── Ayudas ──

    private async Task<(Guid Id, HttpClient Cliente, Guid[] Comparendos)> EnviadaAsync(string prefijo, int cuantos)
    {
        var (_, cliente, ids) = await ListaAsync(prefijo, cuantos);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        return (id, cliente, ids);
    }

    /// <summary>Lo que se va guardando y si, mientras tanto, la carta y sus comparendos estaban libres para los demás.</summary>
    private ConcurrentQueue<(string Tipo, bool Libre)> Vigilar(Guid carta, int comparendos)
    {
        var guardados = new ConcurrentQueue<(string, bool)>();
        Api.AlGuardar = async tipo =>
        {
            var libre = await Api.EnDbAsync(db => db.Database.SqlQuery<Guid>($"""SELECT id AS "Value" FROM comparendos.carta_dp WHERE id = {carta} FOR UPDATE SKIP LOCKED""").ToListAsync(Ct));
            guardados.Enqueue((tipo, libre.Count == 1 && await ComparendosLibresAsync(carta) == comparendos));
        };
        return guardados;
    }

    private async Task<int> ComparendosLibresAsync(Guid carta) => (await Api.EnDbAsync(db => db.Database.SqlQuery<Guid>($"""
        SELECT c.id AS "Value" FROM comparendos.comparendo c JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id
        WHERE d.carta_id = {carta} FOR UPDATE OF c, d SKIP LOCKED
        """).ToListAsync(Ct))).Count;

    /// <summary>Mientras uno la arma pasan los diez minutos, otro la toma y no puede armarla, y alguien la reintenta.</summary>
    private void MientrasSeArma(string radicado, Func<Task> reintento) => Api.AlArmar[radicado] = async () =>
    {
        Api.AlArmar[radicado] = () => throw new InvalidOperationException("Falla de prueba.");
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(11);
        await ProcesarAsync();
        Api.AlArmar.TryRemove(radicado, out _);
        await reintento();
    };

    private static string[] Buzones(string cambio) => cambio switch
    {
        "primero" => [Nuevo, Segundo, Copia],
        "segundo" => [Buzon, Nuevo, Copia],
        "copia" => [Buzon, Segundo, Nuevo],
        _ => [Buzon, Segundo, Copia],
    };

    private Task BuzonesAsync(string cambio)
    {
        var suyos = Buzones(cambio);
        return CanalAsync(cambio == "portal" ? CanalRadicacionDp.Portal : CanalRadicacionDp.Correo, (suyos[0], "Peticiones"), (suyos[1], "Peticiones"), (suyos[2], "Otro"));
    }

    private List<string> Destinos(string radicado) => [.. Api.Enviados.Where(c => c.Asunto.Contains(radicado, StringComparison.Ordinal)).Select(c => c.DestinatarioEmail)];

    private static Task<HttpResponseMessage> ReintentarAsync(HttpClient cliente, Guid carta) => cliente.PostAsync($"{Raiz}/cartas-dp/{carta}/reintentar", null, Ct);

    private static Task<HttpResponseMessage> InsistirAsync(HttpClient cliente, Guid carta) =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/insistencias", new { claveSolicitud = Guid.NewGuid() }, Ct);

    private static async Task<HttpResponseMessage> ResponderAsync(HttpClient cliente, Guid comparendo, string sentido = "Favorable")
    {
        using var pdf = new ByteArrayContent(Encoding.ASCII.GetBytes($"%PDF-1.4 {Guid.NewGuid()}")) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } };
        using var form = new MultipartFormDataContent { { new StringContent("2026-10-09"), "fecha" }, { new StringContent("OT-1"), "radicadoOt" }, { new StringContent(sentido), "sentido" }, { pdf, "archivo", "respuesta.pdf" } };
        return await cliente.PostAsync($"{Raiz}/comparendos/{comparendo}/dp/respuesta", form, Ct);
    }
}

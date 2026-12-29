using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// DP 2.0: un comparendo deja de aparecer en la fuente antes de que su carta quede «Enviada», así que la consulta no lo marca. Si fue desde
/// el día en que el organismo la recibió, queda favorable por confirmar; si fue antes, no fue por la carta y tampoco se insiste por él.
/// </summary>
public sealed class CartasDpDesaparecidosTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>, IAsyncLifetime
{
    private const string Antes = "dejó de aparecer antes de que el organismo recibiera la carta";
    private static readonly DateOnly Recibida = new(2026, 10, 13);

    /// <summary>Las 11:59 de la noche del 12 en Colombia: en hora universal ya es el 13.</summary>
    private static readonly DateTimeOffset LaNocheAnterior = new(2026, 10, 13, 4, 59, 0, TimeSpan.Zero);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        Api.AlEnviar = null;
        return ValueTask.CompletedTask;
    }

    // ── Desde que la recibió ──

    [Theory]
    [InlineData("2026-10-13T04:59:00Z", null)]
    [InlineData("2026-10-13T05:00:00Z", "2026-10-13")]
    [InlineData("2026-10-14T15:00:00Z", "2026-10-14")]
    public async Task AlRadicarla_SoloCuentaElQueDejoDeAparecerDesdeEseDia(string cuando, string? dia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var salio = DateTimeOffset.Parse(cuando, CultureInfo.InvariantCulture);
        var (id, cliente, ids, empresa, prefijo) = await PorRadicarAsync($"SALIO{salio:ddHHmm}");
        await SoloQuedanAsync(empresa, salio, $"{prefijo}-2");
        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.Estado == EstadoDp.PorRadicar, "la consulta solo marca los enviados");

        // La persona la registra dos días después de radicarla.
        Api.Reloj.Hoy(Recibida.AddDays(2));
        await RadicadaAsync(cliente, id);

        var (_, dps, comparendos) = await LeerAsync(id);
        dps.Should().OnlyContain(d => d.FechaRadicacion == Recibida);
        comparendos.Should().OnlyContain(c => c.TieneDp);
        var (suyo, otro) = (dps.Single(d => d.ComparendoId == ids[0]), dps.Single(d => d.ComparendoId == ids[1]));
        (suyo.Estado, suyo.RespuestaSentido, suyo.RespuestaRegistradaEn).Should().Be(dia is null ? (EstadoDp.Enviado, null, null) : (EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar, Api.Reloj.Ahora));
        (otro.Estado, otro.RespuestaSentido).Should().Be((EstadoDp.Enviado, null));
        var eventos = await EventosAsync(ids, TipoEventoTimeline.DpFavorablePorConfirmar);
        if (dia is null)
            eventos.Should().BeEmpty();
        else
            eventos.Should().ContainSingle().Which.Should().StartWith($"Dejó de aparecer en la fuente el {dia}, con el DP {suyo.Radicado} enviado", "se anota tarde, pero dice cuándo fue");
    }

    [Fact]
    public async Task SiDejaDeAparecerMientrasSaleElCorreo_QuedaPorConfirmar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("SALIENDO", 2);
        var (id, _) = await CrearAsync(cliente, ids);
        Api.AlEnviar = () =>
        {
            Api.AlEnviar = null;
            Esperar(() => SoloQuedanAsync(empresa, Api.Reloj.Ahora, "SALIENDO-2"));
        };

        await ProcesarAsync();

        (await EstadosAsync(id, ids)).Should().Equal((EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar), (EstadoDp.Enviado, null));
    }

    [Fact]
    public async Task SiElCorreoSaleDiasDespuesDeQueDejoDeAparecer_NoCuenta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, ids) = await FallidaAsync("SALIOTARDE", 2);
        var (empresa, correo) = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).Select(m => new ValueTuple<Guid, Guid>(m.TenantId!.Value, m.Id)).SingleAsync(Ct));
        await SoloQuedanAsync(empresa, Api.Reloj.Ahora.AddDays(1), "SALIOTARDE-2");
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddDays(3);

        // El correo que había fallado termina de salir ese día.
        await TerminarAsync(correo, () => Task.CompletedTask);

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        (await EstadosAsync(id, ids)).Should().Equal((EstadoDp.Enviado, null), (EstadoDp.Enviado, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SiLaConsultaLoEstaMarcandoEnEseMomento_SeEsperaYSeVeComoQuedo(bool porCorreo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        Guid carta, correo = default;
        HttpClient cliente;
        Guid[] ids;
        if (porCorreo)
        {
            (carta, cliente, ids) = await FallidaAsync("ALAVEZC", 2);
            correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == carta).Select(m => m.Id).SingleAsync(Ct));
        }
        else
        {
            (carta, cliente, ids, _, _) = await PorRadicarAsync("ALAVEZP");
        }

        Api.Reloj.Hoy(Recibida);

        // Lo mismo que hace la consulta: toma el comparendo y su derecho de petición, y no guarda hasta el final.
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        Task enviada = Task.CompletedTask;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Activo, false).SetProperty(c => c.MotivoInactivacion, MotivoInactivacion.DesaparecidoFuente).SetProperty(c => c.InactivadoEn, Api.Reloj.Ahora), Ct);
            await db.ComparendoFuentes.Where(x => x.ComparendoId == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(x => x.Presente, false).SetProperty(x => x.AusenteDesde, Api.Reloj.Ahora), Ct);
            enviada = porCorreo ? TerminarAsync(correo, () => Task.CompletedTask) : RadicadaAsync(cliente, carta);
            await EsperandoCandadoAsync();
            await tx.CommitAsync(Ct);
        });
        await enviada;

        (await EstadosAsync(carta, ids)).Should().Equal((EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar), (EstadoDp.Enviado, null));
    }

    // ── Antes de que la recibiera ──

    [Fact]
    public async Task ElQueSalioAntes_NoVenceNiSeInsistePorEl_YSiVuelveAAparecerTodoVuelve()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa, prefijo) = await PorRadicarAsync("SALIOANTES");
        await SoloQuedanAsync(empresa, LaNocheAnterior, $"{prefijo}-2");
        Api.Reloj.Hoy(Recibida);
        await RadicadaAsync(cliente, id);
        var limite = (await LeerAsync(id)).Carta.FechaLimiteRespuestaOt!.Value;
        Api.Reloj.Hoy(limite.AddDays(1));
        var numero = (await LeerAsync(id)).Comparendos.Single(c => c.Id == ids[0]).Numero;

        // Queda el otro: la carta está vencida, pero solo por él.
        (await ComoSeVeAsync(cliente, id, ids[0])).Should().Be(new Vista(true, true, $"{limite:yyyy-MM-dd}", 1, 1, 1, 1, "DejoDeAparecer", null, false));
        var preparada = await JsonAsync(await PrepararAsync(cliente, id));
        preparada.GetProperty("comparendos").EnumerateArray().Select(c => c.GetProperty("comparendoId").GetGuid()).Should().Equal(ids[1]);
        preparada.GetProperty("advertencias").EnumerateArray().Select(a => a.GetString()).Should().Contain($"El comparendo {numero} queda fuera: {Antes}.");
        var r = await PrepararAsync(cliente, id, ids);
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await r.Content.ReadAsStringAsync(Ct)).Should().Contain("COMPARENDO_SALIO_ANTES").And.Contain($"El comparendo {numero}");

        // Contestan por el otro: ya no hay nada vencido.
        (await ResponderAsync(cliente, ids[1])).EnsureSuccessStatusCode();
        (await ComoSeVeAsync(cliente, id, ids[0])).Should().Be(new Vista(false, false, null, 0, 0, 0, 0, "DejoDeAparecer", null, false));
        (await CodigoAsync(await PrepararAsync(cliente, id))).Should().Be("COMPARENDO_SALIO_ANTES");

        await SoloQuedanAsync(empresa, Api.Reloj.Ahora, $"{prefijo}-1", $"{prefijo}-2");
        (await ComoSeVeAsync(cliente, id, ids[0])).Should().Be(new Vista(true, true, $"{limite:yyyy-MM-dd}", 1, 1, 1, 1, null, $"{limite:yyyy-MM-dd}", true));
        (await JsonAsync(await PrepararAsync(cliente, id))).GetProperty("comparendos").EnumerateArray().Should().ContainSingle().Which.GetProperty("comparendoId").GetGuid().Should().Be(ids[0]);
    }

    /// <summary>Una carta con uno que espera, uno pagado y uno inactivado a mano, y otra solo con uno que salió antes: vencido hay uno, se mire donde se mire.</summary>
    [Fact]
    public async Task ElReporte_LaListaDeCartasYLaBandeja_CuentanLosMismosVencidos()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("TRESCUENTAS", 4);
        var (lector, deOtra) = (await ConReportesAsync(empresa), await ConReportesAsync(await EmpresaAsync(Api, dp: true)));
        await CanalAsync(CanalRadicacionDp.Portal);
        Guid[] cartas = [(await CrearAsync(cliente, ids[..3])).Id, (await CrearAsync(cliente, ids[3..])).Id];
        await ProcesarAsync();
        await SoloQuedanAsync(empresa, LaNocheAnterior, "TRESCUENTAS-1", "TRESCUENTAS-2", "TRESCUENTAS-3");
        Api.Reloj.Hoy(Recibida);
        foreach (var carta in cartas)
            await RadicadaAsync(cliente, carta);
        var limite = (await LeerAsync(cartas[0])).Carta.FechaLimiteRespuestaOt!.Value;
        Api.Reloj.Hoy(limite.AddDays(1));
        static async Task<(int Reporte, Guid[] Listados, int Cartas, int Bandeja)> VencidosAsync(HttpClient lector)
        {
            var reporte = (await lector.GetFromJsonAsync<JsonElement>($"{Raiz}/reportes/dp?desde=2026-10-01&hasta=2026-10-31", Ct)).GetProperty("dp");
            return (reporte.GetProperty("totalVencidos").GetInt32(), [.. reporte.GetProperty("vencidos").EnumerateArray().Select(v => v.GetProperty("comparendoId").GetGuid()).Order()],
                (await lector.GetFromJsonAsync<JsonElement>($"{Raiz}/cartas-dp/resumen", Ct)).GetProperty("vencidas").GetInt32(),
                (await lector.GetFromJsonAsync<JsonElement>($"{Raiz}/comparendos?activos=todos&sinRespuestaFueraDePlazo=true", Ct)).GetProperty("total").GetInt32());
        }

        (await VencidosAsync(lector)).Should().BeEquivalentTo((3, ids[..3].Order().ToArray(), 1, 3), "todavía no se ha pagado ni inactivado ninguno");
        await PagarAsync(ids[1]);
        await InactivarAsync(empresa, ids[2]);

        (await VencidosAsync(lector)).Should().BeEquivalentTo((1, ids[..1], 1, 1));
        (await VencidosAsync(deOtra)).Should().BeEquivalentTo((0, Array.Empty<Guid>(), 0, 0));
    }

    // ── Los que inactivó una persona ──

    [Theory]
    [InlineData("antes de la carta")] // había dejado de aparecer: sin el motivo nuevo, la fecha de hoy lo devolvería a vencido
    [InlineData("con el plazo vencido")]
    public async Task ElQueSeInactivoAMano_NoVenceNiSeInsistePorEl_YSuRespuestaSeRegistra(string caso)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa, prefijo) = await PorRadicarAsync($"AMANO{caso.Length}");
        if (caso == "antes de la carta")
            await SoloQuedanAsync(empresa, LaNocheAnterior, $"{prefijo}-2");
        Api.Reloj.Hoy(Recibida);
        await RadicadaAsync(cliente, id);
        var limite = (await LeerAsync(id)).Carta.FechaLimiteRespuestaOt!.Value;
        Api.Reloj.Hoy(limite.AddDays(1));
        await InactivarAsync(empresa, ids[0]);
        var numero = (await LeerAsync(id)).Comparendos.Single(c => c.Id == ids[0]).Numero;

        (await ComoSeVeAsync(cliente, id, ids[0])).Should().Be(new Vista(true, true, $"{limite:yyyy-MM-dd}", 1, 1, 1, 1, "Inactivado", null, false));
        var preparada = await JsonAsync(await PrepararAsync(cliente, id));
        preparada.GetProperty("comparendos").EnumerateArray().Select(c => c.GetProperty("comparendoId").GetGuid()).Should().Equal(ids[1]);
        preparada.GetProperty("advertencias").EnumerateArray().Select(a => a.GetString()).Should().Contain($"El comparendo {numero} queda fuera: se inactivó a mano.");
        var r = await PrepararAsync(cliente, id, ids);
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var cuerpo = await r.Content.ReadAsStringAsync(Ct);
        cuerpo.Should().Contain("COMPARENDO_INACTIVADO").And.Contain($"El comparendo {numero}");

        // El otro se paga: tampoco queda por quién insistir, y se dicen los dos motivos.
        await PagarAsync(ids[1]);
        (await ComoSeVeAsync(cliente, id, ids[0])).Should().Be(new Vista(false, false, null, 0, 0, 0, 0, "Inactivado", null, false));
        r = await PrepararAsync(cliente, id);
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var error = await JsonAsync(r);
        (error.GetProperty("code").GetString(), error.GetProperty("error").GetString()).Should()
            .Be(("COMPARENDO_INACTIVADO", "Los comparendos de esta carta que esperan respuesta se inactivaron a mano o están marcados como pagados: no se insiste por ellos."));

        // Si coinciden los dos, manda el pago.
        await PagarAsync(ids[0]);
        (await ComoSeVeAsync(cliente, id, ids[0])).SinPlazo.Should().Be("Pagado");

        (await ResponderAsync(cliente, ids[0])).EnsureSuccessStatusCode();
        (await EstadosAsync(id, ids))[0].Should().Be((EstadoDp.Respondido, SentidoRespuestaOt.Desfavorable));
        (await ComoSeVeAsync(cliente, id, ids[0])).SinPlazo.Should().BeNull("ya contestaron por él");
    }

    [Fact]
    public async Task AlAnularSuRespuesta_ElQueSalioAntesTampocoCuenta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa, prefijo) = await PorRadicarAsync("ANULASALIO");
        await SoloQuedanAsync(empresa, LaNocheAnterior, $"{prefijo}-2");
        Api.Reloj.Hoy(Recibida);
        await RadicadaAsync(cliente, id);
        (await ResponderAsync(cliente, ids[0])).EnsureSuccessStatusCode();

        (await Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpAnular])).PostAsJsonAsync($"{Raiz}/comparendos/{ids[0]}/dp/anular-respuesta", new { motivo = "Era de otro" }, Ct)).EnsureSuccessStatusCode();

        (await EstadosAsync(id, ids)).Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.Sentido == null);
    }

    // ── Ayudas ──

    private async Task<(Guid Id, HttpClient Cliente, Guid[] Comparendos, Guid Empresa, string Prefijo)> PorRadicarAsync(string prefijo)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, 2);
        await CanalAsync(CanalRadicacionDp.Portal);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        return (id, cliente, ids, empresa, prefijo);
    }

    private async Task<HttpClient> ConReportesAsync(Guid empresa)
    {
        (await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/capacidades", new
        {
            hasRightPetitionModule = true, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = true,
            tipoIntegracionConductor = "Manual", conjuntoPlantillas = "Flit", requiereRepresentanteLegal = true,
        }, Ct)).EnsureSuccessStatusCode();
        return Api.Cliente(new UsuarioDePrueba(empresa, [.. Operador, Permisos.ReportesVer]));
    }

    private Task<int> PagarAsync(Guid comparendo) => Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == comparendo).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));

    /// <summary>Una consulta de verdad en ese momento, que solo trae esos.</summary>
    private async Task SoloQuedanAsync(Guid empresa, DateTimeOffset cuando, params string[] numeros)
    {
        Api.Reloj.Ahora = cuando;
        var nit = await Api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa).Select(n => n.NumeroBase).SingleAsync(Ct));
        Api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([.. numeros.Select(n => Item(n))]);
        await Api.CicloAsync(CanalIngesta.SimitNit, empresa);
    }

    private static async Task RadicadaAsync(HttpClient cliente, Guid carta)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent($"{Recibida:yyyy-MM-dd}"), "fecha" }, { new StringContent("2026-4455"), "radicadoOrganismo" }, { new StringContent("Portal"), "medio" },
            { new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 constancia")), "soporte", "constancia.pdf" },
        };
        var r = await cliente.PostAsync($"{Raiz}/cartas-dp/{carta}/radicar", form, Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
    }

    private async Task<HttpResponseMessage> ResponderAsync(HttpClient cliente, Guid comparendo)
    {
        using var pdf = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 respuesta")) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } };
        using var form = new MultipartFormDataContent { { new StringContent($"{ColombiaTime.DayOf(Api.Reloj.Ahora):yyyy-MM-dd}"), "fecha" }, { new StringContent("OT-1"), "radicadoOt" }, { new StringContent("Desfavorable"), "sentido" }, { pdf, "archivo", "respuesta.pdf" } };
        return await cliente.PostAsync($"{Raiz}/comparendos/{comparendo}/dp/respuesta", form, Ct);
    }

    private static Task<HttpResponseMessage> PrepararAsync(HttpClient cliente, Guid carta, Guid[]? ids = null) =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/insistencias/preparar", new { comparendoIds = ids }, Ct);

    private async Task<(EstadoDp Estado, SentidoRespuestaOt? Sentido)[]> EstadosAsync(Guid carta, Guid[] ids)
    {
        var dps = (await LeerAsync(carta)).Dps;
        return [.. ids.Select(c => dps.Single(d => d.ComparendoId == c)).Select(d => (d.Estado, d.RespuestaSentido))];
    }

    /// <summary>Todo lo que dice si una carta está vencida o por insistir, y cómo se ve uno de sus comparendos en la ficha, en su detalle y en la bandeja.</summary>
    private sealed record Vista(bool Vencida, bool PuedeInsistir, string? Limite, int Vencidas, int PorInsistir, int EnLista, int EnBandeja, string? SinPlazo, string? SuLimite, bool SuPlazoVencido);

    private static async Task<Vista> ComoSeVeAsync(HttpClient cliente, Guid carta, Guid comparendo)
    {
        Task<JsonElement> LeerJsonAsync(string ruta) => cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/{ruta}", Ct);
        var ficha = await LeerJsonAsync($"cartas-dp/{carta}");
        var (fila, resumen) = (ficha.GetProperty("carta"), await LeerJsonAsync("cartas-dp/resumen"));
        var renglon = ficha.GetProperty("comparendos").EnumerateArray().Single(c => c.GetProperty("comparendoId").GetGuid() == comparendo);
        var enBandeja = (await LeerJsonAsync("comparendos?activos=todos&tamano=50")).GetProperty("items").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == comparendo);
        return new Vista(
            fila.GetProperty("plazoVencido").GetBoolean(), fila.GetProperty("puedeInsistir").GetBoolean(), fila.GetProperty("limiteVigente").GetString(),
            resumen.GetProperty("vencidas").GetInt32(), resumen.GetProperty("porInsistir").GetInt32(), (await LeerJsonAsync("cartas-dp?vencidas=true")).GetProperty("total").GetInt32(),
            (await LeerJsonAsync("comparendos?activos=todos&sinRespuestaFueraDePlazo=true")).GetProperty("total").GetInt32(), renglon.GetProperty("sinPlazo").GetString(),
            (await LeerJsonAsync($"comparendos/{comparendo}")).GetProperty("dp").GetProperty("carta").GetProperty("limiteVigente").GetString(),
            enBandeja.GetProperty("plazoRespuesta").ValueKind == JsonValueKind.Object);
    }

    private async Task EsperandoCandadoAsync()
    {
        for (var i = 0; i < 100; i++)
        {
            if (await Api.EnDbAsync(db => db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").SingleAsync(Ct)) > 0)
                return;
            await Task.Delay(50, Ct);
        }

        Assert.Fail("Nadie quedó esperando el candado.");
    }

    /// <summary>El transporte de prueba avisa sin esperar: aquí sí hay que terminar antes de que el correo quede entregado.</summary>
    private static void Esperar(Func<Task> algo) => Task.Run(algo, Ct).GetAwaiter().GetResult();
}

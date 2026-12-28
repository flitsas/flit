using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, pieza S1.4: lo que contesta el organismo, comparendo por comparendo, y la carta que rebota.</summary>
public sealed class CartasDpRespuestasTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    private const string Favorable = "Favorable", Desfavorable = "Desfavorable", SinFondo = "SinFondo";

    // ── Registrar ──

    [Fact]
    public async Task CadaComparendoQuedaConSuRespuesta_YLosDemasSiguenEsperando()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("CADAUNO", 4);

        var r = await ResponderAsync(cliente, id, [(ids[0], Favorable), (ids[1], Desfavorable), (ids[2], SinFondo)], radicado: " OT-77 ");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var ficha = await JsonAsync(r);
        var fila = ficha.GetProperty("carta");
        (fila.GetProperty("respondidos").GetInt32(), fila.GetProperty("favorables").GetInt32(), fila.GetProperty("desfavorables").GetInt32(), fila.GetProperty("sinFondo").GetInt32()).Should().Be((3, 1, 1, 1));
        fila.GetProperty("estado").GetString().Should().Be("Enviada");
        ficha.GetProperty("comparendos").EnumerateArray().Should().OnlyContain(x => !x.GetProperty("respuestaAutomatica").GetBoolean());
        var (carta, dps, comparendos) = await LeerAsync(id);
        dps.Select(d => (d.Estado, d.RespuestaSentido, d.RespuestaOrigen, d.RespuestaRadicadoOt, d.RespuestaFecha)).Should().Equal(
            (EstadoDp.Respondido, SentidoRespuestaOt.Favorable, OrigenRespuestaOt.Operador, "OT-77", Hoy),
            (EstadoDp.Respondido, SentidoRespuestaOt.Desfavorable, OrigenRespuestaOt.Operador, "OT-77", Hoy),
            (EstadoDp.Enviado, SentidoRespuestaOt.SinFondo, OrigenRespuestaOt.Operador, "OT-77", Hoy),
            (EstadoDp.Enviado, null, null, null, null));
        dps.Take(3).Select(d => d.RespuestaArchivoId).Distinct().Should().ContainSingle("es un solo PDF").Which.Should().NotBeNull();
        dps.Should().OnlyContain(d => d.FechaLimiteRespuestaOt == carta.FechaLimiteRespuestaOt, "contestar sin resolver no mueve el plazo");
        carta.ActualizadoPor.Should().NotBeNull();
        ids.Select(x => comparendos.Single(c => c.Id == x).EstadoGestion).Should().Equal(EstadoGestion.RespuestaOt, EstadoGestion.RespuestaOt, EstadoGestion.RespuestaOt, EstadoGestion.DpEnviado);
        (await EventosAsync([ids[2]], TipoEventoTimeline.DpRespuestaRegistrada)).Should().ContainSingle().Which.Should().Contain("SIN RESPUESTA DE FONDO").And.Contain("OT-77").And.Contain("Sigue esperando");
        (await EventosAsync([ids[1]], TipoEventoTimeline.DpRespuestaRegistrada)).Should().ContainSingle().Which.Should().Contain("DESFAVORABLE").And.NotContain("Sigue esperando");

        // La bandeja: espera el que no ha contestado y el que contestó sin resolver.
        (await BandejaAsync(cliente, "SinRespuesta")).Should().BeEquivalentTo([ids[2], ids[3]]);
        (await BandejaAsync(cliente, SinFondo)).Should().Equal(ids[2]);
        (await DetalleAsync(cliente, ids[2])).GetProperty("estadoProceso").GetString().Should().Be("RespuestaSinFondo");
    }

    [Fact]
    public async Task SinFondo_AdmiteOtraRespuesta_YLaDeFondoLaCierra()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("OTRAVEZ", 2);
        (await ResponderAsync(cliente, id, [(ids[0], SinFondo), (ids[1], SinFondo)], radicado: "OT-1")).EnsureSuccessStatusCode();

        (await ResponderAsync(cliente, id, [(ids[0], Favorable)], radicado: "OT-2")).EnsureSuccessStatusCode();

        (await EventosAsync([ids[0]], TipoEventoTimeline.DpRespuestaRegistrada)).Should().HaveCount(2).And.ContainSingle(e => e.Contains("Reemplaza a la anterior, que no resolvía de fondo (radicado OT-1, 2026-10-09)"));
        // Todo o nada: uno ya está cerrado y se nombra; el otro no se toca.
        var r = await ResponderAsync(cliente, id, [(ids[0], Desfavorable), (ids[1], Desfavorable)], radicado: "OT-3");
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var error = await JsonAsync(r);
        error.GetProperty("code").GetString().Should().Be("RESPUESTA_REGISTRADA");
        error.GetProperty("error").GetString().Should().Contain("OTRAVEZ-1").And.NotContain("OTRAVEZ-2");
        (await LeerAsync(id)).Dps.Select(d => (d.RespuestaSentido, d.RespuestaRadicadoOt)).Should().Equal((SentidoRespuestaOt.Favorable, "OT-2"), (SentidoRespuestaOt.SinFondo, "OT-1"));
    }

    [Theory]
    [InlineData("fecha", "2026-10-10", 422, "FECHA_INVALIDA")] // mañana
    [InlineData("fecha", "2026-10-08", 422, "FECHA_INVALIDA")] // antes de radicarla
    [InlineData("fecha", "ayer", 422, "FECHA_INVALIDA")]
    [InlineData("radicado", "  ", 422, "RADICADO_OT_REQUERIDO")]
    [InlineData("radicado", "1234567890123456789012345678901234567890123456789012345678901", 422, "RADICADO_OT_REQUERIDO")]
    [InlineData("archivo", null, 422, "PDF_REQUERIDO")]
    [InlineData("archivo", "respuesta.png", 422, "ARCHIVO_TIPO_INVALIDO")]
    [InlineData("renglones", "[]", 422, "RENGLONES_REQUERIDOS")]
    [InlineData("renglones", "null", 422, "RENGLONES_REQUERIDOS")]
    [InlineData("renglones", "no es json", 422, "RENGLONES_INVALIDOS")]
    [InlineData("renglones", "[null]", 422, "RENGLONES_INVALIDOS")]
    [InlineData("renglones", """[{"comparendoId":"UNO","sentido":"Favorable"},{"comparendoId":"UNO","sentido":"SinFondo"}]""", 422, "RENGLON_REPETIDO")]
    [InlineData("renglones", """[{"comparendoId":"UNO","sentido":"FavorablePorConfirmar"}]""", 422, "SENTIDO_INVALIDO")]
    [InlineData("renglones", """[{"comparendoId":"UNO","sentido":"0"}]""", 422, "SENTIDO_INVALIDO")]
    [InlineData("renglones", """[{"comparendoId":"UNO"}]""", 422, "SENTIDO_INVALIDO")]
    [InlineData("renglones", """[{"comparendoId":"UNO","sentido":"Favorable"},{"comparendoId":"0199f0a0-0000-7000-8000-000000000001","sentido":"Favorable"}]""", 404, "NO_ENCONTRADO")]
    public async Task Responder_RevisaTodo_YSiFallaNoGuardaNadaNiSubeElPdf(string campo, string? valor, int estado, string codigo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("REVISA", 1);

        var r = await FormularioAsync(cliente, id, campo == "renglones" ? valor!.Replace("UNO", ids[0].ToString(), StringComparison.Ordinal) : Renglones((ids[0], Favorable)),
            campo == "fecha" ? valor! : "2026-10-09", campo == "radicado" ? valor! : "1", campo == "archivo" ? valor : "respuesta.pdf");

        ((int)r.StatusCode).Should().Be(estado, await r.Content.ReadAsStringAsync(Ct));
        (await CodigoAsync(r)).Should().Be(codigo);
        (await LeerAsync(id)).Dps.Single().Should().BeEquivalentTo(new { Estado = EstadoDp.Enviado, RespuestaSentido = (SentidoRespuestaOt?)null });
        (await Api.EnDbAsync(db => db.Archivos.CountAsync(a => a.TenantId == empresa && a.Dominio == "respuesta_ot", Ct))).Should().Be(0, "un PDF subido no se puede borrar");
    }

    [Fact]
    public async Task TrasInsistir_ValeUnaRespuestaDeAntesDeLaInsistencia_PorCualquieraDeLasDosRutas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("TARDE", 2);
        // Lo que hace la insistencia (S1.6): mueve las fechas de los comparendos y la carta conserva las suyas.
        Api.Reloj.Hoy(new DateOnly(2026, 11, 10));
        await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.FechaRadicacion, new DateOnly(2026, 11, 5)), Ct));

        (await ResponderAsync(cliente, id, [(ids[0], Favorable)], fecha: "2026-10-30")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await IndividualAsync(cliente, ids[1], SinFondo, "2026-10-30")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.RespuestaFecha == new DateOnly(2026, 10, 30));
        (await CodigoAsync(await IndividualAsync(cliente, ids[1], Favorable, "2026-10-08"))).Should().Be("FECHA_INVALIDA", "antes de la carta no pudo contestar");
        var mal = await IndividualAsync(cliente, ids[1], "Quizás", "2026-10-30");
        (await JsonAsync(mal)).GetProperty("error").GetString().Should().Contain("Sin respuesta de fondo");
    }

    [Theory]
    [InlineData(SentidoRespuestaOt.FavorablePorConfirmar)]
    [InlineData(SentidoRespuestaOt.Favorable)] // ya confirmada por el sistema
    public async Task LaRespuestaAutomatica_SeDistingueYLaReemplazaLaDelOrganismo(SentidoRespuestaOt automatica)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync($"AUTO{automatica}", 1);
        await ConComparendoAsync(ids[0], (c, dp, linea) =>
        {
            RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, Hoy, Api.Reloj.Ahora, linea);
            if (automatica == SentidoRespuestaOt.Favorable)
                RespuestaAutomaticaDp.Confirmar(c, dp, "Tres consultas", Actor.Sistema, Api.Reloj.Ahora, linea);
        });
        (await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp/{id}", Ct))).GetProperty("comparendos")[0].GetProperty("respuestaAutomatica").GetBoolean().Should().BeTrue();

        var r = await ResponderAsync(cliente, id, [(ids[0], Desfavorable)]);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        (await JsonAsync(r)).GetProperty("comparendos")[0].GetProperty("respuestaAutomatica").GetBoolean().Should().BeFalse();
        (await LeerAsync(id)).Dps.Single().Should().BeEquivalentTo(new { RespuestaSentido = SentidoRespuestaOt.Desfavorable, RespuestaOrigen = OrigenRespuestaOt.Operador, ConfirmadaEn = (DateTimeOffset?)null });
    }

    [Fact]
    public async Task SiAlguienLaConfirmaAlMismoTiempo_LaDelOrganismoQuedaLimpia()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("ALTIEMPO", 1);
        await ConComparendoAsync(ids[0], (c, dp, linea) => RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, Hoy, Api.Reloj.Ahora, linea));
        Task<HttpResponseMessage>? respuesta = null;

        // Lo que hace el confirmador: bloquea el comparendo y su derecho de petición, y confirma.
        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.comparendo c JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id WHERE c.id = {ids[0]} FOR UPDATE OF c, d", Ct);
            respuesta = ResponderAsync(cliente, id, [(ids[0], Desfavorable)]);
            await EsperandoCandadoAsync();
            await db.DerechosPeticion.Where(d => d.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.Favorable).SetProperty(d => d.ConfirmadaEn, Api.Reloj.Ahora), Ct);
            await tx.CommitAsync(Ct);
            return true;
        }));

        (await respuesta!).StatusCode.Should().Be(HttpStatusCode.OK);
        (await LeerAsync(id)).Dps.Single().Should().BeEquivalentTo(new { RespuestaSentido = SentidoRespuestaOt.Desfavorable, RespuestaOrigen = OrigenRespuestaOt.Operador, ConfirmadaEn = (DateTimeOffset?)null });
    }

    [Fact]
    public async Task DosALaVez_UnaPorLaCartaYOtraPorElComparendo_NoSePisan()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("SEPISAN", 1);
        var pdf = await PdfAsync(empresa);
        Task<HttpResponseMessage>? segunda = null;

        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.comparendo c JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id WHERE c.id = {ids[0]} FOR UPDATE OF c, d", Ct);
            segunda = IndividualAsync(cliente, ids[0], Desfavorable, "2026-10-09");
            await EsperandoCandadoAsync();
            await db.DerechosPeticion.Where(d => d.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, EstadoDp.Respondido).SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.Favorable)
                .SetProperty(d => d.RespuestaOrigen, OrigenRespuestaOt.Operador).SetProperty(d => d.RespuestaArchivoId, pdf), Ct);
            await tx.CommitAsync(Ct);
            return true;
        }));

        (await segunda!).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await LeerAsync(id)).Dps.Single().Should().BeEquivalentTo(new { RespuestaSentido = SentidoRespuestaOt.Favorable, RespuestaArchivoId = pdf });
    }

    [Fact]
    public async Task SinFondo_SiDesapareceYVuelve_NoSePierdeLoQueContesto()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("VUELVE", 2);
        (await ResponderAsync(cliente, id, [(ids[0], SinFondo)], radicado: "OT-9")).EnsureSuccessStatusCode();
        var antes = (await LeerAsync(id)).Dps;
        Api.Reloj.Hoy(new DateOnly(2026, 10, 20));

        foreach (var comparendo in ids)
        {
            await ConComparendoAsync(comparendo, (c, dp, linea) => RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, new DateOnly(2026, 10, 20), Api.Reloj.Ahora, linea));
            await ConComparendoAsync(comparendo, (c, dp, linea) => RespuestaAutomaticaDp.Revertir(c, dp, TipoEventoTimeline.DpRevertidoReaparicion, Actor.Sistema, linea).Should().BeTrue());
        }

        var (_, dps, comparendos) = await LeerAsync(id);
        dps.Should().BeEquivalentTo(antes, o => o.Using<DateTimeOffset>(x => x.Subject.Should().BeCloseTo(x.Expectation, TimeSpan.FromMilliseconds(1))).WhenTypeIs<DateTimeOffset>(),
            "el que contestó sin resolver vuelve a decirlo, con su fecha y quién lo registró; el otro sigue sin respuesta");
        ids.Select(x => comparendos.Single(c => c.Id == x).EstadoGestion).Should().Equal(EstadoGestion.RespuestaOt, EstadoGestion.DpEnviado);
        (await EventosAsync([ids[0]], TipoEventoTimeline.DpRevertidoReaparicion)).Should().ContainSingle().Which.Should().Contain("respuesta de fondo");
    }

    [Fact]
    public async Task SinFondo_SeAnulaComoCualquierRespuesta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("ANULA", 1);
        (await ResponderAsync(cliente, id, [(ids[0], SinFondo)])).EnsureSuccessStatusCode();
        var dp = (await DetalleAsync(cliente, ids[0])).GetProperty("dp");
        (dp.GetProperty("puedeAnularRespuesta").GetBoolean(), dp.GetProperty("puedeRegistrarRespuesta").GetBoolean()).Should().Be((true, true));

        var r = await Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpAnular])).PostAsJsonAsync($"{Raiz}/comparendos/{ids[0]}/dp/anular-respuesta", new { motivo = "Era de otra carta" }, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(Ct));
        var (_, dps, comparendos) = await LeerAsync(id);
        dps.Single().Should().BeEquivalentTo(new { Estado = EstadoDp.Enviado, RespuestaSentido = (SentidoRespuestaOt?)null, RespuestaArchivoId = (Guid?)null });
        comparendos.Single().EstadoGestion.Should().Be(EstadoGestion.DpEnviado);
        (await EventosAsync(ids, TipoEventoTimeline.DpRespuestaAnulada)).Should().ContainSingle().Which.Should().Contain("SIN RESPUESTA DE FONDO");
        (await DetalleAsync(cliente, ids[0])).GetProperty("dp").GetProperty("puedeAnularRespuesta").GetBoolean().Should().BeFalse("todavía no hay otra");
    }

    [Fact]
    public async Task AlAnularLaQueReemplazoAUnaSinFondo_VuelveLaSinFondo_YLasAnuladasNo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("RECUPERA", 1);
        (await ResponderAsync(cliente, id, [(ids[0], SinFondo)], radicado: "OT-1")).EnsureSuccessStatusCode();
        var primera = (await LeerAsync(id)).Dps;
        async Task AnularAsync(string estado)
        {
            Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
            (await Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpAnular])).PostAsJsonAsync($"{Raiz}/comparendos/{ids[0]}/dp/anular-respuesta", new { motivo = "Era de otra carta" }, Ct)).EnsureSuccessStatusCode();
            var (_, dps, comparendos) = await LeerAsync(id);
            if (estado == SinFondo)
                dps.Should().BeEquivalentTo(primera, o => o.Using<DateTimeOffset>(x => x.Subject.Should().BeCloseTo(x.Expectation, TimeSpan.FromMilliseconds(1))).WhenTypeIs<DateTimeOffset>());
            else
                dps.Single().Should().BeEquivalentTo(new { Estado = EstadoDp.Enviado, RespuestaSentido = (SentidoRespuestaOt?)null, RespuestaOrigen = (OrigenRespuestaOt?)null, RespuestaArchivoId = (Guid?)null });
            comparendos.Single().EstadoGestion.Should().Be(estado == SinFondo ? EstadoGestion.RespuestaOt : EstadoGestion.DpEnviado);
        }

        foreach (var (sentido, radicado) in new[] { (Favorable, "OT-2"), (SinFondo, "OT-3") })
        {
            Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
            (await ResponderAsync(cliente, id, [(ids[0], sentido)], radicado: radicado)).EnsureSuccessStatusCode();
            await AnularAsync(SinFondo);
        }

        (await EventosAsync(ids, TipoEventoTimeline.DpRespuestaAnulada)).Should().HaveCount(2).And.OnlyContain(e => e.Contains("Vuelve a la anterior, que no resolvía de fondo (radicado OT-1"));
        // Desaparece y vuelve: la vigente es la primera, no la última que se registró.
        await ConComparendoAsync(ids[0], (c, dp, linea) => RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, Hoy, Api.Reloj.Ahora, linea));
        await ConComparendoAsync(ids[0], (c, dp, linea) => RespuestaAutomaticaDp.Revertir(c, dp, TipoEventoTimeline.DpRevertidoReaparicion, Actor.Sistema, linea).Should().BeTrue());
        (await LeerAsync(id)).Dps.Single().RespuestaRadicadoOt.Should().Be("OT-1");

        await AnularAsync("ninguna");
    }

    [Fact]
    public async Task UnCorreoQueSoloDiceDeQueCartaEs_CuentaParaTodos_HastaQueAlguienLoRegistra()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("PORCARTA", 2);
        var (_, _, ajenos, _) = await EnviadaAsync("OTRACARTA", 1);
        var archivo = await CorreoAsync(empresa, id, null, SentidoRespuestaOt.Favorable);
        async Task<HashSet<Guid>> ConfirmablesAsync() => await Api.EnDbAsync(db => SiguientePasoServicio.ConConfirmableAsync(db, [.. ids, .. ajenos], Ct));

        (await ConfirmablesAsync()).Should().BeEquivalentTo(ids);

        await RegistrarAsync(empresa, id, new RespuestaCarta(Hoy, "OT-1", archivo, [new RespuestaRenglon(ids[0], Favorable)]));
        (await ConfirmablesAsync()).Should().BeEmpty("una persona ya lo leyó: el que no nombra sigue esperando");

        // El que sí dice de cuál es cuenta solo para ese.
        await CorreoAsync(empresa, id, (await LeerAsync(id)).Dps.Single(d => d.ComparendoId == ids[1]), SentidoRespuestaOt.Favorable);
        (await ConfirmablesAsync()).Should().Equal(ids[1]);
    }

    [Fact]
    public async Task ElCorreoYaRegistrado_NoSePideRevisarOtraVez()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("CORREO", 1);
        var dp = (await LeerAsync(id)).Dps.Single();
        var primero = await CorreoAsync(empresa, id, dp, SentidoRespuestaOt.SinFondo);
        (await PasoAsync(cliente, ids[0])).Should().Be("RevisarRespuestaCorreo", "contestó sin resolver, pero contestó");

        await RegistrarAsync(empresa, id, new RespuestaCarta(Hoy, "OT-1", primero, [new RespuestaRenglon(ids[0], SinFondo)]));
        (await PasoAsync(cliente, ids[0])).Should().NotBe("RevisarRespuestaCorreo", "ese correo ya se registró");

        await CorreoAsync(empresa, id, dp, SentidoRespuestaOt.Favorable);
        (await PasoAsync(cliente, ids[0])).Should().Be("RevisarRespuestaCorreo", "llegó otro, ahora sí de fondo");
    }

    [Fact]
    public async Task UnaCartaQueNoHaLlegado_NoTieneRespuesta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync("NOLLEGO", 1);

        var r = await ResponderAsync(cliente, id, [(ids[0], Favorable)]);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("CARTA_NO_ENVIADA");
    }

    [Fact]
    public async Task OtraEmpresa_NoRespondeLoAjeno_NiConUnComparendoOUnPdfAjeno()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, ids, empresa) = await EnviadaAsync("AJENA", 1);
        var (propia, cliente, suyos, otra) = await EnviadaAsync("PROPIA", 1);
        var lector = Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.DpGenerar, Permisos.DpEnviar]));

        (await ResponderAsync(cliente, id, [(ids[0], Favorable)])).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ResponderAsync(cliente, propia, [(ids[0], Favorable)])).StatusCode.Should().Be(HttpStatusCode.NotFound, "ese comparendo no va en su carta");
        foreach (var sinPermiso in new[] { lector, Super })
            (await ResponderAsync(sinPermiso, id, [(ids[0], Favorable)])).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // La misma puerta que usa el buzón.
        var ajeno = await PdfAsync(empresa);
        var conCartaAjena = () => RegistrarAsync(otra, id, new RespuestaCarta(Hoy, "1", ajeno, [new RespuestaRenglon(ids[0], Favorable)]));
        (await conCartaAjena.Should().ThrowAsync<ReglaException>()).Which.Status.Should().Be(404);
        var conPdfAjeno = () => RegistrarAsync(otra, propia, new RespuestaCarta(Hoy, "1", ajeno, [new RespuestaRenglon(suyos[0], Favorable)]));
        (await conPdfAjeno.Should().ThrowAsync<ReglaException>()).Which.Codigo.Should().Be("PDF_REQUERIDO");
        (await RebotarAsync(otra, id)).Should().BeFalse("tampoco la da por rebotada");
        foreach (var carta in new[] { id, propia })
            (await LeerAsync(carta)).Dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.RespuestaSentido == null);
    }

    // ── Rebote ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // como lo pide hoy el buzón: por el derecho de petición
    public async Task SiRebota_FallaTodaLaCarta_YSePuedeReintentar(bool porLaCarta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync(porLaCarta ? "REBOTEC" : "REBOTED", 2);
        // Uno dejó de aparecer mientras tanto: sin la carta en el organismo, eso no es un resultado del derecho de petición.
        await ConComparendoAsync(ids[1], (c, dp, linea) => RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, Hoy, Api.Reloj.Ahora, linea));

        (await RebotarAsync(empresa, id, porLaCarta)).Should().BeTrue();

        var (carta, dps, comparendos) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.EnvioFallido, FechaRadicacion = (DateOnly?)null, FechaLimiteRespuestaOt = (DateOnly?)null, EnviadaEn = (DateTimeOffset?)null });
        carta.MotivoFallo.Should().Contain(Buzon).And.Contain("el buzón no existe");
        dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == EstadoDp.EnvioFallido && d.RespuestaSentido == null && d.RespuestaOrigen == null && d.FechaRadicacion == null && d.FechaLimiteRespuestaOt == null);
        comparendos.Should().OnlyContain(c => c.EstadoGestion == EstadoGestion.SinGestion);
        (await EventosAsync(ids, TipoEventoTimeline.DpEnvioFallido)).Should().HaveCount(2).And.OnlyContain(e => e.Contains("no le llegó al organismo") && e.Contains("mismo radicado"));
        (await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp/{id}", Ct))).GetProperty("reintentable").GetBoolean().Should().BeTrue();
        (await RebotarAsync(empresa, id, porLaCarta)).Should().BeFalse("otro aviso del mismo rebote no la vuelve a contar");

        (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaRadicacion == Hoy);
    }

    [Theory]
    [InlineData("copia")] // sale, pero no es del organismo
    [InlineData("otro buzón")] // es del organismo, pero vuelve a fallar
    public async Task UnCorreoReintentadoQueNoLeLlegaAlOrganismo_NoRescataUnaCartaQueReboto(string cual)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync($"RESCATE{cual[..1]}", 1);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, cual == "copia" ? "Otro" : "Peticiones"));
        Api.Fallan[Copia] = "ERROR";
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        (await RebotarAsync(empresa, id)).Should().BeTrue();
        if (cual == "copia")
            Api.Fallan.Clear();
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id && m.Estado == EstadoComunicacion.Fallido).Select(m => m.Id).SingleAsync(Ct));

        (await Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.AvisosEnviar, Permisos.DpEnviar])).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct)).EnsureSuccessStatusCode();

        (await Api.EnDbAsync(db => db.Comunicaciones.SingleAsync(m => m.Id == correo, Ct))).Estado.Should().Be(cual == "copia" ? EstadoComunicacion.Enviado : EstadoComunicacion.Fallido);
        var (carta, dps, _) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.EnvioFallido, FechaRadicacion = (DateOnly?)null, FechaLimiteRespuestaOt = (DateOnly?)null });
        carta.MotivoFallo.Should().Contain("el buzón no existe");
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.EnvioFallido && d.FechaLimiteRespuestaOt == null);
        (await EventosAsync(ids, TipoEventoTimeline.DpEnviado)).Should().ContainSingle("solo la primera vez");
        (await EventosAsync(ids, TipoEventoTimeline.DpEnvioFallido)).Should().ContainSingle("no vuelve a fallar: ya estaba fallida");
    }

    [Fact]
    public async Task SiContestaronMientrasSeLeiaElRebote_LaCartaNoFalla()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, ids, empresa) = await EnviadaAsync("CRUCE", 2);
        Task<bool>? rebote = null;

        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.comparendo c JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id WHERE c.id = {ids[0]} FOR UPDATE OF c, d", Ct);
            rebote = RebotarAsync(empresa, id);
            await EsperandoCandadoAsync();
            await db.DerechosPeticion.Where(d => d.ComparendoId == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.SinFondo).SetProperty(d => d.RespuestaOrigen, OrigenRespuestaOt.Operador), Ct);
            await tx.CommitAsync(Ct);
            return true;
        }));

        (await rebote!).Should().BeFalse();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Theory]
    [InlineData("contestada")]
    [InlineData("contestada y desaparecida")]
    [InlineData("desaparecieron")]
    [InlineData("portal")]
    [InlineData("viejo")]
    [InlineData("insistencia")]
    public async Task ElRebote_NoTocaLaCarta(string caso)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"NOTOCA{caso}", 2);
        if (caso.StartsWith("contestada", StringComparison.Ordinal)) // si contestó, aunque sea sin resolver, la recibió
            (await ResponderAsync(cliente, id, [(ids[0], SinFondo)])).EnsureSuccessStatusCode();
        if (caso == "contestada y desaparecida")
            await ConComparendoAsync(ids[0], (c, dp, linea) => RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, Hoy, Api.Reloj.Ahora, linea));
        if (caso == "desaparecieron")
        {
            foreach (var x in ids)
                await ConComparendoAsync(x, (c, dp, linea) => RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, Hoy, Api.Reloj.Ahora, linea));
        }

        if (caso == "portal")
            await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Canal, CanalRadicacionDp.Portal), Ct));
        var antes = await LeerAsync(id);

        (await RebotarAsync(empresa, id, insistencia: caso == "insistencia" ? Guid.NewGuid() : null, recibido: caso == "viejo" ? Api.Reloj.Ahora.AddDays(-1) : null)).Should().BeFalse();

        var despues = await LeerAsync(id);
        despues.Carta.Should().BeEquivalentTo(antes.Carta);
        despues.Dps.Should().BeEquivalentTo(antes.Dps);
    }

    // ── Ayudas ──

    private async Task<(Guid Id, HttpClient Cliente, Guid[] Comparendos, Guid Empresa)> EnviadaAsync(string prefijo, int cuantos)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        return (id, cliente, ids, empresa);
    }

    private static string Renglones(params (Guid Comparendo, string Sentido)[] r) => JsonSerializer.Serialize(r.Select(x => new { comparendoId = x.Comparendo, sentido = x.Sentido }));

    private static Task<HttpResponseMessage> ResponderAsync(HttpClient cliente, Guid carta, (Guid, string)[] renglones, string fecha = "2026-10-09", string radicado = "OT-1") =>
        FormularioAsync(cliente, carta, Renglones(renglones), fecha, radicado, "respuesta.pdf");

    private static async Task<HttpResponseMessage> FormularioAsync(HttpClient cliente, Guid carta, string renglones, string fecha, string radicado, string? archivo)
    {
        using var form = new MultipartFormDataContent { { new StringContent(fecha), "fecha" }, { new StringContent(radicado), "radicadoOt" }, { new StringContent(renglones), "renglones" } };
        if (archivo is not null)
            form.Add(Archivo(archivo.EndsWith(".pdf", StringComparison.Ordinal) ? "application/pdf" : "image/png"), "archivo", archivo);
        return await cliente.PostAsync($"{Raiz}/cartas-dp/{carta}/respuestas", form, Ct);
    }

    private static async Task<HttpResponseMessage> IndividualAsync(HttpClient cliente, Guid comparendo, string sentido, string fecha)
    {
        using var form = new MultipartFormDataContent { { new StringContent(fecha), "fecha" }, { new StringContent("OT-1"), "radicadoOt" }, { new StringContent(sentido), "sentido" }, { Archivo("application/pdf"), "archivo", "respuesta.pdf" } };
        return await cliente.PostAsync($"{Raiz}/comparendos/{comparendo}/dp/respuesta", form, Ct);
    }

    private static ByteArrayContent Archivo(string tipo) => new(Encoding.ASCII.GetBytes($"%PDF-1.4 {Guid.NewGuid()}")) { Headers = { ContentType = new MediaTypeHeaderValue(tipo) } };

    private static async Task<List<Guid>> BandejaAsync(HttpClient cliente, string resultado) =>
        [.. (await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/comparendos?resultadoDp={resultado}", Ct)).GetProperty("items").EnumerateArray().Select(f => f.GetProperty("id").GetGuid())];

    private static Task<JsonElement> DetalleAsync(HttpClient cliente, Guid comparendo) => cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/comparendos/{comparendo}", Ct);

    private static async Task<string?> PasoAsync(HttpClient cliente, Guid comparendo) => (await DetalleAsync(cliente, comparendo)).GetProperty("siguientePaso").GetProperty("codigo").GetString();

    /// <summary>Un cambio directo sobre el comparendo, como los que hacen la consulta a la fuente y el confirmador.</summary>
    private async Task ConComparendoAsync(Guid comparendo, Action<Comparendo, DerechoPeticion, Timeline> cambio)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        cambio(await db.Comparendos.SingleAsync(c => c.Id == comparendo, Ct), await db.DerechosPeticion.SingleAsync(d => d.ComparendoId == comparendo, Ct), scope.ServiceProvider.GetRequiredService<Timeline>());
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>Hasta que la base diga que hay alguien esperando un candado sobre el comparendo.</summary>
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

    private async Task RegistrarAsync(Guid empresa, Guid carta, RespuestaCarta respuesta)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IRespuestasCarta>().RegistrarAsync(empresa, carta, respuesta, Actor.Sistema, Ct);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
    }

    private async Task<bool> RebotarAsync(Guid empresa, Guid carta, bool porLaCarta = true, Guid? insistencia = null, DateTimeOffset? recibido = null)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var cuando = recibido ?? Api.Reloj.Ahora.AddHours(1);
        var r = porLaCarta
            ? await scope.ServiceProvider.GetRequiredService<IRespuestasCarta>().MarcarReboteAsync(empresa, carta, insistencia, Buzon, "el buzón no existe", cuando, Ct)
            : await scope.ServiceProvider.GetRequiredService<ServicioDp>().MarcarReboteAsync(await db.DerechosPeticion.FirstAsync(d => d.CartaId == carta, Ct), Buzon, "el buzón no existe", cuando, Ct);
        await db.SaveChangesAsync(Ct);
        return r;
    }

    private async Task<Guid> PdfAsync(Guid empresa)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetRequiredService<RegistroArchivos>().GuardarAsync(empresa, "correo_entrante", "r.pdf", "application/pdf", Encoding.ASCII.GetBytes($"%PDF-1.4 {Guid.NewGuid()}"), Ct);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
        return id;
    }

    /// <summary>Un correo del organismo ya asociado, con su PDF. Devuelve el archivo.</summary>
    private async Task<Guid> CorreoAsync(Guid empresa, Guid carta, DerechoPeticion? dp, SentidoRespuestaOt sugerido)
    {
        var archivo = await PdfAsync(empresa);
        await Api.EnDbAsync(async db =>
        {
            var correo = new CorreoEntrante
            {
                Id = Guid.CreateVersion7(), MessageId = $"<{Guid.NewGuid():N}@organismo.prueba>", Remitente = Buzon, Asunto = "Respuesta", RecibidoEn = Api.Reloj.Ahora, CreadoEn = Api.Reloj.Ahora,
                Clasificacion = ClasificacionCorreo.Otro, SentidoSugerido = sugerido, Estado = EstadoCorreoEntrante.Asociado, TenantId = empresa, CartaId = carta, DerechoPeticionId = dp?.Id, ComparendoId = dp?.ComparendoId,
            };
            db.CorreosEntrantes.Add(correo);
            db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto { Id = Guid.CreateVersion7(), CorreoId = correo.Id, ArchivoId = archivo, Nombre = "r.pdf", ContentType = "application/pdf", TamanoBytes = 1, Sha256 = new string('0', 64) });
            return await db.SaveChangesAsync(Ct);
        });
        return archivo;
    }
}

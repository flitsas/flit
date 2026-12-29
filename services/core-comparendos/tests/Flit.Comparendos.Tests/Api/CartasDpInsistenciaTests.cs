using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Dp;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, pieza S1.6: insistir cuando se venció el plazo, solo por los comparendos que siguen esperando.</summary>
public sealed class CartasDpInsistenciaTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    private const string Favorable = "Favorable", SinFondo = "SinFondo";

    /// <summary>Una carta que llegó el 09/10/2026 vence el 03/11/2026.</summary>
    private static readonly DateOnly Vence = new(2026, 11, 3), Vencida = new(2026, 11, 4), NuevoLimite = new(2026, 11, 26);

    // ── Preparar y enviar ──

    [Fact]
    public async Task ElCasoDelPlan_InsistirMueveElPlazoDelComparendo_YLaCartaConservaElSuyo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("PLAN", 2);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, "Otro"));
        Api.Reloj.Hoy(new DateOnly(2026, 12, 23));
        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        var antes = await LeerAsync(id);
        antes.Carta.FechaLimiteRespuestaOt.Should().Be(new DateOnly(2027, 1, 18));

        // El último día todavía puede contestar.
        Api.Reloj.Hoy(new DateOnly(2027, 1, 18));
        (await CodigoAsync(await PrepararAsync(cliente, id))).Should().Be("PLAZO_SIN_VENCER");
        Api.Reloj.Hoy(new DateOnly(2027, 1, 19));
        var p = await JsonAsync(await PrepararAsync(cliente, id));
        (p.GetProperty("numero").GetInt32(), p.GetProperty("canal").GetString(), p.GetProperty("vencioEl").GetString(), p.GetProperty("habilesVencidos").GetInt32()).Should().Be((1, "Correo", "2027-01-18", 1));
        p.GetProperty("correosDestino").EnumerateArray().Select(c => c.GetString()).Should().Equal(Buzon);
        p.GetProperty("comparendos").EnumerateArray().Select(c => c.GetProperty("comparendoId").GetGuid()).Should().BeEquivalentTo(ids);
        p.GetProperty("bloqueos").GetArrayLength().Should().Be(0);
        (await Api.EnDbAsync(db => db.CartaDpInsistencias.CountAsync(i => i.CartaId == id, Ct))).Should().Be(0, "preparar no guarda nada");

        var r = await InsistirAsync(cliente, id, ids);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var ficha = (await JsonAsync(r)).GetProperty("insistencias").EnumerateArray().Single();
        (ficha.GetProperty("estado").GetString(), ficha.GetProperty("numero").GetInt32(), ficha.GetProperty("total").GetInt32()).Should().Be(("EnPreparacion", 1, 2));
        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.FechaLimiteRespuestaOt == new DateOnly(2027, 1, 18), "todavía no le ha llegado");
        await ProcesarAsync();

        var i = await InsistenciaAsync(id);
        i.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, FechaRadicacion = new DateOnly(2027, 1, 19), FechaLimiteRespuestaOt = new DateOnly(2027, 2, 9), MotivoFallo = (string?)null });
        i.Radicado.Should().StartWith("IDP-");
        i.TextoVersionId.Should().NotBeNull();
        var (carta, dps, comparendos) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(antes.Carta, o => o.Excluding(c => c.ActualizadoEn).Excluding(c => c.ActualizadoPor), "la carta no cambia");
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaRadicacion == new DateOnly(2027, 1, 19) && d.FechaLimiteRespuestaOt == new DateOnly(2027, 2, 9));
        dps.Should().OnlyContain(d => d.Radicado == radicado && d.ComunicacionIds.SequenceEqual(antes.Dps[0].ComunicacionIds), "sus correos siguen siendo los de la carta");
        comparendos.Should().OnlyContain(c => c.TieneDp && c.EstadoGestion == EstadoGestion.DpEnviado);
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaEnviada)).Should().HaveCount(2).And.OnlyContain(e => e.Contains(i.Radicado) && e.Contains(radicado) && e.Contains(Buzon));

        // Al organismo le llega la insistencia con la petición original; la copia va aparte.
        var correos = Api.Enviados.Where(c => c.Asunto == $"Insistencia {i.Radicado}").ToList();
        correos.Select(c => c.DestinatarioEmail).Should().BeEquivalentTo(Buzon, Copia);
        correos.Should().OnlyContain(c => c.Plantilla == "comparendos.insistencia_dp_ot");
        correos.Should().OnlyContain(c => c.Adjuntos.Count == 2 && c.Adjuntos.Any(a => a.Nombre == $"{i.Radicado}.pdf") && c.Adjuntos.Any(a => a.Nombre == $"{radicado}.pdf"));
        var guardados = await Api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().Where(m => m.CartaInsistenciaId == i.Id).ToListAsync(Ct));
        guardados.Should().HaveCount(2).And.OnlyContain(m => m.CartaId == id && m.TenantId == empresa && m.Tipo == TipoComunicacion.InsistenciaDpOt);

        // Vencida otra vez, se puede insistir de nuevo. El plazo de la petición sigue siendo el primero.
        Api.Reloj.Hoy(new DateOnly(2027, 2, 9));
        (await CodigoAsync(await PrepararAsync(cliente, id))).Should().Be("PLAZO_SIN_VENCER");
        Api.Reloj.Hoy(new DateOnly(2027, 2, 10));
        var otra = await JsonAsync(await PrepararAsync(cliente, id));
        (otra.GetProperty("numero").GetInt32(), otra.GetProperty("vencioEl").GetString()).Should().Be((2, "2027-01-18"));
    }

    [Fact]
    public async Task DeUnaCartaDeDoce_ConTresSinFondo_SoloVanEsosTres()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("DOCE", 12);
        var filas = (await LeerAsync(id)).Dps;
        var tres = filas.Where(d => d.Orden is 2 or 7 or 11).Select(d => d.ComparendoId).ToArray();
        await ResponderAsync(empresa, id, [.. ids.Except(tres).Select(x => (x, Favorable)), .. tres.Select(x => (x, SinFondo))], "OT-50");
        Api.Reloj.Hoy(Vencida);

        (await JsonAsync(await PrepararAsync(cliente, id))).GetProperty("comparendos").EnumerateArray().Select(c => c.GetProperty("orden").GetInt32()).Should().Equal(2, 7, 11);
        await InsistidaAsync(cliente, id);

        var i = await InsistenciaAsync(id);
        i.Total.Should().Be(3);
        var pedida = Api.Insistidas.Single(s => s.Radicado == i.Radicado);
        pedida.Original.Renglones.Select(x => x.Orden).Should().Equal([2, 7, 11], "conservan el número que tienen en el anexo de la carta");
        pedida.Original.Renglones.Should().OnlyContain(x => x.Letras.Count > 0);
        pedida.SinFondo.Should().BeEquivalentTo(tres);
        (pedida.TotalCarta, pedida.CartaConAnexo, pedida.Numero, pedida.CanalOriginal, pedida.RadicadaEl, pedida.VencioEl).Should().Be((12, true, (short)1, "Correo electrónico", Hoy, Vence));

        // Siguen esperando con lo que contestaron, que además queda anotado en la insistencia.
        var (_, dps, comparendos) = await LeerAsync(id);
        dps.Where(d => tres.Contains(d.ComparendoId)).Should().OnlyContain(d => d.FechaLimiteRespuestaOt == NuevoLimite && d.RespuestaSentido == SentidoRespuestaOt.SinFondo && d.RespuestaRadicadoOt == "OT-50");
        dps.Where(d => !tres.Contains(d.ComparendoId)).Should().HaveCount(9).And.OnlyContain(d => d.FechaLimiteRespuestaOt == Vence && d.Estado == EstadoDp.Respondido);
        comparendos.Should().OnlyContain(c => c.EstadoGestion == (tres.Contains(c.Id) ? EstadoGestion.DpEnviado : EstadoGestion.RespuestaOt));
        var items = await Api.EnDbAsync(db => db.CartaDpInsistenciaItems.AsNoTracking().Where(x => x.InsistenciaId == i.Id).ToListAsync(Ct));
        items.Should().HaveCount(3).And.OnlyContain(x => x.RespuestaAnterior!.Contains("OT-50"));
    }

    [Fact]
    public async Task ElEscritoDeVerdad_SaleConLosDatosDeLaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, _) = await EnviadaAsync("PDFREAL", 2);
        Api.Reloj.Hoy(Vencida);
        (await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{id}/insistencias/vista-previa.pdf", new { }, Ct)).EnsureSuccessStatusCode();
        var previa = Api.Insistidas.Last();
        (previa.Radicado, previa.Original.VistaPrevia).Should().Be((PreparadorInsistencia.RadicadoVistaPrevia, true));
        (await InsistirAsync(cliente, id)).EnsureSuccessStatusCode();
        var radicado = (await InsistenciaAsync(id)).Radicado;
        Api.DeVerdad[radicado] = true;

        await ProcesarAsync();

        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.Enviada, i.MotivoFallo);
        var pdf = await cliente.GetByteArrayAsync($"{Raiz}/cartas-dp/{id}/insistencias/{i.Id}/documento.pdf", Ct);
        pdf.Take(4).Should().Equal("%PDF"u8.ToArray());
        pdf.Length.Should().BeGreaterThan(10_000);
        // Lo que se vio es lo que salió.
        Api.Insistidas.Last(s => s.Radicado == radicado).Should().BeEquivalentTo(previa, o => o.Excluding(s => s.Radicado).Excluding(s => s.Original.VistaPrevia).Excluding(s => s.Original.TextoVersionId).Excluding(s => s.Original.Marca));
    }

    [Theory]
    [InlineData("fallida", 409, "CARTA_NO_ENVIADA")]
    [InlineData("sin vencer", 409, "PLAZO_SIN_VENCER")]
    [InlineData("todos contestados", 409, "SIN_PENDIENTES")]
    [InlineData("uno contestado", 409, "COMPARENDO_YA_CONTESTADO")]
    [InlineData("uno ajeno a la carta", 404, "NO_ENCONTRADO")]
    [InlineData("otra en curso", 409, "INSISTENCIA_EN_CURSO")]
    [InlineData("sin clave", 422, "CLAVE_SOLICITUD_REQUERIDA")]
    [InlineData("demasiados", 422, "SELECCION_INVALIDA")]
    public async Task CuandoNoSePuede_LoDiceYNoCreaNada(string caso, int estado, string codigo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"NO{codigo[..6]}", 2);
        Guid[]? pedidos = null;
        if (caso == "fallida")
            await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCartaDp.EnvioFallido), Ct));
        if (caso == "todos contestados")
            await ResponderAsync(empresa, id, [(ids[0], Favorable), (ids[1], Favorable)]);
        if (caso == "uno contestado")
            await ResponderAsync(empresa, id, [(ids[0], Favorable)]);
        Api.Reloj.Hoy(caso == "sin vencer" ? Vence : Vencida);
        if (caso == "otra en curso")
            (await InsistirAsync(cliente, id, [ids[0]])).EnsureSuccessStatusCode();
        if (caso is "uno contestado" or "otra en curso")
            pedidos = ids;
        if (caso == "uno ajeno a la carta")
            pedidos = [ids[0], Guid.NewGuid()];
        if (caso == "demasiados")
            pedidos = [.. Enumerable.Repeat(ids[0], PreparadorCartas.MaximoSeleccion + 1)];

        var respuestas = new List<HttpResponseMessage> { await InsistirAsync(cliente, id, pedidos, caso == "sin clave" ? Guid.Empty : null) };
        if (caso != "sin clave")
            respuestas.AddRange([await PrepararAsync(cliente, id, pedidos), await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{id}/insistencias/vista-previa.pdf", new { comparendoIds = pedidos }, Ct)]);

        foreach (var r in respuestas)
        {
            ((int)r.StatusCode).Should().Be(estado, await r.Content.ReadAsStringAsync(Ct));
            (await CodigoAsync(r)).Should().Be(codigo);
        }

        (await Api.EnDbAsync(db => db.CartaDpInsistencias.CountAsync(i => i.CartaId == id, Ct))).Should().Be(caso == "otra en curso" ? 1 : 0);
    }

    [Fact]
    public async Task ElPlazoSeMiraEnCadaComparendo_NoEnLaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("CADAPLAZO", 2);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id, ids[0]);

        // Al primero le corre el plazo nuevo; al segundo se le venció el de la carta.
        (await JsonAsync(await PrepararAsync(cliente, id))).GetProperty("comparendos").EnumerateArray().Select(c => c.GetProperty("comparendoId").GetGuid()).Should().Equal(ids[1]);
        var r = await JsonAsync(await InsistirAsync(cliente, id, ids));
        r.GetProperty("code").GetString().Should().Be("PLAZO_SIN_VENCER");
        r.GetProperty("error").GetString().Should().Contain("CADAPLAZO-1").And.Contain("2026-11-26");
    }

    [Theory]
    [InlineData("texto", "SIN_TEXTO_APROBADO")]
    [InlineData("representante", "SIN_REPRESENTANTE_LEGAL")]
    [InlineData("organismo", "OT_SIN_CORREO")]
    [InlineData("peso", "ANEXOS_MUY_PESADOS")]
    [InlineData("pdf", "SIN_DOCUMENTO_CARTA")]
    public async Task LoQueLaBloquea_SeVeAlPreparar_YNoDejaEnviar(string falta, string codigo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, empresa) = await EnviadaAsync($"BLOQ{falta}", 1);
        Api.Reloj.Hoy(Vencida);
        var documento = (await LeerAsync(id)).Carta.DocumentoArchivoId;
        Task<int> TextosAsync(EstadoTextoDp de, EstadoTextoDp a) => Api.EnDbAsync(db => db.TextosDpVersion.Where(v => v.TenantId == null && v.Estado == de).ExecuteUpdateAsync(u => u.SetProperty(v => v.Estado, a), Ct));
        if (falta == "representante")
            await Api.EnDbAsync(db => db.RepresentantesLegales.Where(x => x.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(x => x.Activo, false), Ct));
        if (falta == "peso")
            await Api.EnDbAsync(db => db.Archivos.Where(a => a.Id == documento).ExecuteUpdateAsync(u => u.SetProperty(a => a.TamanoBytes, EnvioCartas.TopeCorreoBytes + 1), Ct));
        if (falta == "pdf")
            await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.DocumentoArchivoId, (Guid?)null), Ct));
        if (falta == "organismo")
        {
            await CanalAsync(CanalRadicacionDp.Correo);
            await Api.EnDbAsync(db => db.OrganismosTransito.Where(o => o.Id == Guid.Parse("aaaaaaaa-0001-4000-8000-000000000001")).ExecuteUpdateAsync(u => u.SetProperty(o => o.CorreosRadicacion, new List<string>()), Ct));
        }

        if (falta == "texto")
            await TextosAsync(EstadoTextoDp.Aprobada, EstadoTextoDp.Borrador);
        try
        {
            (await JsonAsync(await PrepararAsync(cliente, id))).GetProperty("bloqueos").EnumerateArray().Select(b => b.GetProperty("codigo").GetString()).Should().Contain(codigo);
            var r = await InsistirAsync(cliente, id);
            r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await CodigoAsync(r)).Should().Be(codigo);
        }
        finally
        {
            if (falta == "texto")
                await TextosAsync(EstadoTextoDp.Borrador, EstadoTextoDp.Aprobada);
        }

        (await Api.EnDbAsync(db => db.CartaDpInsistencias.CountAsync(i => i.CartaId == id, Ct))).Should().Be(0);
    }

    [Fact]
    public async Task ElCorreo_RespondeALaEmpresa_YLoRecibeQuienPidioCopiaDeLosDerechosDePeticion()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, empresa) = await EnviadaAsync("RESPONDEA", 1);
        await Api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(c => c.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(c => c.CorreoRespuesta, "respuestas@empresa.test")
            .SetProperty(c => c.Cc, """[{"correo":"juridica@empresa.test","tipos":["DpOt"]},{"correo":"otra@empresa.test","tipos":["ResumenDiario"]}]"""), Ct));
        Api.Reloj.Hoy(Vencida);

        await InsistidaAsync(cliente, id);

        var correos = Api.Enviados.Where(c => c.Asunto == $"Insistencia {Api.Insistidas.Last().Radicado}").ToList();
        correos.Select(c => c.DestinatarioEmail).Should().BeEquivalentTo(Buzon, "juridica@empresa.test");
        correos.Should().OnlyContain(c => c.ResponderA == "respuestas@empresa.test");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("respuestas@empresa.test")]
    public async Task LaCartaYLaInsistencia_PidenContestarAlMismoCorreoDelResponderA(string? deLaEmpresa)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync($"CONTESTAR{deLaEmpresa?.Length}", 1);
        await Api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(c => c.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(c => c.CorreoRespuesta, deLaEmpresa), Ct));
        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);

        // El buzón que lee FLIT, no el correo del representante.
        var correo = deLaEmpresa ?? RemitenteDp.ResponderAPorDefecto;
        var (texto, carta, insistencia) = (TextosDpSemilla.Contenido(), Api.Armadas.First(a => a.Radicado == radicado), Api.Insistidas.Last());
        foreach (var dice in new[]
        {
            CartasDpTextoTests.Plano(RedactorDp.Carta(texto, carta, null)), RedactorDp.CorreoCarta(texto, carta).Cuerpo,
            CartasDpTextoTests.Plano(RedactorDp.Insistencia(texto, insistencia)), RedactorDp.CorreoInsistencia(texto, insistencia).Cuerpo,
        })
            dice.Should().Contain(correo).And.NotContain("rl@gestora.test");
        foreach (var asunto in new[] { $"Petición {radicado}", $"Insistencia {insistencia.Radicado}" })
            Api.Enviados.Where(c => c.Asunto == asunto).Should().NotBeEmpty().And.OnlyContain(c => c.ResponderA == correo);
    }

    [Fact]
    public async Task FirmaElRepresentanteDeHoy_PorElMismoPropietario_AunqueElVehiculoYaSeaDeOtro()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("FIRMANTE", 1);
        Api.Reloj.Hoy(Vencida);
        await Api.EnDbAsync(async db =>
        {
            await db.RepresentantesLegales.Where(x => x.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(x => x.Nombres, "Otra Persona de Prueba"), Ct);
            return await db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.NumeroDocumentoInfractor, "800999111").SetProperty(c => c.NombreInfractor, "OTRO DUEÑO S.A.S.").SetProperty(c => c.ValorTotal, 1m), Ct);
        });
        var enLaCarta = Api.Armadas.Last(a => a.Radicado == (LeerAsync(id).GetAwaiter().GetResult()).Carta.Radicado);

        await InsistidaAsync(cliente, id);

        var s = Api.Insistidas.Last().Original;
        s.Peticionario.RepresentanteNombre.Should().Be("Otra Persona de Prueba");
        (s.Peticionario.Nombre, s.Peticionario.Documento).Should().Be((enLaCarta.Peticionario.Nombre, enLaCarta.Peticionario.Documento));
        s.Renglones.Should().BeEquivalentTo(enLaCarta.Renglones, "dice de los comparendos lo que dijo la carta");
    }

    [Fact]
    public async Task UnaCartaAnterior_TambienAdmiteInsistencia_YNoAfirmaQueLlevabaAnexo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("ANTERIOR", 1);
        // Como la dejó la migración: sin lo que se congela desde DP 2.0.
        await Api.EnDbAsync(async db =>
        {
            await db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.DatosDocumento, (string?)null).SetProperty(c => c.TextoVersionId, (Guid?)null).SetProperty(c => c.PeticionarioSnapshot, """{"otraCosa":1}""")
                .SetProperty(c => c.PropietarioNombre, (string?)null), Ct);
            return await db.DerechosPeticion.Where(d => d.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Argumentos, new List<string>()).SetProperty(d => d.ValorAlRadicar, 500m), Ct);
        });
        Api.Reloj.Hoy(Vencida);

        await InsistidaAsync(cliente, id);

        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.Enviada);
        var s = Api.Insistidas.Last();
        s.CartaConAnexo.Should().BeFalse();
        s.Original.Peticionario.Nombre.Should().NotBeNullOrWhiteSpace();
        s.Original.Peticionario.Documento.Should().Contain("-", "va con su dígito de verificación");
        s.Original.Renglones.Should().ContainSingle().Which.Should().BeEquivalentTo(new { ComparendoId = ids[0], Orden = 1, Valor = 500m });
        s.Original.Flota.Should().BeNull();
    }

    // ── Dos veces y a la vez ──

    [Fact]
    public async Task RepetirLaSolicitud_NoInsisteDosVeces_NiALaVez()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("DOBLE", 1);
        var (otra, deOtra, _, _) = await EnviadaAsync("DOBLE2", 1);
        Api.Reloj.Hoy(Vencida);
        var clave = Guid.NewGuid();

        var juntas = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => InsistirAsync(cliente, id, ids, clave)));
        juntas.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK);
        await ProcesarAsync();
        (await InsistirAsync(cliente, id, ids, clave)).StatusCode.Should().Be(HttpStatusCode.OK, "ya salió, y repetirla no es un error");
        await ProcesarAsync();

        var i = await InsistenciaAsync(id);
        Api.Enviados.Count(c => c.Asunto == $"Insistencia {i.Radicado}").Should().Be(1);

        // Con otra clave a la vez, una entra y la otra ve que ya hay una en curso.
        var dos = await Task.WhenAll(InsistirAsync(deOtra, otra), InsistirAsync(deOtra, otra));
        dos.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await CodigoAsync(dos.Single(r => r.StatusCode == HttpStatusCode.Conflict))).Should().Be("INSISTENCIA_EN_CURSO");
    }

    [Fact]
    public async Task LaClaveDeOtraCarta_NoSirve()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("CLAVE", 2);
        var (una, _) = await CrearAsync(cliente, [ids[0]]);
        var (dos, _) = await CrearAsync(cliente, [ids[1]]);
        await ProcesarAsync();
        Api.Reloj.Hoy(Vencida);
        var clave = Guid.NewGuid();
        (await InsistirAsync(cliente, una, clave: clave)).EnsureSuccessStatusCode();

        var r = await InsistirAsync(cliente, dos, clave: clave);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("CLAVE_SOLICITUD_USADA");
    }

    [Fact]
    public async Task LaMismaClaveALaVezEnDosCartas_UnaEntraYLaOtraLoDice()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("CLAVEALAVEZ", 2);
        var (una, _) = await CrearAsync(cliente, [ids[0]]);
        var (dos, _) = await CrearAsync(cliente, [ids[1]]);
        await ProcesarAsync();
        Api.Reloj.Hoy(Vencida);
        var clave = Guid.NewGuid();
        Task<HttpResponseMessage[]>? juntas = null;

        // Las dos esperan el candado de su carta y siguen a la vez: ninguna alcanza a ver a la otra.
        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.carta_dp WHERE id = {una} OR id = {dos} FOR UPDATE", Ct);
            juntas = Task.WhenAll(InsistirAsync(cliente, una, clave: clave), InsistirAsync(cliente, dos, clave: clave));
            await EsperandoCandadoAsync(2);
            await tx.CommitAsync(Ct);
            return true;
        }));

        var respuestas = await juntas!;
        respuestas.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await CodigoAsync(respuestas.Single(r => r.StatusCode == HttpStatusCode.Conflict))).Should().Be("CLAVE_SOLICITUD_USADA");
    }

    [Theory]
    [InlineData(Favorable)]
    [InlineData(SinFondo)] // el escrito diría que no contestaron
    public async Task SiContestanEntreQueSePreparaYSeEnvia_NoSale(string sentido)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"CARRERA{sentido}", 2);
        Api.Reloj.Hoy(Vencida);
        Api.AlLeerTexto = () => ResponderAsync(empresa, id, [(ids[0], sentido)]);

        var r = await InsistirAsync(cliente, id);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("INSISTENCIA_CAMBIO");
        (await Api.EnDbAsync(db => db.CartaDpInsistencias.CountAsync(i => i.CartaId == id, Ct))).Should().Be(0);
    }

    [Fact]
    public async Task SiLlegaUnCorreoEntreQueSePreparaYSeEnvia_NoSale()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, empresa) = await EnviadaAsync("LLEGAANTES", 1);
        await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Favorable);
        await Api.EnDbAsync(db => db.CorreosEntrantes.Where(k => k.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(k => k.Estado, EstadoCorreoEntrante.SinAsociar), Ct));
        Api.Reloj.Hoy(Vencida);
        Task<HttpResponseMessage>? enviar = null;

        // Ya se preparó y espera el candado de la carta: en ese momento el buzón asocia la respuesta.
        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.carta_dp WHERE id = {id} FOR UPDATE", Ct);
            enviar = InsistirAsync(cliente, id);
            await EsperandoCandadoAsync();
            await db.CorreosEntrantes.Where(k => k.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(k => k.Estado, EstadoCorreoEntrante.Asociado), Ct);
            await tx.CommitAsync(Ct);
            return true;
        }));

        (await CodigoAsync(await enviar!)).Should().Be("RESPUESTA_POR_REGISTRAR");
        (await Api.EnDbAsync(db => db.CartaDpInsistencias.CountAsync(i => i.CartaId == id, Ct))).Should().Be(0);
    }

    [Fact]
    public async Task SiContestanPorUnoMientrasSeArma_SaleSinEse_YSiEsPorTodosNoSale()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("ARMANDO", 3);
        Api.Reloj.Hoy(Vencida);
        (await InsistirAsync(cliente, id)).EnsureSuccessStatusCode();
        var radicado = (await InsistenciaAsync(id)).Radicado;
        var veces = 0;
        // El primero queda resuelto; el segundo, contestado sin resolver.
        Api.AlArmar[radicado] = () => veces++ == 0 ? ResponderAsync(empresa, id, [(ids[0], Favorable), (ids[1], SinFondo)]) : Task.CompletedTask;

        await ProcesarAsync();

        var i = await InsistenciaAsync(id);
        (i.Estado, i.Total, veces).Should().Be((EstadoCartaDp.Enviada, 2, 2));
        var salio = Api.Insistidas.Last(s => s.Radicado == radicado);
        salio.Original.Renglones.Select(x => x.ComparendoId).Should().BeEquivalentTo([ids[1], ids[2]]);
        salio.SinFondo.Should().Equal(ids[1]);
        Api.Enviados.Count(c => c.Asunto == $"Insistencia {radicado}").Should().Be(1, "el documento viejo no llegó a salir");
        var items = await Api.EnDbAsync(db => db.CartaDpInsistenciaItems.Where(x => x.InsistenciaId == i.Id).ToListAsync(Ct));
        items.Should().HaveCount(2).And.ContainSingle(x => x.RespuestaAnterior != null);
        (await LeerAsync(id)).Dps.Single(d => d.ComparendoId == ids[0]).FechaLimiteRespuestaOt.Should().Be(Vence);

        var (todos, suCliente, suyos, suEmpresa) = await EnviadaAsync("ARMANDO2", 1);
        Api.Reloj.Hoy(Vencida);
        (await InsistirAsync(suCliente, todos)).EnsureSuccessStatusCode();
        var otro = (await InsistenciaAsync(todos)).Radicado;
        Api.AlArmar[otro] = () => ResponderAsync(suEmpresa, todos, [(suyos[0], Favorable)]);
        await ProcesarAsync();
        (await InsistenciaAsync(todos)).Estado.Should().Be(EstadoCartaDp.Descartada);
        (await EventosAsync(suyos, TipoEventoTimeline.DpInsistenciaFallida)).Should().ContainSingle().Which.Should().Contain("Se descartó la insistencia").And.Contain("dejaron de esperar");
        Api.Enviados.Should().NotContain(c => c.Asunto == $"Insistencia {otro}");
    }

    // ── Los que ya se pagaron ──

    [Fact]
    public async Task PorUnoPagado_NoSeInsiste_YSeDicePorQue()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("PAGADO", 3);
        Api.Reloj.Hoy(Vencida);
        await PagarAsync(ids[0]);
        var numero = await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).Select(c => c.Numero).SingleAsync(Ct));

        foreach (var pedidos in new Guid[]?[] { null, [ids[1]] })
        {
            var p = await JsonAsync(await PrepararAsync(cliente, id, pedidos));
            p.GetProperty("advertencias").EnumerateArray().Select(a => a.GetString()).Should().Contain($"El comparendo {numero} queda fuera: está marcado como pagado.");
            p.GetProperty("comparendos").EnumerateArray().Select(c => c.GetProperty("comparendoId").GetGuid()).Should().BeEquivalentTo(pedidos ?? [ids[1], ids[2]]);
        }

        var r = await InsistirAsync(cliente, id, [ids[0], ids[1]]);
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("COMPARENDO_PAGADO");

        await InsistidaAsync(cliente, id);
        Api.Insistidas.Last().Original.Renglones.Select(x => x.ComparendoId).Should().BeEquivalentTo([ids[1], ids[2]]);
        (await FichaAsync(cliente, id)).GetProperty("carta").GetProperty("limiteVigente").GetString().Should().Be($"{NuevoLimite:yyyy-MM-dd}", "el del pagado no se movió, y ya no cuenta");
        // Lo que conteste sí se puede registrar.
        await ResponderAsync(empresa, id, [(ids[0], Favorable)]);
        (await LeerAsync(id)).Dps.Single(d => d.ComparendoId == ids[0]).RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable);
    }

    [Fact]
    public async Task SiSoloEsperanLosPagados_LaCartaNoEstaVencidaNiPorInsistir()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("TODOPAGADO", 2);
        await ResponderAsync(empresa, id, [(ids[1], Favorable)]);
        Api.Reloj.Hoy(Vencida);
        async Task<(bool, bool, string?, int, int, int)> ComoSeVeAsync()
        {
            var carta = (await FichaAsync(cliente, id)).GetProperty("carta");
            var resumen = await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/cartas-dp/resumen", Ct);
            var lista = await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/cartas-dp?vencidas=true", Ct);
            return (carta.GetProperty("plazoVencido").GetBoolean(), carta.GetProperty("puedeInsistir").GetBoolean(), carta.GetProperty("limiteVigente").GetString(),
                resumen.GetProperty("vencidas").GetInt32(), resumen.GetProperty("porInsistir").GetInt32(), lista.GetProperty("total").GetInt32());
        }

        (await ComoSeVeAsync()).Should().Be((true, true, $"{Vence:yyyy-MM-dd}", 1, 1, 1));
        await PagarAsync(ids[0]);
        (await ComoSeVeAsync()).Should().Be((false, false, null, 0, 0, 0));
        (await CodigoAsync(await PrepararAsync(cliente, id))).Should().Be("COMPARENDO_PAGADO");
    }

    [Fact]
    public async Task AlReintentar_LosQueSePagaronMientrasTanto_YaNoVan()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _, i) = await FallidaInsistenciaAsync("PAGADOTARDE", 2);
        await PagarAsync(ids[0]);

        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();

        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Total = 1, i.Radicado });
        Api.Insistidas.Last(s => s.Radicado == i.Radicado).Original.Renglones.Should().ContainSingle().Which.ComparendoId.Should().Be(ids[1]);

        var (otra, suCliente, suyos, _, suya) = await FallidaInsistenciaAsync("PAGADOTODO", 1);
        await PagarAsync(suyos[0]);
        (await CodigoAsync(await ReintentarAsync(suCliente, otra, suya.Id))).Should().Be("SIN_PENDIENTES");
    }

    // ── El organismo avisó que está en estudio o que amplió el plazo ──

    [Theory]
    [InlineData("sobre la carta", true)]
    [InlineData("sobre una insistencia anterior", true)]
    [InlineData("sobre un comparendo que va", true)]
    [InlineData("sobre un comparendo que no va", false)]
    [InlineData("de otra empresa", false)]
    [InlineData("otra cosa", false)]
    public async Task SiAvisoQueEstaEnEstudio_SeAdvierteSinBloquear_YElEscritoNoNiegaLaProrroga(string caso, bool avisa)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"ESTUDIO{caso.Length}", 2);
        Guid? anterior = null;
        if (caso == "sobre una insistencia anterior")
        {
            Api.Reloj.Hoy(Vencida);
            await InsistidaAsync(cliente, id);
            anterior = (await InsistenciaAsync(id)).Id;
        }

        Api.Reloj.Hoy(new DateOnly(2026, 11, 20));
        var dps = (await LeerAsync(id)).Dps;
        await RecibidoAsync(caso == "de otra empresa" ? Guid.NewGuid() : empresa, id, caso == "otra cosa" ? ClasificacionCorreo.Otro : ClasificacionCorreo.EnEstudio, null, insistencia: anterior,
            dp: caso switch { "sobre un comparendo que va" => dps.Single(d => d.ComparendoId == ids[0]), "sobre un comparendo que no va" => dps.Single(d => d.ComparendoId == ids[1]), _ => null });
        Api.Reloj.Hoy(new DateOnly(2026, 11, 27));

        var p = await JsonAsync(await PrepararAsync(cliente, id, [ids[0]]));
        p.GetProperty("bloqueos").GetArrayLength().Should().Be(0);
        const string aviso = "El organismo escribió el 20/11/2026 que está en estudio o que amplió el plazo. Lee ese correo: si amplió el plazo, espera a la nueva fecha.";
        p.GetProperty("advertencias").EnumerateArray().Select(a => a.GetString()).Contains(aviso).Should().Be(avisa);

        await InsistidaAsync(cliente, id, ids[0]);
        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.Enviada);
        CartasDpTextoTests.Plano(RedactorDp.Insistencia(TextosDpSemilla.Contenido(), Api.Insistidas.Last())).Contains("Tampoco se ha informado", StringComparison.Ordinal).Should().Be(!avisa);
    }

    [Fact]
    public async Task SiAvisaQueEstaEnEstudio_EntreQueSePreparaYSeEnvia_NoSale()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, empresa) = await EnviadaAsync("ESTUDIOANTES", 1);
        Api.Reloj.Hoy(Vencida);
        Api.AlLeerMarca = () => RecibidoAsync(empresa, id, ClasificacionCorreo.EnEstudio, null);

        var r = await InsistirAsync(cliente, id);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("INSISTENCIA_CAMBIO");
        (await Api.EnDbAsync(db => db.CartaDpInsistencias.CountAsync(i => i.CartaId == id, Ct))).Should().Be(0);
        // Al armarla otra vez ya se vio el aviso, y sale.
        await InsistidaAsync(cliente, id);
        Api.Insistidas.Last().EnEstudio.Should().Be(Vencida);
    }

    [Fact]
    public async Task SiAvisaQueEstaEnEstudio_MientrasSeArma_ElEscritoSeRehace()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, empresa) = await EnviadaAsync("ESTUDIOARMANDO", 1);
        Api.Reloj.Hoy(Vencida);
        (await InsistirAsync(cliente, id)).EnsureSuccessStatusCode();
        var radicado = (await InsistenciaAsync(id)).Radicado;
        var veces = 0;
        Api.AlArmar[radicado] = () => veces++ == 0 ? RecibidoAsync(empresa, id, ClasificacionCorreo.EnEstudio, null) : Task.CompletedTask;

        await ProcesarAsync();

        ((await InsistenciaAsync(id)).Estado, veces).Should().Be((EstadoCartaDp.Enviada, 2));
        Api.Insistidas.Where(s => s.Radicado == radicado).Select(s => s.EnEstudio).Should().Equal(null, Vencida);
        Api.Enviados.Count(c => c.Asunto == $"Insistencia {radicado}").Should().Be(1, "el documento viejo no llegó a salir");
    }

    [Fact]
    public async Task PorRadicar_SiAvisaDespuesQueEstaEnEstudio_ElEscritoYaNoEsCierto()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, empresa) = await EnviadaAsync("ESTUDIOPORTAL", 1);
        await CanalAsync(CanalRadicacionDp.Portal);
        Api.Reloj.Hoy(Vencida);
        async Task<bool> CiertaAsync() => (await FichaAsync(cliente, id)).GetProperty("insistencias").EnumerateArray().Single(i => i.GetProperty("estado").GetString() == "PorRadicar").GetProperty("sigueCierta").GetBoolean();
        await InsistidaAsync(cliente, id);
        (await CiertaAsync()).Should().BeTrue();

        await RecibidoAsync(empresa, id, ClasificacionCorreo.EnEstudio, null);
        (await CiertaAsync()).Should().BeFalse("el escrito dice que no informó una prórroga");

        (await DescartarAsync(cliente, id, (await InsistenciaAsync(id)).Id)).EnsureSuccessStatusCode();
        await InsistidaAsync(cliente, id);
        (await CiertaAsync()).Should().BeTrue("se armó sabiéndolo y no lo niega");
        await RecibidoAsync(empresa, id, ClasificacionCorreo.EnEstudio, null);
        (await CiertaAsync()).Should().BeTrue("otro aviso igual no cambia lo que dice");
    }

    // ── Volver a una respuesta sin fondo ──

    [Theory]
    [InlineData("después", EstadoGestion.DpEnviado)]
    [InlineData("antes", EstadoGestion.RespuestaOt)]
    [InlineData("por otro", EstadoGestion.RespuestaOt)]
    [InlineData("no salió", EstadoGestion.RespuestaOt)]
    public async Task AlVolverAUnaRespuestaSinFondo_LaGestionDiceSiDespuesSeInsistio(string insistencia, EstadoGestion queda)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"VOLVER{insistencia.Length}", 2);
        if (insistencia != "antes")
            await ResponderAsync(empresa, id, [(ids[0], SinFondo)]);
        Api.Reloj.Hoy(Vencida);
        if (insistencia == "no salió")
            Api.Fallan[Buzon] = "ERROR";
        await InsistidaAsync(cliente, id, ids[insistencia == "por otro" ? 1 : 0]);
        Api.Fallan.Clear();
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(1);
        if (insistencia == "antes")
            await ResponderAsync(empresa, id, [(ids[0], SinFondo)], fecha: Vencida);
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(1);
        await ResponderAsync(empresa, id, [(ids[0], Favorable)], "OT-2", fecha: Vencida);

        (await Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpAnular])).PostAsJsonAsync($"{Raiz}/comparendos/{ids[0]}/dp/anular-respuesta", new { motivo = "Era de otra carta" }, Ct)).EnsureSuccessStatusCode();

        var (_, dps, comparendos) = await LeerAsync(id);
        dps.Single(d => d.ComparendoId == ids[0]).RespuestaSentido.Should().Be(SentidoRespuestaOt.SinFondo);
        comparendos.Single(c => c.Id == ids[0]).EstadoGestion.Should().Be(queda);
    }

    // ── Un correo que el buzón no supo de quién es ──

    [Theory]
    [InlineData("de esta carta", true)]
    [InlineData("el mismo día", true)]
    [InlineData("de otra carta", false)]
    [InlineData("de antes de la carta", false)]
    [InlineData("ya descartado", false)]
    [InlineData("aviso del servidor de correo", false)]
    public async Task SiHayUnCorreoSinAsociarQuePodriaSerSuRespuesta_SeAdvierte_SinDecirNadaDeEl(string caso, bool avisa)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync($"SUELTO{caso.Length}", 2);
        var dps = (await LeerAsync(id)).Dps;
        var recibido = caso switch { "el mismo día" => Api.Reloj.Ahora, "de antes de la carta" => Api.Reloj.Ahora.AddDays(-1), _ => Api.Reloj.Ahora.AddDays(5) };
        await Api.EnDbAsync(async db =>
        {
            var correo = Guid.CreateVersion7();
            db.CorreosEntrantes.Add(new CorreoEntrante
            {
                Id = correo, MessageId = $"<{correo}@movilidad.test>", Remitente = "secreto@movilidad.test", Asunto = "Asunto secreto", Cuerpo = "Cuerpo secreto", RecibidoEn = recibido, CreadoEn = recibido,
                Estado = caso == "ya descartado" ? EstadoCorreoEntrante.Descartado : EstadoCorreoEntrante.SinAsociar,
                Clasificacion = caso == "aviso del servidor de correo" ? ClasificacionCorreo.AcuseEntrega : ClasificacionCorreo.Otro,
                // El buzón deja un candidato por carta: el primero, aunque no se insista por él.
                DatosExtraidos = AsociadorRespuesta.Datos([], null, null, "Motivo secreto", [Guid.NewGuid(), caso == "de otra carta" ? Guid.NewGuid() : dps.Single(d => d.ComparendoId == ids[0]).Id]),
            });
            return await db.SaveChangesAsync(Ct);
        });
        Api.Reloj.Hoy(Vencida);

        var p = await JsonAsync(await PrepararAsync(cliente, id, [ids[1]]));

        p.GetProperty("bloqueos").GetArrayLength().Should().Be(0, "se advierte, no se impide");
        p.GetProperty("advertencias").EnumerateArray().Select(a => a.GetString())
            .Contains("Llegó un correo del organismo que podría ser la respuesta de esta carta y todavía no está asociado. Pide que lo revisen antes de insistir.").Should().Be(avisa);
        p.GetRawText().Should().NotContainEquivalentOf("secreto", "ese correo todavía no es de ninguna empresa");
        await InsistidaAsync(cliente, id, ids[1]);
        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    // ── Una respuesta que nadie ha registrado ──

    [Theory]
    [InlineData(ClasificacionCorreo.RespuestaFondo, null, true)]
    [InlineData(ClasificacionCorreo.Otro, SentidoRespuestaOt.Desfavorable, true)] // el comparendo la muestra como pendiente
    [InlineData(ClasificacionCorreo.Otro, null, false)]
    [InlineData(ClasificacionCorreo.AcuseEntrega, null, false)]
    public async Task ConUnaRespuestaSinRegistrar_NoSeInsiste(ClasificacionCorreo clasificacion, SentidoRespuestaOt? sugerido, bool frena)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"SINREG{clasificacion}{sugerido}", 2);
        Api.Reloj.Hoy(Vencida);
        var archivo = await RecibidoAsync(empresa, id, clasificacion, sugerido);

        (await JsonAsync(await PrepararAsync(cliente, id))).GetProperty("bloqueos").EnumerateArray().Select(b => b.GetProperty("codigo").GetString()).Should().Equal(frena ? ["RESPUESTA_POR_REGISTRAR"] : []);
        (await FilaAsync(cliente, id)).GetProperty("porConfirmar").GetBoolean().Should().Be(frena);
        var r = await InsistirAsync(cliente, id);
        r.StatusCode.Should().Be(frena ? HttpStatusCode.Conflict : HttpStatusCode.OK);
        if (!frena)
            return;
        (await CodigoAsync(r)).Should().Be("RESPUESTA_POR_REGISTRAR");

        // Alguien la registra desde el correo: no resolvía, y se insiste por los dos.
        await ResponderAsync(empresa, id, [(ids[0], SinFondo), (ids[1], SinFondo)], "OT-1", archivo);
        (await InsistirAsync(cliente, id)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>Lo que FLIT no reconoce se ve en la lista de cartas, pero no impide insistir: lo decide quien lo lea.</summary>
    [Theory]
    [InlineData("contestó en el cuerpo", true)]
    [InlineData("trae un PDF", true)]
    [InlineData("acuse sin PDF", false)]
    [InlineData("aviso del servidor de correo", false)]
    [InlineData("de otra empresa", false)]
    [InlineData("de uno que ya tiene respuesta", false)]
    public async Task UnCorreoNoReconocido_SeVeEnLaLista_HastaQueUnaPersonaDecide(string caso, bool avisa)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("LEER", 2);
        if (caso == "de uno que ya tiene respuesta")
            await ResponderAsync(empresa, id, [(ids[0], Favorable)]);
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
        await (caso switch
        {
            "trae un PDF" => RecibidoAsync(empresa, id, ClasificacionCorreo.SinClasificar, null),
            "acuse sin PDF" => RecibidoAsync(empresa, id, ClasificacionCorreo.AcuseRadicacion, null, conPdf: false),
            "aviso del servidor de correo" => RecibidoAsync(empresa, id, ClasificacionCorreo.AcuseEntrega, null),
            "de otra empresa" => RecibidoAsync(Guid.NewGuid(), id, ClasificacionCorreo.Otro, null, conPdf: false),
            "de uno que ya tiene respuesta" => RecibidoAsync(empresa, id, ClasificacionCorreo.Otro, null, conPdf: false, dp: (await LeerAsync(id)).Dps.Single(d => d.ComparendoId == ids[0])),
            _ => RecibidoAsync(empresa, id, ClasificacionCorreo.Otro, null, conPdf: false),
        });

        (await PorLeerAsync()).Should().Be(avisa ? (true, false, 1, 1) : (false, false, 0, 0));
        if (!avisa)
            return;

        // Registran lo que dice de uno: ya lo leyeron, aunque el otro siga esperando.
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
        await ResponderAsync(empresa, id, [(ids[0], Favorable)]);
        (await PorLeerAsync()).Should().Be((false, false, 0, 0));

        // Llega otro que no contesta: quien lo lee insiste por el que falta.
        Api.Reloj.Hoy(Vencida);
        await RecibidoAsync(empresa, id, ClasificacionCorreo.Otro, null, conPdf: false);
        (await PorLeerAsync()).Should().Be((true, false, 1, 1));
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
        (await InsistirAsync(cliente, id)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PorLeerAsync()).Should().Be((false, false, 0, 0));

        // La insistencia no sale y la descartan: vuelve a faltar. Si pagan lo que quedaba, ya no hay por qué leerlo.
        await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(i => i.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(i => i.Estado, EstadoCartaDp.EnvioFallido), Ct));
        (await DescartarAsync(cliente, id, (await InsistenciaAsync(id)).Id)).IsSuccessStatusCode.Should().BeTrue();
        (await PorLeerAsync()).Should().Be((true, false, 1, 1));
        await PagarAsync(ids[1]);
        (await PorLeerAsync()).Should().Be((false, false, 0, 0));

        async Task<(bool PorLeer, bool PorConfirmar, int Tarjeta, int Filtro)> PorLeerAsync()
        {
            var fila = await FilaAsync(cliente, id);
            var resumen = await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp/resumen", Ct));
            var lista = await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp?porConfirmar=true", Ct));
            return (fila.GetProperty("correoPorLeer").GetBoolean(), fila.GetProperty("porConfirmar").GetBoolean(), resumen.GetProperty("porConfirmar").GetInt32(), lista.GetProperty("total").GetInt32());
        }
    }

    [Fact]
    public async Task ElCorreoYaRegistrado_SigueAtendidoAunqueLaRespuestaSeReemplace_YVuelveSiSeAnula()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("REEMPLAZA", 1);
        var primero = await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.SinFondo);
        await ResponderAsync(empresa, id, [(ids[0], SinFondo)], "OT-1", primero);
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
        var segundo = await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.SinFondo);
        (await FilaAsync(cliente, id)).GetProperty("porConfirmar").GetBoolean().Should().BeTrue("llegó otro");
        await ResponderAsync(empresa, id, [(ids[0], SinFondo)], "OT-2", segundo);

        // El archivo del primero ya no está en ningún comparendo, pero alguien lo leyó.
        async Task<bool> PendienteAsync() => (await FilaAsync(cliente, id)).GetProperty("porConfirmar").GetBoolean() | await Api.EnDbAsync(async db => (await SiguientePasoServicio.ConConfirmableAsync(db, ids, Ct)).Count > 0);
        (await PendienteAsync()).Should().BeFalse();
        Api.Reloj.Hoy(Vencida);
        (await InsistirAsync(cliente, id)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Se había registrado mal: hay que volver a leer ese correo.
        (await Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpAnular])).PostAsJsonAsync($"{Raiz}/comparendos/{ids[0]}/dp/anular-respuesta", new { motivo = "Era de otra carta" }, Ct)).EnsureSuccessStatusCode();
        (await PendienteAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task SiContestaronEnElCuerpoDelCorreo_QuedaAtendidoAlRegistrarla_AunqueOtroSigaEsperando()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("CUERPO", 2);
        await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, null, conPdf: false);
        Api.Reloj.Hoy(Vencida);
        (await CodigoAsync(await InsistirAsync(cliente, id))).Should().Be("RESPUESTA_POR_REGISTRAR");

        await ResponderAsync(empresa, id, [(ids[0], Favorable)]);

        (await FilaAsync(cliente, id)).GetProperty("porConfirmar").GetBoolean().Should().BeFalse();
        (await InsistirAsync(cliente, id)).StatusCode.Should().Be(HttpStatusCode.OK);
        // Si después llega otro igual, sí está por registrar.
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
        await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, null, conPdf: false);
        (await FilaAsync(cliente, id)).GetProperty("porConfirmar").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task UnCorreoSobreUnComparendoYaResuelto_NoFrenaALosDemas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("RESUELTO", 2);
        var suyo = (await LeerAsync(id)).Dps.Single(d => d.ComparendoId == ids[0]);
        await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Favorable, dp: suyo);
        (await FilaAsync(cliente, id)).GetProperty("porConfirmar").GetBoolean().Should().BeTrue();
        // La registraron con su propio PDF, no con el del correo.
        await ResponderAsync(empresa, id, [(ids[0], Favorable)]);
        Api.Reloj.Hoy(Vencida);

        (await FilaAsync(cliente, id)).GetProperty("porConfirmar").GetBoolean().Should().BeFalse();
        (await InsistirAsync(cliente, id)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SiLlegaUnaRespuestaMientrasSeArma_NoSale_YAlRegistrarlaSeReintenta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("LLEGA", 2);
        Api.Reloj.Hoy(Vencida);
        (await InsistirAsync(cliente, id)).EnsureSuccessStatusCode();
        var radicado = (await InsistenciaAsync(id)).Radicado;
        Guid archivo = default;
        Api.AlArmar[radicado] = async () => archivo = archivo == default ? await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Favorable) : archivo;
        await ProcesarAsync();

        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        i.MotivoFallo.Should().Contain("Llegó una respuesta");
        Api.Enviados.Should().NotContain(c => c.Asunto == $"Insistencia {radicado}");
        (await CodigoAsync(await ReintentarAsync(cliente, id, i.Id))).Should().Be("RESPUESTA_POR_REGISTRAR");

        await ResponderAsync(empresa, id, [(ids[0], Favorable)], "OT-1", archivo);
        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Radicado = radicado, Total = 1 });
        Api.Insistidas.Last(s => s.Radicado == radicado).Original.Renglones.Should().ContainSingle().Which.ComparendoId.Should().Be(ids[1]);
    }

    // ── Fallos, reintento y descarte ──

    [Fact]
    public async Task QueLeLlegueSoloALaCopia_NoLaDaPorEnviada_YSeReintentaALaDireccionDeHoy()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("COPIA", 2);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, "Otro"));
        Api.Reloj.Hoy(Vencida);
        Api.Fallan[Buzon] = "ERROR";
        await InsistidaAsync(cliente, id);

        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        Api.Enviados.Where(c => c.Asunto == $"Insistencia {i.Radicado}").Select(c => c.DestinatarioEmail).Should().Equal(Copia);
        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.FechaLimiteRespuestaOt == Vence);
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaFallida)).Should().HaveCount(2).And.OnlyContain(e => e.Contains("mismo radicado"));
        (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("reintentable").GetBoolean().Should().BeTrue();
        (await CodigoAsync(await InsistirAsync(cliente, id))).Should().Be("INSISTENCIA_EN_CURSO");
        var viejo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id && m.Estado != EstadoComunicacion.Enviado).Select(m => m.Id).SingleAsync(Ct));

        await CanalAsync(CanalRadicacionDp.Correo, ("nuevo@movilidad.test", "Peticiones"), ("otro@movilidad.test", "Peticiones"));
        Api.Fallan["otro@movilidad.test"] = "ERROR";
        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();

        var despues = await InsistenciaAsync(id);
        despues.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, i.Radicado, FechaLimiteRespuestaOt = NuevoLimite });
        despues.DocumentoArchivoId.Should().NotBe(i.DocumentoArchivoId!.Value, "el PDF lleva escrita la dirección");
        Api.Insistidas.Last(s => s.Radicado == i.Radicado).Original.Destinatario.Correo.Should().Be("nuevo@movilidad.test");
        (await CodigoAsync(await ReintentarAsync(cliente, id, i.Id))).Should().Be("INSISTENCIA_NO_REINTENTABLE");

        // En el Centro de Mensajes, el del primer intento ya no sale; el segundo buzón del último, sí.
        Api.Fallan.Clear();
        var mensajes = Mensajes(empresa);
        (await CodigoAsync(await mensajes.PostAsync($"{Raiz}/mensajes/{viejo}/reintentar", null, Ct))).Should().Be("CORREO_REEMPLAZADO");
        var suelto = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id && m.Id != viejo && m.Estado != EstadoComunicacion.Enviado).Select(m => m.Id).SingleAsync(Ct));
        (await mensajes.PostAsync($"{Raiz}/mensajes/{suelto}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaEnviada)).Should().HaveCount(2, "no la vuelve a dar por enviada");
    }

    [Fact]
    public async Task UnCorreoReintentadoSuelto_LaRescata_YMientrasEstaEnColaNoSeReintentaNiSeDescarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, empresa, i) = await FallidaInsistenciaAsync("RESCATE", 1);
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id).Select(m => m.Id).SingleAsync(Ct));
        Task PonerAsync(EstadoComunicacion estado) => Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.Id == correo).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, estado), Ct));

        await PonerAsync(EstadoComunicacion.Pendiente);
        (await CodigoAsync(await ReintentarAsync(cliente, id, i.Id))).Should().Be("CORREO_EN_COLA", "saldría dos veces");
        (await CodigoAsync(await DescartarAsync(cliente, id, i.Id))).Should().Be("CORREO_EN_COLA");
        await PonerAsync(EstadoComunicacion.Fallido);

        (await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct)).EnsureSuccessStatusCode();

        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, FechaLimiteRespuestaOt = NuevoLimite, MotivoFallo = (string?)null });
        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.FechaLimiteRespuestaOt == NuevoLimite);
    }

    /// <summary>REX: igual que en la carta. Si se esperan los demás y fallan, la insistencia dice «no salió» y reintentarla la manda dos veces.</summary>
    [Fact]
    public async Task SiSeReenvianLosDosCorreosSueltos_QuedaEnviadaApenasLlegaUno()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const string otro = "otro@movilidad.test";
        var (id, cliente, ids, empresa) = await EnviadaAsync("DOSSUELTOS", 1);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (otro, "Peticiones"));
        Api.Reloj.Hoy(Vencida);
        (Api.Fallan[Buzon], Api.Fallan[otro]) = ("ERROR", "ERROR");
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        var correos = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id).ToListAsync(Ct));
        Guid De(string buzon) => correos.Single(m => ServicioCorreo.Para(m.Destinatarios).Contains(buzon)).Id;
        async Task ReenviarAsync(string buzon) => (await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{De(buzon)}/reintentar", null, Ct)).EnsureSuccessStatusCode();

        Api.Fallan[otro] = "TIEMPO_AGOTADO"; // pasajero: queda en cola
        await ReenviarAsync(otro);
        Api.Fallan.TryRemove(Buzon, out string? _);
        await ReenviarAsync(Buzon);

        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, FechaLimiteRespuestaOt = NuevoLimite, MotivoFallo = (string?)null });
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaEnviada)).Should().ContainSingle().Which.Should().NotContain("no la recibieron", "el otro sigue en cola");

        Api.Fallan[otro] = "ERROR";
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(2);
        (await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharAsync(De(otro), Ct)).Should().Be(EstadoComunicacion.Fallido);

        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.Enviada);
        (await ReintentarAsync(cliente, id, i.Id)).StatusCode.Should().Be(HttpStatusCode.Conflict, "el organismo la recibiría dos veces");
        Api.Enviados.Count(c => c.Asunto == $"Insistencia {i.Radicado}" && c.DestinatarioEmail == Buzon).Should().Be(1);
    }

    [Theory]
    [InlineData("contestada", "INSISTENCIA_CAMBIO")]
    [InlineData("contestada sin resolver", "INSISTENCIA_CAMBIO")]
    [InlineData("pagada", "INSISTENCIA_CAMBIO")]
    [InlineData("inactivada a mano", "INSISTENCIA_CAMBIO")]
    [InlineData("avisó que está en estudio", "INSISTENCIA_CAMBIO")]
    [InlineData("sin registrar", "RESPUESTA_POR_REGISTRAR")]
    [InlineData("hay otra después", "CORREO_REEMPLAZADO")]
    public async Task ElCentroDeMensajes_NoReenviaUnEscritoQueYaNoEsCierto(string caso, string codigo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"CIERTO{codigo[..3]}", 2);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), ("otro@movilidad.test", "Peticiones"));
        Api.Reloj.Hoy(Vencida);
        // Le llegó a un buzón del organismo y falta el otro.
        Api.Fallan["otro@movilidad.test"] = "ERROR";
        await InsistidaAsync(cliente, id);
        Api.Fallan.Clear();
        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.Enviada);
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id && m.Estado == EstadoComunicacion.Fallido).Select(m => m.Id).SingleAsync(Ct));
        if (caso.StartsWith("contestada", StringComparison.Ordinal))
            await ResponderAsync(empresa, id, [(ids[0], caso == "contestada" ? Favorable : SinFondo)]);
        if (caso == "pagada")
            await PagarAsync(ids[0]);
        if (caso == "inactivada a mano")
            await InactivarAsync(empresa, ids[0]);
        if (caso == "sin registrar")
            await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Favorable);
        if (caso.StartsWith("avisó", StringComparison.Ordinal))
            await RecibidoAsync(empresa, id, ClasificacionCorreo.EnEstudio, null);
        if (caso == "hay otra después")
        {
            Api.Reloj.Hoy(new DateOnly(2026, 11, 27));
            await InsistidaAsync(cliente, id);
        }

        var r = await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var error = await JsonAsync(r);
        error.GetProperty("code").GetString().Should().Be(codigo);
        if (codigo == "INSISTENCIA_CAMBIO")
            error.GetProperty("error").GetString().Should().EndWith("Ya le llegó al organismo por otro de sus buzones: no hace falta reenviarla.");
        Api.Enviados.Should().NotContain(c => c.Asunto == $"Insistencia {i.Radicado}" && c.DestinatarioEmail == "otro@movilidad.test");
    }

    /// <summary>Falló del todo: el Centro de Mensajes no la reenvía con uno que ya no va, y dice cómo seguir desde la ficha.</summary>
    [Theory]
    [InlineData(false, "está marcado como pagado, y este correo todavía insiste por él. Reinténtala desde la ficha")]
    [InlineData(true, "se inactivaron a mano o están marcados como pagados, y este correo todavía insiste por ellos. Ya no queda ninguno por el que insistir: descártala desde la ficha")]
    public async Task DesdeElCentroDeMensajes_NoSaleSiAlgunoYaNoVa_YDiceComoSeguir(bool todos, string mensaje)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa, i) = await FallidaInsistenciaAsync($"YANOVA{todos}", 2);
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id).Select(m => m.Id).SingleAsync(Ct));
        await PagarAsync(ids[0]);
        if (todos)
            await InactivarAsync(empresa, ids[1]);

        var r = await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var error = await JsonAsync(r);
        (error.GetProperty("code").GetString(), error.GetProperty("error").GetString()!.Contains(mensaje, StringComparison.Ordinal)).Should().Be(("INSISTENCIA_CAMBIO", true), error.ToString());
        Api.Enviados.Should().NotContain(c => c.Asunto == $"Insistencia {i.Radicado}");

        // Lo que dice el mensaje se puede hacer.
        (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("reintentable").GetBoolean().Should().Be(!todos);
        if (todos)
        {
            (await CodigoAsync(await ReintentarAsync(cliente, id, i.Id))).Should().Be("SIN_PENDIENTES");
            (await DescartarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
            return;
        }

        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Total = 1 });
        Api.Insistidas.Last(s => s.Radicado == i.Radicado).Original.Renglones.Should().ContainSingle().Which.ComparendoId.Should().Be(ids[1]);
    }

    [Theory]
    [InlineData("contestaron", "cambió la situación de alguno de sus comparendos")]
    [InlineData("se pagó", "está marcado como pagado")]
    [InlineData("se inactivó", "se inactivó a mano")]
    public async Task UnCorreoQueSeReintentaSolo_NoSaleSiMientrasTantoCambio(string caso, string motivo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"ESPERATURNO{caso.Length}", 2);
        Api.Reloj.Hoy(Vencida);
        Api.Fallan[Buzon] = "TIEMPO_AGOTADO"; // pasajero: vuelve a intentarlo al minuto
        await InsistidaAsync(cliente, id);
        Api.Fallan.Clear();
        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.Enviando);
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id).Select(m => m.Id).SingleAsync(Ct));
        await (caso switch { "contestaron" => ResponderAsync(empresa, id, [(ids[0], Favorable)]), "se pagó" => PagarAsync(ids[0]), _ => InactivarAsync(empresa, ids[0]) });
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(2);

        (await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharAsync(correo, Ct)).Should().Be(EstadoComunicacion.Fallido);

        Api.Enviados.Should().NotContain(c => c.Asunto == $"Insistencia {i.Radicado}");
        (await Api.EnDbAsync(db => db.Comunicaciones.SingleAsync(m => m.Id == correo, Ct))).MotivoFallo.Should().Contain(motivo)
            .And.EndWith("Mira en qué va desde la ficha de su carta.", "todavía no se sabe si le llega por otro de sus buzones");
        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.FechaLimiteRespuestaOt == Vence);

        // Se reintenta desde la ficha y sale solo por el que queda.
        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Total = 1 });
        Api.Insistidas.Last(s => s.Radicado == i.Radicado).Original.Renglones.Should().ContainSingle().Which.ComparendoId.Should().Be(ids[1]);
    }

    [Fact]
    public async Task SiYaNoCabeEnUnCorreo_LoDice_YReintentarNoSirve()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, _) = await EnviadaAsync("PESADA", 1);
        Api.Reloj.Hoy(Vencida);
        (await InsistirAsync(cliente, id)).EnsureSuccessStatusCode();
        var documento = (await LeerAsync(id)).Carta.DocumentoArchivoId;
        await Api.EnDbAsync(db => db.Archivos.Where(a => a.Id == documento).ExecuteUpdateAsync(u => u.SetProperty(a => a.TamanoBytes, EnvioCartas.TopeCorreoBytes), Ct));

        await ProcesarAsync();

        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        i.MotivoFallo.Should().Contain("MB").And.EndWith("Descarta esta insistencia y ármala de nuevo");
        (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("reintentable").GetBoolean().Should().BeFalse();
        (await CodigoAsync(await ReintentarAsync(cliente, id, i.Id))).Should().Be("INSISTENCIA_NO_REINTENTABLE");
    }

    [Theory]
    [InlineData("almacén lento")] // un tiempo agotado también llega como cancelación
    [InlineData("error")]
    [InlineData("intentos")]
    public async Task SiNoSePuedeArmar_QuedaFallida_YLaColaSigue(string caso)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, _) = await EnviadaAsync($"ARMAR{caso[..3]}", 1);
        Api.Reloj.Hoy(Vencida);
        (await InsistirAsync(cliente, id)).EnsureSuccessStatusCode();
        var radicado = (await InsistenciaAsync(id)).Radicado;
        if (caso == "intentos")
            await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(i => i.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(i => i.Intentos, ProcesadorCartas.MaximoIntentos), Ct));
        else
            Api.AlArmar[radicado] = () => throw (caso == "error" ? new InvalidOperationException("x") : new TaskCanceledException("tiempo agotado"));

        await ProcesarAsync();

        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        i.MotivoFallo.Should().StartWith("No se pudo preparar el documento").And.NotContain("tiempo agotado");
        Api.AlArmar.TryRemove(radicado, out _);
        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Radicado = radicado });
    }

    [Fact]
    public async Task SiElReintentoNoSePudoArmar_ElCorreoDelIntentoAnteriorNoVuelveASalir()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa, i) = await FallidaInsistenciaAsync("VIEJO", 2);
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id).Select(m => m.Id).SingleAsync(Ct));
        // Su PDF insiste por uno que ya contestaron.
        await ResponderAsync(empresa, id, [(ids[0], Favorable)]);
        Api.AlArmar[i.Radicado] = () => throw new InvalidOperationException("x");
        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        Api.AlArmar.TryRemove(i.Radicado, out _);
        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.EnvioFallido);

        (await CodigoAsync(await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct))).Should().Be("CORREO_REEMPLAZADO");

        Api.Enviados.Should().NotContain(c => c.Asunto == $"Insistencia {i.Radicado}");
    }

    [Fact]
    public async Task SiContestaronPorTodos_NoSeReintenta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa, i) = await FallidaInsistenciaAsync("TODOS", 1);
        await ResponderAsync(empresa, id, [(ids[0], Favorable)]);

        (await CodigoAsync(await ReintentarAsync(cliente, id, i.Id))).Should().Be("SIN_PENDIENTES");
        (await DescartarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Descartar_DejaArmarOtra_YSuCorreoYaNoSale()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa, i) = await FallidaInsistenciaAsync("DESCARTA", 2);
        (await CodigoAsync(await DescartarAsync(cliente, id, i.Id, "  "))).Should().Be("MOTIVO_REQUERIDO");

        var r = await DescartarAsync(cliente, id, i.Id, " La dirección estaba mal ");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var ficha = await JsonAsync(r);
        ficha.GetProperty("carta").GetProperty("insistencias").GetInt32().Should().Be(0);
        ficha.GetProperty("carta").GetProperty("puedeInsistir").GetBoolean().Should().BeTrue();
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Descartada, MotivoFallo = "La dirección estaba mal" });
        (await LeerAsync(id)).Dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaLimiteRespuestaOt == Vence);
        (await Api.EnDbAsync(db => db.AuditoriasConfiguracion.SingleAsync(a => a.Entidad == "carta_dp_insistencia" && a.EntidadId == i.Id.ToString(), Ct))).Accion.Should().Be("DESCARTAR");
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaFallida)).Where(e => e.Contains("Se descartó")).Should().HaveCount(2).And.OnlyContain(e => e.Contains(i.Radicado) && e.EndsWith("La dirección estaba mal."));
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id).Select(m => m.Id).SingleAsync(Ct));
        (await CodigoAsync(await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct))).Should().Be("INSISTENCIA_DESCARTADA");

        await InsistidaAsync(cliente, id);
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Numero = (short)2 });
        (await CodigoAsync(await DescartarAsync(cliente, id, (await InsistenciaAsync(id)).Id))).Should().Be("INSISTENCIA_NO_DESCARTABLE");
    }

    [Theory]
    [InlineData(ClasificacionCorreo.Otro, false, "INSISTENCIA_CON_RESPUESTA")]
    [InlineData(ClasificacionCorreo.Otro, true, "INSISTENCIA_CON_RESPUESTA")] // la salida es registrar la radicación
    [InlineData(ClasificacionCorreo.AcuseEntrega, false, null)]
    public async Task SiElOrganismoEscribioSobreElla_NoSeDescarta(ClasificacionCorreo clasificacion, bool porRadicar, string? codigo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, empresa) = await EnviadaAsync($"ESCRIBIO{clasificacion}{porRadicar}", 1);
        Api.Reloj.Hoy(Vencida);
        if (porRadicar)
            await CanalAsync(CanalRadicacionDp.Portal);
        else
            Api.Fallan[Buzon] = "ERROR";
        await InsistidaAsync(cliente, id);
        Api.Fallan.Clear();
        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(porRadicar ? EstadoCartaDp.PorRadicar : EstadoCartaDp.EnvioFallido);
        await RecibidoAsync(empresa, id, clasificacion, null, insistencia: i.Id);

        var r = await DescartarAsync(cliente, id, i.Id);

        if (codigo is null)
            r.EnsureSuccessStatusCode();
        else
            (await CodigoAsync(r)).Should().Be(codigo);
    }

    [Theory]
    [InlineData("contestaron por todos", true)]
    [InlineData("falta uno, pero está pagado", true)]
    [InlineData("falta uno", false)]
    public async Task SiContestaronCitandola_YYaNoQuedaPorQuienInsistir_SeDescartaSinPerderLoQueLlego(string caso, bool seDescarta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"CITADA{caso.Length}", 2);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        // Rebota el buzón principal, pero la copia sí llega y contestan citando la insistencia.
        (await RebotarAsync(empresa, id, i.Id)).Should().BeTrue();
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(3);
        var pdf = await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Favorable, insistencia: i.Id);
        await ResponderAsync(empresa, id, [.. ids.Take(caso == "contestaron por todos" ? 2 : 1).Select(c => (c, Favorable))], archivo: pdf, fecha: Vencida);
        if (caso.EndsWith("pagado", StringComparison.Ordinal))
            await PagarAsync(ids[1]);
        async Task<(List<DerechoPeticion>, List<Comparendo>, CorreoEntrante)> LoQueLlegoAsync()
        {
            var (_, dps, comparendos) = await LeerAsync(id);
            return (dps, comparendos, await Api.EnDbAsync(db => db.CorreosEntrantes.AsNoTracking().SingleAsync(m => m.CartaInsistenciaId == i.Id, Ct)));
        }

        var antes = await LoQueLlegoAsync();

        (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("reintentable").GetBoolean().Should().Be(!seDescarta);
        var r = await DescartarAsync(cliente, id, i.Id, "Ya contestaron");

        (await LoQueLlegoAsync()).Should().BeEquivalentTo(antes, o => o.Excluding(m => m.Name == nameof(Comparendo.UltimoEventoEn)), "descartar solo se anota en la línea de tiempo");
        if (!seDescarta)
        {
            (await CodigoAsync(r)).Should().Be("INSISTENCIA_CON_RESPUESTA");
            (await ReintentarAsync(cliente, id, i.Id)).StatusCode.Should().Be(HttpStatusCode.OK, "es la salida que ofrece la ficha");
            return;
        }

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.Descartada);
        var carta = (await LeerAsync(id)).Carta.Radicado;
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaFallida)).Where(e => e.Contains("Se descartó")).Should().HaveCount(2).And.OnlyContain(e => e.EndsWith($"{carta}: Ya contestaron."), "no se afirma que no les llegó");
    }

    [Fact]
    public async Task SiContestaronCitandolaPorAlgunos_YReintentarYaNoSirve_SeDescartaYSeArmaOtra()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("SINREMEDIO", 2);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        (await RebotarAsync(empresa, id, i.Id)).Should().BeTrue();
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(3);
        var pdf = await RecibidoAsync(empresa, id, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Favorable, insistencia: i.Id);
        await ResponderAsync(empresa, id, [(ids[0], Favorable)], archivo: pdf, fecha: Vencida);
        var documento = (await LeerAsync(id)).Carta.DocumentoArchivoId;
        Task<int> PesaAsync(long bytes) => Api.EnDbAsync(db => db.Archivos.Where(a => a.Id == documento).ExecuteUpdateAsync(u => u.SetProperty(a => a.TamanoBytes, bytes), Ct));
        await PesaAsync(EnvioCartas.TopeCorreoBytes);
        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("reintentable").GetBoolean().Should().BeFalse();

        var r = await DescartarAsync(cliente, id, i.Id, "No cabe en un correo");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        (await LeerAsync(id)).Dps.Single(d => d.ComparendoId == ids[0]).Should().BeEquivalentTo(new { RespuestaSentido = SentidoRespuestaOt.Favorable, RespuestaArchivoId = pdf });
        (await Api.EnDbAsync(db => db.CorreosEntrantes.CountAsync(m => m.CartaInsistenciaId == i.Id && m.Estado == EstadoCorreoEntrante.Asociado, Ct))).Should().Be(1);
        await PesaAsync(1);
        await InsistidaAsync(cliente, id);
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Numero = (short)2, Total = 1 });
    }

    // ── Portal ──

    [Fact]
    public async Task PorPortal_QuedaPorRadicar_YElPlazoCorreDesdeQueSeRadica()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await EnviadaAsync("PORTAL", 2);
        await CanalAsync(CanalRadicacionDp.Portal);
        Api.Reloj.Hoy(Vencida);
        var p = await JsonAsync(await PrepararAsync(cliente, id));
        p.GetProperty("enlacePortal").GetString().Should().Be("https://portal.movilidad.test");
        p.GetProperty("advertencias").EnumerateArray().Select(a => a.GetString()).Should().Contain(a => a!.Contains("adjunta también el PDF de la carta"));
        await InsistidaAsync(cliente, id);

        var i = await InsistenciaAsync(id);
        i.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.PorRadicar, Canal = CanalRadicacionDp.Portal, FechaRadicacion = (DateOnly?)null });
        i.DocumentoArchivoId.Should().NotBeNull();
        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.FechaLimiteRespuestaOt == Vence, "todavía nadie la ha radicado");
        Api.Enviados.Should().NotContain(c => c.Asunto == $"Insistencia {i.Radicado}");

        Api.Reloj.Hoy(new DateOnly(2026, 11, 6));
        (await CodigoAsync(await RadicarAsync(cliente, id, i.Id, "2026-11-05", soporte: false))).Should().Be("SOPORTE_REQUERIDO");
        var antes = await JsonAsync(await RadicarAsync(cliente, id, i.Id, "2026-11-03"));
        antes.GetProperty("code").GetString().Should().Be("FECHA_INVALIDA", "ese día no existía");
        antes.GetProperty("error").GetString().Should().Contain("la insistencia");
        var r = await RadicarAsync(cliente, id, i.Id, "2026-11-05");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        i = await InsistenciaAsync(id);
        i.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, FechaRadicacion = new DateOnly(2026, 11, 5), FechaLimiteRespuestaOt = new DateOnly(2026, 11, 27), RadicadoOrganismo = "OT-INS", Canal = CanalRadicacionDp.Presencial });
        i.SoporteRadicacionArchivoId.Should().NotBeNull();
        i.RadicadaPor.Should().NotBeNull();
        var (carta, dps, _) = await LeerAsync(id);
        dps.Should().OnlyContain(d => d.FechaRadicacion == new DateOnly(2026, 11, 5) && d.FechaLimiteRespuestaOt == new DateOnly(2026, 11, 27) && d.RadicadoOrganismo == null, "el número es de la insistencia");
        (carta.FechaRadicacion, carta.RadicadoOrganismo).Should().Be((Hoy, null));
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaEnviada)).Should().HaveCount(2).And.OnlyContain(e => e.Contains("en la ventanilla") && e.Contains("OT-INS"));
        (await CodigoAsync(await RadicarAsync(cliente, id, i.Id, "2026-11-05"))).Should().Be("INSISTENCIA_NO_RADICABLE");
    }

    [Theory]
    [InlineData("constancia.pdf", "<html>Sesión vencida</html>", false)]
    [InlineData("constancia.pdf", "\u00FF\u00D8\u00FF\u00E0 foto", false)]
    [InlineData("constancia.jpg", "%PDF-1.4", false)]
    [InlineData("constancia.png", "RIFF0000WEBP", false)]
    [InlineData("constancia.PDF", "\n\n%PDF-1.7 /Encrypt", true)]
    [InlineData("constancia.jpg", "\u00FF\u00D8\u00FF\u00E0 foto", true)]
    [InlineData("constancia.png", "\u0089PNG\r\n\u001A\n captura", true)]
    [InlineData("constancia.jpeg", "\u0089PNG\r\n\u001A\n captura", true)] // una imagen con la extensión de la otra se abre igual
    public async Task LaConstancia_SeMiraPorDentro_EnLaCartaYEnLaInsistencia(string nombre, string contenido, bool sirve)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("PORDENTRO", 1);
        await CanalAsync(CanalRadicacionDp.Portal);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();

        async Task ConAsync(string ruta, string fecha, string? archivo = null, string? dentro = null)
        {
            using var form = Radicacion(fecha, soporte: archivo is null);
            if (archivo is not null)
                form.Add(new ByteArrayContent(Encoding.Latin1.GetBytes(dentro!)), "soporte", archivo);
            var r = await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/{ruta}radicar", form, Ct);
            r.StatusCode.Should().Be(archivo is null || sirve ? HttpStatusCode.OK : HttpStatusCode.UnprocessableEntity, await r.Content.ReadAsStringAsync(Ct));
            if (archivo is not null && !sirve)
                (await CodigoAsync(r)).Should().Be("SOPORTE_INVALIDO");
        }

        await ConAsync(string.Empty, "2026-10-09", nombre, contenido);
        var carta = (await LeerAsync(id)).Carta;
        carta.Estado.Should().Be(sirve ? EstadoCartaDp.Enviada : EstadoCartaDp.PorRadicar);
        if (!sirve)
            await ConAsync(string.Empty, "2026-10-09");

        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        await ConAsync($"insistencias/{i.Id}/", "2026-11-04", nombre, contenido);
        (await InsistenciaAsync(id)).Estado.Should().Be(sirve ? EstadoCartaDp.Enviada : EstadoCartaDp.PorRadicar);
        (await Api.EnDbAsync(db => db.Archivos.CountAsync(a => a.TenantId == carta.TenantId && a.Dominio == "radicacion_dp", Ct))).Should().Be(sirve ? 2 : 1, "lo que no sirve no se guarda");
    }

    [Fact]
    public async Task LaConstanciaDeLaCarta_VaConLaInsistencia()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("CONSTANCIA", 1);
        await CanalAsync(CanalRadicacionDp.Portal);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        using (var form = Radicacion("2026-10-09"))
            (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/radicar", form, Ct)).EnsureSuccessStatusCode();
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"));
        Api.Reloj.Hoy(Vencida);

        await InsistidaAsync(cliente, id);

        var s = Api.Insistidas.Last();
        (s.RadicadoOrganismo, s.CanalOriginal).Should().Be(("OT-INS", "Ventanilla"));
        s.Original.Anexos.Should().Contain(PreparadorInsistencia.Constancia);
        Api.Enviados.Last(c => c.Asunto == $"Insistencia {s.Radicado}").Adjuntos.Select(a => a.Nombre).Should().Contain($"{PreparadorInsistencia.Constancia}.pdf");
    }

    [Fact]
    public async Task UnaRadicacionMalRegistrada_SeAnula_SalvoQueHayanContestadoDespues()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("ANULARAD", 2);
        await ResponderAsync(empresa, id, [(ids[0], SinFondo)]);
        await CanalAsync(CanalRadicacionDp.Portal);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        async Task<bool> PuedeAsync() => (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("puedeAnularRadicacion").GetBoolean();
        (await CodigoAsync(await AnularAsync(cliente, id, i.Id))).Should().Be("RADICACION_NO_ANULABLE", "todavía no se ha radicado");
        (await RadicarAsync(cliente, id, i.Id, "2026-11-04")).EnsureSuccessStatusCode();
        (await PuedeAsync()).Should().BeTrue("la respuesta sin fondo es de antes");
        (await CodigoAsync(await AnularAsync(cliente, id, i.Id, " "))).Should().Be("MOTIVO_REQUERIDO");

        (await AnularAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();

        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new
        {
            Estado = EstadoCartaDp.PorRadicar, i.DocumentoArchivoId, FechaRadicacion = (DateOnly?)null, FechaLimiteRespuestaOt = (DateOnly?)null, RadicadoOrganismo = (string?)null, SoporteRadicacionArchivoId = (Guid?)null, RadicadaPor = (Guid?)null,
        });
        var (_, dps, comparendos) = await LeerAsync(id);
        dps.Should().OnlyContain(d => d.FechaRadicacion == Hoy && d.FechaLimiteRespuestaOt == Vence);
        ids.Select(x => comparendos.Single(c => c.Id == x).EstadoGestion).Should().Equal(EstadoGestion.RespuestaOt, EstadoGestion.DpEnviado);
        (await EventosAsync(ids, TipoEventoTimeline.DpPorRadicar)).Should().HaveCount(2).And.OnlyContain(e => e.Contains("OT-INS") && e.Contains("Era de otra carta"));
        (await Api.EnDbAsync(db => db.AuditoriasConfiguracion.SingleAsync(a => a.Entidad == "carta_dp_insistencia" && a.EntidadId == i.Id.ToString(), Ct))).Should().BeEquivalentTo(new { Accion = "ANULAR_RADICACION" });

        (await RadicarAsync(cliente, id, i.Id, "2026-11-04")).EnsureSuccessStatusCode();
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(1);
        await ResponderAsync(empresa, id, [(ids[1], SinFondo)]);
        (await PuedeAsync()).Should().BeFalse();
        (await CodigoAsync(await AnularAsync(cliente, id, i.Id))).Should().Be("INSISTENCIA_CON_RESPUESTA");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueUnComparendoDejeDeAparecer_NoImpideAnularLaRadicacion_SalvoQueAntesHayanContestado(bool contestaron)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("DESAPARECE", 2);
        await ResponderAsync(empresa, id, [(ids[0], SinFondo)]);
        await CanalAsync(CanalRadicacionDp.Portal);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        (await RadicarAsync(cliente, id, i.Id, "2026-11-04")).EnsureSuccessStatusCode();
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(1);
        if (contestaron)
            await ResponderAsync(empresa, id, [(ids[0], SinFondo)], "OT-2");
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(1);
        await DesapareceAsync(ids[0], confirmado: false);

        (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("puedeAnularRadicacion").GetBoolean().Should().Be(!contestaron);
        var r = await AnularAsync(cliente, id, i.Id);

        if (contestaron)
        {
            (await CodigoAsync(r)).Should().Be("INSISTENCIA_CON_RESPUESTA");
            return;
        }

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.PorRadicar);
        (await LeerAsync(id)).Dps.Single(d => d.ComparendoId == ids[0]).Should().BeEquivalentTo(new { Estado = EstadoDp.Respondido, RespuestaSentido = SentidoRespuestaOt.FavorablePorConfirmar, FechaLimiteRespuestaOt = Vence });
    }

    [Fact]
    public async Task PorRadicar_LaFichaDiceSiElEscritoSigueSiendoCierto()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("CIERTA", 3);
        await ResponderAsync(empresa, id, [(ids[0], SinFondo)]);
        await CanalAsync(CanalRadicacionDp.Portal);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id, ids[0], ids[1]);
        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.PorRadicar);
        async Task<bool> CiertaAsync() => (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("sigueCierta").GetBoolean();
        (await CiertaAsync()).Should().BeTrue("la respuesta sin fondo es de antes y el escrito la cuenta");
        await ResponderAsync(empresa, id, [(ids[2], Favorable)]);
        (await CiertaAsync()).Should().BeTrue("por ese comparendo no se insistió");

        await ResponderAsync(empresa, id, [(ids[1], SinFondo)], "OT-2");
        (await CiertaAsync()).Should().BeFalse("el escrito dice que por ese no han contestado nada");
        await ResponderAsync(empresa, id, [(ids[1], Favorable)], "OT-3");
        (await CiertaAsync()).Should().BeFalse("por ese ya no se espera respuesta");

        (await RadicarAsync(cliente, id, i.Id, "2026-11-04")).EnsureSuccessStatusCode();
        (await CiertaAsync()).Should().BeTrue("ya se radicó: no hay nada que corregir");
    }

    [Theory]
    [InlineData("nada", true)]
    [InlineData("acuse", true)] // lo manda el servidor de correo, no el organismo
    [InlineData("correo", false)]
    [InlineData("confirmado", false)]
    [InlineData("confirmado con documento de antes", false)]
    public async Task LaFichaOfreceAnularLaRadicacion_SoloSiVaAFuncionar(string caso, bool puede)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"OFRECE{caso.Length}", 2);
        if (caso.EndsWith("de antes", StringComparison.Ordinal))
            await ResponderAsync(empresa, id, [(ids[0], SinFondo)]);
        await CanalAsync(CanalRadicacionDp.Portal);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        (await RadicarAsync(cliente, id, i.Id, "2026-11-04")).EnsureSuccessStatusCode();
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(1);
        if (caso is "acuse" or "correo")
            await RecibidoAsync(empresa, id, caso == "acuse" ? ClasificacionCorreo.AcuseEntrega : ClasificacionCorreo.Otro, null, insistencia: i.Id);
        if (caso.StartsWith("confirmado", StringComparison.Ordinal))
            await DesapareceAsync(ids[0], confirmado: true);
        var antes = (await LeerAsync(id)).Dps;

        (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("puedeAnularRadicacion").GetBoolean().Should().Be(puede);
        var r = await AnularAsync(cliente, id, i.Id);

        if (puede)
        {
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
            return;
        }

        (await CodigoAsync(r)).Should().Be("INSISTENCIA_CON_RESPUESTA");
        (await r.Content.ReadAsStringAsync(Ct)).Contains("Anula primero la confirmaci", StringComparison.Ordinal).Should().Be(caso != "correo");
        (await LeerAsync(id)).Dps.Should().BeEquivalentTo(antes);
    }

    [Theory]
    [InlineData(true)] // radicada a mano, y se anula esa radicación
    [InlineData(false)] // por correo, y rebota
    public async Task UnaCartaQueTuvoUnaInsistenciaDescartada_TambienSePuedeDescartar(bool aMano)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync($"SOLTAR{aMano}", 2);
        if (aMano)
            await CanalAsync(CanalRadicacionDp.Portal);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        if (aMano)
        {
            using var form = Radicacion("2026-10-09");
            (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/radicar", form, Ct)).EnsureSuccessStatusCode();
        }

        Api.Reloj.Hoy(Vencida);
        Api.Fallan[Buzon] = "ERROR";
        await InsistidaAsync(cliente, id);
        Api.Fallan.Clear();
        var i = await InsistenciaAsync(id);
        (await DescartarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        if (aMano)
            (await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{id}/radicacion/anular", new { motivo = "Era de otra carta" }, Ct)).EnsureSuccessStatusCode();
        else
            (await RebotarAsync(empresa, id, null)).Should().BeTrue();

        var r = await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{id}/descartar", new { motivo = "Nunca llegó" }, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.Descartada);
        dps.Should().BeEmpty();
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { i.Radicado, Total = 2, i.DocumentoArchivoId, Estado = EstadoCartaDp.Descartada, MotivoFallo = "Ya no va" });
        (await FichaAsync(cliente, id)).GetProperty("insistencias")[0].GetProperty("total").GetInt32().Should().Be(2);
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaFallida)).Should().Contain(e => e.Contains($"Se descartó la insistencia {i.Radicado}"), "la historia del comparendo se queda");
        (await CrearAsync(cliente, ids)).Id.Should().NotBe(id, "sus comparendos pueden ir en otra carta");
    }

    [Fact]
    public async Task SiYaSeInsistioOtraVez_LaRadicacionAnteriorNoSeAnula()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, _) = await EnviadaAsync("OTRAVEZ", 1);
        await CanalAsync(CanalRadicacionDp.Portal);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        var primera = await InsistenciaAsync(id);
        (await RadicarAsync(cliente, id, primera.Id, "2026-11-04")).EnsureSuccessStatusCode();
        Api.Reloj.Hoy(new DateOnly(2026, 11, 27));
        await InsistidaAsync(cliente, id);

        (await FichaAsync(cliente, id)).GetProperty("insistencias").EnumerateArray().Should().OnlyContain(i => !i.GetProperty("puedeAnularRadicacion").GetBoolean());
        (await CodigoAsync(await AnularAsync(cliente, id, primera.Id))).Should().Be("INSISTENCIA_CON_OTRA");

        // Si la segunda se descarta, la primera vuelve a ser la última. La segunda también se descarta estando por radicar.
        (await DescartarAsync(cliente, id, (await InsistenciaAsync(id)).Id)).EnsureSuccessStatusCode();
        (await AnularAsync(cliente, id, primera.Id)).EnsureSuccessStatusCode();
    }

    // ── Rebote ──

    [Fact]
    public async Task SiRebota_CadaComparendoVuelveAlPlazoQueTenia_YLaCartaNoCambia()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("REBOTE", 3);
        await ResponderAsync(empresa, id, [(ids[0], SinFondo)]);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id, ids[0], ids[1]);
        Api.Reloj.Hoy(new DateOnly(2026, 11, 27));
        await InsistidaAsync(cliente, id);
        var carta = (await LeerAsync(id)).Carta;
        var segunda = await InsistenciaAsync(id);
        (segunda.Numero, segunda.Total).Should().Be(((short)2, 3));

        (await RebotarAsync(empresa, id, segunda.Id)).Should().BeTrue();

        var i = await InsistenciaAsync(id);
        i.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.EnvioFallido, FechaRadicacion = (DateOnly?)null, FechaLimiteRespuestaOt = (DateOnly?)null, EnviadaEn = (DateTimeOffset?)null });
        i.MotivoFallo.Should().Contain(Buzon).And.Contain("el buzón no existe");
        var (despues, dps, comparendos) = await LeerAsync(id);
        despues.Should().BeEquivalentTo(carta);
        ids.Select(x => dps.Single(d => d.ComparendoId == x)).Select(d => (d.FechaRadicacion, d.FechaLimiteRespuestaOt)).Should().Equal((Vencida, NuevoLimite), (Vencida, NuevoLimite), (Hoy, Vence));
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado);
        ids.Select(x => comparendos.Single(c => c.Id == x).EstadoGestion).Should().Equal(EstadoGestion.RespuestaOt, EstadoGestion.DpEnviado, EstadoGestion.DpEnviado);
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaFallida)).Should().HaveCount(3).And.OnlyContain(e => e.Contains("no le llegó al organismo"));
        (await RebotarAsync(empresa, id, segunda.Id)).Should().BeFalse("otro aviso del mismo rebote no la vuelve a contar");

        (await ReintentarAsync(cliente, id, i.Id)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await InsistenciaAsync(id)).Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, segunda.Radicado, segunda.FechaLimiteRespuestaOt });
    }

    [Fact]
    public async Task UnaCopiaReintentada_NoRescataUnaInsistenciaQueReboto()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("RESCATACOPIA", 1);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, "Otro"));
        Api.Reloj.Hoy(Vencida);
        Api.Fallan[Copia] = "ERROR";
        await InsistidaAsync(cliente, id);
        Api.Fallan.Clear();
        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.Enviada);
        (await RebotarAsync(empresa, id, i.Id)).Should().BeTrue();
        var copia = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == i.Id && m.Estado != EstadoComunicacion.Enviado).Select(m => m.Id).SingleAsync(Ct));

        (await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{copia}/reintentar", null, Ct)).EnsureSuccessStatusCode();

        Api.Enviados.Should().Contain(c => c.Asunto == $"Insistencia {i.Radicado}" && c.DestinatarioEmail == Copia);
        (await InsistenciaAsync(id)).Estado.Should().Be(EstadoCartaDp.EnvioFallido, "al organismo no le llegó");
        (await LeerAsync(id)).Dps.Should().OnlyContain(d => d.FechaLimiteRespuestaOt == Vence);
        (await EventosAsync(ids, TipoEventoTimeline.DpInsistenciaEnviada)).Should().ContainSingle();
    }

    [Theory]
    [InlineData("viejo")]
    [InlineData("contestada después")]
    [InlineData("contestada por todos")]
    [InlineData("por portal")]
    [InlineData("hay otra después")]
    [InlineData("de otra carta")]
    [InlineData("de otra empresa")]
    [InlineData("de la carta")] // llega con el plazo vencido: no es el suyo, y la insistencia dice que se radicó
    public async Task ElRebote_NoLaTumba(string caso)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync($"NOTUMBA{caso}", 2);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        var (carta, quien, cual) = (id, empresa, (Guid?)i.Id);
        if (caso == "contestada después")
        {
            Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(1);
            await ResponderAsync(empresa, id, [(ids[0], SinFondo)], fecha: Vencida);
        }

        if (caso == "contestada por todos")
            await ResponderAsync(empresa, id, [(ids[0], Favorable), (ids[1], Favorable)], fecha: Hoy);
        if (caso == "por portal")
            await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(x => x.Id == i.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Canal, CanalRadicacionDp.Portal), Ct));
        if (caso == "hay otra después")
        {
            Api.Reloj.Hoy(new DateOnly(2026, 11, 27));
            await InsistidaAsync(cliente, id);
        }

        if (caso == "de otra carta")
            carta = (await EnviadaAsync("OTRACARTA", 1)).Id;
        if (caso == "de otra empresa")
            quien = Guid.NewGuid();
        if (caso == "de la carta")
            cual = null;
        var antes = (await LeerAsync(id), await Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleAsync(x => x.Id == i.Id, Ct)));

        (await RebotarAsync(quien, carta, cual, caso == "viejo" ? Api.Reloj.Ahora.AddDays(-1) : null)).Should().BeFalse();

        var despues = await LeerAsync(id);
        despues.Carta.Should().BeEquivalentTo(antes.Item1.Carta);
        despues.Dps.Should().BeEquivalentTo(antes.Item1.Dps);
        (await Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleAsync(x => x.Id == i.Id, Ct))).Should().BeEquivalentTo(antes.Item2);
    }

    [Fact]
    public async Task UnaRespuestaALaCartaRegistradaDespues_NoPruebaQueRecibioLaInsistencia()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("TARDIA", 2);
        Api.Reloj.Hoy(Vencida);
        await InsistidaAsync(cliente, id);
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddHours(1);
        await ResponderAsync(empresa, id, [(ids[0], Favorable)], fecha: new DateOnly(2026, 10, 30));

        (await RebotarAsync(empresa, id, (await InsistenciaAsync(id)).Id)).Should().BeTrue();

        (await LeerAsync(id)).Dps.Single(d => d.ComparendoId == ids[0]).Should().BeEquivalentTo(new { Estado = EstadoDp.Respondido, RespuestaSentido = SentidoRespuestaOt.Favorable, FechaLimiteRespuestaOt = Vence });
    }

    // ── Permisos y otra empresa ──

    [Fact]
    public async Task PorVariosComparendos_HaceFaltaElPermisoMasivo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await EnviadaAsync("MASIVO", 2);
        Api.Reloj.Hoy(Vencida);
        var sinMasivo = Api.Cliente(new UsuarioDePrueba(empresa, SinMasivo));

        // Cuenta cuántos van, no cuántos se escribieron en el pedido.
        var r = await InsistirAsync(sinMasivo, id);
        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodigoAsync(r)).Should().Be("SIN_PERMISO_MASIVO");
        (await InsistirAsync(sinMasivo, id, [ids[0]])).StatusCode.Should().Be(HttpStatusCode.OK);
        await ProcesarAsync();

        Api.Reloj.Hoy(new DateOnly(2026, 11, 27));
        Api.Fallan[Buzon] = "ERROR";
        await InsistidaAsync(cliente, id);
        var i = await InsistenciaAsync(id);
        (i.Estado, i.Total).Should().Be((EstadoCartaDp.EnvioFallido, 2));
        (await CodigoAsync(await ReintentarAsync(sinMasivo, id, i.Id))).Should().Be("SIN_PERMISO_MASIVO");
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task ReenviarlaDesdeElCentroDeMensajes_PideLosMismosPermisosQueEnviarla(bool insistencia, int comparendos)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var id = insistencia ? (await FallidaInsistenciaAsync($"REENVIOI{comparendos}", comparendos)).Id : (await FallidaAsync($"REENVIOC{comparendos}", comparendos)).Id;
        var empresa = (await LeerAsync(id)).Carta.TenantId;
        var tipo = insistencia ? TipoComunicacion.InsistenciaDpOt : TipoComunicacion.DpOt;
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.TenantId == empresa && m.Tipo == tipo && m.Estado == EstadoComunicacion.Fallido).Select(m => m.Id).SingleAsync(Ct));

        async Task<(string? Codigo, bool Boton)> ReenviarAsync(params string[] permisos)
        {
            var cliente = Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MensajesVer, Permisos.AvisosEnviar, .. permisos]));
            var boton = (await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/mensajes/{correo}", Ct)).GetProperty("puedeReintentar").GetBoolean();
            var r = await cliente.PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct);
            r.StatusCode.Should().Be(boton ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
            return (boton ? null : await CodigoAsync(r), boton);
        }

        (await ReenviarAsync()).Should().Be(("SIN_PERMISO_DP", false));
        (await ReenviarAsync(Permisos.DpEnviarMasivo)).Should().Be(("SIN_PERMISO_DP", false));
        if (comparendos > 1)
            (await ReenviarAsync(Permisos.DpEnviar)).Should().Be(("SIN_PERMISO_MASIVO", false));
        (await ReenviarAsync(comparendos > 1 ? [Permisos.DpEnviar, Permisos.DpEnviarMasivo] : [Permisos.DpEnviar])).Should().Be((null, true));
    }

    [Fact]
    public async Task OtraEmpresa_NoVeNiTocaUnaInsistenciaAjena()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, ids, empresa, i) = await FallidaInsistenciaAsync("AJENA", 1);
        var (propia, cliente, _, _) = await EnviadaAsync("PROPIA", 1);
        Api.Reloj.Hoy(Vencida);
        var lector = Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer]));

        // Con la carta ajena, y con la insistencia ajena por medio de la carta propia.
        foreach (var carta in new[] { id, propia })
        {
            foreach (var pedir in Rutas(carta, i.Id))
                (await pedir(cliente)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        (await PrepararAsync(cliente, id)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await InsistirAsync(cliente, id)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{id}/insistencias/vista-previa.pdf", new { }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await InsistirAsync(cliente, propia, ids)).StatusCode.Should().Be(HttpStatusCode.NotFound, "ese comparendo no va en su carta");
        foreach (var sinPermiso in new[] { lector, Super })
        {
            foreach (var pedir in Rutas(id, i.Id).Skip(1).Append(c => PrepararAsync(c, id)).Append(c => InsistirAsync(c, id)))
                (await pedir(sinPermiso)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await InsistenciaAsync(id)).Should().BeEquivalentTo(i);

        Func<HttpClient, Task<HttpResponseMessage>>[] Rutas(Guid carta, Guid insistencia) =>
        [
            c => c.GetAsync($"{Raiz}/cartas-dp/{carta}/insistencias/{insistencia}/documento.pdf", Ct),
            c => ReintentarAsync(c, carta, insistencia),
            c => DescartarAsync(c, carta, insistencia),
            c => RadicarAsync(c, carta, insistencia, "2026-11-04"),
            c => AnularAsync(c, carta, insistencia),
        ];
    }

    // ── Ayudas ──

    private async Task<(Guid Id, HttpClient Cliente, Guid[] Comparendos, Guid Empresa)> EnviadaAsync(string prefijo, int cuantos)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, FechaLimiteRespuestaOt = Vence });
        return (id, cliente, ids, empresa);
    }

    private async Task<(Guid Id, HttpClient Cliente, Guid[] Comparendos, Guid Empresa, CartaDpInsistencia Insistencia)> FallidaInsistenciaAsync(string prefijo, int cuantos)
    {
        var (id, cliente, ids, empresa) = await EnviadaAsync(prefijo, cuantos);
        Api.Reloj.Hoy(Vencida);
        Api.Fallan[Buzon] = "ERROR";
        await InsistidaAsync(cliente, id);
        Api.Fallan.Clear();
        var i = await InsistenciaAsync(id);
        i.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        return (id, cliente, ids, empresa, i);
    }

    private static Task<HttpResponseMessage> PrepararAsync(HttpClient cliente, Guid carta, Guid[]? ids = null) => cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/insistencias/preparar", new { comparendoIds = ids }, Ct);

    private static Task<HttpResponseMessage> InsistirAsync(HttpClient cliente, Guid carta, Guid[]? ids = null, Guid? clave = null) =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/insistencias", new { claveSolicitud = clave ?? Guid.NewGuid(), comparendoIds = ids }, Ct);

    /// <summary>La envía y deja que el trabajo de fondo la despache.</summary>
    private async Task InsistidaAsync(HttpClient cliente, Guid carta, params Guid[] ids)
    {
        var r = await InsistirAsync(cliente, carta, ids);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        await ProcesarAsync();
    }

    private static Task<HttpResponseMessage> ReintentarAsync(HttpClient cliente, Guid carta, Guid insistencia) => cliente.PostAsync($"{Raiz}/cartas-dp/{carta}/insistencias/{insistencia}/reintentar", null, Ct);

    private static Task<HttpResponseMessage> DescartarAsync(HttpClient cliente, Guid carta, Guid insistencia, string motivo = "Ya no va") =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/insistencias/{insistencia}/descartar", new { motivo }, Ct);

    private static Task<HttpResponseMessage> AnularAsync(HttpClient cliente, Guid carta, Guid insistencia, string motivo = "Era de otra carta") =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/insistencias/{insistencia}/radicacion/anular", new { motivo }, Ct);

    private static async Task<HttpResponseMessage> RadicarAsync(HttpClient cliente, Guid carta, Guid insistencia, string fecha, bool soporte = true)
    {
        using var form = Radicacion(fecha, soporte);
        return await cliente.PostAsync($"{Raiz}/cartas-dp/{carta}/insistencias/{insistencia}/radicar", form, Ct);
    }

    private static MultipartFormDataContent Radicacion(string fecha, bool soporte = true)
    {
        var form = new MultipartFormDataContent { { new StringContent(fecha), "fecha" }, { new StringContent("OT-INS"), "radicadoOrganismo" }, { new StringContent("Presencial"), "medio" } };
        if (soporte)
            form.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 constancia")) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } }, "soporte", "constancia.pdf");
        return form;
    }

    private static Task<JsonElement> FichaAsync(HttpClient cliente, Guid carta) => cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/cartas-dp/{carta}", Ct);

    private Task<int> PagarAsync(Guid comparendo) => Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == comparendo).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));

    /// <summary>Hasta que la base diga que hay alguien esperando un candado.</summary>
    private async Task EsperandoCandadoAsync(int cuantos = 1)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await Api.EnDbAsync(db => db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").SingleAsync(Ct)) >= cuantos)
                return;
            await Task.Delay(50, Ct);
        }

        Assert.Fail("Nadie quedó esperando el candado.");
    }

    private static async Task<JsonElement> FilaAsync(HttpClient cliente, Guid carta) => (await FichaAsync(cliente, carta)).GetProperty("carta");

    /// <summary>La última insistencia de la carta.</summary>
    /// <summary>El comparendo deja de aparecer en la fuente; confirmado, queda favorable en firme.</summary>
    private async Task DesapareceAsync(Guid comparendo, bool confirmado)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var linea = scope.ServiceProvider.GetRequiredService<Timeline>();
        var c = await db.Comparendos.SingleAsync(x => x.Id == comparendo, Ct);
        var dp = await db.DerechosPeticion.SingleAsync(d => d.ComparendoId == comparendo, Ct);
        RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, Vencida, Api.Reloj.Ahora, linea);
        if (confirmado)
            RespuestaAutomaticaDp.Confirmar(c, dp, "Ya no aparece", Actor.Sistema, Api.Reloj.Ahora, linea);
        await db.SaveChangesAsync(Ct);
    }

    private async Task<bool> RebotarAsync(Guid empresa, Guid carta, Guid? insistencia, DateTimeOffset? recibido = null)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRespuestasCarta>().MarcarReboteAsync(empresa, carta, insistencia, Buzon, "el buzón no existe", recibido ?? Api.Reloj.Ahora.AddHours(2), Ct);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
        return r;
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, pieza S1.2: enviar una carta por correo, en segundo plano, una sola vez y con todos sus comparendos a la par.</summary>
public sealed class CartasDpEnvioTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    // ── Lo que sale ──

    [Fact]
    public async Task PorCorreo_LaCartaSale_YTodosSusComparendosQuedanEnviados()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("SALE", 2);

        var r = await EnviarAsync(cliente, ids);

        r.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var creada = (await JsonAsync(r)).GetProperty("cartas").EnumerateArray().Should().ContainSingle().Subject;
        creada.GetProperty("estado").GetString().Should().Be("EnPreparacion");
        creada.GetProperty("total").GetInt32().Should().Be(2);
        var radicado = creada.GetProperty("radicado").GetString()!;
        radicado.Should().StartWith("DP-261009");
        var id = creada.GetProperty("id").GetGuid();
        (await cliente.GetAsync($"{Raiz}/cartas-dp/{id}/documento.pdf", Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict, "el PDF se arma después");
        var (_, antes, comparendosAntes) = await LeerAsync(id);
        antes.Should().OnlyContain(d => d.Estado == EstadoDp.Enviando);
        comparendosAntes.Should().OnlyContain(c => c.TieneDp && c.Gestionado);

        await ProcesarAsync();

        var (carta, dps, comparendos) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        carta.EnviadaEn.Should().NotBeNull();
        carta.FechaRadicacion.Should().Be(Hoy);
        carta.FechaLimiteRespuestaOt.Should().Be(new DateOnly(2026, 11, 3), "15 días hábiles");
        dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == EstadoDp.Enviado && d.Radicado == radicado && d.TipologiaId == null
            && d.FechaRadicacion == carta.FechaRadicacion && d.FechaLimiteRespuestaOt == carta.FechaLimiteRespuestaOt && d.DocumentoArchivoId == carta.DocumentoArchivoId);
        dps.Select(d => d.Orden).Should().Equal(1, 2);
        dps.Should().OnlyContain(d => d.CorreosDestino.SequenceEqual(carta.CorreosDestino) && d.EstadoLegalAlRadicar != "" && d.ValorAlRadicar == 604100m);
        comparendos.Should().OnlyContain(c => c.TieneDp && c.EstadoGestion == EstadoGestion.DpEnviado);
        (await EventosAsync(ids, TipoEventoTimeline.DpEnviado)).Should().HaveCount(2).And.OnlyContain(e => e.Contains("una carta con 2 comparendos"));

        var correo = Api.Enviados.Should().ContainSingle(c => c.Asunto == $"Petición {radicado}").Subject;
        correo.DestinatarioEmail.Should().Be(Buzon);
        correo.Adjuntos.Should().ContainSingle().Which.Nombre.Should().Be($"{radicado}.pdf");
        Encoding.UTF8.GetString(correo.Adjuntos[0].Contenido).Should().StartWith("%PDF");
        (await (await cliente.GetAsync($"{Raiz}/cartas-dp/{id}/documento.pdf", Ct)).Content.ReadAsStringAsync(Ct)).Should().StartWith("%PDF");

        // Un correo de varios comparendos no es de ninguno en particular, pero se encuentra por cualquiera.
        foreach (var numero in new[] { "SALE1", "SALE2" })
            (await JsonAsync(await cliente.GetAsync($"{Raiz}/mensajes?comparendo={numero}", Ct))).GetProperty("total").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task LaCarta_DiceLoQueSeVioAlEnviarla_AunqueTodoCambieAntesDeArmarla()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("CONGELA", 1);
        var texto = await Api.EnDbAsync(db => db.TextosDpVersion.Where(v => v.TenantId == null && v.Estado == EstadoTextoDp.Aprobada).Select(v => v.Id).SingleAsync(Ct));
        var (_, radicado) = await CrearAsync(cliente, ids);
        await Api.EnDbAsync(async db =>
        {
            await db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.ValorTotal, 1m).SetProperty(c => c.EstadoCarteraCodigo, "2").SetProperty(c => c.FechaNotificacion, (DateOnly?)null), Ct);
            await db.RepresentantesLegales.Where(r => r.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(r => r.Nombres, "Otra Persona").SetProperty(r => r.CiudadNotificacion, "Cali"), Ct);
        });

        await ProcesarAsync();

        var s = Api.Armadas.Single(x => x.Radicado == radicado);
        s.Peticionario.RepresentanteNombre.Should().Be("Persona de Prueba");
        s.Peticionario.Documento.Should().StartWith("900123456-");
        s.Renglones.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Valor = (decimal?)604100m, AcuerdoPago = false, ConsteNotificacion = true, Orden = 1 });
        s.Renglones[0].Letras.Should().NotBeEmpty();
        s.TextoVersionId.Should().Be(texto, "sale con el texto que estaba aprobado al enviarla");
        s.Marca.Should().NotBeNull("y con el membrete de ese momento, aunque después se publique otro");
        s.VistaPrevia.Should().BeFalse();
    }

    [Fact]
    public async Task PorPortal_QuedaPorRadicar_SinCorreoYSinContarComoEnviada()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("PORTAL", 1);
        await CanalAsync(CanalRadicacionDp.Portal);
        var (id, radicado) = await CrearAsync(cliente, ids);
        (await LeerAsync(id)).Comparendos.Should().OnlyContain(c => !c.TieneDp, "nadie la ha radicado");

        await ProcesarAsync();

        var (carta, dps, comparendos) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.PorRadicar);
        carta.DocumentoArchivoId.Should().NotBeNull();
        carta.FechaLimiteRespuestaOt.Should().BeNull("el plazo corre desde que el organismo la recibe");
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.PorRadicar);
        comparendos.Should().OnlyContain(c => !c.TieneDp);
        Api.Enviados.Should().NotContain(c => c.Asunto.Contains(radicado));
        (await EventosAsync(ids, TipoEventoTimeline.DpPorRadicar)).Should().ContainSingle();
    }

    [Fact]
    public async Task ConElPdfDeVerdad_SaleConElMembreteDelMomentoDelEnvio()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("MEMBRETE", 2);
        Task<Guid> PublicarAsync(int version) => Api.EnDbAsync(async db =>
        {
            await db.MembretesEmpresa.Where(m => m.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoMembrete.Retirado), Ct);
            var m = new MembreteEmpresa { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = version, Estado = EstadoMembrete.Publicado, TextoPieDocumento = $"Versión {version}", ClavePublica = Guid.NewGuid(), CreadoEn = Api.Reloj.Ahora };
            db.MembretesEmpresa.Add(m);
            await db.SaveChangesAsync(Ct);
            return m.Id;
        });
        var primero = await PublicarAsync(1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        Api.DeVerdad[radicado] = true;
        await PublicarAsync(2);

        await ProcesarAsync();

        var carta = (await LeerAsync(id)).Carta;
        carta.Estado.Should().Be(EstadoCartaDp.Enviada, carta.MotivoFallo);
        carta.MembreteId.Should().Be(primero);
        var pdf = Api.Enviados.Single(c => c.Asunto.Contains(radicado)).Adjuntos.Single().Contenido;
        Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
        (await (await cliente.GetAsync($"{Raiz}/cartas-dp/{id}/documento.pdf", Ct)).Content.ReadAsByteArrayAsync(Ct)).Should().Equal(pdf, "lo que recibe el organismo es lo que se guarda");
    }

    [Fact]
    public async Task SiAlTextoAprobadoLeFaltaUnaParte_QuedaEnError_YNoOfreceReintentar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("INCOMPLETO", 1);
        await Api.EnDbAsync(async db =>
        {
            var contenido = TextosDpSemilla.Contenido();
            db.TextosDpVersion.Add(new TextoDpVersion
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = 1, Estado = EstadoTextoDp.Aprobada, Contenido = (contenido with { Bloques = new Dictionary<string, string>() }).AJson(), CreadoEn = Api.Reloj.Ahora,
            });
            await db.SaveChangesAsync(Ct);
        });
        var (id, radicado) = await CrearAsync(cliente, ids);
        Api.DeVerdad[radicado] = true;

        await ProcesarAsync();

        var carta = (await LeerAsync(id)).Carta;
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        carta.MotivoFallo.Should().Contain("le falta una parte").And.EndWith("Descarta esta carta y ármala de nuevo");
        (await EventosAsync(ids, TipoEventoTimeline.DpEnvioFallido)).Should().ContainSingle().Which.Should().NotContain("reintentar");
    }

    // ── Una sola vez ──

    [Fact]
    public async Task RepetirLaMismaSolicitud_DevuelveLaMismaCarta_TambienALaVez()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("REPITE", 2);
        var clave = Guid.NewGuid();

        var aLaVez = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => EnviarAsync(cliente, ids, clave)));
        var despues = await EnviarAsync(cliente, ids, clave);

        var cartas = new List<Guid>();
        foreach (var r in aLaVez.Append(despues))
        {
            r.StatusCode.Should().Be(HttpStatusCode.Accepted);
            cartas.Add((await JsonAsync(r)).GetProperty("cartas").EnumerateArray().Should().ContainSingle().Subject.GetProperty("id").GetGuid());
        }

        cartas.Distinct().Should().ContainSingle();
        (await Api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(1);
    }

    [Fact]
    public async Task DosSolicitudesDistintasALaVez_SoloUnaSeQuedaConElComparendo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("CRUCE", 1);

        var r = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => EnviarAsync(cliente, ids)));

        r.Select(x => x.StatusCode).Order().Should().Equal(HttpStatusCode.Accepted, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict);
        foreach (var x in r.Where(x => x.StatusCode == HttpStatusCode.Conflict))
            (await CodigoAsync(x)).Should().Be("YA_TIENE_DP");
        (await Api.EnDbAsync(db => db.DerechosPeticion.CountAsync(d => d.TenantId == empresa, Ct))).Should().Be(1);
    }

    [Fact]
    public async Task UnTrabajoQueSeDemoroYLlegaTarde_NoMandaElCorreoOtraVez()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("TARDE", 1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        // Mientras este arma el PDF pasan los diez minutos y otro la toma, la arma y la envía.
        Api.AlArmar[radicado] = async () =>
        {
            Api.AlArmar.TryRemove(radicado, out Func<Task>? _);
            Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(11);
            await ProcesarAsync();
        };

        await ProcesarAsync();

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        Api.Enviados.Count(c => c.Asunto == $"Petición {radicado}").Should().Be(1);
    }

    [Fact]
    public async Task UnaCartaTomada_NoLaTomaOtroHastaLosDiezMinutos_YAlCuartoIntentoSeDaPorFallida()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("CAIDA", 1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        Task<int> Tomada(short intentos) => Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.TomadaEn, Api.Reloj.Ahora).SetProperty(c => c.Intentos, intentos), Ct));

        await Tomada(1);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnPreparacion, "otro la está armando");

        await Tomada(3);
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(10);
        await ProcesarAsync();
        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        carta.MotivoFallo.Should().Contain("varios intentos");
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.EnvioFallido);
        Api.Armadas.Should().NotContain(s => s.Radicado == radicado, "si armarla tumba el proceso, no se intenta otra vez");
    }

    // ── Qué cuenta como enviada ──

    [Fact]
    public async Task SiSoloLlegaLaCopia_ElOrganismoNoLaTiene_YSeReintentaConElMismoRadicado()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("COPIA", 2);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, "CobroCoactivo"));
        Api.Fallan[Buzon] = "ERROR";
        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();

        var (fallida, dps, comparendos) = await LeerAsync(id);
        Api.Enviados.Should().Contain(c => c.DestinatarioEmail == Copia && c.Asunto.Contains(radicado));
        fallida.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        fallida.FechaRadicacion.Should().BeNull();
        fallida.MotivoFallo.Should().NotBeNullOrEmpty().And.NotContain("StatusCode", "lo técnico queda en el Centro de Mensajes");
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.EnvioFallido);
        comparendos.Should().OnlyContain(c => c.TieneDp && c.EstadoGestion == EstadoGestion.SinGestion);

        Api.Fallan.TryRemove(Buzon, out string? _);
        var r = await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        var ficha = await JsonAsync(r);
        ficha.GetProperty("carta").GetProperty("estado").GetString().Should().Be("EnPreparacion");
        ficha.GetProperty("motivoFallo").ValueKind.Should().Be(JsonValueKind.Null);
        await ProcesarAsync();

        var (enviada, _, _) = await LeerAsync(id);
        enviada.Estado.Should().Be(EstadoCartaDp.Enviada);
        enviada.Radicado.Should().Be(radicado);
        enviada.DocumentoArchivoId.Should().Be(fallida.DocumentoArchivoId, "es el mismo documento");
        Api.Armadas.Count(s => s.Radicado == radicado).Should().Be(1);
    }

    [Fact]
    public async Task DosCorreosQueTerminanALaVez_NoDejanLaCartaEnviando()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("ALAVEZ", 1);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), ("otro@movilidad.test", "Peticiones"));
        var (id, _) = await CrearAsync(cliente, ids);
        List<Guid> correos;
        await using (var scope = Api.App.Services.CreateAsyncScope())
            correos = [.. await scope.ServiceProvider.GetRequiredService<EnvioCartas>().ArmarAsync(id, Ct)];
        correos.Should().HaveCount(2);

        // El primero ya decidió pero no ha confirmado; el segundo termina en ese momento.
        var decidido = new TaskCompletionSource();
        var confirmar = new TaskCompletionSource();
        var primero = TerminarAsync(correos[0], async () =>
        {
            decidido.TrySetResult();
            await confirmar.Task;
        });
        await Task.WhenAny(decidido.Task, primero);
        var segundo = TerminarAsync(correos[1], () => Task.CompletedTask);
        await Task.WhenAny(segundo, Task.Delay(1000, Ct));
        confirmar.SetResult();
        await Task.WhenAll(primero, segundo);

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task UnCorreoReintentadoDesdeElCentroDeMensajes_DejaEnviadaLaCartaFallida()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("SUELTO", 1);
        Api.Fallan[Buzon] = "ERROR";
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        Api.Fallan.TryRemove(Buzon, out string? _);
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).Select(m => m.Id).SingleAsync(Ct));

        (await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct)).EnsureSuccessStatusCode();

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada, "si no, alguien la volvería a mandar");
    }

    /// <summary>REX: esperaba al otro correo y, cuando ese fallaba, ya nadie miraba que este sí llegó: la carta decía «no salió» y reintentarla la mandaba dos veces.</summary>
    [Fact]
    public async Task SiSeReenvianLosDosCorreosSueltos_LaCartaQuedaEnviadaApenasLlegaUno()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const string otro = "otro@movilidad.test";
        var (empresa, cliente, ids) = await ListaAsync("DOSSUELTOS", 1);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (otro, "Peticiones"));
        (Api.Fallan[Buzon], Api.Fallan[otro]) = ("ERROR", "ERROR");
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        var correos = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).ToListAsync(Ct));
        Guid De(string buzon) => correos.Single(m => ServicioCorreo.Para(m.Destinatarios).Contains(buzon)).Id;
        async Task ReenviarAsync(string buzon) => (await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{De(buzon)}/reintentar", null, Ct)).EnsureSuccessStatusCode();

        Api.Fallan[otro] = "TIEMPO_AGOTADO"; // pasajero: queda en cola
        await ReenviarAsync(otro);
        Api.Fallan.TryRemove(Buzon, out string? _);
        await ReenviarAsync(Buzon);

        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.Enviada, "a un buzón del organismo ya le llegó");
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaLimiteRespuestaOt != null);
        (await Api.EnDbAsync(db => db.Timeline.Where(t => t.ComparendoId == ids[0] && t.Tipo == TipoEventoTimeline.DpEnviado).Select(t => t.Descripcion).SingleAsync(Ct)))
            .Should().NotContain("no lo recibieron", "el otro sigue en cola");

        Api.Fallan[otro] = "ERROR";
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(2);
        (await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharAsync(De(otro), Ct)).Should().Be(EstadoComunicacion.Fallido);

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict, "el organismo la recibiría dos veces");
        Api.Enviados.Count(c => c.Asunto.Contains(carta.Radicado) && c.DestinatarioEmail == Buzon).Should().Be(1);
    }

    [Theory]
    [InlineData("enviada otra vez")]
    [InlineData("en preparación")]
    [InlineData("ahora por portal")]
    public async Task UnCorreoDeUnIntentoAnterior_YaNoSaleDesdeElCentroDeMensajes(string como)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _) = await FallidaAsync($"ANTIGUO{como[..1]}", 1);
        var (antes, _, _) = await LeerAsync(id);
        var viejo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).Select(m => m.Id).SingleAsync(Ct));
        await CanalAsync(como == "ahora por portal" ? CanalRadicacionDp.Portal : CanalRadicacionDp.Correo, ("nuevo@movilidad.test", "Peticiones"));
        (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        if (como != "en preparación")
            await ProcesarAsync();
        var enviados = Api.Enviados.Count(c => c.Asunto.Contains(antes.Radicado));

        var r = await Mensajes(antes.TenantId).PostAsync($"{Raiz}/mensajes/{viejo}/reintentar", null, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, "el organismo la recibiría dos veces");
        (await CodigoAsync(r)).Should().Be("CORREO_REEMPLAZADO");
        (await Api.EnDbAsync(db => db.Comunicaciones.SingleAsync(m => m.Id == viejo, Ct))).Estado.Should().Be(EstadoComunicacion.Fallido);
        Api.Enviados.Count(c => c.Asunto.Contains(antes.Radicado)).Should().Be(enviados);
    }

    /// <summary>REX (cierre): desde la ficha no salía una carta que ya no es cierta, y desde el Centro de Mensajes sí.</summary>
    [Fact]
    public async Task DesdeElCentroDeMensajes_TampocoSaleUnaCartaQueYaNoEsCierta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, ids) = await FallidaAsync("NOCIERTA", 2);
        var (carta, _, _) = await LeerAsync(id);
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).Select(m => m.Id).SingleAsync(Ct));
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));
        var enviados = Api.Enviados.Count(c => c.Asunto.Contains(carta.Radicado));

        var r = await Mensajes(carta.TenantId).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("COMPARENDOS_YA_NO_APLICAN");
        (await Api.EnDbAsync(db => db.Comunicaciones.SingleAsync(m => m.Id == correo, Ct))).Estado.Should().Be(EstadoComunicacion.Fallido);
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        Api.Enviados.Count(c => c.Asunto.Contains(carta.Radicado)).Should().Be(enviados);
    }

    [Fact]
    public async Task SiFaltaUnBuzonDelMismoIntento_SiSePuedeReintentarSuelto()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("SEGUNDO", 1);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), ("otro@movilidad.test", "Peticiones"));
        Api.Fallan["otro@movilidad.test"] = "ERROR";
        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        Api.Fallan.Clear();
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id && m.Estado == EstadoComunicacion.Fallido).Select(m => m.Id).SingleAsync(Ct));

        (await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct)).EnsureSuccessStatusCode();

        Api.Enviados.Count(c => c.Asunto.Contains(radicado) && c.DestinatarioEmail == "otro@movilidad.test").Should().Be(1);
    }

    [Theory]
    [InlineData(EstadoCartaDp.Descartada, CanalRadicacionDp.Correo, "INSISTENCIA_DESCARTADA")]
    [InlineData(EstadoCartaDp.Enviada, CanalRadicacionDp.Correo, null)] // salió por otro buzón y este falló
    [InlineData(EstadoCartaDp.EnPreparacion, CanalRadicacionDp.Correo, "CORREO_REEMPLAZADO")]
    [InlineData(EstadoCartaDp.PorRadicar, CanalRadicacionDp.Portal, "CORREO_REEMPLAZADO")]
    [InlineData(EstadoCartaDp.EnvioFallido, CanalRadicacionDp.Correo, null)]
    public async Task UnCorreoDeUnaInsistencia_SoloVuelveALaColaSiEsDeSuUltimoIntento(EstadoCartaDp estado, CanalRadicacionDp canal, string? codigo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, _) = await FallidaAsync($"INS{estado}", 1);
        var (carta, _, _) = await LeerAsync(id);
        var correo = await Api.EnDbAsync(async db =>
        {
            var i = new CartaDpInsistencia { Id = Guid.CreateVersion7(), TenantId = carta.TenantId, CartaId = id, Numero = 1, Radicado = $"IDP-{Guid.NewGuid():N}"[..30], Canal = canal, Estado = estado, Total = 1, CreadoEn = Api.Reloj.Ahora };
            var m = await db.Comunicaciones.SingleAsync(x => x.CartaId == id, Ct);
            i.DatosDocumento = JsonSerializer.Serialize(new { correos = new[] { m.Id }, sinFondo = Array.Empty<Guid>() });
            db.CartaDpInsistencias.Add(i);
            await db.SaveChangesAsync(Ct);
            (m.CartaId, m.CartaInsistenciaId) = (null, i.Id);
            await db.SaveChangesAsync(Ct);
            return m.Id;
        });

        var r = await Mensajes(carta.TenantId).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct);

        if (codigo is null)
            r.EnsureSuccessStatusCode();
        else
            (await CodigoAsync(r)).Should().Be(codigo);
    }

    [Fact]
    public async Task SiElPdfYaNoEstaEnElAlmacen_ElCorreoNoSaleVacio_YSeAgotaComoCualquierFallo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("SINPDF", 1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        Guid correo;
        await using (var scope = Api.App.Services.CreateAsyncScope())
            correo = (await scope.ServiceProvider.GetRequiredService<EnvioCartas>().ArmarAsync(id, Ct)).Single();
        var documento = (await LeerAsync(id)).Carta.DocumentoArchivoId;
        await Api.EnDbAsync(db => db.Archivos.Where(a => a.Id == documento).ExecuteUpdateAsync(u => u.SetProperty(a => a.Referencia, Guid.NewGuid().ToString()), Ct));
        var despachador = Api.App.Services.GetRequiredService<DespachadorCorreos>();

        (await despachador.DespacharAsync(correo, Ct)).Should().Be(EstadoComunicacion.Pendiente, "puede ser pasajero");
        var m = await Api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().SingleAsync(x => x.Id == correo, Ct));
        m.Should().BeEquivalentTo(new { CantidadReintentos = 1, MotivoFallo = "No se pudieron leer los archivos del correo." });
        for (var i = 0; i < 3; i++)
        {
            await Api.EnDbAsync(db => db.Comunicaciones.Where(x => x.Id == correo).ExecuteUpdateAsync(u => u.SetProperty(x => x.ProximoIntentoEn, (DateTimeOffset?)null), Ct));
            await despachador.DespacharAsync(correo, Ct);
        }

        Api.Enviados.Should().NotContain(c => c.Asunto.Contains(radicado));
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido, "si no, se quedaría «Enviando» para siempre");
    }

    [Fact]
    public async Task SiPesaMasDeLoQueCabe_NoSale_YDicePorQue()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("PESADA", 1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        await Api.EnDbAsync(async db =>
        {
            var anexo = new Archivo { Id = Guid.CreateVersion7(), TenantId = empresa, Referencia = "db:x", NombreOriginal = "poder.pdf", ContentType = "application/pdf", TamanoBytes = EnvioCartas.TopeCorreoBytes, CreadoEn = Api.Reloj.Ahora };
            db.Archivos.Add(anexo);
            await db.SaveChangesAsync(Ct);
            var anexos = JsonSerializer.Serialize(new[] { new { nombre = "Poder", archivoId = anexo.Id } });
            await db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Anexos, anexos), Ct);
        });

        await ProcesarAsync();

        var carta = (await LeerAsync(id)).Carta;
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        carta.MotivoFallo.Should().Contain("pesan 21 MB").And.Contain("caben 20 MB").And.EndWith("Descarta esta carta y ármala de nuevo");
        Api.Enviados.Should().NotContain(c => c.Asunto.Contains(radicado));
    }

    [Fact]
    public async Task SiNoSePuedeArmarElPdf_QuedaFallida_YLaColaSigue()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("ROTA", 1);
        var (rota, radicado) = await CrearAsync(cliente, ids);
        Api.AlArmar[radicado] = () => throw new InvalidOperationException("detalle interno");
        var (_, otro, otros) = await ListaAsync("SANA", 1);
        var (sana, _) = await CrearAsync(otro, otros);

        await ProcesarAsync();

        var carta = (await LeerAsync(rota)).Carta;
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        carta.MotivoFallo.Should().Be("No se pudo preparar el documento");
        (await LeerAsync(sana)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task SiElAlmacenSeDemoraDemasiado_LaCartaQuedaFallida_YSePuedeReintentar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("DEMORA", 1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        // Así avisa HttpClient que se venció su plazo: parece una cancelación, pero nadie canceló.
        Api.AlArmar[radicado] = () => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 60 seconds elapsing.");

        await ProcesarAsync();

        var carta = (await LeerAsync(id)).Carta;
        carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.EnvioFallido, MotivoFallo = "No se pudo preparar el documento" });
        Api.AlArmar.TryRemove(radicado, out _);
        (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    // ── Reintentar ──

    [Fact]
    public async Task Reintentar_SiUnComparendoYaNoAplica_DiceCual_YNoTocaNada()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync("NOAPLICA", 3);
        await Api.EnDbAsync(async db =>
        {
            await db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct);
            await db.DerechosPeticion.Where(d => d.ComparendoId == ids[1]).ExecuteUpdateAsync(u => u.SetProperty(d => d.Argumentos, new List<string> { "A", "F" }), Ct);
        });

        var r = await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var error = await JsonAsync(r);
        error.GetProperty("code").GetString().Should().Be("COMPARENDOS_YA_NO_APLICAN");
        error.GetProperty("error").GetString().Should().Contain("NOAPLICA-1: El comparendo está marcado como pagado.").And.Contain("NOAPLICA-2: Ya no aplica el argumento A.").And.NotContain("NOAPLICA-3");
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
    }

    [Fact]
    public async Task Reintentar_UsaLaDireccionCorregida_YRehaceElPdfConElMismoTexto()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _) = await FallidaAsync("DIRECCION", 1);
        var antes = (await LeerAsync(id)).Carta;
        await CanalAsync(CanalRadicacionDp.Correo, ("nuevo@movilidad.test", "Peticiones"));

        (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        await ProcesarAsync();

        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        carta.CorreosDestino.Should().Equal("nuevo@movilidad.test");
        dps.Should().OnlyContain(d => d.CorreosDestino.Single() == "nuevo@movilidad.test" && d.DocumentoArchivoId == carta.DocumentoArchivoId);
        carta.DocumentoArchivoId.Should().NotBe(antes.DocumentoArchivoId!.Value);
        carta.TextoVersionId.Should().Be(antes.TextoVersionId);
        Api.Armadas.Last(s => s.Radicado == carta.Radicado).Destinatario.Correo.Should().Be("nuevo@movilidad.test");
        Api.Enviados.Should().ContainSingle(c => c.Asunto.Contains(carta.Radicado)).Which.DestinatarioEmail.Should().Be("nuevo@movilidad.test");
    }

    [Fact]
    public async Task Reintentar_DosVecesALaVez_LaMandaUnaSola()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _) = await FallidaAsync("DOBLE", 1);

        var r = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)));
        r.Select(x => x.StatusCode).Order().Should().Equal(HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict);

        await ProcesarAsync();
        var otra = await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct);
        otra.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(otra)).Should().Be("CARTA_NO_REINTENTABLE");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnDpAnteriorALasCartas_SeReintentaPorCualquieraDeLasDosRutas_YLasDosFilasQuedanIgual(bool desdeLaCarta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync(desdeLaCarta ? "VIEJAC" : "VIEJAD", 1, viejos: true);
        var id = await AnteriorFallidaAsync(empresa, cliente, ids[0]);

        (await cliente.PostAsync(desdeLaCarta ? $"{Raiz}/cartas-dp/{id}/reintentar" : $"{Raiz}/comparendos/{ids[0]}/dp/reintentar", null, Ct)).EnsureSuccessStatusCode();
        if (desdeLaCarta)
            (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviando, "si siguiera fallida, se podría mandar otra vez");
        await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharPendientesAsync(Ct);

        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        carta.MotivoFallo.Should().BeNull();
        carta.FechaLimiteRespuestaOt.Should().Be(new DateOnly(2026, 11, 3));
        dps.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Estado = EstadoDp.Enviado, carta.FechaRadicacion, carta.FechaLimiteRespuestaOt });
    }

    /// <summary>Tres clics seguidos en el detalle del comparendo. El que no tiene carta es de los que creó la versión anterior mientras se desplegaba esta.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reintentar_DesdeElComparendo_VariasVecesALaVez_LoMandaUnaSola(bool conCarta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync(conCarta ? "CLICSC" : "CLICSD", 1, viejos: true);
        var id = await AnteriorFallidaAsync(empresa, cliente, ids[0]);
        if (!conCarta)
        {
            await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.CartaId, (Guid?)null), Ct));
            await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteDeleteAsync(Ct));
        }

        var r = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => cliente.PostAsync($"{Raiz}/comparendos/{ids[0]}/dp/reintentar", null, Ct)));

        r.Select(x => x.StatusCode).Order().Should().Equal(HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict);
        (await Api.EnDbAsync(db => db.Comunicaciones.CountAsync(m => m.ComparendoId == ids[0] && m.Tipo == TipoComunicacion.DpOt, Ct))).Should().Be(1);
        (await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == id).Select(d => d.Estado).SingleAsync(Ct))).Should().Be(EstadoDp.Enviado);
    }

    [Theory]
    [InlineData("nueva")]
    [InlineData("anterior")]
    [InlineData("sin carta")]
    public async Task Reintentar_ConUnCorreoDeVueltaEnLaCola_Espera_ParaQueNoSalganLosDos(string cual)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync($"ENCOLA{cual[..1].ToUpperInvariant()}{cual.Length}", 1, viejos: cual != "nueva");
        Guid id;
        Api.Fallan[Buzon] = "ERROR";
        if (cual == "nueva")
        {
            (id, _) = await CrearAsync(cliente, ids);
            await ProcesarAsync();
        }
        else
        {
            id = await AnteriorFallidaAsync(empresa, cliente, ids[0]);
            (await cliente.PostAsync($"{Raiz}/comparendos/{ids[0]}/dp/reintentar", null, Ct)).EnsureSuccessStatusCode();
        }

        Api.Fallan.Clear();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        if (cual == "sin carta")
        {
            await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.CartaId, (Guid?)null), Ct));
            await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(m => m.CartaId, (Guid?)null), Ct));
            await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteDeleteAsync(Ct));
        }

        // Alguien lo reintentó en el Centro de Mensajes y todavía no sale.
        Task<int> PonerAsync(EstadoComunicacion estado) => Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.ComparendoId == ids[0] && m.Tipo == TipoComunicacion.DpOt)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, estado).SetProperty(m => m.ProximoIntentoEn, Api.Reloj.Ahora.AddMinutes(5)), Ct));
        (await PonerAsync(EstadoComunicacion.Pendiente)).Should().Be(1);
        var ruta = cual == "nueva" ? $"{Raiz}/cartas-dp/{id}/reintentar" : $"{Raiz}/comparendos/{ids[0]}/dp/reintentar";

        var r = await cliente.PostAsync(ruta, null, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("CORREO_EN_COLA");
        (await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == id || d.CartaId == id).Select(d => d.Estado).SingleAsync(Ct))).Should().Be(EstadoDp.EnvioFallido);

        // Si ese correo también falla, ya se puede.
        await PonerAsync(EstadoComunicacion.Fallido);
        (await cliente.PostAsync(ruta, null, Ct)).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reintentar_UnaAnterior_SaleALosCorreosDeHoy(bool desdeLaCarta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync(desdeLaCarta ? "HOYC" : "HOYD", 1, viejos: true);
        var id = await AnteriorFallidaAsync(empresa, cliente, ids[0]);
        var pdf = (await LeerAsync(id)).Carta.DocumentoArchivoId;
        await CanalAsync(CanalRadicacionDp.Correo, ("nuevo@movilidad.test", "Peticiones"), (Copia, "CobroCoactivo"));

        (await cliente.PostAsync(desdeLaCarta ? $"{Raiz}/cartas-dp/{id}/reintentar" : $"{Raiz}/comparendos/{ids[0]}/dp/reintentar", null, Ct)).EnsureSuccessStatusCode();
        await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharPendientesAsync(Ct);

        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        carta.CorreosDestino.Should().Equal("nuevo@movilidad.test");
        carta.CorreosCopia.Should().Equal(Copia);
        carta.DocumentoArchivoId.Should().Be(pdf, "su PDF no se puede rehacer: sale el mismo");
        dps.Should().ContainSingle().Which.CorreosDestino.Should().Equal("nuevo@movilidad.test");
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).Select(m => m.Destinatarios).ToListAsync(Ct))).SelectMany(ServicioCorreo.Para).Should().BeEquivalentTo(["nuevo@movilidad.test", Copia]);
    }

    /// <summary>§6.17: un envío masivo de antes de las cartas sigue contando bien cuando uno de los suyos se reintenta.</summary>
    [Fact]
    public async Task UnLoteDeAntes_SigueLoQuePasaConSuCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("LOTE", 1, viejos: true);
        var id = await AnteriorFallidaAsync(empresa, cliente, ids[0]);
        var lote = Guid.CreateVersion7();
        await Api.EnDbAsync(async db =>
        {
            var dp = await db.DerechosPeticion.SingleAsync(d => d.Id == id, Ct);
            dp.LoteId = lote;
            db.LotesDp.Add(new LoteDp { Id = lote, TenantId = empresa, TipologiaId = dp.TipologiaId!.Value, OrganismoTransitoId = dp.OrganismoTransitoId, Estado = EstadoLoteDp.Completado, Total = 1, Enviados = 1, CreadoPor = Guid.NewGuid(), CreadoEn = Api.Reloj.Ahora });
            db.LoteDpItems.Add(new LoteDpItem { Id = Guid.CreateVersion7(), LoteId = lote, ComparendoId = ids[0], DerechoPeticionId = id, Estado = EstadoItemLote.Enviado });
            return await db.SaveChangesAsync(Ct);
        });
        Task<LoteDp> LoteAsync() => Api.EnDbAsync(db => db.LotesDp.AsNoTracking().SingleAsync(l => l.Id == lote, Ct));

        Api.Fallan[Buzon] = "ERROR";
        (await cliente.PostAsync($"{Raiz}/comparendos/{ids[0]}/dp/reintentar", null, Ct)).EnsureSuccessStatusCode();
        (await LoteAsync()).Should().BeEquivalentTo(new { Estado = EstadoLoteDp.CompletadoConErrores, Enviados = 0, Fallidos = 1 });

        Api.Fallan.Clear();
        (await cliente.PostAsync($"{Raiz}/comparendos/{ids[0]}/dp/reintentar", null, Ct)).EnsureSuccessStatusCode();
        (await LoteAsync()).Should().BeEquivalentTo(new { Estado = EstadoLoteDp.Completado, Enviados = 1, Fallidos = 0 });
    }

    // ── Quién puede y qué no entra ──

    [Fact]
    public async Task VariosComparendos_ExigenElPermisoMasivo_YUnoSoloNo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, _, ids) = await ListaAsync("PERMISO", 3);
        var cliente = Api.Cliente(new UsuarioDePrueba(empresa, SinMasivo));

        var varios = await EnviarAsync(cliente, ids);
        varios.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodigoAsync(varios)).Should().Be("SIN_PERMISO_MASIVO");
        (await EnviarAsync(cliente, ids[..1])).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await EnviarAsync(Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.DpGenerar])), ids[1..2])).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        Api.Fallan[Buzon] = "ERROR";
        var (id, _) = await CrearAsync(Api.Cliente(new UsuarioDePrueba(empresa, Operador)), ids[1..]);
        await ProcesarAsync();
        (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "reintentarla también manda varios");
    }

    [Fact]
    public async Task OtraEmpresa_NiEnviaNiReintentaLoAjeno_YSuClaveNoLeMuestraNada()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, ids) = await FallidaAsync("AJENA", 1);
        var clave = (await LeerAsync(id)).Carta.ClaveSolicitud!.Value;
        var (otraEmpresa, ajeno, propios) = await ListaAsync("PROPIA", 1);

        (await EnviarAsync(ajeno, ids)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await EnviarAsync(ajeno, [.. propios, .. ids])).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ajeno.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await EnviarAsync(Super, ids)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "el SuperAdmin no opera por una empresa");
        (await Api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == otraEmpresa, Ct))).Should().Be(0);

        // La misma clave en otra empresa es otra solicitud.
        var suya = (await JsonAsync(await EnviarAsync(ajeno, propios, clave))).GetProperty("cartas")[0].GetProperty("id").GetGuid();
        suya.Should().NotBe(id);
        (await LeerAsync(suya)).Carta.TenantId.Should().Be(otraEmpresa);
    }

    [Fact]
    public async Task LoQueYaNoPuedeIr_SeDice_YConClavesNoSaleOtraCosa()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("FUERA", 3);
        var clave = (await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids }, Ct))).GetProperty("cartas")[0].GetProperty("clave").GetString()!;
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));

        var cambio = await EnviarAsync(cliente, ids, claves: [clave]);
        cambio.StatusCode.Should().Be(HttpStatusCode.Conflict, "quien envía aprobó una carta con los tres");
        (await CodigoAsync(cambio)).Should().Be("CARTA_CAMBIO");
        (await Api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(0);

        var soloPagado = await EnviarAsync(cliente, ids[..1]);
        soloPagado.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await CodigoAsync(soloPagado)).Should().Be("COMPARENDO_PAGADO");

        var sinClaves = await JsonAsync(await EnviarAsync(cliente, ids));
        sinClaves.GetProperty("cartas")[0].GetProperty("total").GetInt32().Should().Be(2);
        sinClaves.GetProperty("fuera").EnumerateArray().Should().ContainSingle().Which.GetProperty("codigo").GetString().Should().Be("COMPARENDO_PAGADO");
        (await EnviarAsync(cliente, ids, Guid.Empty)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SiCambianLosArgumentosDespuesDeRevisarla_NoSaleOtraCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("LETRAS", 1);
        async Task<(string Clave, string Letras)> RevisarAsync()
        {
            var carta = (await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids }, Ct))).GetProperty("cartas")[0];
            return (carta.GetProperty("clave").GetString()!, string.Concat(carta.GetProperty("comparendos")[0].GetProperty("argumentos").EnumerateArray().Select(a => a.GetProperty("letra").GetString())));
        }

        var antes = await RevisarAsync();
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.FechaImposicion, new DateOnly(2021, 1, 5)), Ct));
        var ahora = await RevisarAsync();
        ahora.Letras.Should().NotBe(antes.Letras);

        var r = await EnviarAsync(cliente, ids, claves: [antes.Clave]);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("CARTA_CAMBIO");
        (await Api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(0);
        (await EnviarAsync(cliente, ids, claves: [ahora.Clave])).StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task SinRepresentante_NoSale_YQuedaElAviso()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("SINRL", 2, conRepresentante: false);

        var r = await EnviarAsync(cliente, ids);

        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await CodigoAsync(r)).Should().Be("SIN_REPRESENTANTE_LEGAL");
        (await Api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(0);
        (await EventosAsync(ids, TipoEventoTimeline.DpBloqueadoSinRl)).Should().HaveCount(2, "cada comparendo cuenta por qué no salió");
    }
}

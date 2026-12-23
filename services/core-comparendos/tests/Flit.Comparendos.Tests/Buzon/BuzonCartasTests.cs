using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Buzon;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Buzon;

/// <summary>DP 2.0, pieza S3.6: el buzón decide por carta, y lo que contestó de cada comparendo lo confirma una persona.</summary>
public sealed class BuzonCartasTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    private const string Organismo = "respuestas@movilidad.test", Servidor = "MAILER-DAEMON@mx.flitsas.com";
    private static readonly DateTimeOffset Recibido = new(2026, 10, 20, 15, 0, 0, TimeSpan.Zero);

    private sealed record Enviada(Guid Id, string Radicado, Guid Empresa, HttpClient Cliente, Guid[] Comparendos);

    // ---------------- atajos ----------------

    private async Task<Enviada> EnviadaAsync(string prefijo, int cuantos)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        Api.Reloj.En(Recibido.AddHours(1));
        return new(id, radicado, empresa, cliente, ids);
    }

    private async Task<(Guid Id, Guid Archivo)> CorreoAsync(string asunto, string? cuerpo = null, string remitente = Organismo, ClasificacionCorreo clasificacion = ClasificacionCorreo.SinClasificar, DateTimeOffset? recibido = null)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var correo = new CorreoEntrante
        {
            Id = Guid.CreateVersion7(), MessageId = $"<{Guid.NewGuid():N}@organismo.prueba>", Remitente = remitente, Asunto = asunto, Cuerpo = cuerpo,
            RecibidoEn = recibido ?? Recibido, Clasificacion = clasificacion, CreadoEn = recibido ?? Recibido,
        };
        var pdf = Encoding.ASCII.GetBytes($"%PDF-1.4\n% {correo.Id}\n%%EOF\n");
        var archivo = await scope.ServiceProvider.GetRequiredService<RegistroArchivos>().GuardarAsync(null, "correo_entrante", "respuesta.pdf", "application/pdf", pdf, Ct);
        db.CorreosEntrantes.Add(correo);
        db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto
        {
            Id = Guid.CreateVersion7(), CorreoId = correo.Id, ArchivoId = archivo, Nombre = "respuesta.pdf", ContentType = "application/pdf", TamanoBytes = pdf.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(pdf)),
        });
        await db.SaveChangesAsync(Ct);
        return (correo.Id, archivo);
    }

    private async Task<CorreoEntrante> AsociarAsync(Guid correo)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAsociadorRespuesta>().AsociarAsync(correo, Ct);
        return await LeerCorreoAsync(correo);
    }

    private Task<CorreoEntrante> LeerCorreoAsync(Guid id) => Api.EnDbAsync(db => db.CorreosEntrantes.AsNoTracking().SingleAsync(c => c.Id == id, Ct));

    private Task<Guid?> EmpresaDelArchivoAsync(Guid archivo) => Api.EnDbAsync(db => db.Archivos.Where(a => a.Id == archivo).Select(a => a.TenantId).SingleAsync(Ct));

    private static Task<HttpResponseMessage> ResponderAsync(HttpClient cliente, Guid carta, Guid correo, Guid archivo, params (Guid Comparendo, string Sentido)[] renglones) =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/respuesta-desde-correo",
            new { correoId = correo, archivoId = archivo, radicadoOt = "OT-9", fecha = "2026-10-20", renglones = renglones.Select(r => new { comparendoId = r.Comparendo, sentido = r.Sentido }) }, Ct);

    private static Task<HttpResponseMessage> DesasociarAsync(HttpClient cliente, Guid carta, Guid correo) => cliente.PostAsync($"{Raiz}/cartas-dp/{carta}/correos-organismo/{correo}/desasociar", null, Ct);

    private static async Task<Guid[]> CorreosAsync(HttpClient cliente, string ruta) =>
        [.. (await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/{ruta}/correos-organismo", Ct)).GetProperty("correos").EnumerateArray().Select(c => c.GetProperty("id").GetGuid())];

    private Task<CartaDpInsistencia> InsistirAsync(Enviada e, string buzon) => InsistenciaDePrueba.EnviadaAsync(Api, e.Id, buzon);

    private static string Rebote(string radicado, params string[] buzones) =>
        $"This is the mail system.\n\n{string.Join("\n", buzones.Select(b => $"<{b}>: host mx.organismo said: 550 5.1.1 <{b}>: Recipient address rejected: User unknown"))}\n\nSubject: Derecho de petición {radicado}\n";

    // ---------------- asociar ----------------

    [Fact]
    public async Task ElCorreoQuedaEnLaCarta_YSeVeDesdeCadaComparendo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("ENCARTA", 3);
        var (id, archivo) = await CorreoAsync($"RE: Petición {e.Radicado}", "Va la respuesta de todos.");

        var correo = await AsociarAsync(id);

        (correo.Estado, correo.TenantId, correo.CartaId, correo.CartaInsistenciaId).Should().Be((EstadoCorreoEntrante.Asociado, e.Empresa, e.Id, null), correo.DatosExtraidos);
        (correo.DerechoPeticionId, correo.ComparendoId).Should().Be((null, null), "con varios comparendos no se dice de cuál es");
        (await EmpresaDelArchivoAsync(archivo)).Should().Be(e.Empresa);
        (await EventosAsync(e.Comparendos, TipoEventoTimeline.CorreoOrganismoAsociado)).Should().HaveCount(3).And.OnlyContain(x => x.Contains($"asociado a la carta {e.Radicado} por el radicado del DP"));
        (await CorreosAsync(e.Cliente, $"cartas-dp/{e.Id}")).Should().Equal(id);
        (await CorreosAsync(e.Cliente, $"comparendos/{e.Comparendos[2]}")).Should().Equal(id);
    }

    [Fact]
    public async Task NombrarVariosComparendosDeLaMismaCarta_NoLaVuelveDudosa()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"1100100000{RandomNumberGenerator.GetInt32(100000, 999999)}", 3);
        var numeros = (await LeerAsync(e.Id)).Comparendos.Select(c => c.NumeroNormalizado);
        var correo = await AsociarAsync((await CorreoAsync("Respuesta", $"Sobre los comparendos {string.Join(" y ", numeros)}.")).Id);
        (correo.CartaId, correo.MetodoAsociacion).Should().Be((e.Id, MetodoAsociacionCorreo.NumeroComparendo), correo.DatosExtraidos);
    }

    [Fact]
    public async Task LosCorreosEnCopia_TambienSonDelOrganismo_PeroSuReboteNoTumbaLaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("ENCOPIA", 2);
        var dominio = $"copia{RandomNumberGenerator.GetInt32(100000, 999999)}.test";
        await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == e.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.CorreosCopia, new List<string> { $"juridica@{dominio}" }), Ct));

        var respuesta = await AsociarAsync((await CorreoAsync($"Respuesta a {e.Radicado}", null, $"juridica@{dominio}")).Id);
        respuesta.CartaId.Should().Be(e.Id, respuesta.DatosExtraidos);
        var sinDatos = await AsociarAsync((await CorreoAsync("Respuesta a su petición", null, $"juridica@{dominio}")).Id);
        AsociadorRespuesta.Candidatos(sinDatos.DatosExtraidos).Should().Equal((await LeerAsync(e.Id)).Dps[0].Id);
        var rebote = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, $"juridica@{dominio}") + $"To: {Buzon}\n", Servidor, ClasificacionCorreo.AcuseEntrega)).Id);
        rebote.Estado.Should().Be(EstadoCorreoEntrante.Asociado);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task ConUnSoloComparendo_TambienQuedaEnEl()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("DEUNO", 1);
        var correo = await AsociarAsync((await CorreoAsync(e.Radicado)).Id);
        (correo.CartaId, correo.ComparendoId).Should().Be((e.Id, e.Comparendos[0]));
        correo.DerechoPeticionId.Should().Be((await LeerAsync(e.Id)).Dps[0].Id);
        (await EventosAsync(e.Comparendos, TipoEventoTimeline.CorreoOrganismoAsociado)).Should().ContainSingle().Which.Should().Contain($"al DP {e.Radicado}");
    }

    [Fact]
    public async Task DosLecturasALaVez_LoAsocianUnaVez()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("ALAVEZ", 2);
        var (id, _) = await CorreoAsync(e.Radicado);
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => AsociarAsync(id), Ct)));
        (await EventosAsync(e.Comparendos, TipoEventoTimeline.CorreoOrganismoAsociado)).Should().HaveCount(2);
    }

    [Fact]
    public async Task EnLaDuda_ElAdministradorVeUnCandidatoPorCarta_YLoAsignaALaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (a, b) = (await EnviadaAsync("DUDAA", 2), await EnviadaAsync("DUDAB", 3));
        var placa = $"DUD{RandomNumberGenerator.GetInt32(100, 999)}";
        var suyos = a.Comparendos.Concat(b.Comparendos).ToList();
        await Api.EnDbAsync(db => db.Comparendos.Where(c => suyos.Contains(c.Id)).ExecuteUpdateAsync(u => u.SetProperty(c => c.Placa, placa), Ct));
        var (id, _) = await CorreoAsync($"Respuesta vehículo {placa}");

        (await AsociarAsync(id)).Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);

        async Task<List<JsonElement>> CandidatosAsync(string ruta) => [.. (await Super.GetFromJsonAsync<JsonElement>($"{Raiz}/buzon/{ruta}", Ct)).EnumerateArray()];
        var candidatos = (await CandidatosAsync("sin-asociar")).Single(x => x.GetProperty("id").GetGuid() == id).GetProperty("candidatos").EnumerateArray().ToList();
        candidatos.Select(x => (x.GetProperty("radicadoDp").GetString(), x.GetProperty("comparendos").GetInt32())).Should().BeEquivalentTo([(a.Radicado, 2), (b.Radicado, 3)]);
        (await CandidatosAsync($"candidatos?buscar={placa}")).Select(x => x.GetProperty("radicadoDp").GetString()).Should().BeEquivalentTo([a.Radicado, b.Radicado]);

        var elegido = candidatos.Single(x => x.GetProperty("radicadoDp").GetString() == b.Radicado).GetProperty("derechoPeticionId").GetGuid();
        (await Super.PostAsJsonAsync($"{Raiz}/buzon/correos/{id}/asignar", new { derechoPeticionId = elegido }, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var correo = await LeerCorreoAsync(id);
        (correo.Estado, correo.CartaId, correo.TenantId, correo.ComparendoId).Should().Be((EstadoCorreoEntrante.Asociado, b.Id, b.Empresa, null));
    }

    [Fact]
    public async Task LaBusquedaDelAdministrador_MuestraElComparendoQueCoincide()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("BUSCA", 3);
        var placa = $"BUS{RandomNumberGenerator.GetInt32(100, 999)}";
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == e.Comparendos[2]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Placa, placa), Ct));
        (await Super.GetFromJsonAsync<JsonElement>($"{Raiz}/buzon/candidatos?buscar={placa}", Ct)).EnumerateArray().Select(x => x.GetProperty("comparendoId").GetGuid()).Should().Equal(e.Comparendos[2]);
        (await Super.GetFromJsonAsync<JsonElement>($"{Raiz}/buzon/candidatos?buscar={e.Radicado}", Ct)).EnumerateArray().Should().ContainSingle();
    }

    // ---------------- radicado del organismo e insistencia ----------------

    [Fact]
    public async Task ElAcuse_GuardaElRadicadoEnLaCartaYEnCadaComparendo_YDesasociarLoQuita()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("ACUSE", 2);
        var numero = $"2026{RandomNumberGenerator.GetInt32(1000000, 9999999)}";
        var (id, archivo) = await CorreoAsync($"Radicación exitosa No. {numero}", $"Recibimos {e.Radicado}.", clasificacion: ClasificacionCorreo.AcuseRadicacion);

        (await AsociarAsync(id)).CartaId.Should().Be(e.Id);
        var (carta, dps, _) = await LeerAsync(e.Id);
        dps.Select(d => d.RadicadoOrganismo).Append(carta.RadicadoOrganismo).Should().OnlyContain(r => r == numero);
        (await AsociarAsync((await CorreoAsync($"Respuesta a su radicado No. {numero}")).Id)).CartaId.Should().Be(e.Id);

        (await DesasociarAsync(e.Cliente, e.Id, id)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (carta, dps, _) = await LeerAsync(e.Id);
        dps.Select(d => d.RadicadoOrganismo).Append(carta.RadicadoOrganismo).Should().OnlyContain(r => r == null);
        var correo = await LeerCorreoAsync(id);
        (correo.Estado, correo.CartaId, correo.TenantId).Should().Be((EstadoCorreoEntrante.SinAsociar, null, null));
        (await EmpresaDelArchivoAsync(archivo)).Should().BeNull();
    }

    [Fact]
    public async Task LaInsistencia_SeReconocePorSuRadicado_YGuardaElSuyoAparte()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("INSISTE", 2);
        var i = await InsistirAsync(e, "ventanilla@otro-buzon.test");
        Api.Reloj.Hoy(new DateOnly(2026, 11, 12));
        var despues = new DateTimeOffset(2026, 11, 10, 15, 0, 0, TimeSpan.Zero);
        var numero = $"2026{RandomNumberGenerator.GetInt32(1000000, 9999999)}";

        // El remitente es del buzón al que solo se le escribió con la insistencia.
        var acuse = await AsociarAsync((await CorreoAsync($"Radicación exitosa No. {numero}", $"Recibimos {i.Radicado}, sobre {e.Radicado}.", "avisos@otro-buzon.test", ClasificacionCorreo.AcuseRadicacion, despues)).Id);
        (acuse.CartaId, acuse.CartaInsistenciaId).Should().Be((e.Id, i.Id), acuse.DatosExtraidos);
        (await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(x => x.Id == i.Id).Select(x => x.RadicadoOrganismo).SingleAsync(Ct))).Should().Be(numero);
        (await LeerAsync(e.Id)).Carta.RadicadoOrganismo.Should().BeNull("ese número es de la insistencia");
        var respuesta = await AsociarAsync((await CorreoAsync($"Respuesta al radicado No. {numero}", null, recibido: despues)).Id);
        (respuesta.CartaId, respuesta.CartaInsistenciaId).Should().Be((e.Id, i.Id));

        // Llegó antes de insistir y se lee después: es de la carta.
        var anterior = await AsociarAsync((await CorreoAsync($"RE: {e.Radicado}")).Id);
        (anterior.CartaId, anterior.CartaInsistenciaId).Should().Be((e.Id, null), anterior.DatosExtraidos);
    }

    // ---------------- confirmar la respuesta ----------------

    [Fact]
    public async Task LaPersonaConfirmaComparendoPorComparendo_ConElPdfDelCorreo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("CONFIRMA", 3);
        var (id, archivo) = await CorreoAsync(e.Radicado);
        await AsociarAsync(id);

        var r = await ResponderAsync(e.Cliente, e.Id, id, archivo, (e.Comparendos[0], "Favorable"), (e.Comparendos[1], "SinFondo"));

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        (await JsonAsync(r)).GetProperty("carta").GetProperty("respondidos").GetInt32().Should().Be(2);
        (await LeerAsync(e.Id)).Dps.Select(d => (d.RespuestaSentido, d.RespuestaArchivoId, d.RespuestaRadicadoOt)).Should().Equal(
            (SentidoRespuestaOt.Favorable, archivo, "OT-9"), (SentidoRespuestaOt.SinFondo, archivo, "OT-9"), (null, null, null));
        (await CodigoAsync(await DesasociarAsync(e.Cliente, e.Id, id))).Should().Be("CORREO_CON_RESPUESTA");
        // La ruta de siempre, por comparendo, también sirve con el correo de su carta.
        (await e.Cliente.PostAsJsonAsync($"{Raiz}/comparendos/{e.Comparendos[2]}/dp/respuesta-desde-correo", new { correoId = id, archivoId = archivo, radicadoOt = "OT-9", fecha = "2026-10-20", sentido = "Desfavorable" }, Ct))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task UnPdfQueNoEsDeUnCorreoDeEsaCarta_NoSirve()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (a, b) = (await EnviadaAsync("AJENOA", 2), await EnviadaAsync("AJENOB", 2));
        var ((deA, pdfA), (deB, pdfB)) = (await CorreoAsync(a.Radicado), await CorreoAsync(b.Radicado));
        await AsociarAsync(deA);
        await AsociarAsync(deB);
        var suelto = await CorreoAsync("sin carta");

        foreach (var (correo, pdf) in new[] { (deB, pdfB), (deA, pdfB), (deB, pdfA), (suelto.Id, suelto.Archivo) })
            (await ResponderAsync(a.Cliente, a.Id, correo, pdf, (a.Comparendos[0], "Favorable"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // El correo es suyo, pero el archivo quedó a nombre de otra empresa.
        await Api.EnDbAsync(db => db.Archivos.Where(f => f.Id == pdfA).ExecuteUpdateAsync(u => u.SetProperty(f => f.TenantId, b.Empresa), Ct));
        (await ResponderAsync(a.Cliente, a.Id, deA, pdfA, (a.Comparendos[0], "Favorable"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await Api.EnDbAsync(db => db.Archivos.Where(f => f.Id == pdfA).ExecuteUpdateAsync(u => u.SetProperty(f => f.TenantId, a.Empresa), Ct));
        // La otra empresa no ve, no responde ni quita.
        (await b.Cliente.GetAsync($"{Raiz}/cartas-dp/{a.Id}/correos-organismo", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ResponderAsync(b.Cliente, a.Id, deA, pdfA, (a.Comparendos[0], "Favorable"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DesasociarAsync(b.Cliente, a.Id, deA)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DesasociarAsync(b.Cliente, b.Id, deA)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await LeerCorreoAsync(deA)).CartaId.Should().Be(a.Id);
        (await LeerAsync(a.Id)).Dps.Should().OnlyContain(d => d.RespuestaSentido == null);
    }

    [Fact]
    public async Task ElCorreoDeUnaCartaDeVarios_SeQuitaDesdeLaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("QUITA", 2);
        var (id, archivo) = await CorreoAsync(e.Radicado);
        await AsociarAsync(id);
        var r = await e.Cliente.PostAsync($"{Raiz}/comparendos/{e.Comparendos[0]}/correos-organismo/{id}/desasociar", null, Ct);
        (r.StatusCode, await CodigoAsync(r)).Should().Be((HttpStatusCode.Conflict, "CORREO_DE_CARTA"));

        // Una respuesta sin fondo que ya pasó a la insistencia sigue usando el archivo.
        var i = await InsistirAsync(e, Buzon);
        await Api.EnDbAsync(async db =>
        {
            db.CartaDpInsistenciaItems.Add(new CartaDpInsistenciaItem
            {
                InsistenciaId = i.Id, DerechoPeticionId = await db.DerechosPeticion.Where(d => d.CartaId == e.Id && d.Orden == 1).Select(d => d.Id).SingleAsync(Ct),
                RespuestaAnterior = JsonSerializer.Serialize(new { archivoId = archivo }),
            });
            return await db.SaveChangesAsync(Ct);
        });
        (await CodigoAsync(await DesasociarAsync(e.Cliente, e.Id, id))).Should().Be("CORREO_CON_RESPUESTA");
    }

    [Fact]
    public async Task ConfirmarDesdeUnComparendo_NoPisaLoQueOtroAcabaDeRegistrar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("CARRERA", 1);
        var (id, archivo) = await CorreoAsync(e.Radicado);
        await AsociarAsync(id);

        var r = await MientrasOtroRespondeAsync(e, archivo, () => e.Cliente.PostAsJsonAsync($"{Raiz}/comparendos/{e.Comparendos[0]}/dp/respuesta-desde-correo",
            new { correoId = id, archivoId = archivo, radicadoOt = "OT-9", fecha = "2026-10-20", sentido = "Desfavorable" }, Ct));

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await LeerAsync(e.Id)).Dps[0].RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NadieQuitaElCorreo_MientrasOtroRegistraLaRespuestaConSuPdf(bool desdeLaCarta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"QUITAR{desdeLaCarta}", 1);
        var (id, archivo) = await CorreoAsync(e.Radicado);
        await AsociarAsync(id);

        var r = await MientrasOtroRespondeAsync(e, archivo, () => desdeLaCarta ? DesasociarAsync(e.Cliente, e.Id, id)
            : e.Cliente.PostAsync($"{Raiz}/comparendos/{e.Comparendos[0]}/correos-organismo/{id}/desasociar", null, Ct));

        (r.StatusCode, await CodigoAsync(r)).Should().Be((HttpStatusCode.Conflict, "CORREO_CON_RESPUESTA"));
        (await LeerCorreoAsync(id)).CartaId.Should().Be(e.Id);
    }

    /// <summary>Pide algo mientras otro, con el comparendo bloqueado, registra la respuesta favorable con ese PDF.</summary>
    private async Task<HttpResponseMessage> MientrasOtroRespondeAsync(Enviada e, Guid archivo, Func<Task<HttpResponseMessage>> pedir)
    {
        Task<HttpResponseMessage>? pedido = null;
        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.comparendo c JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id WHERE c.id = {e.Comparendos[0]} FOR UPDATE OF c, d", Ct);
            pedido = pedir();
            for (var i = 0; !pedido.IsCompleted && await Api.EnDbAsync(x => x.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").SingleAsync(Ct)) == 0; i++)
            {
                i.Should().BeLessThan(100, "debería quedar esperando el candado");
                await Task.Delay(50, Ct);
            }

            await db.DerechosPeticion.Where(d => d.CartaId == e.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, EstadoDp.Respondido).SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.Favorable)
                .SetProperty(d => d.RespuestaOrigen, OrigenRespuestaOt.Operador).SetProperty(d => d.RespuestaArchivoId, archivo), Ct);
            await tx.CommitAsync(Ct);
            return true;
        }));
        return await pedido!;
    }

    // ---------------- rebotes ----------------

    [Theory]
    [InlineData("postmaster@atacante.test", null, false)]
    [InlineData("postmaster@atacante.test", "atacante.test", false)]
    [InlineData("postmaster@movilidad.test", null, false)]
    [InlineData("postmaster@movilidad.test", "movilidad.test", true)]
    [InlineData("postmaster@noflitsas.com", null, false)]
    [InlineData(Servidor, null, true)]
    [InlineData(Servidor, "otro.test", false)]
    public async Task SoloElServidorQueEnvia_OElDelOrganismoVerificado_PuedenTumbarLaCarta(string servidor, string? verificado, bool cuenta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"FALSO{RandomNumberGenerator.GetInt32(100000, 999999)}", 2);
        var (id, archivo) = await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, Buzon), servidor, ClasificacionCorreo.AcuseEntrega);
        await Api.EnDbAsync(db => db.CorreosEntrantes.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.AutenticacionRemitente, verificado == null ? null : $"dmarc=pass action=none header.from={verificado}"), Ct));

        var correo = await AsociarAsync(id);

        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(cuenta ? EstadoCartaDp.EnvioFallido : EstadoCartaDp.Enviada);
        correo.Estado.Should().Be(cuenta ? EstadoCorreoEntrante.Asociado : EstadoCorreoEntrante.SinAsociar);
        if (!cuenta)
        {
            AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Be(AsociadorRespuesta.MotivoReboteDesconocido);
            AsociadorRespuesta.Candidatos(correo.DatosExtraidos).Should().ContainSingle("lo revisa una persona, que ve de qué carta es");
            (await EmpresaDelArchivoAsync(archivo)).Should().BeNull();
        }
    }

    [Fact]
    public async Task SiRebota_FallaLaCartaEntera_YSiLlegoAUnBuzon_No()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("REBOTA", 3);
        await Api.EnDbAsync(async db =>
        {
            await db.CartasDp.Where(c => c.Id == e.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.CorreosDestino, new List<string> { Buzon, Copia }), Ct);
            return await db.DerechosPeticion.Where(d => d.CartaId == e.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.CorreosDestino, new List<string> { Buzon, Copia }), Ct);
        });

        var uno = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, Buzon), Servidor, ClasificacionCorreo.AcuseEntrega)).Id);
        (uno.CartaId, (await LeerAsync(e.Id)).Carta.Estado).Should().Be((e.Id, EstadoCartaDp.Enviada));

        await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, Buzon, Copia), Servidor, ClasificacionCorreo.AcuseEntrega)).Id);
        var (carta, dps, _) = await LeerAsync(e.Id);
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        dps.Should().HaveCount(3).And.OnlyContain(d => d.Estado == EstadoDp.EnvioFallido);
        (await EventosAsync(e.Comparendos, TipoEventoTimeline.DpEnvioFallido)).Should().HaveCount(3);
    }

    [Fact]
    public async Task SiElOrganismoYaContesto_ElReboteSoloSeAsocia_YAsiQuedaDicho()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("YACONTESTO", 2);
        var (id, archivo) = await CorreoAsync(e.Radicado);
        await AsociarAsync(id);
        (await ResponderAsync(e.Cliente, e.Id, id, archivo, (e.Comparendos[0], "Favorable"))).EnsureSuccessStatusCode();

        var rebote = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, Buzon), Servidor, ClasificacionCorreo.AcuseEntrega)).Id);

        rebote.CartaId.Should().Be(e.Id);
        AsociadorRespuesta.MotivoGuardado(rebote.DatosExtraidos).Should().Be(AsociadorRespuesta.NotaReboteSinEfecto);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task ElReboteDeLaInsistencia_NoTumbaLaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("REBINS", 2);
        var i = await InsistirAsync(e, "ventanilla@otro-buzon.test");
        Api.Reloj.Hoy(new DateOnly(2026, 11, 12));
        var rebote = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote($"{i.Radicado} sobre {e.Radicado}", "ventanilla@otro-buzon.test"), Servidor, ClasificacionCorreo.AcuseEntrega,
            new(2026, 11, 6, 15, 0, 0, TimeSpan.Zero))).Id);
        (rebote.Estado, rebote.CartaId, rebote.CartaInsistenciaId).Should().Be((EstadoCorreoEntrante.Asociado, e.Id, i.Id), rebote.DatosExtraidos);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    // ---------------- lectura ----------------

    [Theory]
    [InlineData("otro", "sin_fondo", SentidoRespuestaOt.SinFondo)]
    [InlineData("fondo", "sin_fondo", SentidoRespuestaOt.SinFondo)]
    [InlineData("fondo", "favorable", SentidoRespuestaOt.Favorable)]
    [InlineData("otro", "favorable", null)]
    [InlineData("en_estudio", "sin_fondo", null)]
    [InlineData("acuse_radicacion", "sin_fondo", null)]
    public void LaLectura_SugiereSinFondo_SoloCuandoElOrganismoContesta(string tipo, string sentido, SentidoRespuestaOt? esperado)
    {
        var json = $$"""{"radicadoOrganismo":null,"radicadoDp":null,"numeroComparendo":null,"placa":null,"documentoPeticionario":null,"tipo":"{{tipo}}","sentidoSugerido":"{{sentido}}","fechaRespuesta":null}""";
        var lectura = EsquemaLecturaRespuesta.Validar(json, out var motivo);
        motivo.Should().BeNull();
        lectura!.SentidoSugerido.Should().Be(esperado);
    }
}

/// <summary>Lo que deja enviar una insistencia: ella, y los comparendos de su carta con las fechas nuevas.</summary>
internal static class InsistenciaDePrueba
{
    public static readonly DateOnly Radicada = new(2026, 11, 5), Limite = new(2026, 11, 27);

    public static Task<CartaDpInsistencia> EnviadaAsync(ApiConCartas api, Guid cartaId, string buzon) => api.EnDbAsync(async db =>
    {
        var ct = TestContext.Current.CancellationToken;
        var carta = await db.CartasDp.AsNoTracking().SingleAsync(c => c.Id == cartaId, ct);
        var enviada = new DateTimeOffset(Radicada, new(15, 0), TimeSpan.Zero);
        var i = new CartaDpInsistencia
        {
            Id = Guid.CreateVersion7(), TenantId = carta.TenantId, CartaId = cartaId, Numero = 1, Radicado = $"I{carta.Radicado}", Estado = EstadoCartaDp.Enviada, Total = carta.Total, CorreosDestino = [buzon],
            PeticionarioSnapshot = carta.PeticionarioSnapshot, EnviadaEn = enviada, FechaRadicacion = Radicada, FechaLimiteRespuestaOt = Limite, CreadoEn = enviada,
        };
        db.CartaDpInsistencias.Add(i);
        await db.SaveChangesAsync(ct);
        await db.DerechosPeticion.Where(d => d.CartaId == cartaId).ExecuteUpdateAsync(u => u.SetProperty(d => d.FechaRadicacion, Radicada).SetProperty(d => d.FechaLimiteRespuestaOt, Limite), ct);
        return i;
    });
}

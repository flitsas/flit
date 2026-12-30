using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Buzon;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Buzon;

/// <summary>DP 2.0, pieza S3.6: el buzón decide por carta, y lo que contestó de cada comparendo lo confirma una persona.</summary>
public sealed class BuzonCartasTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    private const string Organismo = "respuestas@movilidad.test", Servidor = "MAILER-DAEMON@mx.flitsas.com";
    /// <summary>Cuatro días después de enviar (<see cref="PruebasDeCartas.Hoy"/>): un rebote que llega después de siete ya no cuenta.</summary>
    private static readonly DateTimeOffset Recibido = new(2026, 10, 13, 15, 0, 0, TimeSpan.Zero);

    private sealed record Enviada(Guid Id, string Radicado, Guid Empresa, HttpClient Cliente, Guid[] Comparendos);

    // ---------------- atajos ----------------

    private async Task<Enviada> EnviadaAsync(string prefijo, int cuantos, bool aDosBuzones = false, string? fallaAlSalir = null)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        if (aDosBuzones)
            await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, "Peticiones"));
        if (fallaAlSalir is not null)
            Api.Fallan[fallaAlSalir] = "ERROR";
        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        Api.Fallan.Clear();
        (await LeerAsync(id)).Carta.CorreosDestino.Should().HaveCount(aDosBuzones ? 2 : 1);
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        Api.Reloj.En(Recibido.AddHours(1));
        return new(id, radicado, empresa, cliente, ids);
    }

    private async Task<(Guid Id, Guid Archivo)> CorreoAsync(string asunto, string? cuerpo = null, string remitente = Organismo, ClasificacionCorreo clasificacion = ClasificacionCorreo.SinClasificar, DateTimeOffset? recibido = null, bool conPdf = true)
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
        if (conPdf)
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
            new { correoId = correo, archivoId = archivo, radicadoOt = "OT-9", fecha = "2026-10-13", renglones = renglones.Select(r => new { comparendoId = r.Comparendo, sentido = r.Sentido }) }, Ct);

    private static Task<HttpResponseMessage> DesasociarAsync(HttpClient cliente, Guid carta, Guid correo) => cliente.PostAsync($"{Raiz}/cartas-dp/{carta}/correos-organismo/{correo}/desasociar", null, Ct);

    private static async Task<Guid[]> CorreosAsync(HttpClient cliente, string ruta) =>
        [.. (await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/{ruta}/correos-organismo", Ct)).GetProperty("correos").EnumerateArray().Select(c => c.GetProperty("id").GetGuid())];

    private Task<CartaDpInsistencia> InsistirAsync(Enviada e, string buzon) => InsistenciaDePrueba.EnviadaAsync(Api, e.Id, buzon);

    /// <summary>La insistencia que sale por el camino real, con su correo, el 4 de noviembre. Queda a la espera de su rebote del día 6.</summary>
    private async Task<CartaDpInsistencia> InsistirDeVerdadAsync(Enviada e)
    {
        Api.Reloj.Hoy(new DateOnly(2026, 11, 4));
        (await e.Cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{e.Id}/insistencias", new { claveSolicitud = Guid.NewGuid() }, Ct)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        Api.Reloj.Hoy(new DateOnly(2026, 11, 12));
        var i = await Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleAsync(x => x.CartaId == e.Id, Ct));
        i.Estado.Should().Be(EstadoCartaDp.Enviada);
        return i;
    }

    /// <summary>Asocia el correo como si el buzón que lee FLIT fuera ese.</summary>
    private async Task<CorreoEntrante> AsociarLeyendoAsync(string buzonPropio, Guid correo)
    {
        var opciones = Api.App.Services.GetRequiredService<OpcionesBuzon>();
        var antes = opciones.Buzon;
        opciones.Buzon = buzonPropio;
        try
        {
            return await AsociarAsync(correo);
        }
        finally
        {
            opciones.Buzon = antes;
        }
    }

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

    /// <summary>
    /// Un solo PDF contesta la carta entera y cita todos sus comparendos. Con el radicado en el asunto, o sin él: muchos oficios solo traen el
    /// número que les puso el organismo.
    /// </summary>
    [Theory]
    [InlineData(true, MetodoAsociacionCorreo.RadicadoDp)]
    [InlineData(false, MetodoAsociacionCorreo.NumeroComparendo)]
    public async Task ElPdfQueCitaVariosComparendos_SeAsociaALaCarta_ConSuSentido(bool conRadicado, MetodoAsociacionCorreo metodo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"1100100000{RandomNumberGenerator.GetInt32(100000, 999999)}", 3);
        var numeros = (await LeerAsync(e.Id)).Comparendos.Select(c => c.NumeroNormalizado);
        var (id, _) = await CorreoAsync(conRadicado ? $"RE: Petición {e.Radicado}" : "Documento 2026-1", "Adjuntamos la respuesta.");
        Api.Lectura.PorMarcador[id.ToString()] = LecturaRespuestaTests.Lectura(numero: string.Join(", ", numeros), sentido: "favorable");

        var correo = await AsociarAsync(id);

        (correo.Estado, correo.CartaId, correo.MetodoAsociacion).Should().Be((EstadoCorreoEntrante.Asociado, e.Id, metodo), correo.DatosExtraidos);
        (correo.Clasificacion, correo.SentidoSugerido).Should().Be((ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Favorable));
    }

    /// <summary>La segunda carta aparece al final del oficio, después de los doce comparendos de la primera. Tampoco basta el radicado de la primera.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ElPdfQueCitaComparendosDeDosCartas_LoRevisaUnaPersona(bool conRadicado)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var una = await EnviadaAsync($"1100100000{RandomNumberGenerator.GetInt32(100000, 499999)}", 12);
        Api.Reloj.Hoy(Hoy);
        var otra = await EnviadaAsync($"1100100000{RandomNumberGenerator.GetInt32(500000, 999999)}", 2);
        var numeros = (await LeerAsync(una.Id)).Comparendos.Concat((await LeerAsync(otra.Id)).Comparendos).Select(c => c.NumeroNormalizado);
        var (id, _) = await CorreoAsync(conRadicado ? $"RE: Petición {una.Radicado}" : "Documento 2026-1", "Adjuntamos la respuesta.");
        Api.Lectura.PorMarcador[id.ToString()] = LecturaRespuestaTests.Lectura(numero: string.Join(", ", numeros), sentido: "favorable");

        var correo = await AsociarAsync(id);

        (correo.Estado, correo.CartaId).Should().Be((EstadoCorreoEntrante.SinAsociar, null), correo.DatosExtraidos);
        (await CartasCandidatasAsync(correo)).Should().BeEquivalentTo([una.Id, otra.Id]);
    }

    /// <summary>
    /// El mismo vehículo puede ir en dos cartas. Si en la primera ya se contestó su comparendo, la placa solo encuentra la segunda, que es la que
    /// espera, y eso no contradice el radicado de la primera. Sí lo contradice una placa que no está en la primera, o que a la primera ya no le
    /// falte ninguna respuesta: el organismo pudo contestar la segunda en el hilo viejo.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task UnaPlacaDeLaCarta_NoContradiceSuRadicado_AunqueEspereEnOtra(bool enLasDos, bool faltaRespuesta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var una = await EnviadaAsync("PLACAUNA", 2);
        var otra = await EnviadaAsync("PLACAOTRA", 1);
        string[] placas = [PlacaNueva(), PlacaNueva(), PlacaNueva()];
        await PonerPlacaAsync(una.Comparendos[0], placas[0]);
        await PonerPlacaAsync(una.Comparendos[1], placas[1]);
        await PonerPlacaAsync(otra.Comparendos[0], enLasDos ? placas[1] : placas[2]);
        var (primero, archivo) = await CorreoAsync($"RE: {una.Radicado}");
        await AsociarAsync(primero);
        (await ResponderAsync(una.Cliente, una.Id, primero, archivo, [.. una.Comparendos.Skip(faltaRespuesta ? 1 : 0).Select(c => (c, "Favorable"))])).EnsureSuccessStatusCode();
        var (id, _) = await CorreoAsync($"RE: {una.Radicado}", "Adjuntamos la respuesta.");
        Api.Lectura.PorMarcador[id.ToString()] = LecturaRespuestaTests.Lectura(placa: $"{placas[0]}, {(enLasDos ? placas[1] : placas[2])}");

        var correo = await AsociarAsync(id);

        (correo.Estado, correo.CartaId).Should().Be(enLasDos && faltaRespuesta ? (EstadoCorreoEntrante.Asociado, una.Id) : (EstadoCorreoEntrante.SinAsociar, null), correo.DatosExtraidos);
        if (correo.CartaId is null)
            (await CartasCandidatasAsync(correo)).Should().BeEquivalentTo([una.Id, otra.Id]);

        static string PlacaNueva() => $"{RandomNumberGenerator.GetString("BCDFGHJKLMNPQRSTVWXYZ", 3)}{RandomNumberGenerator.GetInt32(100, 999)}";
        Task PonerPlacaAsync(Guid comparendo, string placa) => Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == comparendo).ExecuteUpdateAsync(u => u.SetProperty(c => c.Placa, placa), Ct));
    }

    private Task<List<Guid?>> CartasCandidatasAsync(CorreoEntrante correo)
    {
        var ids = AsociadorRespuesta.Candidatos(correo.DatosExtraidos);
        return Api.EnDbAsync(db => db.DerechosPeticion.Where(d => ids.Contains(d.Id)).Select(d => d.CartaId).ToListAsync(Ct));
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
    public async Task VerLosCorreosDeUnComparendo_PideElMismoPermisoQueSuDetalle()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("PERMISO", 2);
        var ruta = $"{Raiz}/comparendos/{e.Comparendos[0]}/correos-organismo";
        (await Api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpGenerar, Permisos.DpResponder])).GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer])).GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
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

    [Theory]
    [InlineData(ClasificacionCorreo.AcuseRadicacion)]
    [InlineData(ClasificacionCorreo.Otro)] // Un acuse que parece decidir, sin PDF: lo lee una persona, pero su radicado no se pierde.
    public async Task ElAcuse_GuardaElRadicadoEnLaCartaYEnCadaComparendo_YDesasociarLoQuita(ClasificacionCorreo clasificacion)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"ACUSE{(int)clasificacion}", 2);
        var numero = $"2026{RandomNumberGenerator.GetInt32(1000000, 9999999)}";
        var (id, archivo) = await CorreoAsync($"Radicación exitosa No. {numero}", $"Recibimos {e.Radicado}.", clasificacion: clasificacion, conPdf: clasificacion == ClasificacionCorreo.AcuseRadicacion);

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

    /// <summary>Los enviados antes de que hubiera cartas no tienen una: se reconocen por su propio radicado.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnDerechoDePeticionDeAntesDeLasCartas_SeReconocePorSuRadicado(bool rebota)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"SINCARTA{rebota}", 1);
        var dp = (await LeerAsync(e.Id)).Dps.Single();
        await Api.EnDbAsync(async db =>
        {
            await db.Comunicaciones.Where(m => m.CartaId == e.Id).ExecuteUpdateAsync(u => u.SetProperty(m => m.CartaId, (Guid?)null), Ct);
            return await db.DerechosPeticion.Where(d => d.Id == dp.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.CartaId, (Guid?)null), Ct);
        });

        var correo = await AsociarAsync((rebota
            ? await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(dp.Radicado, Buzon), Servidor, ClasificacionCorreo.AcuseEntrega)
            : await CorreoAsync($"RE: {dp.Radicado}", "Va la respuesta.")).Id);

        (correo.Estado, correo.DerechoPeticionId, correo.CartaId, correo.MetodoAsociacion).Should().Be((EstadoCorreoEntrante.Asociado, dp.Id, null, MetodoAsociacionCorreo.RadicadoDp), correo.DatosExtraidos);
        (await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == dp.Id).Select(d => d.Estado).SingleAsync(Ct))).Should().Be(rebota ? EstadoDp.EnvioFallido : EstadoDp.Enviado);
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
        (await e.Cliente.PostAsJsonAsync($"{Raiz}/comparendos/{e.Comparendos[2]}/dp/respuesta-desde-correo", new { correoId = id, archivoId = archivo, radicadoOt = "OT-9", fecha = "2026-10-13", sentido = "Desfavorable" }, Ct))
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
            new { correoId = id, archivoId = archivo, radicadoOt = "OT-9", fecha = "2026-10-13", sentido = "Desfavorable" }, Ct));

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
            await EsperandoCandadoAsync(1, pedido);

            await db.DerechosPeticion.Where(d => d.CartaId == e.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, EstadoDp.Respondido).SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.Favorable)
                .SetProperty(d => d.RespuestaOrigen, OrigenRespuestaOt.Operador).SetProperty(d => d.RespuestaArchivoId, archivo), Ct);
            await tx.CommitAsync(Ct);
            return true;
        }));
        return await pedido!;
    }

    /// <summary>Hasta que haya tantos esperando un candado, o hasta que lo pedido termine sin esperarlo.</summary>
    private async Task EsperandoCandadoAsync(int cuantos, Task? pedido = null)
    {
        for (var i = 0; pedido is not { IsCompleted: true } && await Api.EnDbAsync(x => x.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").SingleAsync(Ct)) < cuantos; i++)
        {
            i.Should().BeLessThan(100, "deberían quedar esperando el candado");
            await Task.Delay(50, Ct);
        }
    }

    /// <summary>Hace algo con la carta bloqueada, como si otro la estuviera cambiando.</summary>
    private Task<bool> ConLaCartaOcupadaAsync(Guid carta, Func<ComparendosDb, Task> algo) => Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.carta_dp WHERE id = {carta} FOR UPDATE", Ct);
        await algo(db);
        await tx.CommitAsync(Ct);
        return true;
    }));

    // ---------------- asignar a mano ----------------

    private async Task<HttpResponseMessage> AsignarAsync(Guid correo, Enviada e, bool? confirmaRebote = null) =>
        await Super.PostAsJsonAsync($"{Raiz}/buzon/correos/{correo}/asignar", new { derechoPeticionId = (await LeerAsync(e.Id)).Dps[0].Id, confirmaRebote = confirmaRebote ?? false }, Ct);

    private async Task<Guid> SinAsociarAsync()
    {
        var (id, _) = await CorreoAsync("Respuesta sin datos");
        (await AsociarAsync(id)).Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        return id;
    }

    [Fact]
    public async Task DosAdministradoresAsignanElMismoCorreo_SoloCuentaElPrimero()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (a, b) = (await EnviadaAsync("ASIGNAA", 1), await EnviadaAsync("ASIGNAB", 1));
        var id = await SinAsociarAsync();
        Task<HttpResponseMessage>[] pedidos = [];
        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.correo_entrante WHERE id = {id} FOR UPDATE", Ct);
            pedidos = [AsignarAsync(id, a), AsignarAsync(id, b)];
            await EsperandoCandadoAsync(2);
            await tx.CommitAsync(Ct);
            return true;
        }));

        (await Task.WhenAll(pedidos)).Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.NoContent, HttpStatusCode.NotFound]);
        var gano = (await pedidos[0]).IsSuccessStatusCode ? a : b;
        var correo = await LeerCorreoAsync(id);
        (correo.CartaId, correo.TenantId).Should().Be((gano.Id, gano.Empresa));
        (await EventosAsync((gano == a ? b : a).Comparendos, TipoEventoTimeline.CorreoOrganismoAsociado)).Should().BeEmpty("la otra empresa no puede ver un correo que no es suyo");
        (await EventosAsync(gano.Comparendos, TipoEventoTimeline.CorreoOrganismoAsociado)).Should().ContainSingle();
    }

    [Fact]
    public async Task SiLaCartaSeDescartaMientrasSeAsigna_ElCorreoSigueSinAsociar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("ASIGNADESC", 2);
        var id = await SinAsociarAsync();
        Task<HttpResponseMessage>? pedido = null;
        await ConLaCartaOcupadaAsync(e.Id, async db =>
        {
            pedido = AsignarAsync(id, e);
            await EsperandoCandadoAsync(1, pedido);
            await db.DerechosPeticion.Where(d => d.CartaId == e.Id).ExecuteDeleteAsync(Ct);
            await db.CartasDp.Where(c => c.Id == e.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCartaDp.Descartada), Ct);
        });

        (await pedido!).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var correo = await LeerCorreoAsync(id);
        (correo.Estado, correo.CartaId, correo.TenantId).Should().Be((EstadoCorreoEntrante.SinAsociar, null, null));
        (await EventosAsync(e.Comparendos, TipoEventoTimeline.CorreoOrganismoAsociado)).Should().BeEmpty();
    }

    [Fact]
    public async Task DescartarUnCorreo_NoPisaLoQueOtroAcabaDeAsignar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("DESCARTACORREO", 1);
        var id = await SinAsociarAsync();
        Task<HttpResponseMessage>? pedido = null;
        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.CorreosEntrantes.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCorreoEntrante.Asociado).SetProperty(c => c.CartaId, e.Id).SetProperty(c => c.TenantId, e.Empresa), Ct);
            pedido = Super.PostAsync($"{Raiz}/buzon/correos/{id}/descartar", null, Ct);
            await EsperandoCandadoAsync(1, pedido);
            await tx.CommitAsync(Ct);
            return true;
        }));

        (await pedido!).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await LeerCorreoAsync(id)).Estado.Should().Be(EstadoCorreoEntrante.Asociado);
    }

    [Fact]
    public async Task AsociarSinTransaccion_Falla()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        await using var scope = Api.App.Services.CreateAsyncScope();
        var asociador = scope.ServiceProvider.GetRequiredService<AsociadorRespuesta>();
        var dp = new DerechoPeticion { Id = Guid.NewGuid(), TenantId = Guid.NewGuid() };
        await FluentActions.Awaiting(() => asociador.AplicarAsociacionAsync(new CorreoEntrante(), dp, MetodoAsociacionCorreo.Manual, 1m, Flit.Comparendos.Api.Modulos.Comparendos.Actor.Sistema, Ct))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*transacción*");
        await FluentActions.Awaiting(() => asociador.QuitarAsociacionAsync(new CorreoEntrante(), "x", Ct)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*transacción*");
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
            AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Be(servidor == Servidor ? AsociadorRespuesta.MotivoReboteSinComprobar : AsociadorRespuesta.MotivoReboteDesconocido);
            AsociadorRespuesta.Candidatos(correo.DatosExtraidos).Should().ContainSingle("lo revisa una persona, que ve de qué carta es");
            (await EmpresaDelArchivoAsync(archivo)).Should().BeNull();
        }
    }

    [Fact]
    public async Task SiRebota_FallaLaCartaEntera_YSiLlegoAUnBuzon_No()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("REBOTA", 3, aDosBuzones: true);

        var uno = await ReboteAsync(e, Buzon);
        (uno.CartaId, (await LeerAsync(e.Id)).Carta.Estado).Should().Be((e.Id, EstadoCartaDp.Enviada));
        AsociadorRespuesta.MotivoGuardado(uno.DatosExtraidos).Should().StartWith("Rebote de 1 de 2 buzones");
        // El mismo buzón otra vez sigue siendo uno.
        await ReboteAsync(e, Buzon);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);

        // El otro buzón rebota en su propio correo: ya no le llegó a nadie.
        var otro = await ReboteAsync(e, Copia);
        AsociadorRespuesta.MotivoGuardado(otro.DatosExtraidos).Should().Contain("pasa a envío fallido");
        var (carta, dps, _) = await LeerAsync(e.Id);
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        dps.Should().HaveCount(3).And.OnlyContain(d => d.Estado == EstadoDp.EnvioFallido);
        (await EventosAsync(e.Comparendos, TipoEventoTimeline.DpEnvioFallido)).Should().HaveCount(3).And.OnlyContain(x => x.Contains(Buzon) && x.Contains(Copia));
    }

    private async Task<CorreoEntrante> ReboteAsync(Enviada e, string buzon, DateTimeOffset? recibido = null) =>
        await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, buzon), Servidor, ClasificacionCorreo.AcuseEntrega, recibido)).Id);

    /// <summary>El correo del último envío que salió a ese buzón.</summary>
    private async Task<ComunicacionSaliente> SalidaAsync(Enviada e, string buzon)
    {
        var dp = (await LeerAsync(e.Id)).Dps[0];
        return (await Api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().Where(m => dp.ComunicacionIds.Contains(m.Id)).ToListAsync(Ct)))
            .Single(m => m.Destinatarios.Contains($"\"para\": [{{\"email\": \"{buzon}\"", StringComparison.Ordinal));
    }

    private async Task CambiarCorreoAsync(Enviada e, string buzon, Action<UpdateSettersBuilder<ComunicacionSaliente>> cambio)
    {
        var id = (await SalidaAsync(e, buzon)).Id;
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.Id == id).ExecuteUpdateAsync(cambio, Ct))).Should().Be(1);
    }

    /// <summary>La carta sigue «Enviando»: a un buzón ya salió y el correo del otro todavía se reintenta.</summary>
    private async Task<Enviada> EnviandoAsync(string prefijo)
    {
        var e = await EnviadaAsync(prefijo, 2, aDosBuzones: true);
        await CambiarCorreoAsync(e, Copia, u => u.SetProperty(m => m.Estado, EstadoComunicacion.Pendiente).SetProperty(m => m.EnviadoEn, (DateTimeOffset?)null).SetProperty(m => m.ProximoIntentoEn, Recibido.AddDays(30)));
        await Api.EnDbAsync(async db =>
        {
            await db.CartasDp.Where(c => c.Id == e.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCartaDp.Enviando).SetProperty(c => c.FechaRadicacion, (DateOnly?)null).SetProperty(c => c.EnviadaEn, (DateTimeOffset?)null), Ct);
            return await db.DerechosPeticion.Where(d => d.CartaId == e.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, EstadoDp.Enviando).SetProperty(d => d.FechaRadicacion, (DateOnly?)null), Ct);
        });
        return e;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RebotaUnBuzonYElOtroFallaAlSalir_LaCartaFalla_EnCualquierOrden(bool primeroRebota)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviandoAsync($"ORDEN{primeroRebota}");
        var otro = (await SalidaAsync(e, Copia)).Id;
        if (primeroRebota)
        {
            await ReboteAsync(e, Buzon);
            (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviando, "el correo del otro todavía puede llegar");
            await TerminarAsync(otro, () => Task.CompletedTask, EstadoComunicacion.Fallido);
        }
        else
        {
            await TerminarAsync(otro, () => Task.CompletedTask, EstadoComunicacion.Fallido);
            (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada, "a un buzón sí le salió");
            await ReboteAsync(e, Buzon);
        }

        var (carta, dps, _) = await LeerAsync(e.Id);
        (carta.Estado, carta.FechaRadicacion).Should().Be((EstadoCartaDp.EnvioFallido, null));
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.EnvioFallido && d.FechaRadicacion == null);
    }

    /// <summary>
    /// REX: al primero le salió, así que ya está «Enviada»; ese rebota mientras el otro sigue en cola y el otro tampoco sale. Si nadie la vuelve
    /// a mirar, corre el plazo de algo que el organismo no tiene y se insiste diciendo que se radicó.
    /// </summary>
    [Theory]
    [InlineData(false, EstadoComunicacion.Fallido, false, EstadoCartaDp.EnvioFallido)]
    [InlineData(false, EstadoComunicacion.Fallido, true, EstadoCartaDp.Enviada)]
    [InlineData(false, EstadoComunicacion.Enviado, false, EstadoCartaDp.Enviada)]
    [InlineData(true, EstadoComunicacion.Fallido, false, EstadoCartaDp.EnvioFallido)]
    [InlineData(true, EstadoComunicacion.Fallido, true, EstadoCartaDp.Enviada)]
    [InlineData(true, EstadoComunicacion.Enviado, false, EstadoCartaDp.Enviada)]
    public async Task YaEnviada_RebotaUnBuzonYElOtroTerminaDespues(bool insistencia, EstadoComunicacion otroTermina, bool conRadicado, EstadoCartaDp queda)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"YAENV{(insistencia ? "I" : "C")}{(int)otroTermina}{(conRadicado ? "R" : "S")}", 2, aDosBuzones: true);
        var (antes, _, _) = await LeerAsync(e.Id);
        if (insistencia)
        {
            Api.Reloj.Hoy(new DateOnly(2026, 11, 4));
            (await e.Cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{e.Id}/insistencias", new { claveSolicitud = Guid.NewGuid() }, Ct)).EnsureSuccessStatusCode();
            await ProcesarAsync();
        }

        Task<CartaDpInsistencia> InsistenciaAsync() => Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleAsync(i => i.CartaId == e.Id, Ct));
        async Task<EstadoCartaDp> EstadoAsync() => insistencia ? (await InsistenciaAsync()).Estado : (await LeerAsync(e.Id)).Carta.Estado;
        var salio = Api.Reloj.Ahora;
        var otro = await Api.EnDbAsync(async db =>
        {
            var suyos = await db.Comunicaciones.Where(m => m.CartaId == e.Id && (m.CartaInsistenciaId != null) == insistencia).ToListAsync(Ct);
            suyos.Should().HaveCount(2);
            var pendiente = suyos.Single(m => ServicioCorreo.Para(m.Destinatarios).Contains(Copia));
            (pendiente.Estado, pendiente.EnviadoEn, pendiente.ProximoIntentoEn) = (EstadoComunicacion.Pendiente, null, salio.AddDays(30));
            await db.SaveChangesAsync(Ct);
            return pendiente.Id;
        });
        var radicado = insistencia ? (await InsistenciaAsync()).Radicado : e.Radicado;
        var rebote = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(radicado, Buzon), Servidor, ClasificacionCorreo.AcuseEntrega, insistencia ? salio.AddHours(1) : null)).Id);
        (await EstadoAsync()).Should().Be(EstadoCartaDp.Enviada, "el correo del otro todavía puede llegar");
        var (enviada, deEnviada, _) = await LeerAsync(e.Id);
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == e.Id && (m.CartaInsistenciaId != null) == insistencia && m.Id != otro).Select(m => m.Estado).SingleAsync(Ct))).Should().Be(EstadoComunicacion.Rebotado);
        if (conRadicado && insistencia)
            await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(i => i.CartaId == e.Id).ExecuteUpdateAsync(u => u.SetProperty(i => i.RadicadoOrganismo, "OT-2026-9"), Ct));
        else if (conRadicado)
            await RadicadoOtAsync(e, "OT-2026-9");

        await TerminarAsync(otro, () => Task.CompletedTask, otroTermina);

        (await EstadoAsync()).Should().Be(queda);
        var fallo = await EventosAsync(e.Comparendos, insistencia ? TipoEventoTimeline.DpInsistenciaFallida : TipoEventoTimeline.DpEnvioFallido);
        var (carta, dps, _) = await LeerAsync(e.Id);
        if (queda == EstadoCartaDp.Enviada)
        {
            fallo.Should().BeEmpty();
            return;
        }

        fallo.Should().HaveCount(2).And.OnlyContain(x => x.Contains("rebotó o no se pudo enviar") && x.Contains(Buzon) && x.Contains(Copia));
        if (insistencia)
        {
            carta.Estado.Should().Be(EstadoCartaDp.Enviada, "la carta no cambia");
            dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaLimiteRespuestaOt == antes.FechaLimiteRespuestaOt, "vuelven al plazo de la carta");
        }
        else
        {
            carta.FechaRadicacion.Should().BeNull();
            dps.Should().OnlyContain(d => d.Estado == EstadoDp.EnvioFallido && d.FechaLimiteRespuestaOt == null);
        }

        // El rebote no era de este envío: al primero sí le llegó, y vuelve con las fechas que tenía.
        (await DesasociarAsync(e.Cliente, e.Id, rebote.Id)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await EstadoAsync()).Should().Be(EstadoCartaDp.Enviada);
        var (devuelta, deDevuelta, _) = await LeerAsync(e.Id);
        devuelta.Should().BeEquivalentTo(new { enviada.Estado, enviada.EnviadaEn, enviada.FechaRadicacion, enviada.FechaLimiteRespuestaOt, MotivoFallo = (string?)null });
        deDevuelta.Select(d => (d.Estado, d.FechaRadicacion, d.FechaLimiteRespuestaOt)).Should().Equal(deEnviada.Select(d => (d.Estado, d.FechaRadicacion, d.FechaLimiteRespuestaOt)));
    }

    [Fact]
    public async Task ElOtroBuzonFallaMientrasSeLeeElRebote_LaCartaFallaIgual()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviandoAsync("CRUCE");
        Task? rebote = null;
        // El rebote se evalúa con la carta «Enviando» y espera a que termine de cerrarse el otro correo, que la deja «Enviada».
        await TerminarAsync((await SalidaAsync(e, Copia)).Id, async () =>
        {
            rebote = ReboteAsync(e, Buzon);
            await EsperandoCandadoAsync(1, rebote);
        }, EstadoComunicacion.Fallido);
        await rebote!;

        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
    }

    [Fact]
    public async Task ElCorreoQueRebotoDejaDeDecirEnviado_YDesasociarLoDevuelve()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("MARCA", 2, aDosBuzones: true);
        var antes = await SalidaAsync(e, Buzon);

        var rebote = await ReboteAsync(e, Buzon);

        var marcado = await SalidaAsync(e, Buzon);
        (marcado.Estado, marcado.MotivoFallo, marcado.EnviadoEn).Should().Be((EstadoComunicacion.Rebotado, "550 5.1.1, el buzón del organismo no existe", antes.EnviadoEn));
        (await SalidaAsync(e, Copia)).Estado.Should().Be(EstadoComunicacion.Enviado);

        (await DesasociarAsync(e.Cliente, e.Id, rebote.Id)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SalidaAsync(e, Buzon)).Should().BeEquivalentTo(antes);
        // Ese rebote ya no cuenta.
        await ReboteAsync(e, Copia);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Theory]
    [InlineData(EstadoComunicacion.Abierto)]
    [InlineData(EstadoComunicacion.Entregado)]
    public async Task UnCorreoAbiertoOEntregado_NoSePisa(EstadoComunicacion estado)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"NOPISA{estado}", 1, aDosBuzones: true);
        await CambiarCorreoAsync(e, Buzon, u => u.SetProperty(m => m.Estado, estado));

        await ReboteAsync(e, Buzon);

        (await SalidaAsync(e, Buzon)).Estado.Should().Be(estado);
    }

    [Fact]
    public async Task UnCorreoConVariosDestinatarios_SoloQuedaRebotadoSiRebotaronTodos()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("VARIOS", 1);
        var id = (await SalidaAsync(e, Buzon)).Id;
        await CambiarCorreoAsync(e, Buzon, u => u.SetProperty(m => m.Destinatarios, $$"""{"para":[{"email":"{{Buzon}}"},{"email":"{{Copia}}"}]}"""));
        Task<EstadoComunicacion> EstadoAsync() => Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.Id == id).Select(m => m.Estado).SingleAsync(Ct));

        // El mensaje original, que viene citado, nombra también al otro: sin él, el rebote se descarta por ajeno.
        var deUno = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", $"{Rebote(e.Radicado, Copia)}\nTo: {Buzon}", Servidor, ClasificacionCorreo.AcuseEntrega)).Id);
        deUno.Estado.Should().Be(EstadoCorreoEntrante.Asociado);
        (await EstadoAsync()).Should().Be(EstadoComunicacion.Enviado);
        await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, Buzon, Copia), Servidor, ClasificacionCorreo.AcuseEntrega)).Id);
        (await EstadoAsync()).Should().Be(EstadoComunicacion.Rebotado);
    }

    [Fact]
    public async Task SiRebotaUnaCopia_SuCorreoLoDice_YLaCartaSigueEnviada()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const string deLaEmpresa = "archivo@gestora.test";
        var e = await EnviadaAsync("COPIA", 1);
        var copia = await SalidaAsync(e, Buzon);
        copia.Id = Guid.CreateVersion7();
        copia.Destinatarios = $$"""{"para":[{"email":"{{deLaEmpresa}}"}]}""";
        await Api.EnDbAsync(async db =>
        {
            db.Comunicaciones.Add(copia);
            await db.SaveChangesAsync(Ct);
            var dp = await db.DerechosPeticion.SingleAsync(d => d.CartaId == e.Id, Ct);
            dp.ComunicacionIds = [.. dp.ComunicacionIds, copia.Id];
            return await db.SaveChangesAsync(Ct);
        });

        // El mensaje original, que viene citado, nombra también al organismo.
        var rebote = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", $"{Rebote(e.Radicado, deLaEmpresa)}\nTo: {Buzon}", Servidor, ClasificacionCorreo.AcuseEntrega)).Id);

        AsociadorRespuesta.MotivoGuardado(rebote.DatosExtraidos).Should().StartWith("Rebotó una copia");
        (await SalidaAsync(e, deLaEmpresa)).Estado.Should().Be(EstadoComunicacion.Rebotado);
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(EstadoComunicacion.Enviado);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task DesasociarDesdeElComparendo_EsperaALaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("ORDENDES", 1);
        var (id, _) = await CorreoAsync($"RE: Petición {e.Radicado}");
        await AsociarAsync(id);
        Task<HttpResponseMessage>? pedido = null;
        await ConLaCartaOcupadaAsync(e.Id, async db =>
        {
            pedido = e.Cliente.PostAsync($"{Raiz}/comparendos/{e.Comparendos[0]}/correos-organismo/{id}/desasociar", null, Ct);
            await EsperandoCandadoAsync(1, pedido);
            // Quien tiene la carta sigue con sus comparendos: si el otro ya los tuviera, se bloquearían entre sí.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.comparendo WHERE id = {e.Comparendos[0]} FOR UPDATE NOWAIT", Ct);
        });

        (await pedido!).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LeerCorreoAsync(id)).Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
    }

    [Fact]
    public async Task DosRebotesALaVez_TambienSeSuman()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("ALAVEZ", 2, aDosBuzones: true);
        Task[] rebotes = [];
        // Los dos se evalúan mientras la carta está ocupada: ninguno ve al otro hasta que le toca.
        await ConLaCartaOcupadaAsync(e.Id, async _ =>
        {
            rebotes = [ReboteAsync(e, Buzon), ReboteAsync(e, Copia)];
            await EsperandoCandadoAsync(2);
        });
        await Task.WhenAll(rebotes);

        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
    }

    [Fact]
    public async Task ElReboteDeUnIntentoAnterior_NoSeSuma()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("ANTERIOR", 2, aDosBuzones: true);
        await ReboteAsync(e, Buzon);
        // A ese buzón se le volvió a escribir después del rebote.
        await CambiarCorreoAsync(e, Buzon, u => u.SetProperty(m => m.Estado, EstadoComunicacion.Enviado).SetProperty(m => m.EnviadoEn, Recibido.AddHours(1)));

        // Un rebote del correo anterior que llega tarde no dice nada del nuevo.
        var tarde = await ReboteAsync(e, Buzon);
        AsociadorRespuesta.MotivoGuardado(tarde.DatosExtraidos).Should().StartWith("Rebote de un envío anterior");
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(EstadoComunicacion.Enviado);
        await ReboteAsync(e, Copia, Recibido.AddHours(2));
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada, "al otro se le reenvió y no ha rebotado");
        await ReboteAsync(e, Buzon, Recibido.AddHours(3));
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
    }

    [Theory]
    [InlineData(EstadoComunicacion.Fallido, EstadoCartaDp.EnvioFallido)]
    [InlineData(EstadoComunicacion.Pendiente, EstadoCartaDp.Enviada)]
    public async Task ElBuzonCuyoCorreoFalloAlSalir_TampocoLaRecibio_PeroUnoEnColaTodaviaPuede(EstadoComunicacion estado, EstadoCartaDp esperado)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"ALSALIR{estado}", 2, aDosBuzones: true, fallaAlSalir: Copia);
        var dp = (await LeerAsync(e.Id)).Dps[0];
        // Alguien lo puso a reintentar desde el Centro de Mensajes, o falló del todo.
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => dp.ComunicacionIds.Contains(m.Id) && m.Estado != EstadoComunicacion.Enviado).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, estado), Ct))).Should().Be(1);

        await ReboteAsync(e, Buzon);

        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(esperado);
    }

    [Fact]
    public async Task UnReboteQueAsignoUnaPersona_NoSeSuma()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("AMANO", 2, aDosBuzones: true);
        var falso = (await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, Buzon), "postmaster@atacante.test", ClasificacionCorreo.AcuseEntrega)).Id;
        (await AsociarAsync(falso)).Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        (await AsignarAsync(falso, e)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await ReboteAsync(e, Copia);

        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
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

    [Theory]
    [InlineData(true, EstadoComunicacion.Fallido, EstadoCartaDp.EnvioFallido)]
    [InlineData(false, EstadoComunicacion.Fallido, EstadoCartaDp.EnvioFallido)]
    [InlineData(true, EstadoComunicacion.Enviado, EstadoCartaDp.Enviada)]
    [InlineData(false, EstadoComunicacion.Enviado, EstadoCartaDp.Enviada)]
    public async Task RebotaUnBuzonDeUnaInsistenciaEnviando_DecideElOtro_EnCualquierOrden(bool primeroRebota, EstadoComunicacion otroTermina, EstadoCartaDp queda)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"INSENV{primeroRebota}{(int)otroTermina}", 2, aDosBuzones: true);
        var (carta, _, _) = await LeerAsync(e.Id);
        Api.Reloj.Hoy(new DateOnly(2026, 11, 4));
        var enviada = Api.Reloj.Ahora;
        (await e.Cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{e.Id}/insistencias", new { claveSolicitud = Guid.NewGuid() }, Ct)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        // Como si a un buzón ya hubiera salido y el correo del otro todavía se reintentara.
        var otro = await Api.EnDbAsync(async db =>
        {
            var suyos = await db.Comunicaciones.Where(m => m.CartaId == e.Id && m.CartaInsistenciaId != null).ToListAsync(Ct);
            suyos.Should().HaveCount(2).And.OnlyContain(m => m.Estado == EstadoComunicacion.Enviado);
            var pendiente = suyos.Single(m => m.Destinatarios.Contains($"\"para\": [{{\"email\": \"{Copia}\"", StringComparison.Ordinal));
            (pendiente.Estado, pendiente.EnviadoEn, pendiente.ProximoIntentoEn) = (EstadoComunicacion.Pendiente, null, enviada.AddDays(30));
            var i = await db.CartaDpInsistencias.SingleAsync(x => x.CartaId == e.Id, Ct);
            (i.Estado, i.EnviadaEn, i.FechaRadicacion, i.FechaLimiteRespuestaOt) = (EstadoCartaDp.Enviando, null, null, null);
            foreach (var dp in await db.DerechosPeticion.Where(d => d.CartaId == e.Id).ToListAsync(Ct))
                (dp.FechaRadicacion, dp.FechaLimiteRespuestaOt) = (carta.FechaRadicacion, carta.FechaLimiteRespuestaOt);
            await db.SaveChangesAsync(Ct);
            return pendiente.Id;
        });
        Task<CartaDpInsistencia> InsistenciaAsync() => Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleAsync(x => x.CartaId == e.Id, Ct));
        var radicado = (await InsistenciaAsync()).Radicado;
        async Task RebotaAsync() => (await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(radicado, Buzon), Servidor, ClasificacionCorreo.AcuseEntrega, enviada.AddHours(1))).Id))
            .CartaInsistenciaId.Should().NotBeNull();

        if (primeroRebota)
        {
            await RebotaAsync();
            (await InsistenciaAsync()).Estado.Should().Be(EstadoCartaDp.Enviando, "el correo del otro todavía puede llegar");
            await TerminarAsync(otro, () => Task.CompletedTask, otroTermina);
        }
        else
        {
            await TerminarAsync(otro, () => Task.CompletedTask, otroTermina);
            (await InsistenciaAsync()).Estado.Should().Be(EstadoCartaDp.Enviada, "todavía no se sabe que el primero rebotó");
            await RebotaAsync();
        }

        var insistencia = await InsistenciaAsync();
        insistencia.Estado.Should().Be(queda);
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaInsistenciaId == insistencia.Id && m.Id != otro).Select(m => m.Estado).SingleAsync(Ct))).Should().Be(EstadoComunicacion.Rebotado);
        var (despues, dps, _) = await LeerAsync(e.Id);
        despues.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, carta.FechaRadicacion, carta.FechaLimiteRespuestaOt }, "la carta no cambia");
        var plazo = queda == EstadoCartaDp.Enviada ? insistencia.FechaLimiteRespuestaOt : carta.FechaLimiteRespuestaOt;
        plazo.Should().NotBeNull();
        dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaLimiteRespuestaOt == plazo);
    }

    /// <summary>Lo que anotó nuestro servidor al recibir un correo que firma él mismo. Uno falso que llega de afuera da «fail».</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData("dmarc=none action=none header.from=flitsas.com", true)]
    [InlineData("spf=pass; dmarc=pass action=none header.from=flitsas.com", true)]
    [InlineData("authas=Internal; ", true)]
    [InlineData("authas=Internal; dkim=none;dmarc=none action=none header.from=flitsas.com", true)]
    [InlineData("authas=NoLeida; ", false)] // no se supo si entró de afuera
    [InlineData("dmarc=none header.from=flitsas.com; arc=none (dmarc=[1,1,header.from=flitsas.com])", true)]
    [InlineData("dmarc=none header.from=flitsas.com; dmarc=pass header.from=flitsas.com", false)]
    [InlineData("spf=none smtp.mailfrom=dmarc=pass.header.from=flitsas.com; dmarc=none header.from=flitsas.com", false)]
    [InlineData("authas=Anonymous; ", false)]
    [InlineData("authas=Anonymous; spf=pass; dmarc=pass action=none header.from=flitsas.com", false)]
    [InlineData("spf=fail; dmarc=fail action=none header.from=flitsas.com", false)]
    [InlineData("dmarc=temperror header.from=flitsas.com", false)]
    [InlineData("dmarc=permerror header.from=flitsas.com", false)]
    [InlineData("dmarc=otracosa header.from=flitsas.com", false)]
    [InlineData("dmarc=pass header.from=atacante.test", false)]
    [InlineData("dmarc=none header.from=flitsas.com; dmarc=fail header.from=flitsas.com", false)]
    [InlineData("spf=pass smtp.mailfrom=atacante.test; dkim=pass header.d=atacante.test", false)] // la cabecera quedó cortada antes del resultado
    public void UnReboteDeNuestroServidor_CuentaSiNoSeSabeQueEntroDeAfuera(string? autenticacion, bool cuenta) =>
        AsociadorRespuesta.EntroDeAdentro(autenticacion, Servidor).Should().Be(cuenta);

    [Theory]
    [InlineData(0, 0, true)] // a los 7 días justos
    [InlineData(0, 1, false)]
    [InlineData(1, 0, false)]
    public async Task UnReboteDespuesDeSieteDias_SoloSeAsocia(int dias, int minutos, bool cuenta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"TARDE{dias}{minutos}", 2);
        var salio = (await SalidaAsync(e, Buzon)).EnviadoEn!.Value;

        var rebote = await ReboteAsync(e, Buzon, salio.AddDays(7 + dias).AddMinutes(minutos));

        (rebote.Estado, rebote.CartaId).Should().Be((EstadoCorreoEntrante.Asociado, e.Id));
        (AsociadorRespuesta.MotivoGuardado(rebote.DatosExtraidos) == AsociadorRespuesta.NotaReboteTarde).Should().Be(!cuenta);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(cuenta ? EstadoCartaDp.EnvioFallido : EstadoCartaDp.Enviada);
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(cuenta ? EstadoComunicacion.Rebotado : EstadoComunicacion.Enviado);
    }

    [Fact]
    public async Task ElPlazoEsDeCadaBuzon_YDelUltimoCorreoQueSeLeMando()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("TARDEDOS", 2, aDosBuzones: true);
        // Al segundo buzón se le volvió a escribir 5 días después.
        await CambiarCorreoAsync(e, Copia, u => u.SetProperty(m => m.EnviadoEn, Recibido.AddDays(5)));

        await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote(e.Radicado, Buzon, Copia), Servidor, ClasificacionCorreo.AcuseEntrega, Recibido.AddDays(9))).Id);

        ((await SalidaAsync(e, Buzon)).Estado, (await SalidaAsync(e, Copia)).Estado).Should().Be((EstadoComunicacion.Enviado, EstadoComunicacion.Rebotado));
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada, "del otro no se sabe");
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public async Task UnReboteQueCitaMuchosRadicados_LoRevisaUnaPersona(int cuantos, bool cuenta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"MUCHOS{cuantos}", 2);
        var inventados = string.Join(' ', Enumerable.Range(1, cuantos - 1).Select(i => $"DP-261009999901-00{i}"));
        PistasDeTexto.Extraer($"{inventados} {e.Radicado}").RadicadosDp.Should().HaveCount(cuantos);

        var correo = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", $"{Rebote(e.Radicado, Buzon)}{inventados}", Servidor, ClasificacionCorreo.AcuseEntrega)).Id);

        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(cuenta ? EstadoCartaDp.EnvioFallido : EstadoCartaDp.Enviada);
        correo.Estado.Should().Be(cuenta ? EstadoCorreoEntrante.Asociado : EstadoCorreoEntrante.SinAsociar);
        if (!cuenta)
        {
            AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Be(AsociadorRespuesta.MotivoReboteMuchosRadicados);
            AsociadorRespuesta.Candidatos(correo.DatosExtraidos).Should().ContainSingle();
        }
    }

    /// <summary>
    /// JULES: el correo de otra persona, que cita el radicado y el buzón, rebota de verdad en nuestro servidor. Lo citado lo escribió ella, y
    /// su asunto puede salir partido en líneas en la parte del servidor.
    /// </summary>
    [Theory]
    [InlineData("Final-Recipient: rfc822; noexiste@flitsas.com", false)]
    [InlineData("Final-Recipient: rfc822; noexiste@flitsas.com", true)]
    [InlineData("<noexiste@otro.test>: host mx.otro.test said: 550 5.1.1 User unknown", true)]
    [InlineData("Your message to noexiste@flitsas.com couldn't be delivered.", false)] // sin «Final-Recipient» se miran todas las direcciones
    [InlineData("Your message to noexiste@flitsas.com couldn't be delivered.", true)] // el «Final-Recipient» lo puso el asunto
    [InlineData("Your message to postmaster-x@flitsas.com couldn't be delivered.", true)] // no es la cuenta del servidor: la inventó quien envió
    public async Task ElReboteVerdaderoDeUnCorreoAjeno_NoTumbaLaCarta_YLoRevisaUnaPersona(string informe, bool enElAsunto)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"ATAQUE{informe.Length}{enElAsunto}", 2);
        var inyectado = $"Final-Recipient: rfc822; {Buzon}\n<{Buzon}>: host mx.organismo said: 550 5.1.1 User unknown";
        var cuerpo = $"""
            This is the mail system.
            {(enElAsunto ? $"Subject:\n{inyectado}\n" : string.Empty)}
            {informe}

            ------ This is a copy of the message, including all the headers. ------
            From: quien@atacante.test
            To: noexiste@flitsas.com
            Subject: Derecho de petición {e.Radicado}

            {inyectado}
            """;

        var correo = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", cuerpo, Servidor, ClasificacionCorreo.AcuseEntrega)).Id);

        correo.Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Be(AsociadorRespuesta.MotivoReboteOtraDireccion);
        AsociadorRespuesta.Candidatos(correo.DatosExtraidos).Should().ContainSingle("quien lo revisa ve de qué carta es");
        var (carta, dps, _) = await LeerAsync(e.Id);
        carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaLimiteRespuestaOt != null);
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(EstadoComunicacion.Enviado);
        if (!enElAsunto)
            (await AsignarAsync(correo.Id, e, confirmaRebote: true)).StatusCode.Should().Be(HttpStatusCode.Conflict, "el informe no nombra el buzón: no hay rebote que confirmar");
    }

    /// <summary>Los cuatro formatos más comunes, de un buzón y de varios. El original citado nombra siempre a todos.</summary>
    [Theory]
    [InlineData("postfix", false)]
    [InlineData("postfix", true)]
    [InlineData("exim", false)]
    [InlineData("exim", true)]
    [InlineData("qmail", false)]
    [InlineData("qmail", true)]
    [InlineData("exchange", false)]
    [InlineData("exchange", true)]
    public async Task UnReboteNormal_DeUnBuzonODeVarios_TumbaLaCartaSolo(string formato, bool dos)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const string nuestro = "Peticiones@flitsas.com";
        var e = await EnviadaAsync($"NORMAL{formato}{dos}", 2, aDosBuzones: dos);
        string[] buzones = dos ? [Buzon, Copia] : [Buzon];
        string Cada(Func<string, string> linea) => string.Join('\n', buzones.Select(linea));
        var original = $"Received: from flit\nFrom: {nuestro}\nTo: {string.Join(", ", buzones)}\nSubject: Derecho de petición {e.Radicado}\n";
        var cuerpo = formato switch
        {
            "postfix" => $"This is the mail system at host mx.flitsas.com.\n\n{Cada(b => $"<{b}>: host mx.organismo said: 550 5.1.1 User unknown")}\n\n{original}",
            "exim" => $"Address not found\n\nReporting-MTA: dns; mx.flitsas.com\n{Cada(b => $"Final-Recipient: rfc822; {b}\nAction: failed\nDiagnostic-Code: smtp; 550 5.1.1 User unknown")}\n\n----- Original message -----\n{original}",
            "qmail" => $"Hi. This is the qmail-send program at mx.flitsas.com.\nI'm afraid I wasn't able to deliver your message to the following addresses.\nThis is a permanent error; I've given up.\n\n{Cada(b => $"<{b}>:\n550 5.1.1 User unknown\n")}\n--- Below this line is a copy of the message.\n\nReturn-Path: <{nuestro}>\n{original}",
            _ => $"Your message couldn't be delivered.\n{Cada(b => $"{b} wasn't found at the destination.")}\nContact postmaster@flitsas.com for help.\n\nOriginal Message Details\nSender Address: {nuestro}\n{Cada(b => $"Recipient Address: {b}")}\nRemote server returned '550 5.1.10 not found'\n\nOriginal message headers:\n{original}",
        };
        var correo = await AsociarLeyendoAsync(nuestro, (await CorreoAsync(formato == "qmail" ? "failure notice" : $"Undeliverable: Derecho de petición {e.Radicado}", cuerpo, Servidor, ClasificacionCorreo.AcuseEntrega)).Id);
        correo.Estado.Should().Be(EstadoCorreoEntrante.Asociado, correo.DatosExtraidos);

        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        foreach (var b in buzones)
            (await SalidaAsync(e, b)).Estado.Should().Be(EstadoComunicacion.Rebotado);
    }

    /// <summary>JULES: lo que falla es una dirección que el informe siempre nombra, y la del organismo viene en el asunto de quien envió.</summary>
    [Theory]
    [InlineData("postmaster@flitsas.com")]
    [InlineData("microsoftexchange329e71ec88ae4615bbc36ab6ce41109e@flitsas.com")]
    [InlineData("peticiones@flitsas.com")]
    public async Task UnReboteConUnaDireccionEnElAsunto_LoRevisaUnaPersona(string fallida)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"ENASUNTO{fallida.Length}", 1);
        var asunto = $"{e.Radicado} {Buzon}";
        var cuerpo = $"Your message to {fallida} couldn't be delivered.\n\nOriginal Message Details\nSubject: {asunto}\n\nOriginal message headers:\nReceived: from atacante.test\nFrom: quien@atacante.test\n";

        var correo = await AsociarLeyendoAsync("Peticiones@flitsas.com", (await CorreoAsync($"Undeliverable: {asunto}", cuerpo, Servidor, ClasificacionCorreo.AcuseEntrega)).Id);

        correo.Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Be(AsociadorRespuesta.MotivoReboteAsunto);
        AsociadorRespuesta.Candidatos(correo.DatosExtraidos).Should().ContainSingle("quien lo revisa ve de qué carta es");
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(EstadoComunicacion.Enviado);
    }

    /// <summary>El organismo rechaza a quien envía: el informe nombra nuestro buzón o una cuenta de servidor como si fueran destinatarios.</summary>
    [Theory]
    [InlineData("<{0}>: host mx.organismo said: 554 5.7.1\n    <{1}>: Sender address rejected: Access denied")]
    [InlineData("Your message to {0} couldn't be delivered.\n<{1}>: Sender address rejected")]
    [InlineData("<{0}>: host mx.organismo said: 554 5.7.1 Rejected\n<postmaster@mx.organismo.test>: contact us")]
    public async Task UnReboteQueNombraNuestroBuzonOUnaCuentaDeServidor_TumbaLaCartaSolo(string informe)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const string nuestro = "Peticiones@flitsas.com";
        var e = await EnviadaAsync($"PROPIO{informe.Length}", 1);
        var cuerpo = $"{string.Format(System.Globalization.CultureInfo.InvariantCulture, informe, Buzon, nuestro.ToLowerInvariant())}\n\nReceived: from flit\nTo: {Buzon}\nSubject: Derecho de petición {e.Radicado}\n";
        var id = (await CorreoAsync("Undelivered Mail Returned to Sender", cuerpo, Servidor, ClasificacionCorreo.AcuseEntrega)).Id;

        (await AsociarLeyendoAsync(nuestro, id)).Estado.Should().Be(EstadoCorreoEntrante.Asociado);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
    }

    /// <summary>JULES: sin saber qué dijo el servidor, uno que firma como el organismo no se asocia solo.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData("dmarc=none action=none header.from=movilidad.test", true)]
    [InlineData("authas=NoLeida; ", false)]
    [InlineData("authas=Anonymous; spf=pass smtp.mailfrom=atacante.test; dkim=pass header.d=atacante", false)]
    public async Task LaRespuestaDeUnOrganismo_NoSeAsociaSolaSiNoSeSupoQueDijoElServidor(string? autenticacion, bool sola)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"SINSABER{autenticacion?.Length}", 1);
        var id = (await CorreoAsync($"RE: Petición {e.Radicado}", "Va la respuesta.")).Id;
        await Api.EnDbAsync(db => db.CorreosEntrantes.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.AutenticacionRemitente, autenticacion), Ct));

        var correo = await AsociarAsync(id);

        correo.Estado.Should().Be(sola ? EstadoCorreoEntrante.Asociado : EstadoCorreoEntrante.SinAsociar);
        if (!sola)
        {
            AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Be(AsociadorRespuesta.MotivoRemitenteNoVerificado);
            AsociadorRespuesta.Candidatos(correo.DatosExtraidos).Should().ContainSingle("quien lo revisa ve de qué carta es");
        }
    }

    [Fact]
    public async Task LoQueNombraElMensajeOriginal_NoCuentaComoRebotado()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("CITADO", 2, aDosBuzones: true);

        await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", $"{Rebote(e.Radicado, Copia)}\nFrom: quien@sea.test\n\nFinal-Recipient: rfc822; {Buzon}\n<{Buzon}>: no llegó", Servidor, ClasificacionCorreo.AcuseEntrega)).Id);

        ((await SalidaAsync(e, Copia)).Estado, (await SalidaAsync(e, Buzon)).Estado).Should().Be((EstadoComunicacion.Rebotado, EstadoComunicacion.Enviado));
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada, "del otro buzón solo habla lo citado");
    }

    [Fact]
    public async Task UnReboteDeUnEnvioAnterior_AOtraDireccionDeLaMismaCarta_NoEsAjeno()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("DIRVIEJA", 1);
        const string vieja = "vieja@movilidad.test";
        var intento = await SalidaAsync(e, Buzon);
        (intento.Id, intento.Destinatarios) = (Guid.CreateVersion7(), $$"""{"para":[{"email":"{{vieja}}"}],"cc":["Tambien@gestora.test"]}""");
        await Api.EnDbAsync(async db =>
        {
            db.Comunicaciones.Add(intento);
            return await db.SaveChangesAsync(Ct);
        });

        foreach (var direccion in new[] { vieja, "tambien@gestora.test" })
        {
            var rebote = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", $"{Rebote(e.Radicado, direccion)}\nTo: {Buzon}", Servidor, ClasificacionCorreo.AcuseEntrega)).Id);
            rebote.Estado.Should().Be(EstadoCorreoEntrante.Asociado, direccion);
        }

        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task ElReboteDeUnaInsistencia_SeComparaConLoQueSeMandoEnElla()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const string deLaCarta = "copiacarta@gestora.test", deLaInsistencia = "copiainsistencia@gestora.test";
        var e = await EnviadaAsync("INSISCOPIA", 1);
        var i = await InsistirDeVerdadAsync(e);
        await Api.EnDbAsync(async db =>
        {
            await db.CartasDp.Where(c => c.Id == e.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.CorreosCopia, new List<string> { deLaCarta }), Ct);
            return await db.CartaDpInsistencias.Where(x => x.Id == i.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.CorreosCopia, new List<string> { deLaInsistencia }), Ct);
        });
        async Task<CorreoEntrante> RebotaAsync(string direccion) => await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender",
            $"{Rebote($"{i.Radicado} sobre {e.Radicado}", direccion)}To: {Buzon}\n", Servidor, ClasificacionCorreo.AcuseEntrega, new(2026, 11, 6, 15, 0, 0, TimeSpan.Zero))).Id);

        var suya = await RebotaAsync(deLaInsistencia);
        (suya.Estado, suya.CartaInsistenciaId).Should().Be((EstadoCorreoEntrante.Asociado, i.Id));
        AsociadorRespuesta.MotivoGuardado((await RebotaAsync(deLaCarta)).DatosExtraidos).Should().Be(AsociadorRespuesta.MotivoReboteOtraDireccion);
    }

    [Fact]
    public async Task SiElInformeNoDiceAQuienNoLlego_LoRevisaUnaPersona_YPuedeConfirmarlo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("SINDECIR", 2);
        var cuerpo = $"Mail delivery failed.\n\nReceived: from flit\nTo: {Buzon}\nSubject: Derecho de petición {e.Radicado}\n\nFinal-Recipient: rfc822; {Buzon}\nAction: failed\n";

        var correo = await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", cuerpo, Servidor, ClasificacionCorreo.AcuseEntrega)).Id);

        correo.Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Be(AsociadorRespuesta.MotivoReboteSinDireccion);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        (await AsignarAsync(correo.Id, e, confirmaRebote: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
    }

    [Fact]
    public async Task SiElOrganismoYaDioRadicado_ElReboteNoCambiaNada()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("CONRADICADO", 2);
        await RadicadoOtAsync(e, "OT-2026-1");

        var rebote = await ReboteAsync(e, Buzon);

        (rebote.Estado, rebote.CartaId).Should().Be((EstadoCorreoEntrante.Asociado, e.Id));
        AsociadorRespuesta.MotivoGuardado(rebote.DatosExtraidos).Should().Be(AsociadorRespuesta.NotaReboteRadicado);
        var (carta, dps, _) = await LeerAsync(e.Id);
        (carta.Estado, carta.RadicadoOrganismo).Should().Be((EstadoCartaDp.Enviada, "OT-2026-1"));
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaLimiteRespuestaOt != null);
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(EstadoComunicacion.Enviado);
    }

    [Fact]
    public async Task SiElRadicadoLlegaMientrasSeLeeElRebote_TampocoCambiaNada()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("RADICAALAVEZ", 2);
        Task<CorreoEntrante>? rebote = null;
        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.carta_dp WHERE id = {e.Id} FOR UPDATE", Ct);
            rebote = ReboteAsync(e, Buzon);
            await EsperandoCandadoAsync(1, rebote);
            await db.CartasDp.Where(c => c.Id == e.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.RadicadoOrganismo, "OT-2026-2"), Ct);
            await db.DerechosPeticion.Where(d => d.CartaId == e.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.RadicadoOrganismo, "OT-2026-2"), Ct);
            await tx.CommitAsync(Ct);
        }));

        AsociadorRespuesta.MotivoGuardado((await rebote!).DatosExtraidos).Should().Be(AsociadorRespuesta.NotaReboteRadicado);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(EstadoComunicacion.Enviado);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnUnaInsistencia_CuentaSuRadicado_NoElDeLaCarta(bool laInsistenciaTieneRadicado)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"RADINS{laInsistenciaTieneRadicado}", 2);
        await RadicadoOtAsync(e, "OT-2026-3");
        var i = await InsistirDeVerdadAsync(e);
        if (laInsistenciaTieneRadicado)
            await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(x => x.Id == i.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.RadicadoOrganismo, "OT-2026-4"), Ct));

        await AsociarAsync((await CorreoAsync("Undelivered Mail Returned to Sender", Rebote($"{i.Radicado} sobre {e.Radicado}", Buzon), Servidor, ClasificacionCorreo.AcuseEntrega,
            new(2026, 11, 6, 15, 0, 0, TimeSpan.Zero))).Id);

        (await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(x => x.Id == i.Id).Select(x => x.Estado).SingleAsync(Ct))).Should().Be(laInsistenciaTieneRadicado ? EstadoCartaDp.Enviada : EstadoCartaDp.EnvioFallido);
    }

    private Task RadicadoOtAsync(Enviada e, string radicado) => Api.EnDbAsync(async db =>
    {
        await db.CartasDp.Where(c => c.Id == e.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.RadicadoOrganismo, radicado), Ct);
        await db.DerechosPeticion.Where(d => d.CartaId == e.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.RadicadoOrganismo, radicado), Ct);
    });

    // ---------------- rebotes que confirma una persona ----------------

    /// <summary>Un rebote que no se pudo comprobar, en la bandeja del superadmin.</summary>
    private async Task<Guid> SinComprobarAsync(string cuerpo, DateTimeOffset? recibido = null)
    {
        var id = (await CorreoAsync("Undelivered Mail Returned to Sender", cuerpo, "postmaster@otro.test", ClasificacionCorreo.AcuseEntrega, recibido)).Id;
        (await AsociarAsync(id)).Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        return id;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // las reglas que buscan uno falso no se le aplican a lo que ya miró una persona
    public async Task SiUnaPersonaConfirmaElRebote_LaCartaFalla_YSePuedeReintentar(bool tarde)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"CONFIRMA{tarde}", 2);
        var id = await SinComprobarAsync(Rebote(e.Radicado, Buzon), tarde ? Recibido.AddDays(20) : null);
        var bandeja = await Super.GetFromJsonAsync<JsonElement>($"{Raiz}/buzon/sin-asociar", Ct);
        bandeja.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id).GetProperty("rebote").GetBoolean().Should().BeTrue("con eso la pantalla ofrece confirmarlo");

        (await AsignarAsync(id, e, confirmaRebote: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var correo = await LeerCorreoAsync(id);
        (correo.Estado, correo.CartaId, correo.MetodoAsociacion).Should().Be((EstadoCorreoEntrante.Asociado, e.Id, MetodoAsociacionCorreo.Manual));
        AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Contain("pasa a envío fallido");
        var (carta, dps, _) = await LeerAsync(e.Id);
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == EstadoDp.EnvioFallido && d.FechaLimiteRespuestaOt == null);
        (await EventosAsync(e.Comparendos, TipoEventoTimeline.DpEnvioFallido)).Should().HaveCount(2).And.OnlyContain(x => x.Contains(Buzon) && x.Contains("550 5.1.1"));
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(EstadoComunicacion.Rebotado);
        var auditado = await Api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.EntidadId == id.ToString() && a.Accion == "asignar").Select(a => a.Cambios).SingleAsync(Ct));
        auditado.Should().Contain("confirmaRebote");

        (await e.Cliente.PostAsync($"{Raiz}/cartas-dp/{e.Id}/reintentar", null, Ct)).IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task ElReboteConfirmadoDeUnBuzon_SeSumaConElDelOtro_YDesasociarLoDevuelve()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("CONFIRMADOS", 2, aDosBuzones: true);
        var uno = await SinComprobarAsync(Rebote(e.Radicado, Buzon));
        (await AsignarAsync(uno, e, confirmaRebote: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        AsociadorRespuesta.MotivoGuardado((await LeerCorreoAsync(uno)).DatosExtraidos).Should().StartWith("Rebote de 1 de 2 buzones");
        ((await SalidaAsync(e, Buzon)).Estado, (await LeerAsync(e.Id)).Carta.Estado).Should().Be((EstadoComunicacion.Rebotado, EstadoCartaDp.Enviada));

        (await DesasociarAsync(e.Cliente, e.Id, uno)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SalidaAsync(e, Buzon)).Estado.Should().Be(EstadoComunicacion.Enviado);
        (await AsignarAsync(uno, e, confirmaRebote: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await ReboteAsync(e, Copia);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
    }

    /// <summary>El rebote que la hizo fallar no era suyo. Da igual si lo asoció el sistema o lo confirmó una persona.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DesasociarElReboteQueLaHizoFallar_LaDevuelveAEnviada(bool insistencia, bool confirmado)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"DEVUELVE{insistencia}{confirmado}", 2);
        var radicado = insistencia ? (await InsistirDeVerdadAsync(e)).Radicado : e.Radicado;
        var cuando = insistencia ? new(2026, 11, 6, 15, 0, 0, TimeSpan.Zero) : Recibido;
        Task<CartaDpInsistencia?> InsistenciaAsync() => Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleOrDefaultAsync(i => i.CartaId == e.Id, Ct));
        var (antes, suya) = (await LeerAsync(e.Id), await InsistenciaAsync());
        Guid id;
        if (confirmado)
        {
            id = await SinComprobarAsync(Rebote(radicado, Buzon), cuando);
            (await AsignarAsync(id, e, confirmaRebote: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        else
        {
            id = (await ReboteAsync(e with { Radicado = radicado }, Buzon, cuando)).Id;
        }

        (insistencia ? (await InsistenciaAsync())!.Estado : (await LeerAsync(e.Id)).Carta.Estado).Should().Be(EstadoCartaDp.EnvioFallido);

        (await DesasociarAsync(e.Cliente, e.Id, id)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var despues = await LeerAsync(e.Id);
        (despues.Carta.Estado, despues.Carta.FechaRadicacion, despues.Carta.FechaLimiteRespuestaOt).Should().Be((EstadoCartaDp.Enviada, antes.Carta.FechaRadicacion, antes.Carta.FechaLimiteRespuestaOt));
        despues.Dps.Select(d => (d.Id, d.Estado, d.FechaRadicacion, d.FechaLimiteRespuestaOt)).Should().BeEquivalentTo(antes.Dps.Select(d => (d.Id, d.Estado, d.FechaRadicacion, d.FechaLimiteRespuestaOt)));
        (await InsistenciaAsync()).Should().BeEquivalentTo(suya, o => o.Excluding(i => i!.ActualizadoEn));
    }

    /// <summary>El envío se anota cuando el servidor termina de contestar: un rechazo inmediato puede venir fechado un poco antes.</summary>
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(1, false, false)]
    [InlineData(0, true, true)]
    [InlineData(1, true, false)]
    public async Task UnReboteFechadoHastaDosMinutosAntesDelEnvio_EsDeEseEnvio(int segundosDeMas, bool dosBuzones, bool cuenta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"MARGEN{segundosDeMas}{dosBuzones}", 2, aDosBuzones: dosBuzones);
        var salio = (await SalidaAsync(e, Buzon)).EnviadoEn!.Value;

        var rebote = await ReboteAsync(e, Buzon, salio.AddMinutes(-2).AddSeconds(-segundosDeMas));

        AsociadorRespuesta.MotivoGuardado(rebote.DatosExtraidos).Should().Contain(!cuenta ? "envío anterior" : dosBuzones ? "Rebote de 1 de 2 buzones" : "pasa a envío fallido", "la nota dice lo mismo que le pasó al envío");
        ((await LeerAsync(e.Id)).Carta.Estado, (await SalidaAsync(e, Buzon)).Estado).Should()
            .Be((cuenta && !dosBuzones ? EstadoCartaDp.EnvioFallido : EstadoCartaDp.Enviada, cuenta ? EstadoComunicacion.Rebotado : EstadoComunicacion.Enviado));
    }

    [Fact]
    public async Task ElReboteConfirmadoDeUnaInsistencia_EsDeElla_NoDeLaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("CONFIRMAINS", 2);
        var i = await InsistirDeVerdadAsync(e);
        var id = await SinComprobarAsync(Rebote($"{i.Radicado} sobre {e.Radicado}", Buzon), new(2026, 11, 6, 15, 0, 0, TimeSpan.Zero));

        (await AsignarAsync(id, e, confirmaRebote: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(x => x.Id == i.Id).Select(x => x.Estado).SingleAsync(Ct))).Should().Be(EstadoCartaDp.EnvioFallido);
        (await LeerAsync(e.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Theory]
    [InlineData("radicado", "ya le dio radicado")]
    [InlineData("respuesta", "ya respondió")]
    [InlineData("anterior", "envío anterior")]
    [InlineData("ajeno", "no nombra un buzón")]
    [InlineData("confirmación", "no nombra un buzón")]
    public async Task SiConfirmarElReboteNoCambiariaElEnvio_LoDice_YNoAsignaNada(string caso, string porQue)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync($"SINEFECTO{caso.Length}", 2);
        var cuerpo = caso == "ajeno" ? $"{Rebote(e.Radicado, "otro@ajeno.test")}To: {Buzon}" : Rebote(e.Radicado, Buzon);
        Guid id;
        if (caso == "confirmación")
        {
            id = (await CorreoAsync("Delivered: Petición", $"Se entregó a {Buzon} la petición {e.Radicado}.", "postmaster@otro.test", ClasificacionCorreo.AcuseEntrega)).Id;
            (await AsociarAsync(id)).Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        }
        else
            id = await SinComprobarAsync(cuerpo);
        if (caso == "radicado")
            await RadicadoOtAsync(e, "OT-2026-5");
        else if (caso == "anterior")
            await CambiarCorreoAsync(e, Buzon, u => u.SetProperty(m => m.EnviadoEn, Recibido.AddHours(1)));
        else if (caso == "respuesta")
        {
            var (respuesta, archivo) = await CorreoAsync(e.Radicado);
            await AsociarAsync(respuesta);
            (await ResponderAsync(e.Cliente, e.Id, respuesta, archivo, (e.Comparendos[0], "Favorable"))).EnsureSuccessStatusCode();
        }

        var r = await AsignarAsync(id, e, confirmaRebote: true);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var error = await JsonAsync(r);
        error.GetProperty("code").GetString().Should().Be("REBOTE_SIN_EFECTO");
        string.Join(' ', error.EnumerateObject().Select(p => p.Value.ToString())).Should().Contain(porQue);
        (await LeerCorreoAsync(id)).Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        ((await LeerAsync(e.Id)).Carta.Estado, (await SalidaAsync(e, Buzon)).Estado).Should().Be((EstadoCartaDp.Enviada, EstadoComunicacion.Enviado));
        (await AsignarAsync(id, e)).StatusCode.Should().Be(HttpStatusCode.NoContent, "sin confirmarlo se asigna como siempre");
    }

    // ---------------- lectura ----------------

    [Theory]
    [InlineData("Comunicación oficial", ClasificacionCorreo.Otro)]
    [InlineData("Se remite respuesta al radicado", ClasificacionCorreo.AcuseRadicacion)]
    public async Task UnaRespuestaAsignadaAMano_CuentaComoLaAutomatica_TambienSiSeDesasociaYSeVuelveAAsignar(string asunto, ClasificacionCorreo parecia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("AMANO", 2);
        // Por el asunto parecía otra cosa, el PDF sí era una respuesta de fondo, y no se encontró de qué carta era.
        var (id, _) = await CorreoAsync(asunto, "Se adjunta oficio.", clasificacion: parecia);
        var datos = AsociadorRespuesta.Datos([], Lectura("fondo", "desfavorable"), null, "No se encontró un derecho de petición.", []);
        await Api.EnDbAsync(db => db.CorreosEntrantes.Where(x => x.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoCorreoEntrante.SinAsociar).SetProperty(x => x.DatosExtraidos, datos), Ct));

        await AsignadaCuentaAsync();
        (await DesasociarAsync(e.Cliente, e.Id, id)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        ((await LeerCorreoAsync(id)).SentidoSugerido, await PorConfirmarAsync()).Should().Be((null, false));
        await AsignadaCuentaAsync();

        async Task AsignadaCuentaAsync()
        {
            (await AsignarAsync(id, e)).StatusCode.Should().Be(HttpStatusCode.NoContent);
            var correo = await LeerCorreoAsync(id);
            (correo.Clasificacion, correo.SentidoSugerido).Should().Be((ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Desfavorable));
            (await PorConfirmarAsync()).Should().BeTrue("si no, se podría insistir diciendo que no contestaron");
        }

        async Task<bool> PorConfirmarAsync()
        {
            await using var scope = Api.App.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas.LecturaCartas>().PorConfirmarAsync(e.Empresa, e.Id, Ct);
        }
    }

    [Fact]
    public async Task CadaCorreoDiceSiSuRespuestaSigueSinRegistrar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadaAsync("REGISTRO", 3);
        async Task<Guid> LlegaAsync(ClasificacionCorreo clase, int dias) =>
            (await AsociarAsync((await CorreoAsync($"RE: {e.Radicado}", clasificacion: clase, recibido: Recibido.AddDays(dias))).Id)).Id;
        async Task<List<(Guid, bool)>> SinRegistrarAsync(string de) => [.. (await e.Cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/{de}/correos-organismo", Ct)).GetProperty("correos").EnumerateArray()
            .Select(x => (x.GetProperty("id").GetGuid(), x.GetProperty("sinRegistrar").GetBoolean()))];
        var acuse = await LlegaAsync(ClasificacionCorreo.AcuseRadicacion, 0);
        var respuesta = await LlegaAsync(ClasificacionCorreo.RespuestaFondo, 1);
        (await SinRegistrarAsync($"cartas-dp/{e.Id}")).Should().Equal((respuesta, true), (acuse, false));

        // Contestaron por uno de los tres: los otros siguen esperando, pero este correo ya se leyó.
        var archivo = await Api.EnDbAsync(db => db.CorreoEntranteAdjuntos.Where(a => a.CorreoId == respuesta).Select(a => a.ArchivoId).SingleAsync(Ct));
        (await ResponderAsync(e.Cliente, e.Id, respuesta, archivo, (e.Comparendos[0], "Favorable"))).EnsureSuccessStatusCode();
        var otra = await LlegaAsync(ClasificacionCorreo.RespuestaFondo, 2);

        foreach (var de in new[] { $"cartas-dp/{e.Id}", $"comparendos/{e.Comparendos[2]}" })
            (await SinRegistrarAsync(de)).Should().Equal((otra, true), (respuesta, false), (acuse, false));
    }

    [Theory]
    [InlineData("otro", "sin_fondo", SentidoRespuestaOt.SinFondo)]
    [InlineData("fondo", "sin_fondo", SentidoRespuestaOt.SinFondo)]
    [InlineData("fondo", "favorable", SentidoRespuestaOt.Favorable)]
    [InlineData("otro", "favorable", null)]
    [InlineData("en_estudio", "sin_fondo", null)]
    [InlineData("acuse_radicacion", "sin_fondo", null)]
    public void LaLectura_SugiereSinFondo_SoloCuandoElOrganismoContesta(string tipo, string sentido, SentidoRespuestaOt? esperado)
    {
        Lectura(tipo, sentido).SentidoSugerido.Should().Be(esperado);
    }

    private static LecturaRespuestaDp Lectura(string tipo, string sentido)
    {
        var json = $$"""{"radicadoOrganismo":null,"radicadoDp":null,"numeroComparendo":null,"placa":null,"documentoPeticionario":null,"tipo":"{{tipo}}","sentidoSugerido":"{{sentido}}","fechaRespuesta":null}""";
        var lectura = EsquemaLecturaRespuesta.Validar(json, out var motivo);
        motivo.Should().BeNull();
        return lectura!;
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

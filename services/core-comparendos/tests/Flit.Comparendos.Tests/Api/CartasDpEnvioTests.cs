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

/// <summary>Correo y compositor de mentira: qué se les pidió y qué responden. Así las pruebas no dependen del PDF de verdad (S2.2).</summary>
public sealed class ApiConCartas : ApiConFuente
{
    public ConcurrentQueue<CorreoParaEnviar> Enviados { get; } = new();

    /// <summary>Buzones que fallan; con <c>REBOTE</c>, que no existen.</summary>
    public ConcurrentDictionary<string, string> Fallan { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentQueue<SolicitudCarta> Armadas { get; } = new();

    /// <summary>Lo que pasa mientras se arma el PDF, por radicado.</summary>
    public ConcurrentDictionary<string, Func<Task>> AlArmar { get; } = new();

    /// <summary>Radicados que se arman con el compositor de verdad.</summary>
    public ConcurrentDictionary<string, bool> DeVerdad { get; } = new();

    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.AddScoped<IEnvioCorreo>(_ => new Envio(this));
        services.AddScoped<ICompositorCarta>(s => new Compositor(this, s.GetRequiredService<ITextosDp>(), ActivatorUtilities.CreateInstance<CompositorCarta>(s)));
    }

    private sealed class Envio(ApiConCartas api) : IEnvioCorreo
    {
        public Task<ResultadoEnvioCorreo> EnviarAsync(Guid? tenantId, CorreoParaEnviar correo, CancellationToken ct)
        {
            if (api.Fallan.TryGetValue(correo.DestinatarioEmail, out var r))
                return Task.FromResult(new ResultadoEnvioCorreo(r, "Status(StatusCode=Unavailable)", false, null));
            api.Enviados.Enqueue(correo);
            return Task.FromResult(new ResultadoEnvioCorreo(ResultadoEnvioCorreo.Enviado, null, false, Guid.NewGuid().ToString()));
        }
    }

    private sealed class Compositor(ApiConCartas api, ITextosDp textos, ICompositorCarta real) : ICompositorCarta
    {
        public async Task<DocumentoCarta> CartaAsync(SolicitudCarta solicitud, CancellationToken ct)
        {
            api.Armadas.Enqueue(solicitud);
            if (api.AlArmar.TryGetValue(solicitud.Radicado, out var algo))
                await algo();
            if (api.DeVerdad.ContainsKey(solicitud.Radicado))
                return await real.CartaAsync(solicitud, ct);
            return new DocumentoCarta(Encoding.UTF8.GetBytes($"%PDF {solicitud.Radicado} {solicitud.Destinatario.Correo}"),
                solicitud.TextoVersionId ?? (await textos.VigenteAsync(solicitud.TenantId, ct))!.VersionId, solicitud.Marca?.MembreteId);
        }

        public Task<CorreoCarta> CorreoCartaAsync(SolicitudCarta solicitud, CancellationToken ct) => Task.FromResult(new CorreoCarta($"Petición {solicitud.Radicado}", "<p>Hola</p>"));

        public Task<DocumentoCarta> InsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct) => CartaAsync(solicitud.Original with { Radicado = solicitud.Radicado }, ct);

        public Task<CorreoCarta> CorreoInsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct) => Task.FromResult(new CorreoCarta($"Insistencia {solicitud.Radicado}", "<p>Hola</p>"));
    }
}

/// <summary>DP 2.0, pieza S1.2: enviar una carta por correo, en segundo plano, una sola vez y con todos sus comparendos a la par.</summary>
public sealed class CartasDpEnvioTests(ApiConCartas api) : IClassFixture<ApiConCartas>
{
    private const string Raiz = "/api/v1/comparendos";
    private const string Buzon = "radicacion@movilidad.test";
    private const string Copia = "archivo@movilidad.test";
    private static readonly DateOnly Hoy = new(2026, 10, 9);
    private static readonly string[] SinMasivo = [Permisos.BandejaVer, Permisos.DpGenerar, Permisos.DpEnviar, Permisos.DpResponder, Permisos.RepresentantesGestionar, Permisos.MensajesVer];
    private static readonly string[] Operador = [.. SinMasivo, Permisos.DpEnviarMasivo];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Lo que sale ──

    [Fact]
    public async Task PorCorreo_LaCartaSale_YTodosSusComparendosQuedanEnviados()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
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

        var correo = api.Enviados.Should().ContainSingle(c => c.Asunto == $"Petición {radicado}").Subject;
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
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("CONGELA", 1);
        var texto = await api.EnDbAsync(db => db.TextosDpVersion.Where(v => v.TenantId == null && v.Estado == EstadoTextoDp.Aprobada).Select(v => v.Id).SingleAsync(Ct));
        var (_, radicado) = await CrearAsync(cliente, ids);
        await api.EnDbAsync(async db =>
        {
            await db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.ValorTotal, 1m).SetProperty(c => c.EstadoCarteraCodigo, "2").SetProperty(c => c.FechaNotificacion, (DateOnly?)null), Ct);
            await db.RepresentantesLegales.Where(r => r.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(r => r.Nombres, "Otra Persona").SetProperty(r => r.CiudadNotificacion, "Cali"), Ct);
        });

        await ProcesarAsync();

        var s = api.Armadas.Single(x => x.Radicado == radicado);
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
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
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
        api.Enviados.Should().NotContain(c => c.Asunto.Contains(radicado));
        (await EventosAsync(ids, TipoEventoTimeline.DpPorRadicar)).Should().ContainSingle();
    }

    [Fact]
    public async Task ConElPdfDeVerdad_SaleConElMembreteDelMomentoDelEnvio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("MEMBRETE", 2);
        Task<Guid> PublicarAsync(int version) => api.EnDbAsync(async db =>
        {
            await db.MembretesEmpresa.Where(m => m.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoMembrete.Retirado), Ct);
            var m = new MembreteEmpresa { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = version, Estado = EstadoMembrete.Publicado, TextoPieDocumento = $"Versión {version}", ClavePublica = Guid.NewGuid(), CreadoEn = api.Reloj.Ahora };
            db.MembretesEmpresa.Add(m);
            await db.SaveChangesAsync(Ct);
            return m.Id;
        });
        var primero = await PublicarAsync(1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        api.DeVerdad[radicado] = true;
        await PublicarAsync(2);

        await ProcesarAsync();

        var carta = (await LeerAsync(id)).Carta;
        carta.Estado.Should().Be(EstadoCartaDp.Enviada, carta.MotivoFallo);
        carta.MembreteId.Should().Be(primero);
        var pdf = api.Enviados.Single(c => c.Asunto.Contains(radicado)).Adjuntos.Single().Contenido;
        Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
        (await (await cliente.GetAsync($"{Raiz}/cartas-dp/{id}/documento.pdf", Ct)).Content.ReadAsByteArrayAsync(Ct)).Should().Equal(pdf, "lo que recibe el organismo es lo que se guarda");
    }

    [Fact]
    public async Task SiAlTextoAprobadoLeFaltaUnaParte_QuedaEnError_YNoOfreceReintentar()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("INCOMPLETO", 1);
        await api.EnDbAsync(async db =>
        {
            var contenido = TextosDpSemilla.Contenido();
            db.TextosDpVersion.Add(new TextoDpVersion
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = 1, Estado = EstadoTextoDp.Aprobada, Contenido = (contenido with { Bloques = new Dictionary<string, string>() }).AJson(), CreadoEn = api.Reloj.Ahora,
            });
            await db.SaveChangesAsync(Ct);
        });
        var (id, radicado) = await CrearAsync(cliente, ids);
        api.DeVerdad[radicado] = true;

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
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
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
        (await api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(1);
    }

    [Fact]
    public async Task DosSolicitudesDistintasALaVez_SoloUnaSeQuedaConElComparendo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("CRUCE", 1);

        var r = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => EnviarAsync(cliente, ids)));

        r.Select(x => x.StatusCode).Order().Should().Equal(HttpStatusCode.Accepted, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict);
        foreach (var x in r.Where(x => x.StatusCode == HttpStatusCode.Conflict))
            (await CodigoAsync(x)).Should().Be("YA_TIENE_DP");
        (await api.EnDbAsync(db => db.DerechosPeticion.CountAsync(d => d.TenantId == empresa, Ct))).Should().Be(1);
    }

    [Fact]
    public async Task UnTrabajoQueSeDemoroYLlegaTarde_NoMandaElCorreoOtraVez()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("TARDE", 1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        // Mientras este arma el PDF pasan los diez minutos y otro la toma, la arma y la envía.
        api.AlArmar[radicado] = async () =>
        {
            api.AlArmar.TryRemove(radicado, out Func<Task>? _);
            api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(11);
            await ProcesarAsync();
        };

        await ProcesarAsync();

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        api.Enviados.Count(c => c.Asunto == $"Petición {radicado}").Should().Be(1);
    }

    [Fact]
    public async Task UnaCartaTomada_NoLaTomaOtroHastaLosDiezMinutos_YAlCuartoIntentoSeDaPorFallida()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("CAIDA", 1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        Task<int> Tomada(short intentos) => api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.TomadaEn, api.Reloj.Ahora).SetProperty(c => c.Intentos, intentos), Ct));

        await Tomada(1);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnPreparacion, "otro la está armando");

        await Tomada(3);
        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(10);
        await ProcesarAsync();
        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        carta.MotivoFallo.Should().Contain("varios intentos");
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.EnvioFallido);
        api.Armadas.Should().NotContain(s => s.Radicado == radicado, "si armarla tumba el proceso, no se intenta otra vez");
    }

    // ── Qué cuenta como enviada ──

    [Fact]
    public async Task SiSoloLlegaLaCopia_ElOrganismoNoLaTiene_YSeReintentaConElMismoRadicado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("COPIA", 2);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, "CobroCoactivo"));
        api.Fallan[Buzon] = "ERROR";
        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();

        var (fallida, dps, comparendos) = await LeerAsync(id);
        api.Enviados.Should().Contain(c => c.DestinatarioEmail == Copia && c.Asunto.Contains(radicado));
        fallida.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        fallida.FechaRadicacion.Should().BeNull();
        fallida.MotivoFallo.Should().NotBeNullOrEmpty().And.NotContain("StatusCode", "lo técnico queda en el Centro de Mensajes");
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.EnvioFallido);
        comparendos.Should().OnlyContain(c => c.TieneDp && c.EstadoGestion == EstadoGestion.SinGestion);

        api.Fallan.TryRemove(Buzon, out string? _);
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
        api.Armadas.Count(s => s.Radicado == radicado).Should().Be(1);
    }

    [Fact]
    public async Task DosCorreosQueTerminanALaVez_NoDejanLaCartaEnviando()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("ALAVEZ", 1);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), ("otro@movilidad.test", "Peticiones"));
        var (id, _) = await CrearAsync(cliente, ids);
        List<Guid> correos;
        await using (var scope = api.App.Services.CreateAsyncScope())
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
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("SUELTO", 1);
        api.Fallan[Buzon] = "ERROR";
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        api.Fallan.TryRemove(Buzon, out string? _);
        var correo = await api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).Select(m => m.Id).SingleAsync(Ct));

        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.AvisosEnviar])).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct)).EnsureSuccessStatusCode();

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada, "si no, alguien la volvería a mandar");
    }

    [Fact]
    public async Task SiPesaMasDeLoQueCabe_NoSale_YDicePorQue()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("PESADA", 1);
        var (id, radicado) = await CrearAsync(cliente, ids);
        await api.EnDbAsync(async db =>
        {
            var anexo = new Archivo { Id = Guid.CreateVersion7(), TenantId = empresa, Referencia = "db:x", NombreOriginal = "poder.pdf", ContentType = "application/pdf", TamanoBytes = EnvioCartas.TopeCorreoBytes, CreadoEn = api.Reloj.Ahora };
            db.Archivos.Add(anexo);
            await db.SaveChangesAsync(Ct);
            var anexos = JsonSerializer.Serialize(new[] { new { nombre = "Poder", archivoId = anexo.Id } });
            await db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Anexos, anexos), Ct);
        });

        await ProcesarAsync();

        var carta = (await LeerAsync(id)).Carta;
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        carta.MotivoFallo.Should().Contain("pesan 21 MB").And.Contain("caben 20 MB").And.EndWith("Descarta esta carta y ármala de nuevo");
        api.Enviados.Should().NotContain(c => c.Asunto.Contains(radicado));
    }

    [Fact]
    public async Task SiNoSePuedeArmarElPdf_QuedaFallida_YLaColaSigue()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("ROTA", 1);
        var (rota, radicado) = await CrearAsync(cliente, ids);
        api.AlArmar[radicado] = () => throw new InvalidOperationException("detalle interno");
        var (_, otro, otros) = await ListaAsync("SANA", 1);
        var (sana, _) = await CrearAsync(otro, otros);

        await ProcesarAsync();

        var carta = (await LeerAsync(rota)).Carta;
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        carta.MotivoFallo.Should().Be("No se pudo preparar el documento");
        (await LeerAsync(sana)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    // ── Reintentar ──

    [Fact]
    public async Task Reintentar_SiUnComparendoYaNoAplica_DiceCual_YNoTocaNada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync("NOAPLICA", 3);
        await api.EnDbAsync(async db =>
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
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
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
        api.Armadas.Last(s => s.Radicado == carta.Radicado).Destinatario.Correo.Should().Be("nuevo@movilidad.test");
        api.Enviados.Should().ContainSingle(c => c.Asunto.Contains(carta.Radicado)).Which.DestinatarioEmail.Should().Be("nuevo@movilidad.test");
    }

    [Fact]
    public async Task Reintentar_DosVecesALaVez_LaMandaUnaSola()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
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
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync(desdeLaCarta ? "VIEJAC" : "VIEJAD", 1, viejos: true);
        var dci = await api.EnDbAsync(db => db.Tipologias.Where(t => t.Codigo == "DCI").Select(t => t.Id).SingleAsync(Ct));
        (await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/tipologias/{dci}", new { habilitada = true }, Ct)).EnsureSuccessStatusCode();
        (await Super.PatchAsJsonAsync($"{Raiz}/admin/organismos/aaaaaaaa-0001-4000-8000-000000000001", new { correosRadicacion = new[] { Buzon } }, Ct)).EnsureSuccessStatusCode();
        api.Fallan[Buzon] = "ERROR";
        var enviado = await cliente.PostAsJsonAsync($"{Raiz}/comparendos/{ids[0]}/dp", new { tipologiaId = dci }, Ct);
        enviado.IsSuccessStatusCode.Should().BeTrue(await enviado.Content.ReadAsStringAsync(Ct));
        api.Fallan.TryRemove(Buzon, out string? _);
        // Como lo dejó la migración: una carta de un comparendo con el mismo id.
        var id = await api.EnDbAsync(async db =>
        {
            var d = await db.DerechosPeticion.SingleAsync(x => x.ComparendoId == ids[0], Ct);
            d.Estado.Should().Be(EstadoDp.EnvioFallido);
            db.CartasDp.Add(new CartaDp
            {
                Id = d.Id, TenantId = empresa, Radicado = d.Radicado, PropietarioDocumento = NitGestora, OrganismoTransitoId = d.OrganismoTransitoId, TipologiaId = dci, Total = 1,
                Estado = EstadoCartaDp.EnvioFallido, MotivoFallo = "Falló", CorreosDestino = [.. d.CorreosDestino], DocumentoArchivoId = d.DocumentoArchivoId, CreadoEn = d.CreadoEn,
            });
            await db.SaveChangesAsync(Ct);
            d.CartaId = d.Id;
            await db.SaveChangesAsync(Ct);
            return d.Id;
        });

        (await cliente.PostAsync(desdeLaCarta ? $"{Raiz}/cartas-dp/{id}/reintentar" : $"{Raiz}/comparendos/{ids[0]}/dp/reintentar", null, Ct)).EnsureSuccessStatusCode();
        if (desdeLaCarta)
            (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviando, "si siguiera fallida, se podría mandar otra vez");
        await api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharPendientesAsync(Ct);

        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        carta.MotivoFallo.Should().BeNull();
        carta.FechaLimiteRespuestaOt.Should().Be(new DateOnly(2026, 11, 3));
        dps.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Estado = EstadoDp.Enviado, carta.FechaRadicacion, carta.FechaLimiteRespuestaOt });
    }

    // ── Quién puede y qué no entra ──

    [Fact]
    public async Task VariosComparendos_ExigenElPermisoMasivo_YUnoSoloNo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, _, ids) = await ListaAsync("PERMISO", 3);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, SinMasivo));

        var varios = await EnviarAsync(cliente, ids);
        varios.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodigoAsync(varios)).Should().Be("SIN_PERMISO_MASIVO");
        (await EnviarAsync(cliente, ids[..1])).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await EnviarAsync(api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.DpGenerar])), ids[1..2])).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        api.Fallan[Buzon] = "ERROR";
        var (id, _) = await CrearAsync(api.Cliente(new UsuarioDePrueba(empresa, Operador)), ids[1..]);
        await ProcesarAsync();
        (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "reintentarla también manda varios");
    }

    [Fact]
    public async Task OtraEmpresa_NiEnviaNiReintentaLoAjeno_YSuClaveNoLeMuestraNada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (id, _, ids) = await FallidaAsync("AJENA", 1);
        var clave = (await LeerAsync(id)).Carta.ClaveSolicitud!.Value;
        var (otraEmpresa, ajeno, propios) = await ListaAsync("PROPIA", 1);

        (await EnviarAsync(ajeno, ids)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await EnviarAsync(ajeno, [.. propios, .. ids])).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ajeno.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await EnviarAsync(Super, ids)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "el SuperAdmin no opera por una empresa");
        (await api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == otraEmpresa, Ct))).Should().Be(0);

        // La misma clave en otra empresa es otra solicitud.
        var suya = (await JsonAsync(await EnviarAsync(ajeno, propios, clave))).GetProperty("cartas")[0].GetProperty("id").GetGuid();
        suya.Should().NotBe(id);
        (await LeerAsync(suya)).Carta.TenantId.Should().Be(otraEmpresa);
    }

    [Fact]
    public async Task LoQueYaNoPuedeIr_SeDice_YConClavesNoSaleOtraCosa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("FUERA", 3);
        var clave = (await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids }, Ct))).GetProperty("cartas")[0].GetProperty("clave").GetString()!;
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));

        var cambio = await EnviarAsync(cliente, ids, claves: [clave]);
        cambio.StatusCode.Should().Be(HttpStatusCode.Conflict, "quien envía aprobó una carta con los tres");
        (await CodigoAsync(cambio)).Should().Be("CARTA_CAMBIO");
        (await api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(0);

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
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("LETRAS", 1);
        async Task<(string Clave, string Letras)> RevisarAsync()
        {
            var carta = (await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids }, Ct))).GetProperty("cartas")[0];
            return (carta.GetProperty("clave").GetString()!, string.Concat(carta.GetProperty("comparendos")[0].GetProperty("argumentos").EnumerateArray().Select(a => a.GetProperty("letra").GetString())));
        }

        var antes = await RevisarAsync();
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.FechaImposicion, new DateOnly(2021, 1, 5)), Ct));
        var ahora = await RevisarAsync();
        ahora.Letras.Should().NotBe(antes.Letras);

        var r = await EnviarAsync(cliente, ids, claves: [antes.Clave]);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("CARTA_CAMBIO");
        (await api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(0);
        (await EnviarAsync(cliente, ids, claves: [ahora.Clave])).StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task SinRepresentante_NoSale_YQuedaElAviso()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("SINRL", 2, conRepresentante: false);

        var r = await EnviarAsync(cliente, ids);

        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await CodigoAsync(r)).Should().Be("SIN_REPRESENTANTE_LEGAL");
        (await api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(0);
        (await EventosAsync(ids, TipoEventoTimeline.DpBloqueadoSinRl)).Should().HaveCount(2, "cada comparendo cuenta por qué no salió");
    }

    // ── Apoyo ──

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    /// <summary>Una empresa lista para enviar, con sus comparendos, ante un organismo que recibe por correo.</summary>
    private async Task<(Guid Empresa, HttpClient Cliente, Guid[] Comparendos)> ListaAsync(string prefijo, int cuantos, bool conRepresentante = true, bool viejos = false)
    {
        api.Reloj.Hoy(Hoy);
        api.Fallan.Clear();
        // Lo que haya dejado a medias otra prueba no se mezcla con esta.
        await ProcesarAsync();
        var empresa = await EmpresaAsync(api, dp: true);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Operador));
        if (conRepresentante)
        {
            (await cliente.PostAsJsonAsync($"{Raiz}/representantes", new
            {
                alcance = "Empresa", tipoDocumento = "CC", numeroDocumento = "52123456", nombres = "Persona de Prueba", correo = "rl@gestora.test", cargo = "Representante legal",
                direccionNotificacion = "Calle 100 # 9A-45", permisoEnvioDp = true, permisoCambioContraventor = true,
            }, Ct)).EnsureSuccessStatusCode();
        }

        await IngresarAsync(api, empresa, [.. Enumerable.Range(1, cuantos).Select(i => viejos
            ? Item($"{prefijo}-{i}", fotomulta: false) with { FechaImposicion = new DateOnly(2025, 6, 1), FechaNotificacion = new DateOnly(2025, 6, 5) }
            : Item($"{prefijo}-{i}"))]);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"));
        return (empresa, cliente, await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa).OrderBy(c => c.NumeroNormalizado).Select(c => c.Id).ToArrayAsync(Ct)));
    }

    private async Task<(Guid Id, HttpClient Cliente, Guid[] Comparendos)> FallidaAsync(string prefijo, int cuantos)
    {
        var (_, cliente, ids) = await ListaAsync(prefijo, cuantos);
        api.Fallan[Buzon] = "ERROR";
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        api.Fallan.Clear();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        return (id, cliente, ids);
    }

    private Task CanalAsync(CanalRadicacionDp canal, params (string Correo, string Uso)[] correos) => api.EnDbAsync(async db =>
    {
        var bogota = Guid.Parse("aaaaaaaa-0001-4000-8000-000000000001");
        var fila = await db.OrganismosCanalDp.SingleOrDefaultAsync(o => o.OrganismoTransitoId == bogota, Ct);
        if (fila is null)
            db.OrganismosCanalDp.Add(fila = new OrganismoCanalDp { OrganismoTransitoId = bogota, CreadoEn = api.Reloj.Ahora });
        (fila.Canal, fila.EnlacePortal) = (canal, canal == CanalRadicacionDp.Portal ? "https://portal.movilidad.test" : null);
        fila.Correos = JsonSerializer.Serialize(correos.Select(c => new { correo = c.Correo, uso = c.Uso }));
        await db.SaveChangesAsync(Ct);
    });

    private static Task<HttpResponseMessage> EnviarAsync(HttpClient cliente, Guid[] ids, Guid? solicitud = null, string[]? claves = null) =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp", new { claveSolicitud = solicitud ?? Guid.NewGuid(), comparendoIds = ids, claves }, Ct);

    private static async Task<(Guid Id, string Radicado)> CrearAsync(HttpClient cliente, Guid[] ids)
    {
        var r = await EnviarAsync(cliente, ids);
        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
        var carta = (await JsonAsync(r)).GetProperty("cartas").EnumerateArray().Single();
        return (carta.GetProperty("id").GetGuid(), carta.GetProperty("radicado").GetString()!);
    }

    private async Task ProcesarAsync()
    {
        while (await api.App.Services.GetRequiredService<ProcesadorCartas>().ProcesarSiguienteAsync(Ct))
        {
        }
    }

    /// <summary>Lo que hace el despachador al cerrar un correo; <paramref name="antesDeConfirmar"/> corre con la transacción abierta.</summary>
    private Task TerminarAsync(Guid correo, Func<Task> antesDeConfirmar) => Task.Run(async () =>
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            var m = await db.Comunicaciones.SingleAsync(x => x.Id == correo, Ct);
            m.Estado = EstadoComunicacion.Enviado;
            foreach (var reaccion in scope.ServiceProvider.GetServices<IReaccionCorreo>())
                await reaccion.AlTerminarAsync(m, new ResultadoEnvioCorreo(ResultadoEnvioCorreo.Enviado, null, false, null), Ct);
            await db.SaveChangesAsync(Ct);
            await antesDeConfirmar();
            await tx.CommitAsync(Ct);
        });
    }, Ct);

    private Task<(CartaDp Carta, List<DerechoPeticion> Dps, List<Comparendo> Comparendos)> LeerAsync(Guid carta) => api.EnDbAsync(async db =>
    {
        var dps = await db.DerechosPeticion.AsNoTracking().Where(d => d.CartaId == carta).OrderBy(d => d.Orden).ToListAsync(Ct);
        var ids = dps.Select(d => d.ComparendoId).ToList();
        return (await db.CartasDp.AsNoTracking().SingleAsync(c => c.Id == carta, Ct), dps, await db.Comparendos.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(Ct));
    });

    private Task<List<string>> EventosAsync(Guid[] comparendos, TipoEventoTimeline tipo) =>
        api.EnDbAsync(db => db.Timeline.Where(e => comparendos.Contains(e.ComparendoId) && e.Tipo == tipo).Select(e => e.Descripcion).ToListAsync(Ct));

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<string?> CodigoAsync(HttpResponseMessage r) => (await JsonAsync(r)).GetProperty("code").GetString();
}

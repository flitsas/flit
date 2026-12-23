using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, base del sprint: las reglas que las cuatro sesiones dan por ciertas (cuándo se insiste, qué espera respuesta, de quién es la flota).</summary>
public sealed class CartasDpContratoTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Raiz = "/api/v1/comparendos";
    private static readonly DateOnly Vence = new(2026, 11, 3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private async Task<(Guid Empresa, HttpClient Cliente, Guid Carta, List<Guid> Comparendos)> CartaAsync(string numero, int cuantos = 2)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaAsync(api, dp: true);
        var ids = (await IngresarAsync(api, empresa, [.. Enumerable.Range(1, cuantos).Select(i => Item($"{numero}-{i}"))])).Values.ToList();
        var carta = await api.EnDbAsync(async db =>
        {
            var ot = await db.Comparendos.Where(c => c.Id == ids[0]).Select(c => c.OrganismoTransitoId!.Value).SingleAsync(Ct);
            var k = new CartaDp
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, Radicado = $"DP-{Guid.NewGuid():N}"[..30], PropietarioDocumento = NitGestora, OrganismoTransitoId = ot, Total = cuantos,
                Estado = EstadoCartaDp.Enviada, FechaRadicacion = new DateOnly(2026, 10, 9), FechaLimiteRespuestaOt = Vence, CreadoEn = api.Reloj.Ahora,
            };
            db.CartasDp.Add(k);
            db.DerechosPeticion.AddRange(ids.Select((id, i) => new DerechoPeticion
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, ComparendoId = id, CartaId = k.Id, Orden = i + 1, Radicado = k.Radicado, OrganismoTransitoId = ot,
                Estado = EstadoDp.Enviado, FechaRadicacion = k.FechaRadicacion, FechaLimiteRespuestaOt = Vence, CreadoEn = api.Reloj.Ahora,
            }));
            await db.SaveChangesAsync(Ct);
            return k.Id;
        });
        return (empresa, api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.DpGenerar, Permisos.DpEnviar, Permisos.DpResponder])), carta, ids);
    }

    private Task<int> ResponderAsync(Guid carta, int orden, EstadoDp estado, SentidoRespuestaOt sentido) => api.EnDbAsync(db =>
        db.DerechosPeticion.Where(d => d.CartaId == carta && d.Orden == orden).ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, estado).SetProperty(d => d.RespuestaSentido, sentido), Ct));

    private static async Task<JsonElement> FilaAsync(HttpClient cliente, string filtro = "") =>
        (await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp{filtro}", Ct))).GetProperty("items").EnumerateArray().SingleOrDefault();

    [Fact]
    public async Task SinRespuestaDeFondo_SigueEsperando_YSeInsisteSoloCuandoVence()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente, carta, _) = await CartaAsync("FONDO");
        await ResponderAsync(carta, 1, EstadoDp.Respondido, SentidoRespuestaOt.Favorable);
        await ResponderAsync(carta, 2, EstadoDp.Enviado, SentidoRespuestaOt.SinFondo);

        (await FilaAsync(cliente)).GetProperty("puedeInsistir").GetBoolean().Should().BeFalse("el término no ha vencido y el escrito diría que sí");
        api.Reloj.Hoy(Vence);
        (await FilaAsync(cliente)).GetProperty("puedeInsistir").GetBoolean().Should().BeFalse("el último día todavía es del organismo");

        api.Reloj.Hoy(Vence.AddDays(1));
        var fila = await FilaAsync(cliente, "?vencidas=true");
        fila.GetProperty("puedeInsistir").GetBoolean().Should().BeTrue();
        fila.GetProperty("plazoVencido").GetBoolean().Should().BeTrue("una respuesta que no resuelve no cierra el derecho de petición");

        await ResponderAsync(carta, 2, EstadoDp.Respondido, SentidoRespuestaOt.Desfavorable);
        (await FilaAsync(cliente)).GetProperty("puedeInsistir").GetBoolean().Should().BeFalse("ya no espera nada");
    }

    [Theory]
    [InlineData(EstadoCartaDp.PorRadicar, false)]
    [InlineData(EstadoCartaDp.EnvioFallido, false)]
    [InlineData(EstadoCartaDp.Descartada, true)]
    public async Task ConUnaInsistenciaAMedias_NoSePideOtra_YUnaDescartadaNoEstorba(EstadoCartaDp estado, bool puede)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, carta, _) = await CartaAsync("AMEDIAS");
        CartaDpInsistencia Nueva(short numero, EstadoCartaDp e) => new()
        {
            Id = Guid.CreateVersion7(), TenantId = empresa, CartaId = carta, Numero = numero, Estado = e, Radicado = $"IDP-{Guid.NewGuid():N}"[..30], Total = 2, CreadoEn = api.Reloj.Ahora,
        };
        await api.EnDbAsync(async db =>
        {
            db.CartaDpInsistencias.Add(Nueva(1, estado));
            return await db.SaveChangesAsync(Ct);
        });
        api.Reloj.Hoy(Vence.AddDays(1));

        (await FilaAsync(cliente)).GetProperty("puedeInsistir").GetBoolean().Should().Be(puede);
        var segunda = () => api.EnDbAsync(async db =>
        {
            db.CartaDpInsistencias.Add(Nueva(2, EstadoCartaDp.EnPreparacion));
            return await db.SaveChangesAsync(Ct);
        });
        if (puede)
            await segunda.Should().NotThrowAsync();
        else
            await segunda.Should().ThrowAsync<DbUpdateException>("la base no admite dos insistencias a medias de la misma carta");
    }

    [Fact]
    public async Task PorConfirmar_HastaQueAlguienRegistraLaRespuestaDeEseCorreo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, carta, ids) = await CartaAsync("CONFIRMAR");
        (await FilaAsync(cliente)).GetProperty("porConfirmar").GetBoolean().Should().BeFalse();
        var archivo = await PdfAsync(empresa);
        await api.EnDbAsync(async db =>
        {
            var correo = new CorreoEntrante
            {
                Id = Guid.CreateVersion7(), MessageId = $"<{Guid.NewGuid():N}@organismo.prueba>", Remitente = "respuestas@movilidad.test", Asunto = "Respuesta", RecibidoEn = api.Reloj.Ahora, CreadoEn = api.Reloj.Ahora,
                Clasificacion = ClasificacionCorreo.RespuestaFondo, Estado = EstadoCorreoEntrante.Asociado, TenantId = empresa, CartaId = carta,
            };
            db.CorreosEntrantes.Add(correo);
            db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto { Id = Guid.CreateVersion7(), CorreoId = correo.Id, ArchivoId = archivo, Nombre = "r.pdf", ContentType = "application/pdf", TamanoBytes = 1, Sha256 = new string('0', 64) });
            return await db.SaveChangesAsync(Ct);
        });

        (await FilaAsync(cliente, "?porConfirmar=true")).GetProperty("porConfirmar").GetBoolean().Should().BeTrue();
        (await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp/resumen", Ct))).GetProperty("porConfirmar").GetInt32().Should().Be(1);

        api.Reloj.Hoy(new DateOnly(2026, 10, 20));
        await RegistrarAsync(empresa, carta, new RespuestaCarta(new DateOnly(2026, 10, 19), "OT-1", archivo, [new RespuestaRenglon(ids[0], "Favorable")]));

        var fila = await FilaAsync(cliente);
        fila.GetProperty("porConfirmar").GetBoolean().Should().BeFalse();
        fila.GetProperty("respondidos").GetInt32().Should().Be(1, "el otro comparendo sigue esperando");
    }

    [Fact]
    public async Task RegistrarRespuesta_DeUnComparendoQueNoEsDeLaCarta_NoGuardaNada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, _, carta, ids) = await CartaAsync("AJENO");
        var archivo = await PdfAsync(empresa);
        api.Reloj.Hoy(new DateOnly(2026, 10, 20));

        var ajeno = () => RegistrarAsync(empresa, carta, new RespuestaCarta(new DateOnly(2026, 10, 19), "OT-1", archivo, [new(ids[0], "Favorable"), new(Guid.NewGuid(), "Favorable")]));
        await ajeno.Should().ThrowAsync<ReglaException>();
        var otraEmpresa = () => RegistrarAsync(Guid.NewGuid(), carta, new RespuestaCarta(new DateOnly(2026, 10, 19), "OT-1", archivo, [new(ids[0], "Favorable")]));
        await otraEmpresa.Should().ThrowAsync<ReglaException>();

        (await api.EnDbAsync(db => db.DerechosPeticion.CountAsync(d => d.CartaId == carta && d.RespuestaSentido != null, Ct))).Should().Be(0);
    }

    [Fact]
    public async Task Destinatarios_SeLeenComoLosGuardaElCorreo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, carta, _) = await CartaAsync("PARA");
        await api.EnDbAsync(async db =>
        {
            db.Comunicaciones.Add(new ComunicacionSaliente
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, CartaId = carta, Tipo = TipoComunicacion.DpOt, Asunto = "DP", PlantillaClave = "comparendos.dp_ot", CreadoEn = api.Reloj.Ahora, CuerpoHtmlArchivoId = Guid.NewGuid(),
                Destinatarios = """{"para":[{"email":"pqr@ot.test","nombre":"Organismo"}],"cc":["copia@ot.test"],"bcc":[]}""",
            });
            return await db.SaveChangesAsync(Ct);
        });

        var ficha = await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp/{carta}", Ct));
        ficha.GetProperty("correos")[0].GetProperty("destinatarios").EnumerateArray().Select(x => x.GetString()).Should().Equal("pqr@ot.test");
    }

    [Theory]
    [InlineData("900123456", null, "Arrendada", "Arrendada", "la de la empresa vale para su propio NIT")]
    [InlineData("900123456", "Propia", "Arrendada", "Propia", "la del propietario manda")]
    [InlineData("811000111", null, "Arrendada", null, "de otro propietario no se afirma nada")]
    public async Task LaFlota_EsLaDelPropietarioDeLaCarta(string propietario, string? delNit, string deLaEmpresa, string? esperada, string porque)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaAsync(api, dp: true);
        static TipoFlota? Flota(string? s) => s is null ? null : Enum.Parse<TipoFlota>(s);
        await api.EnDbAsync(async db =>
        {
            await db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa && n.NumeroBase == propietario).ExecuteDeleteAsync(Ct);
            db.IdentificacionesMonitoreadas.Add(new IdentificacionMonitoreada { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroBase = propietario, TipoFlota = Flota(delNit), CreadoEn = api.Reloj.Ahora });
            await db.SaveChangesAsync(Ct);
            return await db.ConfiguracionesEmpresa.Where(c => c.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(c => c.TipoFlota, Flota(deLaEmpresa)), Ct);
        });
        var ids = (await IngresarAsync(api, empresa, Item("FLOTA-1") with { NumeroDocumentoInfractor = propietario })).Values.ToList();

        await using var scope = api.App.Services.CreateAsyncScope();
        var preparador = scope.ServiceProvider.GetRequiredService<PreparadorCartas>();
        var clave = (await preparador.PrepararAsync(empresa, new PedidoPreparar(ids), Ct)).Cartas[0].Clave;
        (await preparador.VistaPreviaAsync(empresa, new PedidoVistaPrevia(ids, clave), Ct)).Flota.Should().Be(Flota(esperada), porque);
    }

    [Theory]
    [InlineData("insistencias/preparar", """{"comparendoIds":[]}""", "S1.6")]
    [InlineData("insistencias/vista-previa.pdf", "{}", "S1.6")]
    [InlineData("insistencias/00000000-0000-0000-0000-000000000001/descartar", """{"motivo":"No sirve reintentarla"}""", "S1.6")]
    [InlineData("respuesta-desde-correo", """{"correoId":"00000000-0000-0000-0000-000000000001","archivoId":"00000000-0000-0000-0000-000000000001","radicadoOt":"1","fecha":"2026-10-09","renglones":[]}""", "S3.6")]
    public async Task LasRutasDelContrato_ExistenYDicenQuienLasHace(string ruta, string cuerpo, string pieza)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);
        var url = $"{Raiz}/cartas-dp/{Guid.NewGuid()}/{ruta}";
        StringContent Cuerpo() => new(cuerpo, Encoding.UTF8, "application/json");

        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.DpGenerar, Permisos.DpEnviar, Permisos.DpResponder])).PostAsync(url, Cuerpo(), Ct);
        r.StatusCode.Should().Be(HttpStatusCode.NotImplemented);
        (await r.Content.ReadAsStringAsync(Ct)).Should().Contain(pieza);
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer])).PostAsync(url, Cuerpo(), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task UnaCartaQueYaSalio_SeVuelveAArmarConSuMembrete_NoConElNuevo()
    {
        var marca = new MarcaDePrueba();
        var membreteDeLaCarta = Guid.NewGuid();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await using var scope = api.App.Services.CreateAsyncScope();
        var compositor = ActivatorUtilities.CreateInstance<CompositorCarta>(scope.ServiceProvider, marca);
        var solicitud = new SolicitudCarta(Guid.NewGuid(), "DP-1", new DateOnly(2026, 10, 9), new PeticionarioCarta("Empresa", "900123456", null, null, null, "a@b.test", null, null, null),
            new DestinatarioCarta("Organismo", null, null, null), [new RenglonCarta(Guid.NewGuid(), 1, "1", null, null, null, null, false, false, [LetraArgumento.A])], null, []);

        (await compositor.CartaAsync(solicitud, Ct)).MembreteId.Should().Be(marca.Vigente);
        (await compositor.CartaAsync(solicitud with { Marca = new MarcaCongelada(membreteDeLaCarta) }, Ct)).MembreteId.Should().Be(membreteDeLaCarta);
        (await compositor.CartaAsync(solicitud with { Marca = new MarcaCongelada(null) }, Ct)).MembreteId.Should().BeNull("salió con el de FLIT y así se queda, aunque la empresa ya tenga uno propio");
    }

    [Fact]
    public void CorreoConMarca_LlevaLoDeLaEmpresa_YSinMarcaQuedaIgualQueHoy()
    {
        const string recursos = "https://flit.test/correo";
        var hoy = HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Flit, "Título", "<p>Cuerpo</p>", "Empresa", recursos);
        var marca = new MarcaCorreo("https://flit.test/publico/encabezado.png", "https://flit.test/publico/pie.png", null, "Carrera 1 <b>");

        var conMarca = HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Flit, "Título", "<p>Cuerpo</p>", "Empresa", recursos, marca);

        conMarca.Should().Contain(marca.EncabezadoUrl).And.Contain(marca.PieUrl).And.Contain("Carrera 1 &lt;b&gt;").And.NotContain("flit-banner-correo.png").And.NotContain("flit-logo-firma.png");
        hoy.Should().Contain("flit-banner-correo.png").And.Contain("flit-logo-firma.png");
        // S3.3: lo publicado manda también en el canal de Renting, y ahí no se menciona a FLIT. Sin membrete propio, Renting queda igual.
        HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Renting, "Título", "<p>Cuerpo</p>", "Empresa", "https://ejemplo.test/correo", marca with { EncabezadoUrl = "https://ejemplo.test/e.png", PieUrl = null })
            .Should().Contain("https://ejemplo.test/e.png").And.NotContain("renting-cabecera").And.NotContainEquivalentOf("flit");
        HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Renting, "Título", "<p>Cuerpo</p>", "Empresa", recursos).Should().Contain("renting-cabecera-dp.jpg");
    }

    private async Task<Guid> PdfAsync(Guid empresa)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetRequiredService<RegistroArchivos>().GuardarAsync(empresa, "correo_entrante", "r.pdf", "application/pdf", Encoding.ASCII.GetBytes($"%PDF-1.4 {Guid.NewGuid()}"), Ct);
        await scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>().SaveChangesAsync(Ct);
        return id;
    }

    private async Task RegistrarAsync(Guid empresa, Guid carta, RespuestaCarta respuesta)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IRespuestasCarta>().RegistrarAsync(empresa, carta, respuesta, Actor.Sistema, Ct);
        await scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>().SaveChangesAsync(Ct);
    }

    private sealed class MarcaDePrueba : IMarcaEmpresa
    {
        public Guid Vigente { get; } = Guid.NewGuid();

        public Task<MarcaVigente> VigenteAsync(Guid tenantId, CancellationToken ct) => Task.FromResult(new MarcaVigente(Vigente, null, null));

        public Task<MarcaVigente> DeVersionAsync(Guid tenantId, Guid? membreteId, CancellationToken ct) => Task.FromResult(new MarcaVigente(membreteId, null, null));
    }
}

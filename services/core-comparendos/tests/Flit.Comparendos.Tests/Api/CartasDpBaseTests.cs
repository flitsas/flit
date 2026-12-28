using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, base del sprint: los contratos de cartas, textos y membrete responden con datos reales o dicen que no están.</summary>
public sealed class CartasDpBaseTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Raiz = "/api/v1/comparendos";
    private static readonly string[] Operador = [Permisos.BandejaVer, Permisos.DpGenerar, Permisos.DpEnviar, Permisos.DpResponder, Permisos.RepresentantesGestionar, Permisos.ConfiguracionVer];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private async Task<(Guid Empresa, HttpClient Cliente)> EmpresaConRepresentanteAsync()
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaAsync(api, dp: true);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Operador));
        (await cliente.PostAsJsonAsync($"{Raiz}/representantes", new
        {
            alcance = "Empresa", tipoDocumento = "CC", numeroDocumento = "52123456", nombres = "Persona de Prueba", correo = "rl@gestora.test", cargo = "Representante legal",
            direccionNotificacion = "Calle 100 # 9A-45", permisoEnvioDp = true, permisoCambioContraventor = true,
        }, Ct)).EnsureSuccessStatusCode();
        return (empresa, cliente);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    [Fact]
    public async Task Preparar_AgrupaPorPropietarioYOrganismo_YDiceQuienQuedaFuera()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaConRepresentanteAsync();
        var ids = await IngresarAsync(api, empresa,
            Item("CARTA-1"), Item("CARTA-2") with { NumeroDocumentoInfractor = "9001234568" }, Item("CARTA-3", fotomulta: false), Item("CARTA-4"), Item("CARTA-5") with { NumeroDocumentoInfractor = "811000111" });
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa && c.Numero == "CARTA-4").ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));

        var r = await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids.Values }, Ct));

        var carta = r.GetProperty("cartas").EnumerateArray().Should().ContainSingle("el NIT con y sin dígito de verificación es el mismo dueño").Subject;
        carta.GetProperty("propietarioDocumento").GetString().Should().Be("900123456");
        carta.GetProperty("total").GetInt32().Should().Be(2);
        carta.GetProperty("valorTotal").GetDecimal().Should().Be(1_208_200m);
        carta.GetProperty("comparendos").EnumerateArray().Select(c => c.GetProperty("orden").GetInt32()).Should().Equal(1, 2);
        carta.GetProperty("comparendos")[0].GetProperty("argumentos")[0].GetProperty("nombre").GetString().Should().Be("Culpa no probada", "el nombre sale del texto aprobado");
        r.GetProperty("fuera").EnumerateArray().ToDictionary(f => f.GetProperty("numero").GetString()!, f => f.GetProperty("codigo").GetString())
            .Should().BeEquivalentTo(new Dictionary<string, string> { ["CARTA-3"] = "SIN_ARGUMENTOS", ["CARTA-4"] = "COMPARENDO_PAGADO", ["CARTA-5"] = "PROPIETARIO_AJENO" });
    }

    [Fact]
    public async Task VistaPrevia_DaElPdfDeLaCarta_YSiCambioLoDice()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaConRepresentanteAsync();
        var ids = (await IngresarAsync(api, empresa, Item("PREVIA-1"), Item("PREVIA-2"))).Values.ToList();
        var clave = (await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids }, Ct))).GetProperty("cartas")[0].GetProperty("clave").GetString();

        var pdf = await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/vista-previa.pdf", new { comparendoIds = ids, clave }, Ct);
        (await pdf.Content.ReadAsByteArrayAsync(Ct)).Take(4).Should().Equal("%PDF"u8.ToArray());

        var otra = await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/vista-previa.pdf", new { comparendoIds = ids.Take(1), clave }, Ct);
        otra.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await JsonAsync(otra)).GetProperty("code").GetString().Should().Be("CARTA_CAMBIO");
    }

    [Fact]
    public async Task OtraEmpresa_NoPreparaNiVeUnaCartaAjena()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, _) = await EmpresaConRepresentanteAsync();
        var (_, ajeno) = await EmpresaConRepresentanteAsync();
        var ids = (await IngresarAsync(api, empresa, Item("AJENA-1"))).Values.ToList();
        var carta = await SembrarCartaAsync(empresa, ids);

        (await ajeno.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ajeno.GetAsync($"{Raiz}/cartas-dp/{carta}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ajeno.GetAsync($"{Raiz}/cartas-dp/{carta}/documento.pdf", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await JsonAsync(await ajeno.GetAsync($"{Raiz}/cartas-dp", Ct))).GetProperty("total").GetInt32().Should().Be(0);
        (await ajeno.GetAsync($"{Raiz}/cartas-dp?empresa={empresa}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ListaResumenYFicha_CuentanPorComparendo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaConRepresentanteAsync();
        var ids = (await IngresarAsync(api, empresa, Item("FICHA-1", placa: "FIC001"), Item("FICHA-2"), Item("FICHA-3"))).Values.ToList();
        var carta = await SembrarCartaAsync(empresa, ids);
        await api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.CartaId == carta && d.Orden == 1)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, EstadoDp.Respondido).SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.Favorable), Ct));

        var fila = (await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp?buscar=fic001", Ct))).GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        fila.GetProperty("respondidos").GetInt32().Should().Be(1);
        fila.GetProperty("favorables").GetInt32().Should().Be(1);
        fila.GetProperty("plazoVencido").GetBoolean().Should().BeFalse("el plazo vence el 03/11/2026");

        api.Reloj.Hoy(new DateOnly(2026, 11, 4));
        var vencida = (await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp?vencidas=true", Ct))).GetProperty("items")[0];
        vencida.GetProperty("puedeInsistir").GetBoolean().Should().BeTrue();
        var resumen = await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp/resumen", Ct));
        resumen.GetProperty("vencidas").GetInt32().Should().Be(1);
        resumen.GetProperty("porInsistir").GetInt32().Should().Be(1);

        var ficha = await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp/{carta}", Ct));
        ficha.GetProperty("comparendos").EnumerateArray().Select(c => c.GetProperty("orden").GetInt32()).Should().Equal(1, 2, 3);
        ficha.GetProperty("comparendos")[1].GetProperty("argumentos").EnumerateArray().Select(a => a.GetString()).Should().Equal("F", "G");
    }

    [Fact]
    public async Task LaCarta_LlevaLaCiudadDelRepresentante_YLaDireccionDelOrganismo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaConRepresentanteAsync();
        var rl = await api.EnDbAsync(db => db.RepresentantesLegales.Where(r => r.TenantId == empresa).Select(r => r.Id).SingleAsync(Ct));
        object Datos(string ciudad) => new
        {
            alcance = "Empresa", tipoDocumento = "CC", numeroDocumento = "52123456", nombres = "Persona de Prueba", cargo = "Representante legal",
            direccionNotificacion = "Calle 100 # 9A-45", ciudadNotificacion = ciudad, permisoEnvioDp = true, permisoCambioContraventor = true,
        };
        var ruta = $"{Raiz}/representantes/{rl}";
        (await cliente.PutAsJsonAsync(ruta, Datos(new string('x', 101)), Ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await JsonAsync(await cliente.PutAsJsonAsync(ruta, Datos(" Medellín "), Ct))).GetProperty("ciudadNotificacion").GetString().Should().Be("Medellín");
        var ids = (await IngresarAsync(api, empresa, Item("CIUDAD-1"))).Values.ToList();
        var organismo = await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).Select(c => c.OrganismoTransitoId!.Value).SingleAsync(Ct));

        var canal = await api.EnDbAsync(async db =>
        {
            // Sin guardar: el organismo es de todas las empresas y lo usan otras pruebas.
            var ot = await db.OrganismosTransito.AsNoTracking().SingleAsync(o => o.Id == organismo, Ct);
            return CanalesDp.Resolver(ot, new OrganismoCanalDp { OrganismoTransitoId = organismo, Direccion = "Carrera 1 # 2-3" });
        });
        canal.Direccion.Should().Be("Carrera 1 # 2-3");

        await using var scope = api.App.Services.CreateAsyncScope();
        var preparador = scope.ServiceProvider.GetRequiredService<PreparadorCartas>();
        var clave = (await preparador.PrepararAsync(empresa, new PedidoPreparar(ids), Ct)).Cartas[0].Clave;
        (await preparador.VistaPreviaAsync(empresa, new PedidoVistaPrevia(ids, clave), Ct)).Peticionario.Ciudad.Should().Be("Medellín");
    }

    [Fact]
    public async Task Textos_LaEmpresaUsaElDeFlit_HastaTenerUnoPropioAprobado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaConRepresentanteAsync();
        var estado = await JsonAsync(await cliente.GetAsync($"{Raiz}/textos-dp", Ct));
        estado.GetProperty("vigente").GetProperty("esDeFlit").GetBoolean().Should().BeTrue();
        estado.GetProperty("historial").GetArrayLength().Should().Be(0);
        (await cliente.GetAsync($"{Raiz}/textos-dp?alcance=flit", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // El abogado apaga la notificación (F): solo cambia para su empresa.
        var contenido = TextosDpSemilla.Contenido();
        var propio = contenido with { Argumentos = [.. contenido.Argumentos.Select(a => a with { Activo = a.Letra != LetraArgumento.F })] };
        await api.EnDbAsync(async db =>
        {
            db.TextosDpVersion.Add(new TextoDpVersion { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = 1, Estado = EstadoTextoDp.Aprobada, Contenido = propio.AJson(), CreadoEn = api.Reloj.Ahora });
            return await db.SaveChangesAsync(Ct);
        });
        var (otra, clienteOtra) = await EmpresaConRepresentanteAsync();
        (await LetrasAsync(empresa, cliente, "TEXTO-1")).Should().Equal("E", "G", "H");
        (await LetrasAsync(otra, clienteOtra, "TEXTO-2")).Should().Equal("E", "F", "G", "H");
        (await JsonAsync(await cliente.GetAsync($"{Raiz}/textos-dp", Ct))).GetProperty("flitMejoro").GetBoolean().Should().BeTrue("no salió de la versión vigente de FLIT");
    }

    [Fact]
    public async Task Argumentos_SalenDeLasResolucionesYElCobroDeCadaComparendo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaConRepresentanteAsync();
        var ids = await IngresarAsync(api, empresa, Item("HECHOS-1", fotomulta: false), Item("HECHOS-2", fotomulta: false), Item("HECHOS-3", fotomulta: false), Item("HECHOS-4", fotomulta: false));
        await api.EnDbAsync(async db =>
        {
            await db.Comparendos.Where(c => c.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(c => c.FechaImposicion, new DateOnly(2022, 1, 10)), Ct);
            await db.Comparendos.Where(c => c.Id == ids["HECHOS3"]).ExecuteUpdateAsync(u => u.SetProperty(c => c.NumeroCoactivo, "M-1").SetProperty(c => c.FechaCoactivo, new DateOnly(2023, 5, 2)), Ct);
            // La 1 tuvo una decisión a tiempo y otra tardía: cuenta la primera. La 2 solo tuvo la tardía. De una de la 4 no se sabe la fecha: no se afirma que se decidió tarde.
            db.Resoluciones.AddRange(Resuelta("HECHOS1", "R-1", 2022), Resuelta("HECHOS1", "R-2", 2024), Resuelta("HECHOS2", "R-3", 2024), Resuelta("HECHOS3", "R-4", 2022), Resuelta("HECHOS4", "R-5", 2024), Resuelta("HECHOS4", "R-6", null));
            return await db.SaveChangesAsync(Ct);
        });

        var r = await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids.Values }, Ct));

        r.GetProperty("cartas").EnumerateArray().SelectMany(c => c.GetProperty("comparendos").EnumerateArray())
            .ToDictionary(c => c.GetProperty("numero").GetString()!, c => string.Concat(c.GetProperty("argumentos").EnumerateArray().Select(a => a.GetProperty("letra").GetString())))
            .Should().BeEquivalentTo(new Dictionary<string, string> { ["HECHOS-1"] = "A", ["HECHOS-2"] = "AC", ["HECHOS-3"] = "B", ["HECHOS-4"] = "A" });

        Resolucion Resuelta(string comparendo, string numero, int? anio) => new()
        {
            Id = Guid.CreateVersion7(), TenantId = empresa, ComparendoId = ids[comparendo], NumeroComparendo = comparendo, Numero = numero, FechaResolucion = anio is { } a ? new DateOnly(a, 6, 1) : null, UltimaVezVistaEn = api.Reloj.Ahora,
        };
    }

    [Fact]
    public void Semilla_TraeLosDiezArgumentosCompletos_YSobreviveIdaYVuelta()
    {
        var c = TextosDpSemilla.Contenido();
        c.Argumentos.Select(a => a.Letra).Should().Equal(Enum.GetValues<LetraArgumento>());
        c.Argumentos.Should().OnlyContain(a => a.Activo && a.Titulo.Length > 0 && a.Norma.Length > 0 && a.Peticion.Length > 0 && a.Fundamento.Count > 0 && a.Pruebas.Count > 0);
        ContenidoTextoJson.Leer(c.AJson()).Should().BeEquivalentTo(c);
    }

    [Fact]
    public async Task CanalPorOrganismo_SoloElSuperAdmin()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente) = await EmpresaConRepresentanteAsync();
        (await cliente.GetAsync($"{Raiz}/admin/canales-dp", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await JsonAsync(await Super.GetAsync($"{Raiz}/admin/canales-dp?tamano=5", Ct))).GetProperty("total").GetInt32().Should().BeGreaterThan(200);
    }

    [Fact]
    public async Task SemillaDeCanales_CalzaConElCatalogo_YNoPisaLoQueCambioUnaPersona()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var filas = CanalesDpSemilla.Filas();
        filas.Select(f => f.Codigo).Should().OnlyHaveUniqueItems();
        filas.SelectMany(f => f.Correos).Should().OnlyContain(c => Enum.IsDefined(typeof(UsoCorreoOrganismo), c.Uso) && c.Correo.Contains('@'));
        filas.Where(f => f.Canal == "Portal").Should().OnlyContain(f => f.EnlacePortal != null);
        var sembrados = await api.EnDbAsync(db => db.OrganismosCanalDp.CountAsync(x => x.Origen == CanalesDpSemilla.Origen, Ct));
        sembrados.Should().Be(filas.Count, "todos los códigos de la semilla están en el catálogo");

        var (manual, semilla) = await api.EnDbAsync(async db =>
        {
            var dos = await db.OrganismosCanalDp.OrderBy(x => x.OrganismoTransitoId).Take(2).ToListAsync(Ct);
            (dos[0].Origen, dos[0].NombreOficial) = ("MANUAL", "Corregido a mano");
            dos[1].NombreOficial = "Versión vieja de la semilla";
            await db.SaveChangesAsync(Ct);
            await CanalesDpSemilla.SembrarAsync(db, api.Reloj.Ahora, conCorreos: true, Ct);
            await db.SaveChangesAsync(Ct);
            return (dos[0].NombreOficial, dos[1].NombreOficial);
        });
        manual.Should().Be("Corregido a mano");
        semilla.Should().NotBe("Versión vieja de la semilla");
    }

    [Fact]
    public void Canal_ElCorreoJudicialSoloSiElCatalogoNoTieneOtro()
    {
        var ot = new OrganismoTransito { Id = Guid.NewGuid(), Nombre = "TRÁNSITO DE PRUEBA" };
        var soloJudicial = CanalesDp.Resolver(ot, new OrganismoCanalDp { Correos = """[{"correo":"judicial@ot.test","uso":"NotificacionesJudiciales"}]""" });
        soloJudicial.Destino.Should().BeEmpty();
        soloJudicial.Copia.Should().Equal("judicial@ot.test");

        var completo = CanalesDp.Resolver(ot, new OrganismoCanalDp { Correos = """[{"correo":"pqr@ot.test","uso":"Peticiones"},{"correo":"PQR@ot.test","uso":"Comparendos"},{"correo":"cobro@ot.test","uso":"CobroCoactivo"}]""" });
        completo.Destino.Should().Equal("pqr@ot.test");
        completo.Copia.Should().Equal("cobro@ot.test");

        // Sin directorio: el judicial del catálogo es el último recurso y queda dicho.
        static OrganismoTransito Con(params string[] correos) => new() { Id = Guid.NewGuid(), Nombre = "TRÁNSITO DE PRUEBA", CorreosRadicacion = [.. correos] };
        CanalesDp.Resolver(Con("notificacionesJudiciales@ot.test"), null).Should().BeEquivalentTo(new { Destino = new[] { "notificacionesJudiciales@ot.test" }, SoloJudicial = true, CorreoEnLaCarta = "notificacionesJudiciales@ot.test" });
        CanalesDp.Resolver(Con("judicial@ot.test", "pqr@ot.test"), null).Should().BeEquivalentTo(new { Destino = new[] { "pqr@ot.test" }, Copia = new[] { "judicial@ot.test" }, SoloJudicial = false });
        CanalesDp.Resolver(Con("contactenos@judicial.test"), null).SoloJudicial.Should().BeFalse("cuenta el nombre del buzón, no su dominio");
        CanalesDp.Resolver(Con(), null).Should().BeEquivalentTo(new { Destino = Array.Empty<string>(), SoloJudicial = false });

        // Con directorio: antes que el judicial del catálogo, otro correo del organismo; y el que el directorio marca como judicial lo es aunque no lo diga su nombre.
        const string transito = """[{"correo":"juridico@ot.test","uso":"NotificacionesJudiciales"},{"correo":"transito@ot.test","uso":"OficinaTransito"}]""";
        CanalesDp.Resolver(Con("judicial@ot.test"), new OrganismoCanalDp { Correos = transito }).Destino.Should().Equal("transito@ot.test");
        CanalesDp.Resolver(Con("juridico@ot.test"), new OrganismoCanalDp { Correos = transito }).Destino.Should().Equal("transito@ot.test");

        // Por portal no se escribe en la carta, pero se guarda: con su dominio se reconoce la respuesta.
        var portal = CanalesDp.Resolver(Con("judicial@ot.test"), new OrganismoCanalDp { Canal = CanalRadicacionDp.Portal, Correos = "[]" });
        portal.Destino.Should().Equal("judicial@ot.test");
        portal.CorreoEnLaCarta.Should().BeNull();
    }

    [Fact]
    public void Membrete_ConUnaSolaBandaEnImagen_GeneraElPdf()
    {
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        var membrete = new MembretePdf(null, null, null) { BandaSuperior = png, TextoPie = "Carrera 1 # 2-3" };
        membrete.ConBandas.Should().BeTrue();
        new MembretePdf(null, null, null).ConBandas.Should().BeFalse();
        HtmlAPdf.Generar("<p>Hola</p>", membrete: membrete).Take(4).Should().Equal("%PDF"u8.ToArray());
    }

    private async Task<IEnumerable<string?>> LetrasAsync(Guid empresa, HttpClient cliente, string numero)
    {
        var ids = (await IngresarAsync(api, empresa, Item(numero))).Values;
        var r = await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids }, Ct));
        return r.GetProperty("cartas")[0].GetProperty("comparendos")[0].GetProperty("argumentos").EnumerateArray().Select(a => a.GetProperty("letra").GetString()).ToList();
    }

    /// <summary>Una carta enviada el 09/10/2026 (vence el 03/11/2026) con un derecho de petición por comparendo.</summary>
    private Task<Guid> SembrarCartaAsync(Guid empresa, List<Guid> comparendos) => api.EnDbAsync(async db =>
    {
        var ot = await db.Comparendos.Where(c => c.Id == comparendos[0]).Select(c => c.OrganismoTransitoId!.Value).SingleAsync(Ct);
        var carta = new CartaDp
        {
            Id = Guid.CreateVersion7(), TenantId = empresa, Radicado = $"DP-PRUEBA-{Guid.NewGuid():N}"[..30], PropietarioDocumento = NitGestora, OrganismoTransitoId = ot, Total = comparendos.Count,
            Estado = EstadoCartaDp.Enviada, FechaRadicacion = new DateOnly(2026, 10, 9), FechaLimiteRespuestaOt = new DateOnly(2026, 11, 3), CreadoEn = api.Reloj.Ahora,
        };
        db.CartasDp.Add(carta);
        db.DerechosPeticion.AddRange(comparendos.Select((id, i) => new DerechoPeticion
        {
            Id = Guid.CreateVersion7(), TenantId = empresa, ComparendoId = id, CartaId = carta.Id, Orden = i + 1, Argumentos = ["F", "G"], Radicado = carta.Radicado, OrganismoTransitoId = ot,
            Estado = EstadoDp.Enviado, FechaRadicacion = carta.FechaRadicacion, FechaLimiteRespuestaOt = carta.FechaLimiteRespuestaOt, CreadoEn = api.Reloj.Ahora,
        }));
        await db.SaveChangesAsync(Ct);
        return carta.Id;
    });
}

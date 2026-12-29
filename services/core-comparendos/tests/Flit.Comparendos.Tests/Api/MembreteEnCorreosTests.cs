using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, S3.3: cada correo sale con el membrete que publicó la empresa dueña del dato; sin uno propio, sale como hoy.</summary>
public sealed class MembreteEnCorreosTests(ApiConOcr api) : IClassFixture<ApiConOcr>
{
    private const string Base = "/api/v1/comparendos";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<Guid> IdAsync(HttpResponseMessage r) => (await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

    /// <summary>Corre un trabajo de fondo de verdad, solo para la empresa.</summary>
    private async Task CorrerAsync(TipoTrabajo tipo, Guid empresa)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetServices<IEjecutorTrabajo>().Single(e => e.Atiende(tipo)).EjecutarAsync(new SolicitudTrabajo(tipo, Disparo.Programado, empresa), CancellationToken.None);
    }

    /// <summary>Hace salir, por su camino normal, cada correo que lleva la marca de la empresa.</summary>
    private async Task EnviarTodosAsync(MembreteEnDocumentosTests.Caso caso)
    {
        var cliente = api.Cliente(new UsuarioDePrueba(caso.Empresa, [.. MembreteEnDocumentosTests.Todos, Permisos.ReportesConsultas, Permisos.ReportesProgramar]));
        (await cliente.PostAsJsonAsync($"{Base}/comparendos/{caso.Comparendo}/avisos", new { tipo = "Aviso1" }, Ct)).EnsureSuccessStatusCode();
        (await cliente.PostAsJsonAsync($"{Base}/ocr/documentos/{caso.DocumentoOcr}/asociar", new { reemplazar = false }, Ct)).EnsureSuccessStatusCode();
        (await cliente.PostAsync($"{Base}/comparendos/{caso.Comparendo}/cambio-contraventor", null, Ct)).EnsureSuccessStatusCode();

        var consulta = await IdAsync(await cliente.PostAsJsonAsync($"{Base}/reportes/consultas/saved", new
        {
            nombre = "Consulta de prueba",
            definition = new { fechas = new { campo = "fechaImposicion", preset = "personalizado", from = new DateOnly(2026, 9, 1), to = new DateOnly(2026, 10, 9) }, condiciones = Array.Empty<object>(), columnas = new[] { "numero" } },
        }, Ct));
        foreach (var cuerpo in new[] { null, "Hola,\n\n{{tabla}}" })
            await IdAsync(await cliente.PostAsJsonAsync($"{Base}/reportes/consultas/programaciones", new { consultaId = consulta, periodicidad = "semanal", diasSemana = new[] { 5 }, hora = "08:00", destinatarios = new[] { "destino@example.test" }, cuerpo, activa = true }, Ct));
        await IdAsync(await cliente.PostAsJsonAsync($"{Base}/reportes/informes-programados", new { periodicidad = "semanal", diasSemana = new[] { 5 }, hora = "08:00", destinatarios = new[] { "destino@example.test" }, activa = true }, Ct));

        await api.EnDbAsync(async db =>
        {
            var vencida = api.Reloj.Ahora.AddMinutes(-1);
            await db.ConsultasProgramadas.Where(x => x.TenantId == caso.Empresa).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, vencida), Ct);
            await db.InformesProgramados.Where(x => x.TenantId == caso.Empresa).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, vencida), Ct);
            var empresa = await db.ConfiguracionesEmpresa.SingleAsync(e => e.TenantId == caso.Empresa, Ct);
            (empresa.DestinatariosReportes, empresa.DpAutomaticoActivo, empresa.CorreosAlertaOperativa) = (["destino@example.test"], true, ["destino@example.test"]);
            // Uno que lleva horas sin confirmación: basta para que salga el resumen del envío automático.
            var c = await db.Comparendos.SingleAsync(x => x.Id == caso.Comparendo, Ct);
            db.DerechosPeticion.Add(new DerechoPeticion
            {
                Id = Guid.NewGuid(), TenantId = caso.Empresa, ComparendoId = c.Id, TipologiaId = Guid.NewGuid(), PlantillaVersionId = Guid.NewGuid(), Radicado = $"MC-{Guid.NewGuid():N}"[..20],
                OrganismoTransitoId = c.OrganismoTransitoId!.Value, DocumentoArchivoId = Guid.NewGuid(), EstadoLegalAlRadicar = "EnTiempo", Estado = EstadoDp.Enviando, EnvioAutomatico = true,
                EnviadoPor = Guid.Empty, CreadoEn = api.Reloj.Ahora.AddHours(-5),
            });
            await db.SaveChangesAsync(Ct);
        });
        foreach (var tipo in new[] { TipoTrabajo.ConsultasProgramadas, TipoTrabajo.ReporteSemanal, TipoTrabajo.EnvioAutomaticoDp })
            await CorrerAsync(tipo, caso.Empresa);
    }

    private async Task<List<(TipoComunicacion Tipo, string Html)>> CorreosAsync(Guid empresa)
    {
        var filas = await api.EnDbAsync(db => (from c in db.Comunicaciones
                                               join f in db.Archivos on c.CuerpoHtmlArchivoId equals f.Id
                                               where c.TenantId == empresa && c.PlantillaClave != "comparendos.prueba"
                                               select new { c.Tipo, f.Referencia }).ToListAsync(Ct));
        await using var scope = api.App.Services.CreateAsyncScope();
        var almacen = scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>();
        var correos = new List<(TipoComunicacion, string)>();
        foreach (var f in filas)
            correos.Add((f.Tipo, Encoding.UTF8.GetString((await almacen.LeerAsync(f.Referencia, Ct))!)));
        return correos;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CadaCorreo_SaleConLoQuePublicoLaEmpresa_YSinPublicarComoHoy(bool renting, bool publica)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        // En el canal de Renting no se edita el membrete: el que tiene uno lo publicó antes de cambiar de canal.
        var caso = await MembreteEnDocumentosTests.PrepararAsync(api);
        var clave = publica ? await MembreteEmpresaTests.PublicarCorreoAsync(api, caso.Empresa) : Guid.Empty;
        if (renting)
            MembreteEmpresaTests.PasarAlCanalDeRenting(api, caso.Empresa);

        await EnviarTodosAsync(caso);

        var correos = await CorreosAsync(caso.Empresa);
        correos.Select(c => c.Tipo).Distinct().Should().BeEquivalentTo([
            TipoComunicacion.Aviso1, TipoComunicacion.Evidencia, TipoComunicacion.CambioContraventorOt, TipoComunicacion.Aviso4, TipoComunicacion.ConsultaProgramada,
            TipoComunicacion.InformeProgramado, TipoComunicacion.ReporteSemanal, TipoComunicacion.ResumenEnvioAutomaticoDp]);
        correos.Count(c => c.Tipo == TipoComunicacion.ConsultaProgramada).Should().Be(2, "con el texto de siempre y con uno propio");
        var esperado = publica ? "empresa" : renting ? "renting" : "flit";
        string.Join(" | ", correos.Select(c => (c.Tipo, Marco: Marco(c.Html, clave))).Where(c => c.Marco != esperado).Select(c => $"{c.Tipo}: {c.Marco}")).Should().BeEmpty($"todos salen con el marco «{esperado}»");
        if (renting)
            correos.Where(c => c.Html.Contains("flit", StringComparison.OrdinalIgnoreCase)).Select(c => c.Tipo).Should().BeEmpty("a la gente de Renting no se le menciona");
    }

    /// <summary>De quién es el marco de un correo. Con el de la empresa van sus dos imágenes, su texto y su color, y nada de los otros.</summary>
    private static string Marco(string html, Guid clave)
    {
        bool Hay(string texto) => html.Contains(texto, StringComparison.Ordinal);
        string[] propio = [$"/publico/membrete/{clave:N}/encabezado-correo", $"/publico/membrete/{clave:N}/pie-correo", "Carrera 7 # 1-23", "#8A1538"], deFlit = ["/flit-banner-correo.png"], deRenting = ["/renting-cabecera"];
        string[] ajenoAlPropio = ["/flit-", "/renting-", "#2F6FED", "linear-gradient"];
        return propio.All(Hay) && !ajenoAlPropio.Any(Hay) ? "empresa"
            : propio.Any(Hay) ? "mezclado: " + string.Join(", ", ajenoAlPropio.Where(Hay).Concat(propio.Where(p => !Hay(p))))
            : deFlit.All(Hay) && !Hay("/renting-") ? "flit" : deRenting.All(Hay) && !Hay("/flit-") ? "renting" : "ninguno";
    }

    [Fact]
    public async Task UnaVersionSoloDeCorreos_DejaLosDocumentosComoEstaban_YUnaSoloDeDocumentosDejaLosCorreos()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (flit, renting, documentos) = (await EmpresaAsync(api), await EmpresaAsync(api), await EmpresaAsync(api));
        await MembreteEmpresaTests.PublicarCorreoAsync(api, flit);
        await MembreteEmpresaTests.PublicarCorreoAsync(api, renting);
        MembreteEmpresaTests.PasarAlCanalDeRenting(api, renting);
        await MembreteEmpresaTests.PublicarBandaAsync(api, documentos);

        await using var scope = api.App.Services.CreateAsyncScope();
        var marca = scope.ServiceProvider.GetRequiredService<IMarcaEmpresa>();
        (await marca.VigenteAsync(flit, Ct)).Should().Match<MarcaVigente>(m => m.Documento == MembretePdf.Flit && m.Correo != null);
        (await marca.VigenteAsync(renting, Ct)).Should().Match<MarcaVigente>(m => m.Documento == null && m.Correo != null, "su carta sigue sin membrete, no con el de FLIT");
        (await marca.VigenteAsync(documentos, Ct)).Should().Match<MarcaVigente>(m => m.Documento!.BandaSuperior != null && m.Correo == null);
    }

    /// <summary>Un almacén que falla como el de verdad (la espera se vence) o cuenta cuántas veces se lee.</summary>
    private sealed class AlmacenDePrueba(IAlmacenArchivos? interno) : IAlmacenArchivos
    {
        public int Lecturas { get; private set; }

        public Task<ArchivoGuardado> GuardarAsync(Guid empresaId, string tipo, string nombre, string contentType, byte[] contenido, CancellationToken ct) => throw new NotSupportedException();

        public Task<byte[]?> LeerAsync(string referencia, CancellationToken ct)
        {
            Lecturas++;
            return interno is null ? throw new TaskCanceledException("La espera se venció.") : interno.LeerAsync(referencia, ct);
        }
    }

    [Fact]
    public async Task UnLogo_VaConSuAncho_IgualEnLaVistaPreviaYEnUnReenvio_YSeMideUnaSolaVez()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var editor = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ConfiguracionVer, Permisos.MembreteEditar]));
        var version = await IdAsync(await editor.PostAsync($"{Base}/membrete/borrador", null, Ct));
        (await MembreteEmpresaTests.SubirAsync(editor, "encabezado-correo", MembreteEmpresaTests.Imagen(180, 60))).EnsureSuccessStatusCode();
        (await MembreteEmpresaTests.SubirAsync(editor, "pie-correo", MembreteEmpresaTests.Imagen(1280, 120))).EnsureSuccessStatusCode();
        var previa = await (await editor.GetAsync($"{Base}/membrete/{version}/vista-previa-correo", Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        previa.GetProperty("html").GetString().Should().Contain("width=\"180\"", "la vista previa muestra lo mismo que saldrá");
        (await MembreteEmpresaTests.PublicarBorradorAsync(editor)).EnsureSuccessStatusCode();

        await using var scope = api.App.Services.CreateAsyncScope();
        var servicios = scope.ServiceProvider;
        var almacen = new AlmacenDePrueba(servicios.GetRequiredService<IAlmacenArchivos>());
        using var memoria = new CacheMembretes();
        MarcaEmpresa Marca(IAlmacenArchivos a, CacheMembretes c) => ActivatorUtilities.CreateInstance<MarcaEmpresa>(servicios, ActivatorUtilities.CreateInstance<RegistroArchivos>(servicios, a), c);
        var vigente = (await Marca(almacen, memoria).VigenteAsync(empresa, Ct)).Correo;
        (vigente!.AnchoEncabezado, vigente.AnchoPie).Should().Be((180, null));
        (await Marca(almacen, memoria).DeVersionAsync(empresa, version, Ct)).Correo.Should().Be(vigente, "un reenvío se ve igual");
        almacen.Lecturas.Should().Be(2, "cada imagen se lee una vez y no en cada correo");

        // Con el almacén caído el correo sale: solo no se sabe el ancho.
        using var vacia = new CacheMembretes();
        (await Marca(new AlmacenDePrueba(null), vacia).VigenteAsync(empresa, Ct)).Correo.Should().Be(vigente with { AnchoEncabezado = null });
        (await Marca(almacen, vacia).VigenteAsync(empresa, Ct)).Correo.Should().Be(vigente, "la falla no se recuerda");
    }

    [Fact]
    public async Task LaImagenPublica_SoloSirveLasDosPiezasDeCorreoDeLoQueYaSalio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var editor = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ConfiguracionVer, Permisos.MembreteEditar]));
        using var cualquiera = api.Anonimo();
        var correo = MembreteEmpresaTests.Imagen(1280, 240);
        (await editor.PostAsync($"{Base}/membrete/borrador", null, Ct)).EnsureSuccessStatusCode();
        foreach (var (pieza, imagen) in new[] { ("encabezado-correo", correo), ("pie-correo", MembreteEmpresaTests.Imagen(1280, 120, jpg: true)), ("encabezado", MembreteEmpresaTests.Imagen(2550, 300)), ("pie", MembreteEmpresaTests.Imagen(2550, 200)) })
            (await MembreteEmpresaTests.SubirAsync(editor, pieza, imagen)).EnsureSuccessStatusCode();
        var clave = await api.EnDbAsync(db => db.MembretesEmpresa.Where(m => m.TenantId == empresa).Select(m => m.ClavePublica).SingleAsync(Ct));
        Task<HttpResponseMessage> Pedir(object k, string pieza) => cualquiera.GetAsync($"{Base}/publico/membrete/{k}/{pieza}", Ct);

        // Lo que no se sirve responde siempre lo mismo: no se puede averiguar si la clave existe ni en qué estado está.
        var noExiste = await Pedir(Guid.NewGuid(), "encabezado-correo");
        noExiste.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var respuesta = await noExiste.Content.ReadAsStringAsync(Ct);
        async Task NoSirveAsync(string pieza, string motivo)
        {
            var r = await Pedir(clave, pieza);
            (r.StatusCode, await r.Content.ReadAsStringAsync(Ct)).Should().Be((HttpStatusCode.NotFound, respuesta), motivo);
        }

        await NoSirveAsync("encabezado-correo", "un borrador no existe para nadie de afuera");
        (await MembreteEmpresaTests.PublicarBorradorAsync(editor)).EnsureSuccessStatusCode();
        foreach (var pieza in new[] { "encabezado", "pie", "fondo", "otra" })
            await NoSirveAsync(pieza, "con la hoja membretada se falsifica una carta");

        var imagenPublica = await Pedir(clave.ToString("N"), "encabezado-correo");
        imagenPublica.StatusCode.Should().Be(HttpStatusCode.OK);
        (await imagenPublica.Content.ReadAsByteArrayAsync(Ct)).Should().Equal(correo);
        imagenPublica.Content.Headers.ContentType!.ToString().Should().Be("image/png");
        imagenPublica.Headers.CacheControl!.ToString().Should().Contain("private").And.Contain("max-age=31536000", "la caché es de quien mira: el proxy puede poner ahí la cookie de la sesión");
        imagenPublica.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        imagenPublica.Headers.GetValues("Content-Security-Policy").Should().Equal("default-src 'none'; sandbox");
        (await Pedir(clave, "pie-correo")).Content.Headers.ContentType!.ToString().Should().Be("image/jpeg");

        // Retirada, los correos que ya salieron se siguen viendo.
        (await editor.PostAsync($"{Base}/membrete/retirar", null, Ct)).EnsureSuccessStatusCode();
        (await Pedir(clave, "encabezado-correo")).StatusCode.Should().Be(HttpStatusCode.OK);
        await NoSirveAsync("encabezado", "tampoco retirada");

        // Un archivo de otra empresa no sale, aunque la fila lo señale y ya esté en memoria por la suya.
        var otra = await EmpresaAsync(api);
        var claveDeLaOtra = await MembreteEmpresaTests.PublicarCorreoAsync(api, otra);
        (await Pedir(claveDeLaOtra, "encabezado-correo")).StatusCode.Should().Be(HttpStatusCode.OK);
        await api.EnDbAsync(async db =>
        {
            var ajeno = await db.MembretesEmpresa.Where(m => m.TenantId == otra).Select(m => m.EncabezadoCorreoArchivoId).SingleAsync(Ct);
            await db.MembretesEmpresa.Where(m => m.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(m => m.EncabezadoCorreoArchivoId, ajeno), Ct);
        });
        await NoSirveAsync("encabezado-correo", "es de otra empresa");
    }

    [Fact]
    public async Task LaImagenPublica_TieneSuPropioLimite_MasAmplioQueElDelPortal()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        using var cliente = api.Anonimo();
        cliente.DefaultRequestHeaders.Add("X-Real-IP", "203.0.113.77");
        var ruta = $"{Base}/publico/membrete/{Guid.NewGuid()}/ninguna";
        for (var i = 0; i < 600; i++)
            (await cliente.GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, $"petición {i + 1}: el proxy de un lector de correo pide por miles de personas");
        (await cliente.GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        cliente.DefaultRequestHeaders.Remove("X-Real-IP");
        cliente.DefaultRequestHeaders.Add("X-Real-IP", "203.0.113.78");
        (await cliente.GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, "el límite es por dirección");
    }

    [Theory]
    [InlineData("203.0.113.77", "203.0.113.77")]
    [InlineData(" 2001:DB8::1 ", "2001:db8::1")]
    [InlineData("otro-visitante-123", "10.0.0.9")]
    [InlineData("", "10.0.0.9")]
    public void ElLimiteCuentaPorUnaIpDeVerdad(string cabecera, string cuenta)
    {
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.9");
        http.Request.Headers["X-Real-IP"] = cabecera;
        Flit.Comparendos.Api.Modulos.Portal.PortalEndpoints.IpDe(http).Should().Be(cuenta, "con un texto cualquiera se evadiría el límite");
    }

    [Fact]
    public async Task ElBorradorSeVeEnUnCorreoAntesDePublicarlo_YOtraEmpresaNo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var editor = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ConfiguracionVer, Permisos.MembreteEditar]));
        var borrador = await IdAsync(await editor.PostAsync($"{Base}/membrete/borrador", null, Ct));
        var ruta = $"{Base}/membrete/{borrador}/vista-previa-correo";
        async Task<string> Html(HttpClient c)
        {
            var r = await (await c.GetAsync(ruta, Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
            r.GetProperty("asunto").GetString().Should().NotBeNullOrWhiteSpace();
            return r.GetProperty("html").GetString()!;
        }

        (await Html(editor)).Should().Contain("/flit-banner-correo.png", "vacío, el correo sale como hoy");
        var imagen = MembreteEmpresaTests.Imagen(1280, 240);
        (await MembreteEmpresaTests.SubirAsync(editor, "encabezado-correo", imagen)).EnsureSuccessStatusCode();
        (await editor.PutAsJsonAsync($"{Base}/membrete/borrador", new { colorCorreo = "#8A1538", textoPieCorreo = "Calle <1>" }, Ct)).EnsureSuccessStatusCode();
        var html = await Html(editor);
        html.Should().Contain($"data:image/png;base64,{Convert.ToBase64String(imagen)}", "un borrador no tiene dirección pública").And.Contain("#8A1538").And.Contain("Calle &lt;1&gt;")
            .And.NotContain("/flit-banner-correo.png").And.NotContain("/publico/membrete/");

        (await Html(api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)))).Should().Be(html);
        (await api.Cliente(new UsuarioDePrueba(await EmpresaAsync(api), [Permisos.ConfiguracionVer])).GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer])).GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}

/// <summary>El marco del correo con el membrete de una empresa, sin base de datos.</summary>
public sealed class MarcoDeCorreoTests
{
    private const string Recursos = "https://ejemplo.test/correo";
    private static readonly MarcaCorreo Marca = new("https://ejemplo.test/encabezado", "https://ejemplo.test/pie", "#8A1538", "Carrera 7 <1>");

    public static TheoryData<TipoPlantilla, ConjuntoPlantillas> Correos()
    {
        var casos = new TheoryData<TipoPlantilla, ConjuntoPlantillas>();
        foreach (var tipo in Enum.GetValues<TipoPlantilla>().Where(ServicioPlantillas.EsCorreo))
        {
            casos.Add(tipo, ConjuntoPlantillas.Flit);
            casos.Add(tipo, ConjuntoPlantillas.Renting);
        }

        return casos;
    }

    private static string Armar(TipoPlantilla tipo, ConjuntoPlantillas conjunto, MarcaCorreo? marca) =>
        ServicioPlantillas.Armar(new PlantillaVersion { Asunto = "Asunto", CuerpoHtml = "<p style=\"color:#2F6FED\">Comparendo {{comparendo.numero}}</p>" }, tipo,
            new Dictionary<string, string?> { ["empresa.razon_social"] = "Empresa <Ejemplo>", ["comparendo.numero"] = "123" }, conjunto, Recursos, marca).Html;

    [Theory]
    [MemberData(nameof(Correos))]
    public void CadaPlantillaDeCorreo_TomaElMarcoDeLaEmpresa(TipoPlantilla tipo, ConjuntoPlantillas conjunto)
    {
        var html = Armar(tipo, conjunto, Marca);

        html.Should().Contain(Marca.EncabezadoUrl).And.Contain(Marca.PieUrl).And.Contain("Carrera 7 &lt;1&gt;").And.Contain("<p style=\"color:#8A1538\">Comparendo 123</p>");
        html.Should().NotContain($"{Recursos}/").And.NotContain("#2F6FED").And.NotContain("#557EFF").And.NotContain("<Ejemplo>");
        if (conjunto == ConjuntoPlantillas.Renting)
            html.Should().NotContainEquivalentOf("flit").And.NotContain("Cordialmente").And.Contain(tipo == TipoPlantilla.CorreoDpOt ? ">Empresa &lt;Ejemplo&gt;</p>" : ">Empresa &lt;Ejemplo&gt; · Correo automático, no lo respondas.</p>");
        else
            html.Should().Contain("con FLIT").And.Contain("soporte@flitsas.com");
        html.Contains("Cordialmente", StringComparison.Ordinal).Should().Be(Armar(tipo, conjunto, null).Contains("Cordialmente", StringComparison.Ordinal), "la firma no cambia con el membrete");
    }

    [Theory]
    [InlineData("#8A1538", "#8A1538", "#FFFFFF")]
    [InlineData("#FFD400", "#162744", "#162744")]
    [InlineData("#FFFFFF", "#162744", "#162744")]
    [InlineData("#000000", "#000000", "#FFFFFF")]
    [InlineData("#F58220", "#162744", "#162744")]
    public void ConCualquierColor_ElTituloYElBotonSeLeen(string color, string titulo, string sobreElBoton)
    {
        var html = HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Flit, "Título", HtmlCorreo.Boton("Ver", "https://ejemplo.test/?a=1&b=2", color), "Empresa", Recursos, Marca with { Color = color });

        html.Should().Contain($"font-weight:700;color:{titulo};text-align:center").And.Contain($"bgcolor=\"{color}\"").And.Contain($"font-weight:600;color:{sobreElBoton};text-decoration:none").And.Contain("?a=1&amp;b=2");
    }

    [Fact]
    public void SinImagenDeEncabezado_VaElNombreDeLaEmpresaSobreSuColor_YSinColorConLosDeSiempre()
    {
        var html = HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Flit, "Título", "<p>Cuerpo</p>", "Empresa <Ejemplo>", Recursos, new MarcaCorreo(null, null, "#FFD400", null));
        html.Should().Contain("bgcolor=\"#FFD400\"").And.Contain("color:#162744;font-size:18px").And.Contain("Empresa &lt;Ejemplo&gt;</td>").And.NotContain("<img");

        HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Flit, "Título", "<p>Cuerpo</p>", "Empresa", Recursos, Marca with { Color = null }).Should().Contain("#557EFF", "sin color propio, el azul de siempre");
        HtmlCorreo.Boton("Ver", "https://ejemplo.test").Should().Contain("linear-gradient");
    }

    [Theory]
    [InlineData(1280, 240, null)] // banda
    [InlineData(1280, 400, null)] // la cabecera más alta de hoy
    [InlineData(640, 100, null)]
    [InlineData(639, 100, 576)] // alargada, pero se vería borrosa de borde a borde
    [InlineData(300, 40, 300)]
    [InlineData(180, 60, 180)]
    [InlineData(640, 600, 128)]
    [InlineData(600, 600, 120)]
    [InlineData(2000, 1000, 240)]
    [InlineData(200, 500, 48)]
    [InlineData(2, 2000, 1)]
    public void UnLogoNuncaSeAgrandaNiPasaDeSuAlto_YSoloUnaBandaDeVerdadVaDeBordeABorde(int ancho, int alto, int? enCorreo) =>
        new ImagenMembrete([], "image/png", ancho, alto).AnchoEnCorreo.Should().Be(enCorreo);

    [Fact]
    public void ElAnchoDeUnLogoVaComoAtributo_YSinAnchoLaImagenVaDeBordeABorde()
    {
        string Correo(MarcaCorreo marca) => HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Flit, "Título", "<p>Cuerpo</p>", "Empresa <Ejemplo>", Recursos, marca);

        const string DeBordeABorde = "width=\"640\" style=\"display:block;width:100%;max-width:640px";
        Correo(Marca).Split(DeBordeABorde).Should().HaveCount(3, "arriba y abajo");
        var conLogos = Correo(Marca with { AnchoEncabezado = 180, AnchoPie = 90 });
        conLogos.Should().NotContain(DeBordeABorde).And.Contain("src=\"https://ejemplo.test/encabezado\" alt=\"Empresa &lt;Ejemplo&gt;\" width=\"180\" style=\"display:block;margin:0 auto;width:180px;max-width:100%;")
            .And.Contain("src=\"https://ejemplo.test/pie\" alt=\"Empresa &lt;Ejemplo&gt;\" width=\"90\"");
    }

    /// <summary>Con <c>COMPARENDOS_CORREO_OUT=/ruta</c> deja correos de muestra para verlos en el navegador.</summary>
    [Fact]
    public void Muestra_EscribeCorreosDeEjemplo()
    {
        var carpeta = Environment.GetEnvironmentVariable("COMPARENDOS_CORREO_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(carpeta), "Solo a pedido: COMPARENDOS_CORREO_OUT=/ruta");
        var semilla = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Flit.Comparendos.Api", "Semillas", "Plantillas", "CorreoAviso1.html"));
        string Datos(byte[] imagen) => $"data:image/png;base64,{Convert.ToBase64String(imagen)}";
        var completa = new MarcaCorreo(Datos(MembreteEmpresaTests.Imagen(1280, 240, color: "#8A1538")), Datos(MembreteEmpresaTests.Imagen(1280, 100, color: "#3B0A19")), "#8A1538", "Empresa de Ejemplo S.A.S. · Carrera 7 # 1-23, Bogotá");
        var marcas = new Dictionary<string, MarcaCorreo> { ["completa"] = completa, ["clara-sin-imagen"] = new(null, null, "#FFD400", "Carrera 7 # 1-23"), ["solo-texto"] = new(null, null, null, "Carrera 7 # 1-23") };
        foreach (var (nombre, ancho, alto) in new[] { ("logo", 180, 60), ("logo-grande", 640, 600), ("cuadrado", 600, 600), ("vertical", 200, 500) })
        {
            var imagen = MembreteEmpresaTests.Imagen(ancho, alto, color: "#8A1538");
            var enCorreo = ImagenMembrete.Leer(imagen)!.AnchoEnCorreo;
            marcas[nombre] = new MarcaCorreo(Datos(imagen), Datos(imagen), "#8A1538", "Carrera 7 # 1-23", enCorreo, enCorreo);
        }

        foreach (var (nombre, marca) in marcas)
        {
            foreach (var conjunto in Enum.GetValues<ConjuntoPlantillas>())
            {
                var valores = ContextoPlantilla.Ejemplo();
                valores["empresa.razon_social"] = "Empresa de Ejemplo S.A.S.";
                File.WriteAllText(Path.Combine(carpeta!, $"{nombre}-{conjunto}-aviso.html"), ServicioPlantillas.Armar(new PlantillaVersion { Asunto = "Aviso", CuerpoHtml = semilla }, TipoPlantilla.CorreoAviso1, valores, conjunto, Recursos, marca).Html);
            }

            File.WriteAllText(Path.Combine(carpeta!, $"{nombre}-reporte.html"), HtmlCorreo.DeEmpresa(ConjuntoPlantillas.Flit, "Cierre semanal de comparendos",
                HtmlCorreo.Tabla([("Deuda activa total", "$ 12.345.678 en 12 comparendos"), ("Comparendos nuevos", "3 por $ 1.812.300")]) + HtmlCorreo.Boton("Ver el dashboard", "https://ejemplo.test", marca.Color), "Empresa de Ejemplo S.A.S.", Recursos, marca));
        }
    }
}

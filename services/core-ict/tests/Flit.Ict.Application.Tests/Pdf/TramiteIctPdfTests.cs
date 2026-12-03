using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Flit.Ict.Api.Authorization;
using Flit.Ict.Api.Endpoints;
using Flit.Ict.Api.Pdf;
using Flit.Ict.Application.Tests.Observability;
using Flit.Ict.Domain.Enums;
using Flit.Ict.Domain.Trazabilidad;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Flit.Ict.Application.Tests.Pdf;

/// <summary>
/// Feature B (Oleada 4) — PDF del trámite de la integración: el BORDE (mismo acceso y alcance que <c>/recorrido</c>, H-1, H-2, tope,
/// cabeceras) sobre un <c>TestServer</c> con las consultas sustituidas, el mapper (novedad por catálogo cerrado, listas blancas,
/// referencia) y el PDF real con pdftotext.
/// </summary>
public sealed class TramiteIctPdfTests : IAsyncLifetime
{
    private static readonly Guid TenantId = Guid.Parse("92569aac-ede9-48f1-9a0e-4a724bade866");
    private static readonly DateTime T0 = new(2026, 11, 20, 14, 0, 0, DateTimeKind.Utc);
    private const long Numero = 1001;
    private const string Url = "/api/v1/ict/trazabilidad/tramites/1001/pdf";

    private readonly IRecorridoTramiteQuery _recorridos = Substitute.For<IRecorridoTramiteQuery>();
    private readonly IConsultasFuenteQuery _consultas = Substitute.For<IConsultasFuenteQuery>();
    private readonly IDocumentoPdfGenerador _generador = Substitute.For<IDocumentoPdfGenerador>();
    private DocumentoPdf? _generado;
    private WebApplication? _app;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _generador.Generar(Arg.Do<DocumentoPdf>(d => _generado = d), Arg.Any<DateTimeOffset>()).Returns([0x25, 0x50, 0x44, 0x46]);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(Substitute.For<ITrazabilidadBandejaQuery>());
        builder.Services.AddSingleton(Substitute.For<ITiposTramiteQuery>());
        builder.Services.AddSingleton(_recorridos);
        builder.Services.AddSingleton(_consultas);
        builder.Services.AddSingleton(Substitute.For<IDatosTramiteQuery>());
        builder.Services.AddSingleton(Substitute.For<ILogTramiteQuery>());
        builder.Services.AddSingleton(Substitute.For<IRevelarDatosPersonalesQuery>());
        builder.Services.AddSingleton(_generador);
        builder.Configuration["Jwt:PublicKeyPem"] = PlatformTokenTestKit.PublicKeyPem;
        builder.Services.AddIctPlatformTokenValidation(builder.Configuration, builder.Environment);
        _app = builder.Build();
        _app.UseIctPlatformToken();
        _app.MapIctTrazabilidadEndpoints();
        await _app.StartAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
            await _app.DisposeAsync();
    }

    // ── Borde ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task ConPermiso_DelTenant_200_ConArchivoSeguro_NoStore_YMismaLecturaQueLaPantalla()
    {
        Existe(TenantId);

        var r = await Client(Token("AdminCompany", TenantId, "ict.trazabilidad.read")).GetAsync(Url, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        r.Content.Headers.ContentDisposition!.FileName.Should().Be("tramite-ict-1001.pdf");
        r.Headers.CacheControl!.NoStore.Should().BeTrue();
        r.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        r.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("sandbox");
        await _recorridos.Received(1).ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>());
        await _consultas.Received(1).ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SuperAdmin_LeeSinTenant_200()
    {
        Existe(null);

        var r = await Client(Token("SuperAdmin", null)).GetAsync(Url, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        await _recorridos.Received(1).ConsultarAsync(Numero, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SinPermiso_403_MismoCuerpoQueLaPantalla_YNoLee()
    {
        var r = await Client(Token("admin_tramites", TenantId, "ict.reportes.read")).GetAsync(Url, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await r.Content.ReadAsStringAsync(Ct)).Should().Contain("\"error\":\"forbidden\"");
        await _recorridos.DidNotReceiveWithAnyArgs().ConsultarAsync(default, default, Ct);
    }

    [Fact]
    public async Task OtroTenant_O_Inexistente_404_H2()
    {
        // La consulta filtra por tenant: el trámite de otra compañía llega como null, igual que uno que no existe.
        _recorridos.ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>()).Returns((RecorridoTramite?)null);

        var r = await Client(Token("AdminCompany", TenantId, "ict.trazabilidad.read")).GetAsync(Url, Ct);

        await EsProblema(r, HttpStatusCode.NotFound, TramitePdfMensajes.Fuera);
        _generador.DidNotReceiveWithAnyArgs().Generar(default!, default);
    }

    [Fact]
    public async Task ConsultasNull_404_H2()
    {
        _recorridos.ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>()).Returns(Recorrido());
        _consultas.ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>()).Returns((IReadOnlyList<ConsultaFuente>?)null);

        var r = await Client(Token("AdminCompany", TenantId, "ict.trazabilidad.read")).GetAsync(Url, Ct);

        await EsProblema(r, HttpStatusCode.NotFound, TramitePdfMensajes.Fuera);
    }

    [Fact]
    public async Task FalloAlArmar_500_H1_SinDetalleInterno()
    {
        Existe(TenantId);
        _generador.Generar(Arg.Any<DocumentoPdf>(), Arg.Any<DateTimeOffset>()).Throws(new InvalidOperationException("Npgsql host=10.0.0.5"));

        var r = await Client(Token("AdminCompany", TenantId, "ict.trazabilidad.read")).GetAsync(Url, Ct);

        var cuerpo = await EsProblema(r, HttpStatusCode.InternalServerError, TramitePdfMensajes.Fallo);
        cuerpo.Should().NotContain("Npgsql").And.NotContain("10.0.0.5");
    }

    [Fact]
    public async Task MasDelTope_500_H1_NuncaParcial()
    {
        _recorridos.ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>()).Returns(Recorrido());
        _consultas.ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(0, TramitePdfMensajes.TopeFilas + 1).Select(i => Consulta(intentos: i % 3)).ToList());

        var r = await Client(Token("AdminCompany", TenantId, "ict.trazabilidad.read")).GetAsync(Url, Ct);

        await EsProblema(r, HttpStatusCode.InternalServerError, TramitePdfMensajes.Fallo);
        _generador.DidNotReceiveWithAnyArgs().Generar(default!, default);
    }

    [Fact]
    public async Task EnElTope_200_ConTodasLasFilasSinCorte()
    {
        _recorridos.ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>()).Returns(Recorrido());
        _consultas.ConsultarAsync(Numero, TenantId, Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(0, TramitePdfMensajes.TopeFilas).Select(_ => Consulta()).ToList());

        var r = await Client(Token("AdminCompany", TenantId, "ict.trazabilidad.read")).GetAsync(Url, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        _generado!.Secciones.OfType<SeccionTabla>().Single().Filas.Should().HaveCount(TramitePdfMensajes.TopeFilas);
    }

    [Fact]
    public void NombreSeguro_SoloCaracteresPermitidos()
    {
        TramitePdfMensajes.NombreSeguro("tramite-ict-1001").Should().Be("tramite-ict-1001");
        TramitePdfMensajes.NombreSeguro("../a b\"c\r\n").Should().Be("a-b-c");
        TramitePdfMensajes.NombreSeguro("").Should().Be("tramite");
    }

    // ── Mapper ────────────────────────────────────────────────────────────

    [Fact]
    public void Mapear_TodosLosHitosEnOrden_EtiquetasDeLista_YConsultasSinRespuesta()
    {
        var d = TramiteIctPdfMapper.Mapear(Recorrido(), [Consulta(respuesta: "{\"documento\":\"1023456789\",\"token\":\"abc\"}")]);

        var linea = d.Secciones.OfType<SeccionLinea>().Single();
        linea.Tarjetas.Select(t => t.Titulo).Should().Equal(
            "Recibido por la integración", "Validación de negocio", "Consulta a fuentes externas", "Borrador de trámite creado");
        linea.Tarjetas.Select(t => t.Marca).Should().Equal("Completado", "Completado", "Con novedad", "Pendiente");
        d.Ficha.Should().Contain(c => c.Etiqueta == "Estado" && c.Valor == "Con novedades");
        var tabla = d.Secciones.OfType<SeccionTabla>().Single();
        tabla.Filas.Single().Should().Equal("Principal", "Conductor", "****6789", "Sí", "No", "2", "20/11/2026 09:05");
        Texto(d).Should().NotContain("token").And.NotContain("1023456789").And.NotContain("{");
    }

    [Fact]
    public void Mapear_CodigosDesconocidos_NoSeImprimenCrudos()
    {
        var r = Recorrido() with { Estado = "estado_nuevo_raro" };
        var hitos = r.Hitos.Select(h => h with { Etapa = "etapa_x", Resultado = "resultado_x" }).ToList();
        var d = TramiteIctPdfMapper.Mapear(r with { Hitos = hitos }, [Consulta(nivel: "ZZZZ", tipo: "OTRA")]);

        var texto = Texto(d);
        texto.Should().NotContain("estado_nuevo_raro").And.NotContain("etapa_x").And.NotContain("resultado_x")
            .And.NotContain("ZZZZ").And.NotContain("OTRA");
        d.Ficha.Should().NotContain(c => c.Etiqueta == "Estado");
        d.Secciones.OfType<SeccionLinea>().Single().Tarjetas.Should().OnlyContain(t => t.Titulo == "Etapa del recorrido" && t.Marca == "Sin clasificar");
    }

    [Fact]
    public void Novedad_FragmentosDelCatalogo_SeTraducen_YElMensajeDeLaExcepcionNoSale()
    {
        TramiteIctPdfMapper.NovedadLegible("CON NOVEDADES VALIDANDO REGLAS DE NEGOCIO:  plate tiene un formato errado; seller/email formato invalido;")
            .Should().Be("La placa tiene un formato errado; correo del vendedor con formato inválido.");
        TramiteIctPdfMapper.NovedadLegible(" plate tiene un formato errado; SOAT no vigente; vin tiene caracteres no validos;")
            .Should().Be("La placa tiene un formato errado; SOAT no vigente; el VIN tiene caracteres no válidos.");
        TramiteIctPdfMapper.NovedadLegible(" Fuentes externas no disponibles tras 5 intentos: Status(StatusCode=\"Unavailable\", Detail=\"Error connecting to subchannel http://core-api:5001\")")
            .Should().Be("Las fuentes externas no estuvieron disponibles tras 5 intentos.");
        TramiteIctPdfMapper.NovedadLegible(" La red del organismo de tránsito no está activa (network_inactive);")
            .Should().Be("La red del organismo de tránsito no está activa.");
        TramiteIctPdfMapper.NovedadLegible(NotasRecorrido.DocumentosPendientes).Should().Be("No se ha procesado porque no se han terminado de cargar los documentos adjuntos.");
    }

    [Fact]
    public void Novedad_TextoDesconocido_NoSeImprime_YSeCuenta()
    {
        TramiteIctPdfMapper.NovedadLegible("ERR_DESCONOCIDO cliente 1023456789 juan@correo.com").Should().Be(TramiteIctPdfMapper.SinNovedadLegible);
        TramiteIctPdfMapper.NovedadLegible(" SOAT no vigente; algo nuevo 1023456789; otra cosa;")
            .Should().Be("SOAT no vigente; 2 observaciones más.");
        TramiteIctPdfMapper.NovedadLegible(" SOAT no vigente; algo nuevo;").Should().Be("SOAT no vigente; otra observación.");
        TramiteIctPdfMapper.NovedadLegible("  ").Should().BeNull();
    }

    // ── Catálogo completo (REX): cada frase REAL de los productores sale traducida, nunca como novedad genérica ──

    public static TheoryData<string> FrasesDelSql()
    {
        var datos = new TheoryData<string>();
        foreach (var script in Flit.Ict.Infrastructure.Persistence.Sql.EmbeddedDdl.AllScriptsInOrder())
            foreach (var m in System.Text.RegularExpressions.Regex.Matches(
                         Flit.Ict.Infrastructure.Persistence.Sql.EmbeddedDdl.LoadUp(script), @"' ([^';]+);'").Cast<System.Text.RegularExpressions.Match>())
                if (!datos.Any(d => d.Data == m.Groups[1].Value))
                    datos.Add(m.Groups[1].Value);
        return datos;
    }

    [Theory]
    [MemberData(nameof(FrasesDelSql))]
    public void Catalogo_CubreCadaFraseDelSqlDeNegocio(string frase) => Traducida(frase);

    [Fact]
    public void Catalogo_LeeVariasFrasesDelSql_YNoSeQuedaCorto()
    {
        var frases = FrasesDelSql().Select(d => d.Data).ToList();
        frases.Should().HaveCountGreaterThan(30).And.Contain("traffic_secretary_code no esta habilitado para la compania")
            .And.Contain("traffic_secretary_code corresponde a un organismo de transito que no esta operativo");
        TramiteIctPdfMapper.NovedadLegible(" traffic_secretary_code no esta habilitado para la compania;").Should().Be("El organismo de tránsito no está habilitado para la compañía.");
        TramiteIctPdfMapper.NovedadLegible(" traffic_secretary_code corresponde a un organismo de transito que no esta operativo;").Should().Be("El organismo de tránsito no está operativo.");
    }

    [Fact]
    public void Catalogo_CubreLasFrasesDelValidadorDeFuentes()
    {
        var fuente = File.ReadAllText(Repo("src/Flit.Ict.Domain/Validation/ExternalSourceValidators.cs"));
        var frases = System.Text.RegularExpressions.Regex.Matches(fuente, @"(?:issues|warnings)\.Add\(""([^""]+)""\)").Select(m => m.Groups[1].Value).ToList();
        frases.Should().HaveCountGreaterThanOrEqualTo(6);
        foreach (var frase in frases)
            Traducida(frase);
        TramiteIctPdfMapper.NovedadLegible(" El actor tiene sanciones o medidas correctivas activas (RNMC);")
            .Should().Be("El actor tiene sanciones o medidas correctivas activas (RNMC).");
        TramiteIctPdfMapper.NovedadLegible(" SOAT no vigente; El actor presenta multas pendientes; el organismo de tránsito no aprobará la solicitud hasta resolverlas (paz y salvo);")
            .Should().Contain("SOAT no vigente").And.Contain("hasta resolverlas (paz y salvo)").And.NotContain("observaci");
    }

    [Fact]
    public void Catalogo_CubreLosMensajesDeCoreApi()
    {
        var fuente = File.ReadAllText(Repo("src/Flit.Ict.Infrastructure/Jobs/MaterializacionNovedades.cs"));
        var codigos = System.Text.RegularExpressions.Regex.Matches(fuente, @"""([A-Za-z_]+)"" =>").Select(m => m.Groups[1].Value).ToList();
        codigos.Should().HaveCountGreaterThanOrEqualTo(7);
        foreach (var codigo in codigos)
        {
            var mensaje = Flit.Ict.Infrastructure.Jobs.MaterializacionNovedades.MensajeError(codigo)!;
            var legible = TramiteIctPdfMapper.NovedadLegible($" {mensaje};");
            legible.Should().NotBe(TramiteIctPdfMapper.SinNovedadLegible).And.NotContain(codigo).And.NotContain("observaci");
        }
    }

    [Fact]
    public void Catalogo_CubreLosAvisosDeBorradorCreadoConNovedades()
    {
        var fuente = File.ReadAllText(Repo("src/Flit.Ict.Infrastructure/Jobs/MaterializacionNovedades.cs"));
        var codigos = System.Text.RegularExpressions.Regex.Matches(fuente, @"\[""([a-z]+_warning:[a-z_]+)""\]").Select(m => m.Groups[1].Value).ToList();
        codigos.Should().HaveCountGreaterThanOrEqualTo(4);
        foreach (var codigo in codigos)
        {
            var mensaje = Flit.Ict.Infrastructure.Jobs.MaterializacionNovedades.Mensaje(codigo)!;
            var legible = TramiteIctPdfMapper.NovedadLegible($" {mensaje};");
            legible.Should().StartWith(TramiteIctPdfMapper.BorradorConNovedades).And.NotContain(codigo).And.NotContain("observaci")
                .And.NotContain("borrador creado en FLIT", $"«{codigo}» tiene texto en el productor y debe salir traducido");
        }

        // Varios avisos juntos (unidos por «, »), uno sin texto y otra novedad del SP en el mismo comentario.
        var varios = Flit.Ict.Infrastructure.Jobs.MaterializacionNovedades.Mensaje("color_warning:fuera_de_catalogo;actors_warning:rol_sin_dato;combustible_warning:sin_equivalencia")!;
        TramiteIctPdfMapper.NovedadLegible($" plate tiene un formato errado; {varios};").Should().Be(
            "El borrador se creó con novedades; el color enviado no corresponde al catálogo de colores; el gestor debe elegirlo; " +
            "el combustible enviado no tiene equivalencia en el catálogo; el gestor debe elegirlo; la placa tiene un formato errado; otra observación.");
    }

    private static void Traducida(string frase)
    {
        var legible = TramiteIctPdfMapper.NovedadLegible($" {frase};");
        legible.Should().NotBe(TramiteIctPdfMapper.SinNovedadLegible, $"«{frase}» es una frase real de un productor");
        legible.Should().NotContain("observaci", $"«{frase}» no debe contarse como observación");
    }

    private static string Repo(string relativa)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, relativa);
            if (File.Exists(ruta))
                return ruta;
        }

        throw new FileNotFoundException(relativa);
    }

    [Fact]
    public void Identificador_VinYPlacaCompletos_DocumentoSinCifrasLargas()
    {
        TramiteIctPdfMapper.Identificador(Consulta(tipo: "VIN", identificador: "9BWZZZ377VT004251")).Should().Be("9BWZZZ377VT004251");
        TramiteIctPdfMapper.Identificador(Consulta(tipo: "VEHICLE", identificador: "ABC123")).Should().Be("ABC123");
        TramiteIctPdfMapper.Identificador(Consulta(tipo: "DRIVER", identificador: "****4321")).Should().Be("****4321");
        TramiteIctPdfMapper.Identificador(Consulta(tipo: "DRIVER", identificador: "1023456789")).Should().Be("****6789");
    }

    [Fact]
    public void Referencia_SaneadaEnmascaradaYRecortada()
    {
        TramiteIctPdfMapper.Referencia("PEDIDO-2026-77").Should().Be("PEDIDO-2026-77");
        TramiteIctPdfMapper.Referencia("cliente 1023456789 ana@empresa.com").Should().NotContain("1023456789").And.NotContain("ana@empresa.com");
        TramiteIctPdfMapper.Referencia(new string('x', 200))!.Length.Should().Be(81);
    }

    [Fact]
    public void ConsultasVacias_DiceSiNoLlegoALaEtapa()
    {
        TramiteIctPdfMapper.Mapear(Recorrido() with { Estado = IctEstado.EnValidacionNegocio }, []).Secciones.OfType<SeccionTabla>().Single().Vacio
            .Should().Contain("todavía no ha llegado");
        TramiteIctPdfMapper.Mapear(Recorrido(), []).Secciones.OfType<SeccionTabla>().Single().Vacio.Should().Contain("no quedó registrada");
    }

    [Theory]
    [InlineData(45L, "45 s")]
    [InlineData(265L, "4 min 25 s")]
    [InlineData(15120L, "4 h 12 min")]
    [InlineData(183600L, "2 d 3 h")]
    public void Duracion_ComoLaPantalla(long segundos, string esperado) => TramiteIctPdfMapper.Duracion(segundos).Should().Be(esperado);

    // ── PDF real ──────────────────────────────────────────────────────────

    [Fact]
    public void PdfReal_TraeSuContenido_YNadaSensible()
    {
        var texto = Pdftotext(new DocumentoPdfGenerador().Generar(Muestra(), new DateTimeOffset(T0)));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");

        texto.Should().Contain("Trámite de la integración").And.Contain("Recibido por la integración").And.Contain("Consultas al RUNT")
            .And.Contain("La placa tiene un formato errado").And.Contain("****6789");
        foreach (var palabra in PdfSaneo.PalabrasProhibidas.Concat(["api", "subchannel", "statuscode", "10.0.0.5"]))
            texto!.ToLowerInvariant().Should().NotContain(palabra);
        texto.Should().NotContain("1023456789").And.NotContain("juan@correo.com");
    }

    // Uso manual: ICT_PDF_OUT=/ruta/dir dotnet test --filter TramiteIctPdfTests.Muestra
    [Fact]
    public void Muestra_EscribeElPdfDeEjemplo_SiSePide()
    {
        var dir = Environment.GetEnvironmentVariable("ICT_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con ICT_PDF_OUT");
        Directory.CreateDirectory(dir!);
        var g = new DocumentoPdfGenerador();
        File.WriteAllBytes(Path.Combine(dir!, "tramite-ict-con-novedad.pdf"), g.Generar(Muestra(), new DateTimeOffset(T0)));
        File.WriteAllBytes(Path.Combine(dir!, "tramite-ict-recien-recibido.pdf"), g.Generar(TramiteIctPdfMapper.Mapear(
            Recorrido() with
            {
                Estado = IctEstado.EnValidacionNegocio, MensajeNovedad = null,
                Hitos = [Hito(IctEstado.Recibido, "ok", 0), Hito(IctEstado.EnValidacionNegocio, "espera", 1, NotasRecorrido.DocumentosPendientes),
                         Hito(IctEstado.EnValidacionExterna, "pendiente", null), Hito(IctEstado.BorradorCreado, "pendiente", null)],
            }, []), new DateTimeOffset(T0)));
    }

    private static DocumentoPdf Muestra() => TramiteIctPdfMapper.Mapear(
        Recorrido() with
        {
            Hitos =
            [
                Hito(IctEstado.Recibido, "ok", 0), Hito(IctEstado.EnValidacionNegocio, "ok", 1),
                Hito(IctEstado.EnValidacionExterna, "error", 5,
                    " plate tiene un formato errado; Fuentes externas no disponibles tras 5 intentos: Status(StatusCode=\"Unavailable\", Detail=\"http://10.0.0.5\"); algo 1023456789 juan@correo.com;"),
                Hito(IctEstado.BorradorCreado, "pendiente", null),
            ],
        },
        [Consulta(), Consulta(nivel: "LERE", tipo: "VIDEN", identificador: "****4321", valida: true, intentos: 1),
         Consulta(nivel: "VEHI", tipo: "VEHICLE", identificador: "ABC123", valida: true, intentos: 1)]);

    // ── Ayudas ────────────────────────────────────────────────────────────

    private void Existe(Guid? tenant)
    {
        _recorridos.ConsultarAsync(Numero, tenant, Arg.Any<CancellationToken>()).Returns(Recorrido());
        _consultas.ConsultarAsync(Numero, tenant, Arg.Any<CancellationToken>()).Returns(new List<ConsultaFuente> { Consulta() });
    }

    private static RecorridoTramite Recorrido() => new(
        Guid.NewGuid(), Numero, "PEDIDO-2026-77", "ABC123", "9BWZZZ377VT004251", "Traspaso", "Particular", TenantId, "Renting Andino S.A.S.",
        IctEstado.ConNovedades,
        [Hito(IctEstado.Recibido, "ok", 0), Hito(IctEstado.EnValidacionNegocio, "ok", 1),
         Hito(IctEstado.EnValidacionExterna, "error", 5, " plate tiene un formato errado;"), Hito(IctEstado.BorradorCreado, "pendiente", null)],
        new TiemposRecorrido(300, 60, null, 7200), " plate tiene un formato errado;", null, "11001", "Secretaría de Movilidad de Bogotá");

    private static HitoTrazabilidad Hito(string etapa, string resultado, int? minuto, string? mensaje = null) =>
        new(etapa, "título del servidor", minuto is { } m ? T0.AddMinutes(m) : null, minuto is > 0 ? 60 : null, resultado, minuto == 5, mensaje);

    private static ConsultaFuente Consulta(
        string nivel = "MAIN", string tipo = "DRIVER", string? identificador = "1023456789", bool valida = false, int intentos = 2, string? respuesta = null) =>
        new(Guid.NewGuid(), nivel, "x", tipo, "y", identificador, true, valida, intentos, !valida, T0.AddMinutes(5), respuesta);

    private static string Texto(DocumentoPdf d) =>
        string.Join("\n", d.Ficha.Select(c => $"{c.Etiqueta} {c.Valor}")
            .Concat(d.Secciones.OfType<SeccionLinea>().SelectMany(s => s.Tarjetas).SelectMany(t => new[] { t.Titulo, t.Marca ?? "" }.Concat(t.Campos.Select(c => $"{c.Etiqueta} {c.Valor}"))))
            .Concat(d.Secciones.OfType<SeccionTabla>().SelectMany(s => s.Filas).SelectMany(f => f)));

    private static async Task<string> EsProblema(HttpResponseMessage r, HttpStatusCode codigo, string detalle)
    {
        r.StatusCode.Should().Be(codigo);
        var cuerpo = await r.Content.ReadAsStringAsync(Ct);
        JsonDocument.Parse(cuerpo).RootElement.GetProperty("detail").GetString().Should().Be(detalle);
        return cuerpo;
    }

    private HttpClient Client(string token)
    {
        var client = _app!.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Token(string role, Guid? tenantId, params string[] permissions) => PlatformTokenTestKit.Sign(role, tenantId, permissions);

    private static readonly string[] PdftotextRutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    private static string? Pdftotext(byte[] pdf)
    {
        var exe = PdftotextRutas.FirstOrDefault(File.Exists);
        if (exe is null)
            return null;
        var dir = Directory.CreateTempSubdirectory("ict-pdf-").FullName;
        try
        {
            var archivo = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(archivo, pdf);
            var psi = new System.Diagnostics.ProcessStartInfo(exe, [archivo, "-"]) { RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return texto;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

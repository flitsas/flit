using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;
using Flit.Comparendos.Api.Infraestructura.Pdf.Documento;
using Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;
using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Dp;
using Flit.Comparendos.Tests.InformeGerencial;
using Flit.Comparendos.Tests.SeguimientoPdf;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, S3.2: cada PDF sale con el membrete de la empresa dueña del dato; sin uno propio, sale como hoy.</summary>
public sealed class MembreteEnDocumentosTests(ApiConOcr api) : IClassFixture<ApiConOcr>
{
    internal static readonly string[] Todos =
    [
        Permisos.BandejaVer, Permisos.MensajesVer, Permisos.OcrVer, Permisos.OcrGestionar, Permisos.ReportesVer, Permisos.PlantillasVer, Permisos.ConfiguracionVer, Permisos.CambioContraventorSolicitar,
        Permisos.ContraventorAsignar, Permisos.ContraventorDocumentos, Permisos.RepresentantesVer, Permisos.RepresentantesGestionar, Permisos.AvisosEnviar,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private enum Hoja { Empresa, Flit, Renting, Ninguna }

    /// <summary>De quién es el membrete, por lo que el PDF lleva dentro: la banda de prueba es JPG en carta, las de FLIT son degradados y la de Renting es JPG en A4.</summary>
    private static Hoja Membrete(byte[] pdf)
    {
        var texto = Encoding.Latin1.GetString(pdf);
        texto.Should().StartWith("%PDF");
        var (jpg, degradado) = (texto.Contains("/DCTDecode", StringComparison.Ordinal), texto.Contains("/ShadingType", StringComparison.Ordinal));
        (jpg && degradado).Should().BeFalse("no se mezclan dos membretes");
        return degradado ? Hoja.Flit : !jpg ? Hoja.Ninguna : texto.Contains("/MediaBox [0 0 612 792]", StringComparison.Ordinal) ? Hoja.Empresa : Hoja.Renting;
    }

    internal sealed record Caso(Guid Empresa, Guid Comparendo, Guid DocumentoOcr, HttpClient Cliente, Dictionary<string, string> Rutas);

    /// <summary>Una empresa con un comparendo listo para el cambio de contraventor, un correo y un documento leído.</summary>
    internal static async Task<Caso> PrepararAsync(ApiConOcr api, bool renting = false)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        (await super.PatchAsJsonAsync("/api/v1/comparendos/admin/organismos/aaaaaaaa-0001-4000-8000-000000000001", new { correosRadicacion = new[] { "radicacion@movilidad.test" } }, Ct)).EnsureSuccessStatusCode();
        var empresa = await EmpresaAsync(api, dp: true, cambio: true, ocr: true, reportes: true);
        if (renting)
        {
            api.Empresas.Agregar(empresa, "Gestora de prueba", CanalDeTramites.NitRenting, CanalCorreo.EmpresaApi);
            api.App.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove(CanalDeTramites.ClaveCache);
        }

        var numero = $"MD-{Random.Shared.Next(1_000_000)}";
        var id = (await IngresarAsync(api, empresa, propietarioEsElNit: true, Item(numero))).Values.Single();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Todos));
        (await cliente.PutAsJsonAsync($"/api/v1/comparendos/comparendos/{id}/contraventor", new
        {
            tipoDocumento = "CC", numeroDocumento = "1020304050", nombres = "Juan Pérez", correo = "juan@example.test", declaracionTratamientoDatos = true,
        }, Ct)).EnsureSuccessStatusCode();
        foreach (var tipo in new[] { "Cedula", "Licencia" })
        {
            var archivo = new ByteArrayContent("%PDF-1.4"u8.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } };
            (await cliente.PostAsync($"/api/v1/comparendos/comparendos/{id}/documentos?tipo={tipo}", new MultipartFormDataContent { { archivo, "archivo", $"{tipo}.pdf" } }, Ct)).EnsureSuccessStatusCode();
        }

        await RepresentanteDelNitAsync(api, cliente, empresa, Ct);
        var representante = await api.EnDbAsync(db => db.RepresentantesLegales.Where(r => r.TenantId == empresa).Select(r => r.Id).SingleAsync(Ct));
        var firma = new ByteArrayContent(MembreteEmpresaTests.Imagen(200, 60)) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } };
        (await cliente.PostAsync($"/api/v1/comparendos/representantes/{representante}/documentos/firma", new MultipartFormDataContent { { firma, "archivo", "firma.png" } }, Ct)).EnsureSuccessStatusCode();

        Guid mensaje;
        await using (var scope = api.App.Services.CreateAsyncScope())
        {
            mensaje = (await scope.ServiceProvider.GetRequiredService<ServicioCorreo>().RegistrarAsync(new CorreoNuevo
            {
                TenantId = empresa, Tipo = TipoComunicacion.Aviso1, Plantilla = "comparendos.prueba", Para = [new Destinatario("destino@example.test", "Destino")], Asunto = "Prueba", Html = "<html><body><p>Hola</p></body></html>",
            }, Ct))[0].Id;
            await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
        }

        api.Ocr.Responder(numero, () => OcrDePrueba.Campos(numero, placa: "XYZ-987"));
        var lote = new MultipartFormDataContent { { new StringContent("Lote"), "nombre" }, { new StringContent("true"), "iniciar" }, { new ByteArrayContent(Encoding.UTF8.GetBytes(numero)), "archivos", $"{numero}.jpg" } };
        var paquete = (await (await cliente.PostAsync("/api/v1/comparendos/ocr/paquetes", lote, Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await api.ProcesarAsync();
        var documento = await api.EnDbAsync(db => db.DocumentosOcr.AsNoTracking().Where(d => d.PaqueteId == paquete).Select(d => d.Id).SingleAsync(Ct));

        return new Caso(empresa, id, documento, cliente, new Dictionary<string, string>
        {
            ["seguimiento"] = $"comparendos/{id}/seguimiento/pdf",
            ["mensaje"] = $"mensajes/{mensaje}/pdf",
            ["ocr"] = $"ocr/documentos/{documento}/pdf",
            ["informe"] = "reportes/informe-gerencial.pdf?desde=2026-10-01&hasta=2026-10-09",
            ["formato"] = $"comparendos/{id}/cambio-contraventor/vista-previa",
            ["carta"] = $"comparendos/{id}/cambio-contraventor/vista-previa?documento=carta",
        });
    }

    private static async Task<Hoja> DescargarAsync(HttpClient cliente, string ruta)
    {
        var r = await cliente.GetAsync($"/api/v1/comparendos/{ruta}", Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, $"{ruta}: {(r.IsSuccessStatusCode ? "" : await r.Content.ReadAsStringAsync(Ct))}");
        return Membrete(await r.Content.ReadAsByteArrayAsync(Ct));
    }

    private static async Task<Dictionary<string, Hoja>> DescargarTodoAsync(Caso c)
    {
        var hojas = new Dictionary<string, Hoja>();
        foreach (var (nombre, ruta) in c.Rutas)
            hojas[nombre] = await DescargarAsync(c.Cliente, ruta);
        return hojas;
    }

    /// <summary>Solicita el cambio de contraventor y devuelve el membrete del formato que se radica y el de la autorización que va al conductor.</summary>
    private async Task<(Hoja Formato, Hoja Autorizacion)> SolicitarCambioAsync(Caso c)
    {
        (await c.Cliente.PostAsync($"/api/v1/comparendos/comparendos/{c.Comparendo}/cambio-contraventor", null, Ct)).EnsureSuccessStatusCode();
        var adjuntos = await api.EnDbAsync(db => (from m in db.Comunicaciones
                                                  join a in db.ComunicacionAdjuntos on m.Id equals a.ComunicacionId
                                                  join f in db.Archivos on a.ArchivoId equals f.Id
                                                  where m.ComparendoId == c.Comparendo
                                                  select new { a.Nombre, f.Referencia }).ToListAsync(Ct));
        await using var scope = api.App.Services.CreateAsyncScope();
        var almacen = scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>();
        async Task<Hoja> Leer(string prefijo) => Membrete((await almacen.LeerAsync(adjuntos.First(a => a.Nombre.StartsWith(prefijo, StringComparison.Ordinal)).Referencia, Ct))!);
        return (await Leer("cambio-contraventor"), await Leer("autorizacion"));
    }

    [Fact]
    public async Task TodosLosDocumentos_TomanElMembreteDeLaEmpresa_AlPublicarlo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var caso = await PrepararAsync(api);
        (await DescargarTodoAsync(caso)).Values.Should().OnlyContain(h => h == Hoja.Flit, "sin membrete propio sale el de FLIT, como hoy");

        await MembreteEmpresaTests.PublicarBandaAsync(api, caso.Empresa);

        (await DescargarTodoAsync(caso)).Should().OnlyContain(h => h.Value == Hoja.Empresa);
        (await SolicitarCambioAsync(caso)).Should().Be((Hoja.Empresa, Hoja.Empresa));

        // El SuperAdmin descarga el documento de la empresa y no uno con su propia marca.
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        foreach (var nombre in new[] { "seguimiento", "mensaje", "ocr" })
            (await DescargarAsync(super, caso.Rutas[nombre])).Should().Be(Hoja.Empresa, nombre);
        (await DescargarAsync(super, $"{caso.Rutas["informe"]}&empresa={caso.Empresa}")).Should().Be(Hoja.Empresa);

        // Otra empresa sigue con el de FLIT.
        var otra = await EmpresaAsync(api, reportes: true);
        (await DescargarAsync(api.Cliente(new UsuarioDePrueba(otra, Todos)), caso.Rutas["informe"])).Should().Be(Hoja.Flit);
    }

    [Fact]
    public async Task Renting_SigueComoHoy_EnCadaDocumento()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var caso = await PrepararAsync(api, renting: true);
        (await DescargarTodoAsync(caso)).Should().BeEquivalentTo(new Dictionary<string, Hoja>
        {
            ["seguimiento"] = Hoja.Flit, ["mensaje"] = Hoja.Flit, ["ocr"] = Hoja.Flit, ["informe"] = Hoja.Renting, ["formato"] = Hoja.Ninguna, ["carta"] = Hoja.Ninguna,
        });
        (await SolicitarCambioAsync(caso)).Should().Be((Hoja.Ninguna, Hoja.Renting), "la carta y el formato van sin membrete; la autorización, con la imagen de V1");
    }

    [Fact]
    public async Task LaVistaPreviaDeUnaPlantilla_UsaElDeLaEmpresaDelComparendo_YRespetaElConjuntoPedido()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaAsync(api);
        var id = (await IngresarAsync(api, empresa, Item($"VP-{Random.Shared.Next(1_000_000)}"))).Values.Single();
        await MembreteEmpresaTests.PublicarBandaAsync(api, empresa);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Todos));
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

        static async Task<Hoja> VerAsync(HttpClient c, Guid? comparendoId, string? conjunto = null)
        {
            var r = await c.PostAsJsonAsync("/api/v1/comparendos/plantillas/vista-previa", new { tipo = "DpDocumento", cuerpoHtml = "<p>Texto</p>", formato = "pdf", comparendoId, conjunto }, Ct);
            return Membrete(await r.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync(Ct));
        }

        (await VerAsync(cliente, id)).Should().Be(Hoja.Empresa);
        (await VerAsync(cliente, null)).Should().Be(Hoja.Empresa, "sin comparendo, el de quien mira");
        (await VerAsync(super, id)).Should().Be(Hoja.Empresa, "la empresa es la del comparendo");
        (await VerAsync(super, null)).Should().Be(Hoja.Flit);
        (await VerAsync(cliente, id, "Renting")).Should().Be(Hoja.Ninguna, "pidió ver el conjunto de Renting");

        // La misma empresa, ya en el canal de Renting: su conjunto es el otro y lo publicado sigue mandando.
        MembreteEmpresaTests.PasarAlCanalDeRenting(api, empresa);
        (await VerAsync(cliente, id, "Renting")).Should().Be(Hoja.Empresa);
    }

    [Fact]
    public async Task ElBorradorSeVeEnPdfAntesDePublicarlo_YOtraEmpresaNo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ConfiguracionVer, Permisos.MembreteEditar]));
        var borrador = (await (await cliente.PostAsync("/api/v1/comparendos/membrete/borrador", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var ruta = $"membrete/{borrador}/vista-previa.pdf";
        (await DescargarAsync(cliente, ruta)).Should().Be(Hoja.Flit, "vacío: lo mismo que saldría si se publicara solo un cambio en los correos");
        (await MembreteEmpresaTests.SubirAsync(cliente, "encabezado", MembreteEmpresaTests.Imagen(2550, 300, jpg: true))).EnsureSuccessStatusCode();

        (await DescargarAsync(cliente, ruta)).Should().Be(Hoja.Empresa);
        (await DescargarAsync(api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)), ruta)).Should().Be(Hoja.Empresa);
        var ajeno = api.Cliente(new UsuarioDePrueba(await EmpresaAsync(api), [Permisos.ConfiguracionVer]));
        (await ajeno.GetAsync($"/api/v1/comparendos/{ruta}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer])).GetAsync($"/api/v1/comparendos/{ruta}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}

/// <summary>Los documentos que no salen de una plantilla caben en cualquier membrete. Con <c>COMPARENDOS_PDF_OUT=/ruta</c> deja los PDF para verlos.</summary>
public sealed class MembreteEnHojaTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 12, 15, 0, 0, TimeSpan.Zero);

    internal static Dictionary<string, MembretePdf> Membretes() => new()
    {
        ["bandas"] = new(null, null, null) { BandaSuperior = MembreteEmpresaTests.Imagen(2550, 300), BandaInferior = MembreteEmpresaTests.Imagen(2550, 300, jpg: true), TextoPie = "Calle 1 # 2-3 · Bogotá · www.ejemplo.test" },
        ["logo"] = new(null, null, null) { BandaSuperior = MembreteEmpresaTests.Imagen(600, 200), BandaInferior = MembreteEmpresaTests.Imagen(300, 300) },
        ["solo-texto"] = new(null, null, null) { TextoPie = "Calle 1 # 2-3 · Bogotá" },
        ["hoja"] = MembretePdf.DeFondo(MembreteEmpresaTests.Imagen(850, 1100, color: "#EAF1FB")) with { FondoEnCarta = true, MargenSuperiorCm = 3, MargenInferiorCm = 2.5f },
        ["hoja-margen-maximo"] = MembretePdf.DeFondo(MembreteEmpresaTests.Imagen(850, 1100, color: "#EAF1FB")) with { FondoEnCarta = true, MargenSuperiorCm = ServicioMembrete.MargenMaximoMm / 10f, MargenInferiorCm = ServicioMembrete.MargenMaximoMm / 10f },
        ["hoja-margen-minimo"] = MembretePdf.DeFondo(MembreteEmpresaTests.Imagen(850, 1100, color: "#EAF1FB")) with { FondoEnCarta = true, MargenSuperiorCm = ServicioMembrete.MargenMinimoMm / 10f, MargenInferiorCm = ServicioMembrete.MargenMinimoMm / 10f },
    };

    [Fact]
    public void CadaDocumento_CabeEnCualquierMembrete()
    {
        var largo = string.Join(" ", Enumerable.Repeat("El organismo de tránsito rechazó la solicitud porque el documento no coincide con el registrado y pidió corregirlo.", 12));
        var seguimiento = SeguimientoPdfConstructor.Construir(SeguimientoPdfContenidoTests.Datos([.. Enumerable.Range(0, 40).Select(i => SeguimientoPdfContenidoTests.Ev("NotaManual", i % 7 == 0 ? largo : $"Nota {i}", i))]));
        var tarjetas = Enumerable.Range(0, 30).Select(i => new TarjetaPdf($"Intento {i}", [new CampoTarjeta("Resultado", i % 5 == 0 ? largo : "Enviado")])).ToList();
        var documento = new DocumentoPdf("Mensajes", "Correo enviado", "Prueba", [new CampoFicha("Tipo", "Aviso 1")], [new SeccionLinea("Intentos", tarjetas, "Sin registros")]);
        var informe = InformeGerencialConstructor.Construir(InformeGerencialPdfTests.Ejemplo());
        var salida = Environment.GetEnvironmentVariable("COMPARENDOS_PDF_OUT");

        var generadores = new Dictionary<string, Func<MembretePdf, byte[]>>
        {
            ["seguimiento"] = m => new SeguimientoPdfGenerador().Generar(seguimiento with { Membrete = m }, T0),
            ["documento"] = m => new DocumentoPdfGenerador().Generar(documento with { Membrete = m }, T0),
            ["informe"] = m => new InformeGerencialPdfGenerador().Generar(informe with { Membrete = m }),
            ["carta"] = EjemploMembrete.Pdf,
            ["legal-1"] = m => CartaLegal(1, m),
            ["legal-250"] = m => CartaLegal(250, m),
        };
        foreach (var (nombre, membrete) in Membretes())
        {
            foreach (var (tipo, generar) in generadores)
            {
                var pdf = generar(membrete);
                var texto = Encoding.Latin1.GetString(pdf);
                texto.Should().StartWith("%PDF").And.Contain("/MediaBox [0 0 612 792]", $"{tipo} con {nombre} sale en carta").And.NotContain("/ShadingType", $"{tipo} con {nombre} no lleva las bandas de FLIT");
                if (salida is { Length: > 0 })
                    File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(salida).FullName, $"{nombre}--{tipo}.pdf"), pdf);
            }
        }
    }

    /// <summary>La carta de verdad (S2.2), con todos los argumentos: el cierre con la firma viaja entero y es lo más alto que debe caber.</summary>
    private static byte[] CartaLegal(int comparendos, MembretePdf? membrete)
    {
        var renglones = Enumerable.Range(1, comparendos).Select(i => CartasDpTextoTests.Renglon(i, i == 1 ? "ABCDEFGHIJ" : "EFGH", "C29", "2022-10-09")).ToArray();
        return DocumentoLegalPdf.Generar(RedactorDp.Carta(Flit.Comparendos.Api.Semillas.TextosDpSemilla.Contenido(), CartasDpTextoTests.Solicitud(renglones), new DateOnly(2026, 12, 20)), membrete);
    }

    [Theory]
    [InlineData(2550, 300, true)]
    [InlineData(3000, 200, true)]
    [InlineData(600, 200, false)]
    [InlineData(300, 300, false)]
    public void SoloUnaImagenAlargadaLlegaDeBordeABorde(int ancho, int alto, bool cubre) =>
        MembretePdf.CubreElAncho(MembreteEmpresaTests.Imagen(ancho, alto)).Should().Be(cubre);
}

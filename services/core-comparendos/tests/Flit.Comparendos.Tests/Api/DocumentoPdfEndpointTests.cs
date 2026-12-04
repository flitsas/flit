using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Pdf.Documento;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.PdfDocumentos;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// Feature B (Oleada 3) — HTTP de <c>GET /mensajes/{id}/pdf</c> y <c>GET /ocr/documentos/{id}/pdf</c> sobre Postgres real: mismo
/// permiso y alcance que la pantalla (otra empresa → 404 H-2, sin permiso → 403, Super Admin lee, alertas internas solo Super
/// Admin, empresa sin OCR → el MISMO 403 que la pantalla), archivo PDF con nombre seguro y, en el PDF real, nada sensible.
/// </summary>
public sealed class DocumentoPdfEndpointTests(ApiConOcr api) : IClassFixture<ApiConOcr>
{
    private const string MensajeH2 = "No puedes descargar este mensaje: está fuera de tu alcance.";
    private const string OcrH2 = "No puedes descargar este documento: está fuera de tu alcance.";

    private async Task<Guid> MensajeAsync(Guid? empresa, TipoComunicacion tipo = TipoComunicacion.Aviso1)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var correo = scope.ServiceProvider.GetRequiredService<ServicioCorreo>();
        var lista = await correo.RegistrarAsync(new CorreoNuevo
        {
            TenantId = empresa, Tipo = tipo, Plantilla = "comparendos.prueba", Para = [new Destinatario("destino.real@example.test", "Destino Real")],
            Asunto = "Asunto de prueba", Html = "<html><body><p>Cuerpo secreto del correo</p></body></html>",
        }, CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync();
        return lista[0].Id;
    }

    private static async Task Problema(HttpResponseMessage r, HttpStatusCode status, string detalle, CancellationToken ct)
    {
        var body = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(status, body);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("detail").GetString().Should().Be(detalle);
    }

    [Fact]
    public async Task Mensaje_Propio_200_PdfSinCuerpoNiCorreoCompleto_YNombreDeArchivo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        var id = await MensajeAsync(empresa);
        await api.EnDbAsync(db => db.Comunicaciones.Where(c => c.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoComunicacion.Fallido).SetProperty(c => c.MotivoFallo, "SMTP 550 relay denied")));

        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MensajesVer])).GetAsync($"/api/v1/comparendos/mensajes/{id}/pdf", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"mensaje-{id.ToString("N")[..8]}.pdf");
        DescargaSegura(r);
        var bytes = await r.Content.ReadAsByteArrayAsync(ct);
        bytes.Take(4).Should().Equal((byte)'%', (byte)'P', (byte)'D', (byte)'F');
        var texto = MensajeYOcrPdfTests.Pdftotext(bytes);
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");
        texto.Should().Contain("Aviso 1 al conductor").And.Contain("de***@example.test").And.Contain("no constituye prueba de");
        texto.Should().NotContain("destino.real@example.test").And.NotContain("Cuerpo secreto").And.NotContain("relay").And.NotContain("SMTP");
    }

    [Fact]
    public async Task Mensaje_OtraEmpresa_404_H2_SinPermiso_403_Anonimo_401_SuperAdmin_200()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var id = await MensajeAsync(Guid.NewGuid());
        var url = $"/api/v1/comparendos/mensajes/{id}/pdf";

        await Problema(await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.MensajesVer])).GetAsync(url, ct), HttpStatusCode.NotFound, MensajeH2, ct);
        (await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.BandejaVer])).GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await api.Anonimo().GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)).GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        await Problema(await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.MensajesVer])).GetAsync($"/api/v1/comparendos/mensajes/{Guid.NewGuid()}/pdf", ct),
            HttpStatusCode.NotFound, MensajeH2, ct);
    }

    [Fact]
    public async Task Mensaje_AlertaInterna_SoloSuperAdmin_LaPantallaYElPdfIgual()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var id = await MensajeAsync(null, TipoComunicacion.AlertaFalloIntegracion);
        var usuario = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.MensajesVer]));

        (await usuario.GetAsync($"/api/v1/comparendos/mensajes/{id}", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await Problema(await usuario.GetAsync($"/api/v1/comparendos/mensajes/{id}/pdf", ct), HttpStatusCode.NotFound, MensajeH2, ct);
        (await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)).GetAsync($"/api/v1/comparendos/mensajes/{id}/pdf", ct))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Mensaje_AlertaInterna_UsuarioSinEmpresa_404_EnPantallaYPdf_ElCasoRealDeLaVulnerabilidad()
    {
        // Guid.Empty = el token no lleva tenant_id (ApiDePrueba.Token, igual que el PR #1147): antes «null != null» la dejaba ver.
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var id = await MensajeAsync(null, TipoComunicacion.AlertaFalloIntegracion);
        var sinEmpresa = api.Cliente(new UsuarioDePrueba(Guid.Empty, [Permisos.MensajesVer]));

        (await sinEmpresa.GetAsync($"/api/v1/comparendos/mensajes/{id}", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await Problema(await sinEmpresa.GetAsync($"/api/v1/comparendos/mensajes/{id}/pdf", ct), HttpStatusCode.NotFound, MensajeH2, ct);
        (await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)).GetAsync($"/api/v1/comparendos/mensajes/{id}/pdf", ct))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Mensaje_MasIntentosQueElTope_500_H1_SinArchivo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        var id = await MensajeAsync(empresa);
        await api.EnDbAsync(async db =>
        {
            db.ComunicacionIntentos.AddRange(Enumerable.Range(1, DocumentoPdfRespuestas.TopeFilas + 1).Select(n => new Flit.Comparendos.Api.Persistence.Modelo.ComunicacionIntento
            {
                Id = Guid.NewGuid(), ComunicacionId = id, Numero = (short)n, ResultadoPlataforma = "TIEMPO_AGOTADO", DuracionMs = 1, IntentadoEn = DateTimeOffset.UtcNow,
            }));
            return await db.SaveChangesAsync();
        });

        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MensajesVer])).GetAsync($"/api/v1/comparendos/mensajes/{id}/pdf", ct);

        await Problema(r, HttpStatusCode.InternalServerError, "No se pudo generar el PDF del mensaje: fallo al armar el archivo.", ct);
        r.Content.Headers.ContentDisposition.Should().BeNull("nunca un archivo parcial");
    }

    // ── Documento OCR ─────────────────────────────────────────────────────

    private async Task<(Guid Empresa, Guid Documento)> DocumentoOcrAsync(string clave)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaAsync(api, ocr: true);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.OcrVer, Permisos.OcrGestionar]));
        api.Ocr.Responder(clave, () => OcrDePrueba.Campos("OCR-PDF-1", placa: "XYZ-987"));
        var form = new MultipartFormDataContent { { new StringContent("Lote 1023456789"), "nombre" }, { new StringContent("true"), "iniciar" } };
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(clave)), "archivos", $"{clave}.jpg");
        var creado = await cliente.PostAsync("/api/v1/comparendos/ocr/paquetes", form, CancellationToken.None);
        creado.IsSuccessStatusCode.Should().BeTrue(await creado.Content.ReadAsStringAsync());
        var paquete = (await creado.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await api.ProcesarAsync();
        var documento = await api.EnDbAsync(db => db.DocumentosOcr.AsNoTracking().Where(d => d.PaqueteId == paquete).Select(d => d.Id).SingleAsync());
        return (empresa, documento);
    }

    [Fact]
    public async Task Ocr_Propio_200_SinProveedorNiModelo_YNombreDeArchivo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, documento) = await DocumentoOcrAsync("pdf-propio");

        foreach (var cliente in new[] { api.Cliente(new UsuarioDePrueba(empresa, [Permisos.OcrVer])), api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)) })
        {
            var r = await cliente.GetAsync($"/api/v1/comparendos/ocr/documentos/{documento}/pdf", ct);
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
            r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"documento-ocr-{documento.ToString("N")[..8]}.pdf");
            DescargaSegura(r);
            var texto = MensajeYOcrPdfTests.Pdftotext(await r.Content.ReadAsByteArrayAsync(ct));
            Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");
            texto.Should().Contain("OCR-PDF-1").And.Contain("Lote ****6789", "las cifras largas del nombre del paquete se enmascaran");
            texto.Should().NotContain("modelo-prueba", "ni el Super Admin ve el proveedor o el modelo en el PDF").And.NotContain("Prompt");
        }
    }

    [Fact]
    public async Task Ocr_OtraEmpresa_404_H2_SinPermiso_403_YSinCapacidad_ElMismo403DeLaPantalla()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, documento) = await DocumentoOcrAsync("pdf-alcance");
        var url = $"/api/v1/comparendos/ocr/documentos/{documento}";

        await Problema(await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.OcrVer])).GetAsync(url + "/pdf", ct), HttpStatusCode.NotFound, OcrH2, ct);
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer])).GetAsync(url + "/pdf", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // La empresa pierde la capacidad OCR: la pantalla responde 403 CAPACIDAD_NO_HABILITADA y el PDF EXACTAMENTE lo mismo (no un 500).
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        (await super.PutAsJsonAsync($"/api/v1/comparendos/admin/empresas/{empresa}/capacidades", new
        {
            hasRightPetitionModule = false, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = false,
            tipoIntegracionConductor = "Manual", conjuntoPlantillas = "Flit", requiereRepresentanteLegal = true,
        }, ct)).EnsureSuccessStatusCode();
        var gestora = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.OcrVer]));
        var pantalla = await gestora.GetAsync(url, ct);
        var pdf = await gestora.GetAsync(url + "/pdf", ct);
        pantalla.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        pdf.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await pdf.Content.ReadAsStringAsync(ct)).Should().Be(await pantalla.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Cabeceras de descarga segura (REX): sin caché y sin adivinar el tipo, como DescargaSegura de los demás servicios.</summary>
    internal static void DescargaSegura(HttpResponseMessage r)
    {
        r.Headers.CacheControl!.NoStore.Should().BeTrue();
        r.Headers.Pragma.ToString().Should().Be("no-cache");
        r.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
    }
}

/// <summary>La API con un generador de PDF genérico que falla: los dos endpoints responden H-1 y nunca un archivo.</summary>
public sealed class ApiConDocumentoPdfQueFalla : ApiConOcr
{
    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.AddSingleton<IDocumentoPdfGenerador>(new GeneradorQueFalla());
    }

    private sealed class GeneradorQueFalla : IDocumentoPdfGenerador
    {
        public byte[] Generar(DocumentoPdf documento, DateTimeOffset generado) => throw new InvalidOperationException("detalle interno con correos");
    }
}

public sealed class DocumentoPdfFalloTests(ApiConDocumentoPdfQueFalla api) : IClassFixture<ApiConDocumentoPdfQueFalla>
{
    [Fact]
    public async Task Mensaje_FalloDelGenerador_500_H1_SinDetalleInterno()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        Guid id;
        await using (var scope = api.App.Services.CreateAsyncScope())
        {
            var lista = await scope.ServiceProvider.GetRequiredService<ServicioCorreo>().RegistrarAsync(new CorreoNuevo
            {
                TenantId = empresa, Tipo = TipoComunicacion.Aviso2, Plantilla = "comparendos.prueba", Para = [new Destinatario("d@example.test", "D")], Asunto = "A", Html = "<p>x</p>",
            }, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(ct);
            id = lista[0].Id;
        }

        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MensajesVer])).GetAsync($"/api/v1/comparendos/mensajes/{id}/pdf", ct);

        var body = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.InternalServerError, body);
        body.Should().Contain("No se pudo generar el PDF del mensaje: fallo al armar el archivo.").And.NotContain("detalle interno");
    }
}

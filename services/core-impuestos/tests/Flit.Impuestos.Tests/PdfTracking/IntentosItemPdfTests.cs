using System.Net;
using Flit.Impuestos.Api;
using Flit.Impuestos.Api.Infraestructura.Pdf;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Ejecucion;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using M = Flit.Impuestos.Tests.Liquidaciones.EntornoMasiva;

namespace Flit.Impuestos.Tests.PdfTracking;

/// <summary>
/// Feature B (Oleada 4) — <c>GET /liquidaciones/{id}/items/{itemId}/intentos/pdf</c>: mismo permiso, misma regla de <c>?empresa</c>
/// (lectura del Super Admin auditada) y misma lectura que el detalle del ítem; H-1, H-2, tope; el texto del PDF (lista blanca, sin el
/// mensaje crudo, sin el propietario, correo de quien relanzó enmascarado). Con base efímera <c>flit_imp_*</c>.
/// </summary>
public sealed class IntentosItemPdfTests
{
    private static readonly string[] Ver = [Permisos.LiquidacionesVer];
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 14, 0, 0, TimeSpan.Zero);

    // ── Borde y contenido real ────────────────────────────────────────────

    [Fact]
    public async Task Con_permiso_200_todos_los_intentos_en_orden_sin_crudo_ni_propietario()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarAsync(api, ct);
        await IntentosAsync(api, empresa, item, ct,
            Intento(1, EstadoItem.Error, "portal_rejected", "La placa LHQ479 no se encuentra inscrita en nuestra base de datos.", null, "operadora@empresa.test"),
            Intento(2, EstadoItem.Error, "codigo_nuevo_raro", "Traceback http 500 at worker api key=sk-123 cliente 1023456789", null, "Gestora Demo"),
            Intento(3, EstadoItem.Exitoso, null, null, 771700m, "otra@empresa.test"));

        var r = await api.Cliente(api.Token(empresa: empresa, permisos: Ver)).GetAsync(Ruta(lote, item), ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        PdfDePrueba.NombreArchivo(r).Should().Be($"historial-intentos-{lote:N}"[..27] + $"-{item:N}"[..9] + ".pdf").And.NotContain("LHQ479");
        r.Headers.CacheControl!.NoStore.Should().BeTrue();
        var texto = PdfDePrueba.Texto(await r.Content.ReadAsByteArrayAsync(ct));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");

        texto.Should().Contain("Historial de intentos").And.Contain("LHQ479").And.Contain("Con error").And.Contain("Exitosa")
            .And.Contain("no se encuentra inscrita en el portal").And.Contain("El motivo registrado no se puede mostrar")
            .And.Contain("op***@empresa.test").And.Contain("Gestora Demo").And.Contain("$ 771.700");
        texto!.IndexOf("Intento 1", StringComparison.Ordinal).Should().BeLessThan(texto.IndexOf("Intento 2", StringComparison.Ordinal));
        texto.IndexOf("Intento 2", StringComparison.Ordinal).Should().BeLessThan(texto.IndexOf("Intento 3", StringComparison.Ordinal));
        texto.Should().NotContain("operadora@empresa.test").And.NotContain("Traceback").And.NotContain("sk-123").And.NotContain("1023456789")
            .And.NotContain("codigo_nuevo_raro").And.NotContain("portal_rejected").And.NotContain("Propietario Demo").And.NotContain("0000000");
        PdfDePrueba.SinProhibidas(texto);
    }

    [Fact]
    public async Task Otra_compania_otro_lote_o_inexistente_404_H2()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarAsync(api, ct);
        var (otroLote, _) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ZZZ999"], ct);
        var otra = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, otra, ct);
        var cliente = api.Cliente(api.Token(empresa: empresa, permisos: Ver));

        await PdfDePrueba.EsProblemaAsync(await cliente.GetAsync(Ruta(lote, Guid.NewGuid()), ct), HttpStatusCode.NotFound, DocumentoPdfMensajes.IntentosFuera, ct);
        await PdfDePrueba.EsProblemaAsync(await cliente.GetAsync(Ruta(otroLote, item), ct), HttpStatusCode.NotFound, DocumentoPdfMensajes.IntentosFuera, ct);
        await PdfDePrueba.EsProblemaAsync(await api.Cliente(api.Token(empresa: otra, permisos: Ver)).GetAsync(Ruta(lote, item), ct),
            HttpStatusCode.NotFound, DocumentoPdfMensajes.IntentosFuera, ct);
    }

    [Fact]
    public async Task Sin_permiso_y_empresa_explicita_responden_igual_que_la_pantalla_y_el_Super_Admin_queda_auditado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarAsync(api, ct);
        var pantalla = $"{Program.Prefijo}/liquidaciones/{lote}/items/{item}";

        async Task Igual(string token, string sufijo, HttpStatusCode codigo)
        {
            using var p = await api.Cliente(token).GetAsync(pantalla + sufijo, ct);
            using var d = await api.Cliente(token).GetAsync(Ruta(lote, item) + sufijo, ct);
            d.StatusCode.Should().Be(codigo);
            p.StatusCode.Should().Be(codigo);
            (await d.Content.ReadAsStringAsync(ct)).Should().Be(await p.Content.ReadAsStringAsync(ct));
        }

        await Igual(api.Token(empresa: empresa, permisos: []), "", HttpStatusCode.Forbidden);
        await Igual(api.Token(empresa: empresa, permisos: Ver), $"?empresa={empresa}", HttpStatusCode.Forbidden);
        await Igual(api.Token(superAdmin: true, tipoEmpresa: "FLIT"), "", HttpStatusCode.BadRequest);

        await using (var db = api.Contexto(empresa))
            await db.Set<LecturaBackoffice>().ExecuteDeleteAsync(ct);
        using var sa = await api.Cliente(api.Token(superAdmin: true, tipoEmpresa: "FLIT")).GetAsync($"{Ruta(lote, item)}?empresa={empresa}", ct);
        sa.StatusCode.Should().Be(HttpStatusCode.OK, await sa.Content.ReadAsStringAsync(ct));
        await using var db2 = api.Contexto(empresa);
        (await db2.Set<LecturaBackoffice>().CountAsync(ct)).Should().Be(1, "la lectura del Super Admin queda auditada");
    }

    [Fact]
    public async Task Fallo_al_armar_500_H1_sin_detalle_interno()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync(configurar: b => b.Services.AddSingleton<IDocumentoPdfGenerador, GeneradorQueFalla>());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarAsync(api, ct);

        var cuerpo = await PdfDePrueba.EsProblemaAsync(await api.Cliente(api.Token(empresa: empresa, permisos: Ver)).GetAsync(Ruta(lote, item), ct),
            HttpStatusCode.InternalServerError, DocumentoPdfMensajes.IntentosFallo, ct);

        cuerpo.Should().NotContain("Npgsql").And.NotContain("sk-123");
    }

    [Fact]
    public async Task Mas_intentos_que_el_tope_500_H1_nunca_parcial()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarAsync(api, ct);
        await IntentosAsync(api, empresa, item, ct,
            [.. Enumerable.Range(1, DocumentoPdfRespuestas.TopeFilas + 1).Select(n => Intento(n, EstadoItem.Error, "timeout", null, null, null))]);

        await PdfDePrueba.EsProblemaAsync(await api.Cliente(api.Token(empresa: empresa, permisos: Ver)).GetAsync(Ruta(lote, item), ct),
            HttpStatusCode.InternalServerError, DocumentoPdfMensajes.IntentosFallo, ct);
    }

    // ── Mapper ────────────────────────────────────────────────────────────

    [Fact]
    public void Lista_blanca_de_estados_cubre_el_enum()
    {
        foreach (var e in Enum.GetValues<EstadoItem>())
            IntentosItemPdf.Estado.Should().ContainKey(CodigosDeEnum.Codigo(e));
    }

    [Theory]
    [InlineData("ERROR", null, null, null)]
    [InlineData("ERROR", "timeout", "texto crudo del portal", "El portal del departamento tardó demasiado en responder. Puedes relanzar la placa.")]
    [InlineData("ERROR", "codigo_x", null, "El motivo registrado no se puede mostrar en este documento.")]
    [InlineData("ERROR", null, "solo un mensaje crudo", "El motivo registrado no se puede mostrar en este documento.")]
    [InlineData("ERROR", "portal_rejected", "Placa no se encuentra inscrita en la BD", IntentosItemPdf.PlacaNoInscrita)]
    [InlineData("ERROR", "portal_rejected", "Otra cosa", "El portal del departamento rechazó la consulta de esta placa.")]
    public void Mensaje_solo_por_codigo(string estado, string? codigo, string? mensaje, string? esperado) =>
        IntentosItemPdf.MensajeDe(estado, codigo, mensaje, "Cundinamarca").Should().Be(esperado);

    [Fact]
    public void Departamento_inactivo_no_nombra_la_tecnologia()
    {
        var texto = IntentosItemPdf.MensajeDe("ERROR", "source_inactive", null, "Cundinamarca");
        texto.Should().Contain("el departamento de Cundinamarca");
        PdfDePrueba.SinProhibidas(texto!);
        foreach (var f in IntentosItemPdf.Mensaje.Values)
            PdfDePrueba.SinProhibidas(f("Antioquia"));
    }

    [Fact]
    public void Relanzador_correo_enmascarado_y_nombre_saneado()
    {
        IntentosItemPdf.Relanzador("operadora@empresa.test").Should().Be("op***@empresa.test");
        IntentosItemPdf.Relanzador("Gestora 1023456789").Should().NotContain("1023456789");
        IntentosItemPdf.Relanzador(null).Should().BeNull();
    }

    [Fact]
    public void Estado_desconocido_no_sale_crudo()
    {
        var t = IntentosItemPdf.Tarjeta(new IntentoItemDto(1, "ESTADO_NUEVO", null, null, null, T0, null), null);
        t.Campos.Should().Contain(c => c.Etiqueta == "Estado" && c.Valor == "Sin clasificar");
        t.Marca.Should().BeNull();
    }

    // Uso manual: IMPUESTOS_PDF_OUT=/ruta/dir dotnet test --filter IntentosItemPdfTests.Muestra
    [Fact]
    public void Muestra_escribe_el_pdf_de_ejemplo_si_se_pide()
    {
        var dir = Environment.GetEnvironmentVariable("IMPUESTOS_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con IMPUESTOS_PDF_OUT");
        Directory.CreateDirectory(dir!);
        var d = new ItemDetalleDto(Guid.NewGuid(), Guid.Parse("0193f2aa-1111-7000-8000-000000000001"), 1, "LHQ479", "EXITOSO", null, null, null, null,
            new DepartamentoItemDto("25", "Cundinamarca"), new PropietarioDto("Propietario Demo", "CC", "1023456789"), 771700m, "con_deuda", false, false,
            false, null, null, null, null, new ReferenciaDto(Guid.NewGuid(), "Renting Andino S.A.S."), new ReferenciaDto(Guid.NewGuid(), "Gestora"), T0,
            "completed", null, [], [], 3,
            [new IntentoItemDto(2, "ERROR", "source_inactive", "Proveedor 503", null, T0.AddHours(2), "operadora@empresa.test"),
             new IntentoItemDto(1, "ERROR", "portal_rejected", "La placa no se encuentra inscrita en nuestra base de datos.", null, T0, null)]);
        var g = new DocumentoPdfGenerador();
        File.WriteAllBytes(Path.Combine(dir!, "historial-intentos.pdf"), g.Generar(IntentosItemPdf.Mapear(d), T0.AddDays(1)));
        File.WriteAllBytes(Path.Combine(dir!, "historial-intentos-vacio.pdf"), g.Generar(IntentosItemPdf.Mapear(d with { Intentos = [], NumeroIntento = 1 }), T0.AddDays(1)));
    }

    // ── Ayudas ────────────────────────────────────────────────────────────

    private static string Ruta(Guid lote, Guid item) => $"{Program.Prefijo}/liquidaciones/{lote}/items/{item}/intentos/pdf";

    private static LiquidacionItemIntento Intento(int n, EstadoItem estado, string? codigo, string? mensaje, decimal? total, string? relanzo) =>
        new() { Numero = n, Estado = estado, ErrorCodigo = codigo, ErrorMensaje = mensaje, TotalAPagar = total, RegistradoEn = T0.AddHours(n), RelanzadoPor = relanzo };

    private static async Task IntentosAsync(ApiDePrueba api, Guid empresa, Guid item, CancellationToken ct, params LiquidacionItemIntento[] intentos)
    {
        await using var db = api.Contexto(empresa);
        foreach (var i in intentos)
        {
            i.ItemId = item;
            i.TenantId = empresa;
        }

        db.AddRange(intentos);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Compañía lista y una individual con su ítem ENVIADO y el propietario cifrado (como <c>ItemDetalleTests</c>).</summary>
    private static async Task<(Guid Empresa, Guid Lote, Guid Item)> SembrarAsync(ApiDePrueba api, CancellationToken ct)
    {
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (lote, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["LHQ479"], ct, EstadoItem.Enviado);
        var proteccion = api.App.Services.GetRequiredService<IProteccionImpuestos>();
        await using var db = api.Contexto(empresa);
        await db.Set<LiquidacionItem>().Where(i => i.Id == items[0]).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.DocumentoTipo, "CC")
            .SetProperty(i => i.PropietarioNombreCifrado, proteccion.ProtegerPii("Propietario Demo"))
            .SetProperty(i => i.DocumentoNumeroCifrado, proteccion.ProtegerPii("0000000")), ct);
        return (empresa, lote, items[0]);
    }
}

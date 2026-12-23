using System.Net;
using Flit.Impuestos.Api;
using Flit.Impuestos.Api.Infraestructura.Pdf;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Aprovisionamiento;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Credenciales;
using Flit.Impuestos.Tests.Plataforma;
using Flit.Impuestos.Tests.Usuarios;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.PdfTracking;

/// <summary>
/// Feature B (Oleada 4) — <c>GET /backoffice/empresas/{tenantId}/aprovisionamiento/pdf</c>: misma política, permiso y empresa
/// explícita (lectura auditada) que el detalle del back-office; H-1, H-2, tope; el texto del PDF (lista blanca sin tecnología, motivo
/// no mostrable, nunca el detalle crudo del motivo). Con base efímera <c>flit_imp_*</c>.
/// </summary>
public sealed class AprovisionamientoPdfTests(ApiUsuariosFixture fixture) : IClassFixture<ApiUsuariosFixture>
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 14, 0, 0, TimeSpan.Zero);

    private ApiDePrueba Api => fixture.Api;

    [Fact]
    public async Task Super_Admin_200_con_historial_en_orden_sin_crudo_y_auditado()
    {
        var ct = Preparar();
        var empresa = await SembrarAsync(ct);

        using var r = await Api.Cliente(CargaManualCredencialesTests.TokenSuperAdmin(Api)).GetAsync(Ruta(empresa), ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        PdfDePrueba.NombreArchivo(r).Should().Be($"aprovisionamiento-{empresa:N}"[..26] + ".pdf").And.NotContain("900123456");
        r.Headers.CacheControl!.NoStore.Should().BeTrue();
        await using (var db = Api.Contexto(empresa))
            (await db.Set<LecturaBackoffice>().AsNoTracking().ToListAsync(ct)).Should().ContainSingle().Which.Recurso.Should().Be("aprovisionamiento");
        var texto = PdfDePrueba.Texto(await r.Content.ReadAsByteArrayAsync(ct));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");

        texto.Should().Contain("Aprovisionamiento de la compañía").And.Contain("Transportes Prueba").And.Contain("900123456-7")
            .And.Contain("No se pudo contactar el servicio de liquidación").And.Contain("Reintentar el aprovisionamiento")
            .And.Contain("El motivo registrado no se puede mostrar").And.Contain("Super Admin").And.Contain("Respaldo de firma");
        texto!.IndexOf("Pasó a «Pendiente»", StringComparison.Ordinal).Should().BeLessThan(texto.IndexOf("Pasó a «Listo", StringComparison.Ordinal));
        texto.IndexOf("Pasó a «Listo", StringComparison.Ordinal).Should().BeLessThan(texto.IndexOf("Pasó a «Error»", StringComparison.Ordinal));
        texto.Should().NotContain("Respuesta cruda").And.NotContain("sk-live").And.NotContain("CODIGO_NUEVO").And.NotContain("PROVEEDOR_INALCANZABLE");
        PdfDePrueba.SinProhibidas(texto);
    }

    [Fact]
    public async Task Sin_Impuestos_404_H2()
    {
        var ct = Preparar();

        using var r = await Api.Cliente(CargaManualCredencialesTests.TokenSuperAdmin(Api)).GetAsync(Ruta(Guid.NewGuid()), ct);

        await PdfDePrueba.EsProblemaAsync(r, HttpStatusCode.NotFound, DocumentoPdfMensajes.AprovisionamientoFuera, ct);
    }

    [Fact]
    public async Task Fuera_del_back_office_responde_igual_que_la_pantalla()
    {
        var ct = Preparar();
        var empresa = await SembrarAsync(ct);
        var pantalla = $"{SuspensionConservaDatosTests.RutaEmpresas}/{empresa}/aprovisionamiento";

        foreach (var token in new[]
                 {
                     Api.Token(roles: ["admin_impuestos"], permisos: [Permisos.BackofficeVer, Permisos.UsuariosGestionar]),
                     UsuariosEndpointsTests.TokenGestor(Api, empresa),
                     Api.Token(tipoEmpresa: "FLIT", roles: ["soporte_flit"], permisos: [Permisos.BackofficeVer]),
                 })
        {
            using var p = await Api.Cliente(token).GetAsync(pantalla, ct);
            using var d = await Api.Cliente(token).GetAsync(Ruta(empresa), ct);
            d.StatusCode.Should().Be(p.StatusCode);
            ((int)d.StatusCode).Should().BeOneOf(403, 400);
            (await d.Content.ReadAsStringAsync(ct)).Should().Be(await p.Content.ReadAsStringAsync(ct));
        }

        using var anonimo = await Api.Anonimo().GetAsync(Ruta(empresa), ct);
        anonimo.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Mas_historial_que_el_tope_500_H1_nunca_parcial()
    {
        var ct = Preparar();
        var empresa = Guid.NewGuid();
        await AlmacenCredencialesTests.SembrarAprovisionamientoAsync(Api, empresa, ct, EstadoAprovisionamiento.Listo);
        await using (var db = Api.Contexto(empresa))
        {
            db.AddRange(Enumerable.Range(0, DocumentoPdfRespuestas.TopeFilas + 1).Select(i => new HistorialAprovisionamiento
            {
                TenantId = empresa, Desde = EstadoAprovisionamiento.Pendiente, Hacia = EstadoAprovisionamiento.Listo, ActorTipo = "SISTEMA", En = T0.AddMinutes(i),
            }));
            await db.SaveChangesAsync(ct);
        }

        using var r = await Api.Cliente(CargaManualCredencialesTests.TokenSuperAdmin(Api)).GetAsync(Ruta(empresa), ct);

        await PdfDePrueba.EsProblemaAsync(r, HttpStatusCode.InternalServerError, DocumentoPdfMensajes.AprovisionamientoFallo, ct);
    }

    [Fact]
    public async Task Fallo_al_armar_500_H1_sin_detalle_interno()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync(b => b.Services.AddSingleton<IDocumentoPdfGenerador, GeneradorQueFalla>());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await AlmacenCredencialesTests.SembrarAprovisionamientoAsync(api, empresa, ct, EstadoAprovisionamiento.Listo);

        using var r = await api.Cliente(CargaManualCredencialesTests.TokenSuperAdmin(api)).GetAsync(Ruta(empresa), ct);

        var cuerpo = await PdfDePrueba.EsProblemaAsync(r, HttpStatusCode.InternalServerError, DocumentoPdfMensajes.AprovisionamientoFallo, ct);
        cuerpo.Should().NotContain("Npgsql").And.NotContain("sk-123");
    }

    // ── Mapper ────────────────────────────────────────────────────────────

    [Fact]
    public void Listas_blancas_cubren_el_enum_y_los_motivos_del_contrato_sin_tecnologia()
    {
        foreach (var e in Enum.GetValues<EstadoAprovisionamiento>())
            AprovisionamientoPdf.EstadoDe(e).Should().NotBe("Sin clasificar");
        AprovisionamientoPdf.Motivo.Keys.Should().BeEquivalentTo(EmpresasBackofficeEndpoints.MotivosDelContrato, "el PDF muestra los mismos motivos que la pantalla");
        foreach (var t in AprovisionamientoPdf.Estado.Values.Concat(AprovisionamientoPdf.Motivo.Values).Concat(AprovisionamientoPdf.Accion.Values)
                     .Append(AprovisionamientoPdf.ModoRespaldo))
            PdfDePrueba.SinProhibidas(t);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("NIT_AUSENTE", "La compañía no tiene NIT.")]
    [InlineData("CODIGO_NUEVO", "El motivo registrado no se puede mostrar en este documento.")]
    [InlineData("CLAVE_ROTADA", "El motivo registrado no se puede mostrar en este documento.")]
    public void Motivo_por_lista_blanca(string? codigo, string? esperado) => AprovisionamientoPdf.MotivoDe(codigo).Should().Be(esperado);

    [Fact]
    public void Actor_desconocido_dice_Sistema_y_nunca_el_codigo()
    {
        var t = AprovisionamientoPdf.Tarjeta(new HistorialAprovisionamiento
        {
            TenantId = Guid.NewGuid(), Hacia = EstadoAprovisionamiento.Error, ActorTipo = "USUARIO_X", En = T0,
        });
        t.Campos.Should().Contain(c => c.Etiqueta == "Por" && c.Valor == "Sistema");
        t.Campos.Should().Contain(c => c.Etiqueta == "De" && c.Valor == "Sin estado previo");
    }

    // Uso manual: IMPUESTOS_PDF_OUT=/ruta/dir dotnet test --filter AprovisionamientoPdfTests.Muestra
    [Fact]
    public void Muestra_escribe_el_pdf_de_ejemplo_si_se_pide()
    {
        var dir = Environment.GetEnvironmentVariable("IMPUESTOS_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con IMPUESTOS_PDF_OUT");
        Directory.CreateDirectory(dir!);
        var empresa = Guid.Parse("0193f2aa-2222-7000-8000-000000000002");
        var (fila, historial) = Datos(empresa);
        File.WriteAllBytes(Path.Combine(dir!, "aprovisionamiento.pdf"), new DocumentoPdfGenerador().Generar(
            AprovisionamientoPdf.Mapear(fila, historial, new EmpresaIdentificadaDto(empresa, "Transportes Prueba S.A.S.", "900123456-7")), T0.AddDays(1)));
    }

    // ── Ayudas ────────────────────────────────────────────────────────────

    private static string Ruta(Guid empresa) => $"{SuspensionConservaDatosTests.RutaEmpresas}/{empresa}/aprovisionamiento/pdf";

    private CancellationToken Preparar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        fixture.Plataforma.Reiniciar();
        return TestContext.Current.CancellationToken;
    }

    private static (AprovisionamientoEmpresa Fila, List<HistorialAprovisionamiento> Historial) Datos(Guid empresa) =>
    (
        new AprovisionamientoEmpresa
        {
            TenantId = empresa, Estado = EstadoAprovisionamiento.Error, MotivoCodigo = "PROVEEDOR_INALCANZABLE",
            MotivoDetalle = "Respuesta cruda http 503 api key sk-live-abc", ModoRespaldoFirma = true, ActualizadoEn = T0.AddHours(3),
        },
        [
            new HistorialAprovisionamiento { TenantId = empresa, Desde = null, Hacia = EstadoAprovisionamiento.Pendiente, ActorTipo = "PLATAFORMA", En = T0 },
            new HistorialAprovisionamiento { TenantId = empresa, Desde = EstadoAprovisionamiento.Pendiente, Hacia = EstadoAprovisionamiento.ListoSinWebhook, MotivoCodigo = "CODIGO_NUEVO", ActorTipo = "SUPER_ADMIN", En = T0.AddHours(1) },
            new HistorialAprovisionamiento { TenantId = empresa, Desde = EstadoAprovisionamiento.ListoSinWebhook, Hacia = EstadoAprovisionamiento.Error, MotivoCodigo = "PROVEEDOR_INALCANZABLE", ActorTipo = "SISTEMA", En = T0.AddHours(2) },
        ]
    );

    private async Task<Guid> SembrarAsync(CancellationToken ct)
    {
        var empresa = Guid.NewGuid();
        fixture.Directorio.Sembrar(empresa, "Transportes Prueba S.A.S.", "900123456-7");
        var (fila, historial) = Datos(empresa);
        await using var db = Api.Contexto(empresa);
        db.Add(fila);
        db.AddRange(historial);
        await db.SaveChangesAsync(ct);
        return empresa;
    }
}

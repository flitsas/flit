using Flit.Admin.Application.OtClientProcedures;
using Flit.Api.Endpoints.Tramites;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using PdfSharpCore.Pdf.IO;
using Xunit;

namespace Flit.Infrastructure.Tests.Documents.Tracking;

// Épica #14781 — generador del PDF de tracking, mapeo del OT y respuesta de error H-1.
public sealed class TrackingPdfTests
{
    private static readonly byte[] PdfMagic = [0x25, 0x50, 0x44, 0x46];
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 15, 0, 0, TimeSpan.Zero);

    private static TrackingPdfContent Contenido(int filas) => new(
        "Tracking del trámite",
        new TrackingPdfHeader("FT1-0000123", "ABC123", "Empresa Uno", "Secretaría de Movilidad", "Ana Gestora"),
        Enumerable.Range(0, filas)
            .Select(i => new TrackingPdfRow("Estado", $"E{i} → E{i + 1}", T0.AddMinutes(i), "Ana Gestora", "Empresa Uno", i % 5 == 0 ? "motivo" : null, "Ana Gestora"))
            .ToList());

    private static int Paginas(byte[] pdf)
    {
        using var ms = new MemoryStream(pdf);
        using var doc = PdfReader.Open(ms, PdfDocumentOpenMode.ReadOnly);
        return doc.PageCount;
    }

    [Fact]
    public void ConMovimientos_ProduceUnPdfValido()
    {
        var bytes = new TrackingPdfGenerator().Generate(Contenido(5));

        bytes.Take(4).Should().Equal(PdfMagic);
        Paginas(bytes).Should().Be(1);
    }

    [Fact]
    public void TipoDeMovimiento_EsEstadoEventoODocumento()
    {
        TrackingPdfTexto.Categoria("estado").Should().Be("estado");
        TrackingPdfTexto.Categoria("documento_admin").Should().Be("documento");
        TrackingPdfTexto.Categoria("placa").Should().Be("evento");
        TrackingPdfTexto.Categoria("reasignacion_gestor").Should().Be("evento");
    }

    // Uso manual: TRACKING_PDF_OUT=/ruta/dir dotnet test --filter Muestra  → deja los PDF para revisarlos a ojo.
    [Fact]
    public void Muestra_EscribeLosPdfDeEjemplo_SiSePide()
    {
        var dir = Environment.GetEnvironmentVariable("TRACKING_PDF_OUT");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        var g = new TrackingPdfGenerator();
        File.WriteAllBytes(Path.Combine(dir, "con-movimientos.pdf"), g.Generate(new TrackingPdfContent(
            "Tracking del trámite",
            new TrackingPdfHeader("FT1-0000101", "ABC123", "Empresa Uno S.A.S.", "Secretaría de Movilidad de Medellín", "Ana Gestora"),
            [
                new TrackingPdfRow("estado", "Borrador → Preparado", T0, "Ana Gestora", "Empresa Uno S.A.S.", null, "Ana Gestora"),
                new TrackingPdfRow("evento", "Placa: AAA111 → BBB222", T0.AddMinutes(30), "Beto OT", "Tránsito Uno", "Corrección de placa", "Ana Gestora"),
                new TrackingPdfRow("documento", "Documento actualizado por el administrador: soat.pdf", T0.AddHours(2), "Carla Admin", "FLIT", "Documento ilegible", "Ana Gestora"),
            ])));
        File.WriteAllBytes(Path.Combine(dir, "vacio.pdf"), g.Generate(new TrackingPdfContent(
            "Tracking del trámite",
            new TrackingPdfHeader("FT1-0000102", "XYZ987", "Empresa Uno S.A.S.", null, null), [])));
    }

    [Fact]
    public void MasDeCienMovimientos_NoSeCortan_SaleEnVariasPaginas()
    {
        var corto = new TrackingPdfGenerator().Generate(Contenido(5));
        var largo = new TrackingPdfGenerator().Generate(Contenido(380));

        Paginas(largo).Should().BeGreaterThan(Paginas(corto));
        Paginas(largo).Should().BeGreaterThan(5, "380 filas no caben en pocas hojas: nada se recortó");
    }

    [Fact]
    public void SinMovimientos_ProduceUnPdfValido_NoUnError()
    {
        var vacio = new TrackingPdfContent(
            "Trazabilidad de identidad",
            new TrackingPdfHeader("FT1-0000123", null, null, null, null, "1010101010 · Carlos Comprador"),
            []);

        var bytes = new TrackingPdfGenerator().Generate(vacio);

        bytes.Take(4).Should().Equal(PdfMagic);
        Paginas(bytes).Should().Be(1);
    }

    [Fact]
    public void FalloDeGeneracion_RespondeH1_NuncaUnArchivoParcial()
    {
        var generator = Substitute.For<ITrackingPdfGenerator>();
        generator.Generate(Arg.Any<TrackingPdfContent>()).Returns(_ => throw new InvalidOperationException("boom con datos privados"));

        var result = TrackingPdfResults.Archivo(generator, Contenido(1), "tracking", NullLogger.Instance);

        var problem = result.Should().BeAssignableTo<IStatusCodeHttpResult>().Subject;
        problem.StatusCode.Should().Be(500);
        result.GetType().Name.Should().Contain("Problem");
        TrackingPdfMensajes.FalloGeneracion.Should().Be("No se pudo generar el PDF del tracking: fallo al armar el archivo.");
        var detail = ((Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult)result).ProblemDetails.Detail;
        detail.Should().Be(TrackingPdfMensajes.FalloGeneracion);
        detail.Should().NotContain("boom");
    }

    [Fact]
    public void NombreDeArchivo_NoAdmiteInyeccion()
    {
        TrackingPdfResults.NombreSeguro("FT1-0000123").Should().Be("FT1-0000123");
        TrackingPdfResults.NombreSeguro("a\"; filename=\"x\r\nSet-Cookie: y").Should().NotContainAny("\"", "\r", "\n", ";", " ");
        TrackingPdfResults.NombreSeguro("///").Should().Be("sin-radicado");
    }

    [Fact]
    public void FueraDeAlcance_UsaElTextoExacto()
    {
        var r = (Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult)TrackingPdfResults.FueraDeAlcance();

        r.StatusCode.Should().Be(404);
        r.ProblemDetails.Detail.Should().Be("No puedes descargar el tracking de este trámite: está fuera de tu alcance.");
    }

    // ── Mapeo del OT: mismas filas que la pantalla (modificaciones + historial sin repetir) ──

    private static OtClientProcedureResponse Detalle(
        IReadOnlyList<OtClientProcedureModificacionResponse> mods, IReadOnlyList<OtClientProcedureStatusHistoryResponse> hist) =>
        new()
        {
            ReferenceNumber = "FT1-0000123", ClientTenantName = "Empresa Uno", Placa = "ABC123", GestorNombre = "Ana Gestora",
            Modificaciones = mods, StatusHistory = hist,
        };

    private static OtClientProcedureModificacionResponse Mod(string campo, string de, string a, int min, string etiqueta = "Estado") =>
        new() { Etiqueta = etiqueta, Campo = campo, Anterior = de, Nuevo = a, ChangedAt = T0.AddMinutes(min), ActorNombre = "Beto" };

    private static OtClientProcedureStatusHistoryResponse Hist(string? de, string a, int min) =>
        new() { FromStatus = de, ToStatus = a, ChangedAt = T0.AddMinutes(min), ChangedByName = "Beto", Reason = "r" };

    [Fact]
    public void OT_UnPasoQueYaEsModificacionEstado_NoSeRepite_YSaleAscendente()
    {
        var detalle = Detalle(
            [Mod("estado", "entregado", "aprobado", 10), Mod("placa", "AAA111", "BBB222", 5, "Placa")],
            [Hist("entregado", "aprobado", 10), Hist("preparado", "entregado", 2)]);

        var content = OtTrackingPdfMapper.Map(detalle, "Tránsito Uno");

        content.Rows.Select(r => r.Fecha).Should().BeInAscendingOrder();
        content.Rows.Should().HaveCount(3, "el paso entregado→aprobado ya viene como modificación y no se repite");
        content.Rows.Select(r => r.Detalle).Should().Contain(["Preparado → Entregado", "Placa: AAA111 → BBB222", "Entregado → Aprobado"]);
        content.Rows.Select(r => r.Tipo).Should().Equal("estado", "evento", "estado");
        content.Header.Ot.Should().Be("Tránsito Uno");
        content.Header.Placa.Should().Be("ABC123");
    }

    [Fact]
    public void OT_SinMovimientos_DevuelveFilasVacias()
    {
        OtTrackingPdfMapper.Map(Detalle([], []), null).Rows.Should().BeEmpty();
    }

    [Fact]
    public void OT_MasDelTopeDeFilas_FallaControlado()
    {
        var mods = Enumerable.Range(0, GetTrackingPdfContentHandler.MaxFilas + 1)
            .Select(i => Mod("placa", "a", "b", i, "Placa")).ToList();

        var act = () => OtTrackingPdfMapper.Map(Detalle(mods, []), null);

        act.Should().Throw<InvalidOperationException>();
    }
}

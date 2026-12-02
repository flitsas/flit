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

    private static readonly string[] PdftotextRutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    private static readonly string[] ColumnasEnCabecera =
        ["Radicado", "Placa", "Cliente", "OT", "Tipo de", "De →", "Fecha y hora", "Quién", "Compañía del", "Motivo", "Responsable"];

    private static readonly string[] Prohibidas = ["kyverum", "manual", "proveedor", "simulado", "migración", "migracion", "migrad"];

    [Fact]
    public void Tabla_TieneLas11ColumnasEnElOrdenDeLaDemo_ConGuionesYHoraDeColombia()
    {
        var contenido = new TrackingPdfContent(
            "Tracking del trámite",
            new TrackingPdfHeader("FT1-0000101", "ABC123", "Empresa Uno", null, "Ana Gestora"),
            [new TrackingPdfRow("estado", "Borrador → Preparado", T0, "Ana", null, null, "Ana Gestora")]);

        TrackingPdfGenerator.Headers.Should().Equal(
            "Radicado", "Placa", "Cliente / compañía", "OT", "Tipo de movimiento", "De → a / descripción",
            "Fecha y hora", "Quién", "Compañía del actor", "Motivo / causa", "Responsable");
        var fila = TrackingPdfGenerator.Tabla(contenido).Single();

        // T0 = 15:00 UTC -> 10:00 en Colombia (UTC-5), formato DD/MM/YYYY HH:mm.
        fila.Should().Equal(
            "FT1-0000101", "ABC123", "Empresa Uno", "—", "estado", "Borrador → Preparado",
            "01/11/2026 10:00", "Ana", "—", "—", "Ana Gestora");
    }

    [Fact]
    public void Tabla_SinMovimientos_UnaFilaConIdentificacionYGuiones()
    {
        var vacio = new TrackingPdfContent(
            "Tracking del trámite", new TrackingPdfHeader("FT1-0000102", "XYZ987", "Empresa Uno", "Tránsito", null), []);

        TrackingPdfGenerator.Tabla(vacio).Single().Should().Equal(
            "FT1-0000102", "XYZ987", "Empresa Uno", "Tránsito", "—", "Sin movimientos", "—", "—", "—", "—", "—");
    }

    [Fact]
    public void Cabecera_ImprimeLaIdentificacionDeLaPersonaValidada_SoloEnIdentidad()
    {
        var identidad = new TrackingPdfContent(
            "Trazabilidad de identidad",
            new TrackingPdfHeader("FT1-0000103", null, null, null, null, "1010101010 · Carlos Comprador"), []);

        TrackingPdfGenerator.Cabecera(identidad, T0).Should().Contain("Identificación: 1010101010 · Carlos Comprador");
        TrackingPdfGenerator.Cabecera(Contenido(1), T0).Should().NotContain(l => l.StartsWith("Identificación"));
    }

    [Fact]
    public void PalabrasProhibidas_NuncaSalenEnElPdf_NiEnLaCabeceraNiEnLaTabla()
    {
        var sucio = new TrackingPdfContent(
            "Trazabilidad de identidad",
            new TrackingPdfHeader("FT1-0000104", "ABC123", "Empresa Manual S.A.S.", null, "Proveedor Uno", "1010 · Kyverum Simulado"),
            [new TrackingPdfRow(
                "evento", "Validación manual simulada migrada de Kyverum por el proveedor (migración V1)", T0,
                "Revisor manual", "Proveedores Ltda", "Motivo: flujo manual y revisión manual manualmente", "Proveedor")]);

        var texto = string.Join("\n",
            TrackingPdfGenerator.Cabecera(sucio, T0).Concat(TrackingPdfGenerator.Tabla(sucio).SelectMany(f => f)));

        foreach (var p in Prohibidas)
            texto.Should().NotContainEquivalentOf(p);
    }

    [Fact]
    public void ElTextoDelPdfReal_TraeLasColumnasEnOrden_SiHayPdftotext()
    {
        var pdftotext = PdftotextRutas.FirstOrDefault(File.Exists);
        if (pdftotext is null)
            return; // Solo local: en CI la tabla se verifica con Tabla()/Cabecera().

        var dir = Directory.CreateTempSubdirectory("tracking-pdf-").FullName;
        try
        {
            var pdf = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(pdf, new TrackingPdfGenerator().Generate(Contenido(2)));
            var psi = new System.Diagnostics.ProcessStartInfo(pdftotext, ["-layout", pdf, "-"]) { RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();

            var cabecera = texto.Split('\n').First(l => l.Contains("Radicado") && l.Contains("Responsable"));
            var posiciones = ColumnasEnCabecera
                .Select(h => cabecera.IndexOf(h, StringComparison.Ordinal)).ToList();
            posiciones.Should().NotContain(-1).And.BeInAscendingOrder();
            texto.Should().Contain("01/11/2026").And.Contain("10:00");
            texto.Should().Contain("Generado:");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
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

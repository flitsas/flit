using System.Diagnostics;
using System.Globalization;
using System.Text;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using FluentAssertions;
using PdfSharpCore.Pdf.IO;
using Xunit;

namespace Flit.Infrastructure.Tests.Documents.Tracking.Prototipos;

/// <summary>
/// PROTOTIPO (Épica #14781, rediseño del contenido). Pruebas ligeras de los 3 prototipos y generador de muestras y métricas:
/// <c>TRACKING_PROTO_OUT=/ruta dotnet test tests/Flit.Infrastructure.Tests --filter "FullyQualifiedName~Prototipos&amp;DisplayName~Muestra"</c>.
/// </summary>
public sealed class TrackingTimelinePrototipoTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 15, 0, 0, TimeSpan.Zero);
    private static readonly VarianteTracking[] Variantes = [VarianteTracking.A, VarianteTracking.B, VarianteTracking.C];

    private static readonly TrackingPdfHeader Ficha = new(
        "FT1-0000101", "BBB222", "Empresa Demo FLIT S.A.S.", "SECRETARÍA DISTRITAL DE MOVILIDAD DE BOGOTÁ", "Ana Gestora");

    private const string MotivoLargo =
        "El documento aportado por el cliente no corresponde con el vehículo radicado: la placa del SOAT no coincide con la de la "
        + "tarjeta de propiedad, el número de motor está ilegible y la fecha de expedición es posterior a la de la radicación. "
        + "Se solicita al gestor cargar nuevamente el documento completo, en formato PDF, con buena resolución, y confirmar con el "
        + "cliente que los datos del vehículo corresponden con los registrados en el RUNT antes de volver a radicar el trámite.";

    /// <summary>Movimientos realistas en orden ascendente; el último es el vigente.</summary>
    internal static IReadOnlyList<TrackingPdfRow> Movimientos(int n)
    {
        TrackingPdfRow Estado(int i, string de, string a, string? motivo = null, string quien = "Usuario Demo", string comp = "Empresa Demo FLIT") =>
            new("estado", TrackingPdfTexto.Descripcion("Estado", "estado", de, a), T0.AddMinutes(i * 7), quien, comp, motivo, "Ana Gestora");

        var baseRows = new List<Func<int, TrackingPdfRow>>
        {
            i => Estado(i, "", "borrador"),
            i => Estado(i, "borrador", "preparado"),
            i => new("evento", "Placa: AAA111 → BBB222", T0.AddMinutes(i * 7), "Beto OT", "Secretaría de Movilidad Bogotá OT (DEV)", "Corrección de placa solicitada por el cliente", "Ana Gestora"),
            i => new("evento", "Reasignación de gestor", T0.AddMinutes(i * 7), "Carla Administradora", "FLIT", null, "Beto Gestor"),
            i => new("documento", "Documento actualizado por el administrador: soat-vehiculo-BBB222-2026.pdf", T0.AddMinutes(i * 7), "Carla Administradora", "FLIT", "Documento ilegible", "Ana Gestora"),
            i => Estado(i, "preparado", "preasignacion", "Radicación: sin placa; pendiente de asignación de placa por el organismo de tránsito.", "Administrador OT Demo", "Secretaría de Movilidad Bogotá OT (DEV)"),
            i => new("evento", "Dirección: Calle 1 # 2-3 → Carrera 4 # 5-6, Barrio El Poblado, comuna 14, Medellín, Antioquia, Colombia, apartamento 701 torre 2, entrada por la portería sur frente al parque", T0.AddMinutes(i * 7), "Usuario Demo", "Empresa Demo FLIT", null, "Ana Gestora"),
            i => Estado(i, "preasignacion", "asignado", MotivoLargo, "Administrador OT Demo", "Secretaría de Movilidad Bogotá OT (DEV)"),
            i => new("evento", "Validación manual simulada migrada de Kyverum por el proveedor", T0.AddMinutes(i * 7), "Sistema · Validación de identidad", "—", "Worker: aún pendiente", "Ana Gestora"),
            i => Estado(i, "asignado", "entregado", "Enviado al organismo de tránsito con placa asignada."),
            i => Estado(i, "entregado", "rechazado", "Falta el documento de identidad del vendedor.", "Administrador OT Demo", "Secretaría de Movilidad Bogotá OT (DEV)"),
            i => Estado(i, "rechazado", "subsanacion"),
        };

        return Enumerable.Range(0, n).Select(i => baseRows[i % baseRows.Count](i)).ToList();
    }

    internal static TrackingPdfContent Tramite(int n) => new("Tracking del trámite", Ficha, Movimientos(n));

    internal static TrackingPdfContent Vacio() => new("Tracking del trámite", Ficha, []);

    internal static TrackingPdfContent Identidad(int n = 9)
    {
        string[] pasos =
        [
            "Envío de la validación: OK", "Respuesta de la validación: OK", "Notificación recibida: Pendiente — Intento rechazado contado (1/3)",
            "Consulta de estado: Pendiente — Aún pendiente", "Consulta de estado: Pendiente — Aún pendiente",
            "Notificación recibida: Pendiente — Intento rechazado contado (2/3)", "Consulta de estado: OK — Estado sincronizado (intentos 2/3)",
            "Resultado aplicado: Aprobado — Estado: Aprobado", "Evento de la validación: Resultado no especificado",
        ];
        var header = new TrackingPdfHeader("FT1-0000101", "BBB222", "Empresa Demo FLIT S.A.S.", null, null, "1037669356 · Willyn Smith Londoño Calle");
        return new TrackingPdfContent(
            "Trazabilidad de identidad", header,
            Enumerable.Range(0, n).Select(i => new TrackingPdfRow("evento", pasos[i % pasos.Length], T0.AddMinutes(i * 2), "—", "—", null, null)).ToList());
    }

    private static int Paginas(byte[] pdf)
    {
        using var ms = new MemoryStream(pdf);
        using var doc = PdfReader.Open(ms, PdfDocumentOpenMode.ReadOnly);
        return doc.PageCount;
    }

    [Theory]
    [InlineData(VarianteTracking.A)]
    [InlineData(VarianteTracking.B)]
    [InlineData(VarianteTracking.C)]
    public void Prototipo_GeneraPdfValido_ConTramiteVacioEIdentidad(VarianteTracking v)
    {
        foreach (var contenido in new[] { Tramite(12), Vacio(), Identidad() })
        {
            var pdf = TrackingTimelinePrototipo.Generate(contenido, v);
            pdf.Take(4).Should().Equal(0x25, 0x50, 0x44, 0x46);
            Paginas(pdf).Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public void TarjetaDeEstado_TituloEsElEstadoNuevo_YDetalleDiceDesde()
    {
        var contenido = new TrackingPdfContent(
            "Tracking del trámite", Ficha,
            [
                new TrackingPdfRow("estado", TrackingPdfTexto.Descripcion("Estado", "estado", "", "borrador"), T0, "Ana", "Empresa", null, "Ana Gestora"),
                new TrackingPdfRow("estado", TrackingPdfTexto.Descripcion("Estado", "estado", "preparado", "preasignacion"), T0.AddMinutes(1), "Ana", "Empresa", null, "Ana Gestora"),
                new TrackingPdfRow("evento", "Placa: AAA111 → BBB222", T0.AddMinutes(2), "Ana", "Empresa", null, "Ana Gestora"),
            ]);

        var t = TrackingTimelinePrototipo.Tarjetas(contenido);

        (t[0].Titulo, t[0].Detalle).Should().Be(("Borrador", "Borrador"));
        (t[1].Titulo, t[1].Detalle).Should().Be(("Preasignación", "Preasignación desde Preparado"));
        (t[2].Titulo, t[2].Detalle).Should().Be(("Placa", "AAA111 → BBB222"));
    }

    [Fact]
    public void CamposVacios_NoSePintan_EnLasTarjetas_PeroElAnexoConservaLosGuiones()
    {
        var contenido = new TrackingPdfContent(
            "Trazabilidad de identidad", Ficha,
            [new TrackingPdfRow("evento", "Envío de la validación: OK", T0, "—", "—", null, null)]);

        var t = TrackingTimelinePrototipo.Tarjetas(contenido).Single();

        t.Quien.Should().BeNull();
        t.Compania.Should().BeNull();
        t.Motivo.Should().BeNull();
        TrackingPdfGenerator.Tabla(contenido).Single().Should().Contain("—");
    }

    [Fact]
    public void Tarjetas_SaneanElTextoLibre_YDejanIntactosLosNombres()
    {
        var contenido = new TrackingPdfContent(
            "Tracking del trámite", Ficha,
            [
                new TrackingPdfRow("evento", "Validación manual simulada migrada de Kyverum por el proveedor", T0, "Manualidades S.A.S.", "Proveedora ABC S.A.S.", "Worker: aún pendiente", "Mockus"),
                new TrackingPdfRow("estado", "Borrador → Preparado", T0.AddMinutes(1), "Ana", "Empresa", null, "Ana Gestora"),
            ]);

        var tarjetas = TrackingTimelinePrototipo.Tarjetas(contenido);

        var texto = string.Join("\n", tarjetas.SelectMany(t => new[] { t.Titulo, t.Detalle, t.Motivo }));
        foreach (var p in TrackingPdfSaneo.PalabrasProhibidas)
            texto.Should().NotContainEquivalentOf(p);
        tarjetas[0].Quien.Should().Be("Manualidades S.A.S.");
        tarjetas[0].Compania.Should().Be("Proveedora ABC S.A.S.");
        tarjetas[0].Responsable.Should().Be("Mockus", "difiere del responsable de la ficha");
        tarjetas[1].Responsable.Should().BeNull("es igual al de la ficha");
        tarjetas[1].Vigente.Should().BeTrue();
        tarjetas[0].Vigente.Should().BeFalse();
    }

    [Theory]
    [InlineData(VarianteTracking.A)]
    [InlineData(VarianteTracking.B)]
    [InlineData(VarianteTracking.C)]
    public void TarjetaEnorme_NoLanzaExcepcion_YSeParte(VarianteTracking v)
    {
        var motivo = string.Join(" ", Enumerable.Repeat(MotivoLargo, 12)); // ~40 líneas
        var contenido = new TrackingPdfContent(
            "Tracking del trámite", Ficha,
            [
                new TrackingPdfRow("estado", "Borrador → Preparado", T0, "Ana", "Empresa", null, "Ana Gestora"),
                new TrackingPdfRow("estado", "Preparado → Rechazado", T0.AddMinutes(5), "Ana", "Empresa", motivo, "Ana Gestora"),
                new TrackingPdfRow("estado", "Rechazado → En subsanación", T0.AddMinutes(9), "Ana", "Empresa", null, "Ana Gestora"),
            ]);

        var pdf = TrackingTimelinePrototipo.Generate(contenido, v);

        Paginas(pdf).Should().BeGreaterThan(1, "la tarjeta de 40 líneas no cabe en una página y se parte sin fallar");
    }

    // ── Muestras y métricas (solo si se pide) ──────────────────────────────

    [Fact]
    public void Muestra_Prototipos_SiSePide()
    {
        var dir = Environment.GetEnvironmentVariable("TRACKING_PROTO_OUT");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);

        var hoy = new TrackingPdfGenerator();
        var casos = new (string Nombre, TrackingPdfContent Contenido)[]
        {
            ("con-movimientos", Tramite(12)),
            ("vacio", Vacio()),
            ("identidad", Identidad()),
            ("largo-380", Tramite(380)),
            ("tarjeta-enorme", new TrackingPdfContent("Tracking del trámite", Ficha,
            [
                new TrackingPdfRow("estado", "Borrador → Preparado", T0, "Ana", "Empresa", null, "Ana Gestora"),
                new TrackingPdfRow("estado", "Preparado → Rechazado", T0.AddMinutes(5), "Ana", "Empresa", string.Join(" ", Enumerable.Repeat(MotivoLargo, 12)), "Ana Gestora"),
                new TrackingPdfRow("estado", "Rechazado → En subsanación", T0.AddMinutes(9), "Ana", "Empresa", null, "Ana Gestora"),
            ])),
        };

        foreach (var (nombre, contenido) in casos)
        {
            File.WriteAllBytes(Path.Combine(dir, $"hoy-{nombre}.pdf"), hoy.Generate(contenido));
            File.WriteAllBytes(Path.Combine(dir, $"hoyfe-{nombre}.pdf"), TrackingTimelinePrototipo.GenerateHoyConFilasEnteras(contenido));
            foreach (var v in Variantes)
                File.WriteAllBytes(Path.Combine(dir, $"{v.ToString().ToLowerInvariant()}-{nombre}.pdf"), TrackingTimelinePrototipo.Generate(contenido, v));
        }

        // Métricas: se calienta una vez y se mide cada tamaño.
        var sb = new StringBuilder("| Variante | Movimientos | Páginas | Segundos | Tamaño PDF (KB) |\n|---|---|---|---|---|\n");
        var memoriaAntes = GC.GetTotalMemory(true);
        foreach (var (nombre, gen) in new (string, Func<TrackingPdfContent, byte[]>)[]
        {
            ("Hoy (producción)", c => hoy.Generate(c)),
            ("Hoy con filas enteras", c => TrackingTimelinePrototipo.GenerateHoyConFilasEnteras(c)),
            ("A", c => TrackingTimelinePrototipo.Generate(c, VarianteTracking.A)),
            ("B", c => TrackingTimelinePrototipo.Generate(c, VarianteTracking.B)),
            ("C", c => TrackingTimelinePrototipo.Generate(c, VarianteTracking.C)),
        })
        {
            _ = gen(Tramite(12)); // calentamiento
            foreach (var n in new[] { 12, 380, 5000 })
            {
                var contenido = Tramite(n);
                var sw = Stopwatch.StartNew();
                var pdf = gen(contenido);
                sw.Stop();
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {nombre} | {n} | {Paginas(pdf)} | {sw.Elapsed.TotalSeconds:0.00} | {pdf.Length / 1024} |"));
            }
        }

        sb.AppendLine().AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"Memoria administrada tras medir: {(GC.GetTotalMemory(false) - memoriaAntes) / 1024 / 1024} MB sobre la línea base; pico del proceso: {Process.GetCurrentProcess().PeakWorkingSet64 / 1024 / 1024} MB."));
        File.WriteAllText(Path.Combine(dir, "metricas.md"), sb.ToString());
    }
}

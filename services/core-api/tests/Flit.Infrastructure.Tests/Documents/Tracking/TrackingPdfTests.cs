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
            .Select(i => new TrackingPdfRow("estado", $"E{i} → E{i + 1}", T0.AddMinutes(i), "Ana Gestora", "Empresa Uno", i % 5 == 0 ? "motivo" : null, "Ana Gestora"))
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
        Paginas(bytes).Should().BeGreaterThan(0);
    }

    [Fact]
    public void TipoDeMovimiento_EsEstadoEventoODocumento()
    {
        TrackingPdfTexto.Categoria("estado").Should().Be("estado");
        TrackingPdfTexto.Categoria("documento_admin").Should().Be("documento");
        TrackingPdfTexto.Categoria("placa").Should().Be("evento");
        TrackingPdfTexto.Categoria("reasignacion_gestor").Should().Be("evento");
    }

    private static readonly string[] PdftotextRutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    private static readonly string[] Prohibidas = ["kyverum", "manual", "proveedor", "simulado", "migración", "migracion", "migrad", "worker", "webhook"];

    private static readonly TrackingPdfHeader FichaDemo = new(
        "FT1-0000101", "BBB222", "Empresa Demo FLIT S.A.S.", "SECRETARÍA DISTRITAL DE MOVILIDAD DE BOGOTÁ", "Ana Gestora");

    private const string MotivoLargo =
        "El documento aportado por el cliente no corresponde con el vehículo radicado: la placa del SOAT no coincide con la de la "
        + "tarjeta de propiedad, el número de motor está ilegible y la fecha de expedición es posterior a la de la radicación. "
        + "Se solicita al gestor cargar nuevamente el documento completo, en formato PDF, con buena resolución, y confirmar con el "
        + "cliente que los datos del vehículo corresponden con los registrados en el RUNT antes de volver a radicar el trámite.";

    /// <summary>Movimientos de muestra realistas, en orden ascendente (el último es el vigente).</summary>
    private static List<TrackingPdfRow> Movimientos(int n)
    {
        TrackingPdfRow Estado(int i, string de, string a, string? motivo = null, string quien = "Usuario Demo", string comp = "Empresa Demo FLIT") =>
            new("estado", TrackingPdfTexto.Descripcion("Estado", "estado", de, a), T0.AddMinutes(i * 7), quien, comp, motivo, "Ana Gestora");

        var plantillas = new List<Func<int, TrackingPdfRow>>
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
        return Enumerable.Range(0, n).Select(i => plantillas[i % plantillas.Count](i)).ToList();
    }

    private static TrackingPdfContent Tramite(int n) => new("Tracking del trámite", FichaDemo, Movimientos(n));

    private static string? Pdftotext(byte[] pdf)
    {
        var exe = PdftotextRutas.FirstOrDefault(File.Exists);
        if (exe is null)
            return null; // Solo local: en CI el texto se verifica con Tarjetas()/Ficha()/Cabecera().
        var dir = Directory.CreateTempSubdirectory("tracking-pdf-").FullName;
        try
        {
            var archivo = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(archivo, pdf);
            var psi = new System.Diagnostics.ProcessStartInfo(exe, ["-layout", archivo, "-"]) { RedirectStandardOutput = true };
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

    [Fact]
    public void Tarjetas_VanEnOrdenAscendente_ConEstadosConTildeYTituloIgualAlEstadoNuevo()
    {
        var t = TrackingPdfGenerator.Tarjetas(Tramite(12));

        t.Select(x => x.Fecha).Should().BeInAscendingOrder();
        t[0].Fecha.Should().Be("01/11/2026 10:00", "15:00 UTC es 10:00 en Colombia (UTC-5)");
        t[1].Titulo.Should().Be("Preparado");
        t[1].Detalle.Should().Be("Preparado desde Borrador");
        var preasignacion = t.Single(x => x.Titulo == "Preasignación");
        preasignacion.Detalle.Should().Be("Preasignación desde Preparado");
        t[^1].Titulo.Should().Be("En subsanación");
        t[^1].Detalle.Should().Be("En subsanación desde Rechazado");
        t[0].Detalle.Should().Be("Borrador", "sin estado anterior solo se dice el estado");
    }

    [Fact]
    public void Tarjetas_EventoUsaLaHeuristicaDeTituloAntesDeDosPuntos_YDocumentoLlevaElArchivo()
    {
        var t = TrackingPdfGenerator.Tarjetas(Tramite(12));

        var placa = t.Single(x => x.Titulo == "Placa");
        placa.Detalle.Should().Be("AAA111 → BBB222");
        var documento = t.Single(x => x.EsDocumento);
        documento.Titulo.Should().Be("Documento actualizado por el administrador");
        documento.Archivo.Should().Be("soat-vehiculo-BBB222-2026.pdf");
    }

    [Fact]
    public void Vigente_SoloEnElUltimoMovimiento()
    {
        var t = TrackingPdfGenerator.Tarjetas(Tramite(12));

        t.Count(x => x.Vigente).Should().Be(1);
        t[^1].Vigente.Should().BeTrue();
    }

    [Fact]
    public void Responsable_SoloSePintaEnLaTarjetaSiDifiereDelDeLaFicha()
    {
        var t = TrackingPdfGenerator.Tarjetas(Tramite(12));

        t.Single(x => x.Titulo == "Reasignación de gestor").Responsable.Should().Be("Beto Gestor");
        t.Where(x => x.Titulo != "Reasignación de gestor").Should().OnlyContain(x => x.Responsable == null);
    }

    [Fact]
    public void CamposVacios_NoSePintan_NiEnLasTarjetasNiEnLaFicha()
    {
        var contenido = new TrackingPdfContent(
            "Trazabilidad de identidad",
            new TrackingPdfHeader("FT1-0000101", null, "Empresa Demo", null, null, "1037669356 · Willyn Smith"),
            [new TrackingPdfRow("evento", "Envío de la validación: OK", T0, "—", "—", null, null)]);

        var t = TrackingPdfGenerator.Tarjetas(contenido).Single();
        var ficha = TrackingPdfTarjetas.Ficha(contenido.Header).Select(f => f.Etiqueta).ToList();

        t.Quien.Should().BeNull();
        t.Compania.Should().BeNull();
        t.Motivo.Should().BeNull();
        t.Responsable.Should().BeNull();
        ficha.Should().Equal("Radicado", "Cliente / compañía", "Identificación");
    }

    [Fact]
    public void Ficha_LlevaLosDatosFijosUnaVez_YLaIdentificacionSoloEnIdentidad()
    {
        TrackingPdfTarjetas.Ficha(FichaDemo).Select(f => f.Etiqueta)
            .Should().Equal("Radicado", "Placa", "Responsable", "Cliente / compañía", "OT");
        TrackingPdfTarjetas.Ficha(new TrackingPdfHeader("FT1-1", null, null, null, null)).Should().ContainSingle()
            .Which.Valor.Should().Be("FT1-1", "el radicado siempre va");
    }

    [Fact]
    public void Cabecera_TieneTituloYRadicadoConFechaDeGeneracion_SinIdentificacion()
    {
        var cabecera = TrackingPdfGenerator.Cabecera(Tramite(1), T0);

        cabecera.Should().Equal("Tracking del trámite", "Radicado FT1-0000101  ·  Generado: 01/11/2026 10:00");
    }

    [Fact]
    public void SinMovimientos_NoHayTarjetas_YElPdfDiceSinMovimientos()
    {
        var vacio = new TrackingPdfContent("Tracking del trámite", FichaDemo, []);

        TrackingPdfGenerator.Tarjetas(vacio).Should().BeEmpty();
        var pdf = new TrackingPdfGenerator().Generate(vacio);
        pdf.Take(4).Should().Equal(PdfMagic);
        Pdftotext(pdf)?.Should().Contain("Sin movimientos").And.Contain("FT1-0000101");
    }

    [Fact]
    public void PalabrasProhibidas_NuncaSalenEnElTextoLibre_DeLasTarjetas()
    {
        var sucio = new TrackingPdfContent(
            "Tracking del trámite",
            new TrackingPdfHeader("FT1-0000104", "ABC123", "Empresa Uno", null, "Ana"),
            [new TrackingPdfRow(
                "evento", "Validación manual simulada migrada de Kyverum por el proveedor (migración V1)", T0,
                "Ana", "Empresa Uno", "Motivo: flujo manual y revisión manual manualmente, Mock y migrado, Worker: webhook", "Ana")]);

        var t = TrackingPdfGenerator.Tarjetas(sucio).Single();
        var texto = string.Join("\n", t.Titulo, t.Detalle, t.Motivo);

        foreach (var p in Prohibidas)
            texto.Should().NotContainEquivalentOf(p);
    }

    [Fact]
    public void DatosDePersonasYCompanias_NoSeAlteran_AunqueParezcanUnaPalabraProhibida()
    {
        var contenido = new TrackingPdfContent(
            "Trazabilidad de identidad",
            new TrackingPdfHeader("FT1-0000105", "MAN123", "Inmigración Ltda", "Proveedora Tránsito", "Mockus", "1010 · Manuel Proveedora"),
            [new TrackingPdfRow("evento", "Envío", T0, "Manualidades S.A.S.", "Proveedora ABC S.A.S.", null, "Proveedor Uno")]);

        var t = TrackingPdfGenerator.Tarjetas(contenido).Single();
        var ficha = TrackingPdfTarjetas.Ficha(contenido.Header).ToDictionary(f => f.Etiqueta, f => f.Valor);

        (t.Quien, t.Compania, t.Responsable).Should().Be(("Manualidades S.A.S.", "Proveedora ABC S.A.S.", "Proveedor Uno"));
        ficha["Cliente / compañía"].Should().Be("Inmigración Ltda");
        ficha["OT"].Should().Be("Proveedora Tránsito");
        ficha["Identificación"].Should().Be("1010 · Manuel Proveedora");
    }

    [Theory]
    [InlineData("Validación manual", "Validación de revisión")]
    [InlineData("Manual de usuario", "De revisión de usuario")]
    [InlineData("Revisión manual aprobada", "Revisión aprobada")]
    [InlineData("Respuesta de Kyverum", "Respuesta de la validación")]
    [InlineData("Kyverum respondió", "La validación respondió")]
    [InlineData("Enviado al proveedor", "Enviado al servicio de identidad")]
    [InlineData("Modo simulado", "Modo de prueba")]
    [InlineData("Datos migrados", "Datos histórico")]
    [InlineData("Manualidades", "Manualidades")]
    [InlineData("Proveedora ABC", "Proveedora ABC")]
    [InlineData("Mockus", "Mockus")]
    [InlineData("inmigración", "inmigración")]
    [InlineData("Simulacro", "Simulacro")]
    public void Saneo_ReemplazaSoloPalabrasCompletas_YConservaLaMayusculaInicial(string entrada, string esperado) =>
        TrackingPdfSaneo.Limpio(entrada).Should().Be(esperado);

    [Theory]
    [InlineData("borrador", "Borrador")]
    [InlineData("anulado", "Anulado")]
    [InlineData("preparado", "Preparado")]
    [InlineData("preasignacion", "Preasignación")]
    [InlineData("asignado", "Asignado")]
    [InlineData("entregado", "Entregado")]
    [InlineData("aprobado", "Aprobado")]
    [InlineData("rechazado", "Rechazado")]
    [InlineData("revocado", "Revocado")]
    [InlineData("subsanacion", "En subsanación")]
    [InlineData("estado_nuevo", "Estado nuevo")]
    public void Estado_UsaLaEtiquetaDeLaPantalla_YCapitalizaLosDesconocidos(string codigo, string esperado) =>
        TrackingPdfTexto.Estado(codigo).Should().Be(esperado);

    [Fact]
    public void Estado_NoSeDesviaDeEstadoLabelsDelFrontend_SiElArchivoExiste()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        FileInfo? ts = null;
        while (dir is not null && ts is null)
        {
            var candidato = Path.Combine(dir.FullName, "frontend", "lib", "tramites", "estados.ts");
            if (File.Exists(candidato))
                ts = new FileInfo(candidato);
            dir = dir.Parent;
        }

        if (ts is null)
            return; // Solo en el monorepo: en CI aislado se cubre con la lista fija de arriba.

        var texto = File.ReadAllText(ts.FullName);
        var bloque = texto[texto.IndexOf("ESTADO_LABELS", StringComparison.Ordinal)..];
        bloque = bloque[..bloque.IndexOf("};", StringComparison.Ordinal)];
        var pantalla = System.Text.RegularExpressions.Regex.Matches(bloque, @"(\w+):\s*'([^']+)'")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

        pantalla.Should().NotBeEmpty();
        TrackingPdfTexto.EtiquetasDeEstado.Should().BeEquivalentTo(pantalla, "el PDF dice lo mismo que la pantalla");
    }

    [Theory]
    [InlineData("Worker: aún pendiente.", "Aún pendiente.")]
    [InlineData("Webhook de intento rechazado contado", "Notificación de intento rechazado contado")]
    [InlineData("Reconciliación on-demand: aún pendiente", "Reconciliación a demanda: aún pendiente")]
    [InlineData("Se encola para retry por timeout", "Se encola para reintento por tiempo de espera")]
    [InlineData("Respuesta HTTP 500 en JSON", "Respuesta código 500 en datos")]
    [InlineData("HTTP 404 al consultar", "Código 404 al consultar")]
    [InlineData("Ver http://x.com/a y https://flit.co/b", "Ver http://x.com/a y https://flit.co/b")]
    [InlineData("Protocolo HTTP sin código", "Protocolo HTTP sin código")]
    [InlineData("HTTP 5000", "HTTP 5000")]
    [InlineData("Falló el outbox y el polling", "Falló el envío y el sondeo")]
    [InlineData("Networker S.A.S.", "Networker S.A.S.")]
    [InlineData("Jobless Ltda", "Jobless Ltda")]
    [InlineData("Stacking Corp", "Stacking Corp")]
    [InlineData("Httpserver", "Httpserver")]
    [InlineData("Jsonata", "Jsonata")]
    public void Saneo_NeutralizaJergaInterna_SoloPalabrasCompletas(string entrada, string esperado) =>
        TrackingPdfSaneo.Limpio(entrada).Should().Be(esperado);

    // Uso manual: TRACKING_PDF_OUT=/ruta/dir dotnet test --filter Muestra → deja los PDF REALES para revisarlos a ojo.
    [Fact]
    public async Task Muestra_EscribeLosPdfDeEjemplo_SiSePide()
    {
        var dir = Environment.GetEnvironmentVariable("TRACKING_PDF_OUT");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        var g = new TrackingPdfGenerator();
        File.WriteAllBytes(Path.Combine(dir, "con-movimientos.pdf"), g.Generate(Tramite(12)));
        File.WriteAllBytes(Path.Combine(dir, "vacio.pdf"), g.Generate(new TrackingPdfContent("Tracking del trámite", FichaDemo, [])));
        File.WriteAllBytes(Path.Combine(dir, "largo-380.pdf"), g.Generate(Tramite(380)));
        File.WriteAllBytes(Path.Combine(dir, "tarjeta-enorme.pdf"), g.Generate(new TrackingPdfContent("Tracking del trámite", FichaDemo,
        [
            new TrackingPdfRow("estado", TrackingPdfTexto.Descripcion("Estado", "estado", "borrador", "preparado"), T0, "Ana", "Empresa", null, "Ana Gestora"),
            new TrackingPdfRow("estado", TrackingPdfTexto.Descripcion("Estado", "estado", "preparado", "rechazado"), T0.AddMinutes(5), "Ana", "Empresa", string.Join(" ", Enumerable.Repeat(MotivoLargo, 12)), "Ana Gestora"),
            new TrackingPdfRow("estado", TrackingPdfTexto.Descripcion("Estado", "estado", "rechazado", "subsanacion"), T0.AddMinutes(9), "Ana", "Empresa", null, "Ana Gestora"),
        ])));

        // Identidad, con y sin trámite, desde el handler real (mensajes reales de la bitácora, incluida jerga).
        var tenant = Guid.NewGuid();
        var validacion = Guid.NewGuid();
        var instancia = Guid.NewGuid();
        var repo = Substitute.For<Flit.Tramites.Domain.Repositories.IProcedureInstanceRepository>();
        static Flit.Tramites.Domain.Entities.IdentityValidationAuditEvent E(Guid v, string stage, string outcome, int min, string? msg = null, string? err = null, string? prov = null) =>
            new() { ValidationId = v, OccurredAt = T0.AddMinutes(min), Stage = stage, Outcome = outcome, Message = msg, ErrorType = err, ProviderStatus = prov };
        repo.GetBiometricByIdAsync(validacion, Arg.Any<CancellationToken>()).Returns(new Flit.Tramites.Domain.Entities.ProcedureInstanceBiometricValidation
        { Id = validacion, TenantId = tenant, ProcedureInstanceId = instancia, Name = "Carlos Comprador", DocumentNumber = "1010101010" });
        repo.ListIdentityAuditByValidationAsync(validacion, Arg.Any<CancellationToken>()).Returns(
        [
            E(validacion, "send", "ok", 0),
            E(validacion, "send_response", "error", 1, err: "ErrorRaroDelProveedor"),
            E(validacion, "etapa_rara_kyverum", "resultado_raro_simulado", 3, msg: "Kyverum respondió; validación manual simulada"),
            E(validacion, "reconcile", "pendiente", 4, msg: "Worker: aún pendiente.", prov: "en_proceso"),
            E(validacion, "webhook_received", "pendiente", 5, msg: "Webhook de intento rechazado contado (1/3). Se reconcilia contra el resultado."),
            E(validacion, "webhook_applied", "aprobado", 6, prov: "aprobado"),
            E(validacion, "reconcile", "ok", 7, msg: "Mensaje nuevo del worker vía webhook con JSON y timeout"),
        ]);
        repo.GetByIdAsync(instancia, tenant, Arg.Any<CancellationToken>()).Returns(
            new Flit.Tramites.Domain.Entities.ProcedureInstance { Id = instancia, TenantId = tenant, ReferenceNumber = "FT1-0000101", Plate = "ABC123" });
        repo.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [tenant] = "Empresa Uno S.A.S." });
        var handler = new GetIdentityTrackingPdfContentHandler(repo);
        var audit = new Flit.Tramites.Application.UseCases.ProcedureInstances.GetIdentityAuditByValidationHandler(repo);
        var ct = TestContext.Current.CancellationToken;
        var (conTramite, _) = await handler.HandleAsync(tenant, validacion, (r, _) => Task.FromResult(r), audit, ct);

        var sinTramiteId = Guid.NewGuid();
        repo.GetBiometricByIdAsync(sinTramiteId, Arg.Any<CancellationToken>()).Returns(new Flit.Tramites.Domain.Entities.ProcedureInstanceBiometricValidation
        { Id = sinTramiteId, TenantId = tenant, Name = "Laura Vendedora", DocumentNumber = "52525252" });
        repo.ListIdentityAuditByValidationAsync(sinTramiteId, Arg.Any<CancellationToken>()).Returns([E(sinTramiteId, "send", "ok", 0), E(sinTramiteId, "webhook_applied", "aprobado", 4, prov: "aprobado")]);
        var (sinTramite, _) = await handler.HandleAsync(tenant, sinTramiteId, (r, _) => Task.FromResult(r), audit, ct);

        File.WriteAllBytes(Path.Combine(dir, "identidad.pdf"), g.Generate(conTramite!));
        File.WriteAllBytes(Path.Combine(dir, "identidad-sin-tramite.pdf"), g.Generate(sinTramite!));
        File.WriteAllText(Path.Combine(dir, "identidad-nombres-de-archivo.txt"),
            $"trazabilidad-identidad-{TrackingPdfResults.NombreSeguro(conTramite!.NombreArchivoBase ?? conTramite.Header.Radicado)}.pdf\n" +
            $"trazabilidad-identidad-{TrackingPdfResults.NombreSeguro(sinTramite!.NombreArchivoBase ?? sinTramite.Header.Radicado)}.pdf\n");
    }

    [Fact]
    public void ElTextoDelPdfReal_TraeFichaTarjetasEnOrdenYUnSoloVigente_SiHayPdftotext()
    {
        var texto = Pdftotext(new TrackingPdfGenerator().Generate(Tramite(5)));
        if (texto is null)
            return;

        string[] enOrden = ["Radicado", "FT1-0000101", "Borrador", "Preparado", "Placa", "Reasignación de gestor", "Documento actualizado por el administrador"];
        var desde = 0;
        foreach (var h in enOrden)
        {
            var pos = texto.IndexOf(h, desde, StringComparison.Ordinal);
            pos.Should().BeGreaterThanOrEqualTo(0, $"«{h}» debe aparecer después de lo anterior (orden ascendente)");
            desde = pos;
        }

        texto.Should().Contain("01/11/2026 10:00").And.Contain("Generado:");
        texto.Split("Vigente").Length.Should().Be(2, "solo el último movimiento es el vigente");
        texto.Should().Contain("Preparado desde Borrador");
    }

    [Fact]
    public void MasDeCienMovimientos_NoSeCortan_SaleEnVariasPaginas()
    {
        var corto = new TrackingPdfGenerator().Generate(Tramite(5));
        var largo = new TrackingPdfGenerator().Generate(Tramite(380));

        Paginas(largo).Should().BeGreaterThan(Paginas(corto));
        Paginas(largo).Should().BeGreaterThan(30, "380 tarjetas no caben en pocas hojas: nada se recortó");
    }

    private static TrackingPdfContent UnaTarjeta(string detalle, string? motivo = null, string tipo = "evento") =>
        new("Tracking del trámite", FichaDemo, [new TrackingPdfRow(tipo, detalle, T0, "Ana", "Empresa", motivo, "Ana Gestora")]);

    [Fact]
    public void UnaSolaTarjetaGigante_QueSuperaLaPagina_NoLanzaExcepcion_YSeParteEnVariasPaginas()
    {
        var motivo = string.Join(" ", Enumerable.Repeat(MotivoLargo, 3000)); // más de 1 MB de texto en UNA tarjeta

        var pdf = new TrackingPdfGenerator().Generate(UnaTarjeta("Observación: algo", motivo));

        pdf.Take(4).Should().Equal(PdfMagic);
        Paginas(pdf).Should().BeGreaterThan(1, "una sola tarjeta de ese tamaño no cabe en una página");
    }

    [Fact]
    public void TextosPatologicos_GeneranUnPdfValido_SinDocumentLayoutException()
    {
        var generador = new TrackingPdfGenerator();
        var casos = new Dictionary<string, TrackingPdfContent>
        {
            ["palabra de 20 000 caracteres sin espacios"] = UnaTarjeta("Observación: x", new string('a', 20_000)),
            ["archivo de 9 000 caracteres"] = UnaTarjeta("Documento actualizado por el administrador: " + new string('f', 9_000) + ".pdf", null, "documento"),
            ["800 saltos de línea"] = UnaTarjeta("Observación: x", string.Join("\n", Enumerable.Repeat("línea", 800))),
            ["título de 5 000 caracteres"] = UnaTarjeta(new string('t', 5_000)),
        };

        foreach (var (nombre, contenido) in casos)
        {
            var pdf = generador.Generate(contenido);
            pdf.Take(4).Should().Equal(PdfMagic, nombre);
            Paginas(pdf).Should().BeGreaterThan(0, nombre);
        }
    }

    [Fact]
    public void LaEstimacionDeAlto_CuentaLasLineasDelTitulo()
    {
        var corto = TrackingPdfGenerator.Tarjetas(UnaTarjeta("Placa: AAA111 → BBB222")).Single();
        var largo = TrackingPdfGenerator.Tarjetas(UnaTarjeta(string.Join(" ", Enumerable.Repeat("Evento sin dos puntos con un título larguísimo", 12)))).Single();

        largo.Titulo.Length.Should().BeGreaterThan(400, "sin «: » todo el texto es el título");
        TrackingPdfGenerator.EstimarAlto(largo).Should().BeGreaterThan(TrackingPdfGenerator.EstimarAlto(corto) + 60);
    }

    [Theory]
    [InlineData("—")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ana gestora")]
    [InlineData("  ANA GESTORA  ")]
    public void Responsable_NoSePintaSiEsVacioGuionOElMismoDeLaFichaConOtraCapitalizacion(string responsable)
    {
        var contenido = new TrackingPdfContent(
            "Tracking del trámite", FichaDemo, [new TrackingPdfRow("evento", "Placa: A → B", T0, "Ana", "Empresa", null, responsable)]);

        TrackingPdfGenerator.Tarjetas(contenido).Single().Responsable.Should().BeNull();
    }

    [Fact]
    public void Responsable_SiDifiereSePintaSinEspaciosSobrantes()
    {
        var contenido = new TrackingPdfContent(
            "Tracking del trámite", FichaDemo, [new TrackingPdfRow("evento", "Reasignación de gestor", T0, "Ana", "Empresa", null, "  Beto Gestor ")]);

        TrackingPdfGenerator.Tarjetas(contenido).Single().Responsable.Should().Be("Beto Gestor");
    }

    [Theory]
    [InlineData("estado", "")]
    [InlineData("estado", " → ")]
    [InlineData("estado", "   ")]
    [InlineData("evento", "")]
    [InlineData("evento", ": ")]
    [InlineData("evento", " → ")]
    public void MovimientoSinTexto_NoDejaUnaTarjetaSinTitulo(string tipo, string detalle)
    {
        var t = TrackingPdfGenerator.Tarjetas(UnaTarjeta(detalle, null, tipo)).Single();

        t.Titulo.Should().Be("Movimiento");
        t.Detalle.Should().BeEmpty();
    }

    [Fact]
    public void DocumentoSinTexto_ConservaSuTituloPorDefecto()
    {
        var t = TrackingPdfGenerator.Tarjetas(UnaTarjeta("", null, "documento")).Single();

        t.Titulo.Should().Be("Documento");
    }

    [Fact]
    public void SinTramite_LaCabeceraLaFichaYElPieNoDicenRadicado()
    {
        var contenido = new TrackingPdfContent(
            "Trazabilidad de identidad",
            new TrackingPdfHeader("Validación sin trámite", null, null, null, null, "52525252 · Laura Vendedora"),
            [],
            "60c686b4");

        TrackingPdfGenerator.Cabecera(contenido, T0)[1].Should().Be("Validación sin trámite  ·  Generado: 01/11/2026 10:00");
        TrackingPdfTarjetas.Ficha(contenido.Header, TrackingPdfGenerator.SinTramite(contenido)).Select(f => f.Etiqueta)
            .Should().Equal("Origen", "Identificación");
        var texto = Pdftotext(new TrackingPdfGenerator().Generate(contenido));
        if (texto is not null)
        {
            texto.Should().NotContain("Radicado", "ni la cabecera, ni la ficha, ni el pie dicen Radicado sin trámite");
            texto.Should().Contain("Origen").And.Contain("Validación sin trámite");
        }
    }

    [Fact]
    public void ConTramite_TodoSigueDiciendoRadicado()
    {
        var contenido = new TrackingPdfContent("Trazabilidad de identidad", FichaDemo, []);

        TrackingPdfGenerator.Cabecera(contenido, T0)[1].Should().StartWith("Radicado FT1-0000101");
        TrackingPdfTarjetas.Ficha(contenido.Header, TrackingPdfGenerator.SinTramite(contenido))[0].Etiqueta.Should().Be("Radicado");
        Pdftotext(new TrackingPdfGenerator().Generate(contenido))?.Should().Contain("Generado por FLIT · Radicado FT1-0000101");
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

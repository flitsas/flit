using System.Text.Json.Nodes;
using FluentAssertions;
using Flit.Tramites.Application.Ocr;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #15002 — OCR reusado en el lote con tolerancia a fallos (placa + VIN, tipo por OCR, apagado, fallos del proveedor).</summary>
public sealed class CargaDocumentosOcrPasoTests
{
    private static readonly Guid TramiteId = Guid.NewGuid();
    private static readonly byte[] Pdf = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37];

    private readonly IDocumentOcrAnalyzer _analizador = Substitute.For<IDocumentOcrAnalyzer>();
    private readonly IDocumentBatchClassifier _clasificador = Substitute.For<IDocumentBatchClassifier>();
    private readonly IIaConsumoAmbito _consumo = Substitute.For<IIaConsumoAmbito>();
    private readonly IPdfPageExtractor _pdf = Substitute.For<IPdfPageExtractor>();

    private OcrCargaDocumentosPaso Paso() => new(new AnalyzeDocumentHandler(_analizador), _clasificador, _consumo, _pdf);

    private static CargaDocumentosBatch Lote(bool ocr = true) =>
        new() { Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), OcrApplied = ocr };

    private static CargaDocumentosFile Archivo(string mime = "application/pdf") =>
        new() { Id = Guid.NewGuid(), OriginalName = "x.pdf", Mimetype = mime };

    private static TramiteContextoLote Tramite(bool editable = true, string? placa = "ABC123", string? vin = "9BWZZZ377VT004251") =>
        new(new ProcedureInstanceRef(TramiteId, Guid.NewGuid(), "FLT-1", placa), editable,
            [new FaltanteDocumentalDto("soat", "SOAT", true, FaltanteOrigen.Checklist, true, null, "soat.pdf", true)], [], 0, vin);

    private static OcrPasoEntrada Entrada(
        string? tipoPorNombre = "soat", bool ocr = true, TramiteContextoLote? tramite = null, byte[]? contenido = null,
        string mime = "application/pdf", TimeSpan? presupuesto = null, bool sinTramite = false) =>
        new(Lote(ocr), Archivo(mime), contenido ?? Pdf, sinTramite ? null : tramite ?? Tramite(), tipoPorNombre, presupuesto);

    private void AnalizadorResponde(JsonObject data) =>
        _analizador.AnalyzeAsync(Arg.Any<string>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DocumentOcrAnalysis(true, data));

    private static JsonObject Doc(string placa = "ABC123", string vin = "9BWZZZ377VT004251", bool valido = true) =>
        new() { ["es_valido"] = valido, ["vehiculo_placa"] = placa, ["vehiculo_vin"] = vin, ["paginas_documento"] = new JsonArray(1), ["total_paginas"] = 1 };

    private static VeredictoOcrArchivo Veredicto(OcrPasoResultado r) => VeredictoOcrArchivo.Leer(r.OcrState, r.DataJson, r.Mensaje);

    [Fact]
    public async Task AC_OCR_coincide_placa_y_VIN_queda_valido_con_campos_y_veredicto_para_el_adjunto()
    {
        AnalizadorResponde(Doc());

        var r = await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken);

        r.OcrState.Should().Be(CargaDocumentosOcrEstado.Ok);
        r.Ok.Should().BeTrue();
        var v = Veredicto(r);
        (v.Status, v.Reason, v.Desmarcar).Should().Be((VeredictoOcrEstado.Verified, null, false));
        JsonNode.Parse(r.DataJson!)!["vehiculo_placa"]!.GetValue<string>().Should().Be("ABC123");
    }

    [Fact]
    public async Task AC_OCR_no_coincide_por_placa_queda_rechazado_y_desmarcado()
    {
        AnalizadorResponde(Doc(placa: "XYZ987"));

        var r = await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken);

        var v = Veredicto(r);
        (v.Status, v.Codigo, v.Desmarcar).Should().Be((VeredictoOcrEstado.Rejected, VeredictoOcrCodigo.PlacaNoCoincide, true));
        v.Reason.Should().Be("no_confirmado", "el adjunto solo admite el catálogo cerrado de ADR-0085");
        r.Ok.Should().BeFalse();
    }

    [Fact]
    public async Task AC_VIN_distinto_dice_el_VIN_del_documento_y_el_del_tramite()
    {
        AnalizadorResponde(Doc(vin: "AAAAAAAAAAAAAAAAA"));

        var v = Veredicto(await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken));

        (v.Status, v.Reason, v.Desmarcar).Should().Be((VeredictoOcrEstado.Rejected, "vin_mismatch", true));
        v.Mensaje.Should().Be("El VIN del documento es AAAAAAAAAAAAAAAAA, no 9BWZZZ377VT004251.");
    }

    [Fact]
    public async Task Un_documento_que_ampara_varios_vehiculos_cruza_por_pertenencia_del_VIN_y_no_rechaza()
    {
        AnalizadorResponde(Doc(vin: "11111111111111111, 9bwzzz377vt004251; 22222222222222222"));

        var v = Veredicto(await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken));

        v.Status.Should().Be(VeredictoOcrEstado.Verified);
    }

    [Fact]
    public async Task Un_dato_ausente_en_el_documento_no_rechaza()
    {
        AnalizadorResponde(Doc(placa: "", vin: ""));

        var v = Veredicto(await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken));

        v.Status.Should().Be(VeredictoOcrEstado.Verified);
    }

    [Fact]
    public async Task Sin_VIN_ni_placa_en_el_tramite_no_se_cruza()
    {
        AnalizadorResponde(Doc(placa: "XYZ987", vin: "AAAAAAAAAAAAAAAAA"));

        var r = await Paso().EjecutarAsync(Entrada(tramite: Tramite(placa: null, vin: null)), TestContext.Current.CancellationToken);

        Veredicto(r).Status.Should().Be(VeredictoOcrEstado.Verified);
    }

    [Fact]
    public async Task Documento_de_otro_tipo_queda_tipo_invalido_y_desmarcado()
    {
        AnalizadorResponde(Doc(valido: false));

        var v = Veredicto(await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken));

        (v.Status, v.Reason, v.Desmarcar).Should().Be((VeredictoOcrEstado.Rejected, "tipo_invalido", true));
    }

    [Fact]
    public async Task AC_PDF_con_varios_documentos_avisa_y_queda_desmarcado()
    {
        var data = Doc();
        data["paginas_documento"] = new JsonArray(2);
        data["total_paginas"] = 5;
        AnalizadorResponde(data);

        var v = Veredicto(await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken));

        (v.Status, v.Codigo, v.Desmarcar).Should().Be((VeredictoOcrEstado.Verified, VeredictoOcrCodigo.VariosDocumentos, true));
        v.Mensaje.Should().Contain("varios documentos");
    }

    [Fact]
    public async Task AC_tipo_propuesto_por_OCR_cuando_el_nombre_no_lo_dice()
    {
        _clasificador.ClassifyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new BatchClassification(true, 1, [new ClassifiedDocument("soat", [1], 0.9)], []));
        AnalizadorResponde(Doc());

        var r = await Paso().EjecutarAsync(Entrada(tipoPorNombre: null), TestContext.Current.CancellationToken);

        r.TipoPropuesto.Should().Be("soat");
        Veredicto(r).Status.Should().Be(VeredictoOcrEstado.Verified);
        await _clasificador.Received(1).ClassifyAsync(
            Arg.Is<IReadOnlyCollection<string>>(t => t.Single() == "soat"), Arg.Any<ReadOnlyMemory<byte>>(), "application/pdf", Arg.Any<CancellationToken>());
        _consumo.Received().Abrir(IaProcesosTramites.OcrLote, "ABC123", IaProcesosTramites.EntidadTramite, TramiteId.ToString());
    }

    [Fact]
    public async Task Con_varios_documentos_reconocidos_gana_el_de_mayor_confianza()
    {
        _clasificador.ClassifyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new BatchClassification(true, 3, [new ClassifiedDocument("rtm", [3], 0.4), new ClassifiedDocument("soat", [1, 2], 0.95)], []));
        AnalizadorResponde(Doc());

        var r = await Paso().EjecutarAsync(Entrada(tipoPorNombre: null), TestContext.Current.CancellationToken);

        r.TipoPropuesto.Should().Be("soat");
        var v = Veredicto(r);
        (v.Codigo, v.Desmarcar).Should().Be((VeredictoOcrCodigo.VariosDocumentos, true));
        await _analizador.Received(1).AnalyzeAsync("soat", Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Clasificador_sin_documentos_deja_el_archivo_sin_tipo_y_sigue()
    {
        _clasificador.ClassifyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new BatchClassification(true, 1, [], []));

        var r = await Paso().EjecutarAsync(Entrada(tipoPorNombre: null), TestContext.Current.CancellationToken);

        r.TipoPropuesto.Should().BeNull();
        Veredicto(r).Status.Should().Be(VeredictoOcrEstado.Skipped);
    }

    [Fact]
    public async Task AC_OCR_falla_el_archivo_sigue_como_no_disponible_con_analisis_fallido_y_conserva_el_tipo_por_nombre()
    {
        _analizador.AnalyzeAsync(Arg.Any<string>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DocumentOcrAnalysis(false, null, 503, "proveedor caído"));

        var r = await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken);

        r.OcrState.Should().Be(CargaDocumentosOcrEstado.NoDisponible);
        r.TipoPropuesto.Should().BeNull("el tipo por nombre lo conserva el clasificador del lote");
        var v = Veredicto(r);
        (v.Status, v.Reason).Should().Be((VeredictoOcrEstado.Skipped, "analisis_fallido"));
        v.Desmarcar.Should().BeFalse("el archivo se puede cargar");
    }

    [Fact]
    public async Task Una_excepcion_del_proveedor_no_se_propaga()
    {
        _analizador.AnalyzeAsync(Arg.Any<string>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<DocumentOcrAnalysis>>(_ => throw new HttpRequestException("429 sin cupo"));

        var r = await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken);

        (r.OcrState, Veredicto(r).Reason).Should().Be((CargaDocumentosOcrEstado.NoDisponible, "analisis_fallido"));
    }

    [Fact]
    public async Task Falla_del_clasificador_queda_no_disponible_sin_frenar()
    {
        _clasificador.ClassifyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(BatchClassification.Failure(503, "caído"));

        var r = await Paso().EjecutarAsync(Entrada(tipoPorNombre: null), TestContext.Current.CancellationToken);

        (r.OcrState, Veredicto(r).Reason).Should().Be((CargaDocumentosOcrEstado.NoDisponible, "analisis_fallido"));
    }

    [Fact]
    public async Task Un_proveedor_que_no_responde_dentro_del_presupuesto_degrada_a_no_disponible()
    {
        _analizador.AnalyzeAsync(Arg.Any<string>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<DocumentOcrAnalysis>>(async c =>
            {
                await Task.Delay(Timeout.Infinite, c.ArgAt<CancellationToken>(3));
                return new DocumentOcrAnalysis(true, Doc());
            });

        var r = await Paso().EjecutarAsync(Entrada(presupuesto: TimeSpan.FromMilliseconds(50)), TestContext.Current.CancellationToken);

        (r.OcrState, Veredicto(r).Reason).Should().Be((CargaDocumentosOcrEstado.NoDisponible, "analisis_fallido"));
    }

    [Fact]
    public async Task La_cancelacion_del_worker_se_propaga_para_que_el_procesador_decida()
    {
        using var cts = new CancellationTokenSource();
        _analizador.AnalyzeAsync(Arg.Any<string>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<DocumentOcrAnalysis>>(async c =>
            {
                await cts.CancelAsync();
                c.ArgAt<CancellationToken>(3).ThrowIfCancellationRequested();
                return new DocumentOcrAnalysis(true, Doc());
            });

        var act = async () => await Paso().EjecutarAsync(Entrada(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task AC_OCR_apagado_en_el_lote_no_llama_al_proveedor_y_dice_OCR_apagado()
    {
        var r = await Paso().EjecutarAsync(Entrada(ocr: false), TestContext.Current.CancellationToken);

        r.OcrState.Should().Be(CargaDocumentosOcrEstado.OmitidoInterruptor);
        var v = Veredicto(r);
        (v.Status, v.Codigo, v.Mensaje).Should().Be((VeredictoOcrEstado.Skipped, VeredictoOcrCodigo.OcrApagado, "OCR apagado."));
        await NingunaLlamada();
    }

    [Fact]
    public async Task AC_tipo_sin_prompt_se_carga_sin_validacion_y_dice_Sin_OCR()
    {
        var r = await Paso().EjecutarAsync(Entrada(tipoPorNombre: "prenda_solicitud"), TestContext.Current.CancellationToken);

        r.OcrState.Should().Be(CargaDocumentosOcrEstado.SinPrompt);
        Veredicto(r).Codigo.Should().Be(VeredictoOcrCodigo.SinOcr);
        await NingunaLlamada();
    }

    [Fact]
    public async Task Un_archivo_que_excede_el_tope_de_tamano_no_gasta_una_llamada()
    {
        var grande = new byte[AnalyzeDocumentHandler.MaxFileBytes + 1];
        Pdf.CopyTo(grande, 0);

        var r = await Paso().EjecutarAsync(Entrada(contenido: grande), TestContext.Current.CancellationToken);

        (r.OcrState, Veredicto(r).Reason).Should().Be((CargaDocumentosOcrEstado.NoDisponible, "excede_tamano"));
        await NingunaLlamada();
    }

    [Fact]
    public async Task Un_PDF_con_mas_paginas_que_el_tope_tampoco_se_envia()
    {
        _pdf.CountPages(Arg.Any<ReadOnlyMemory<byte>>()).Returns(AnalyzeBatchHandler.MaxPdfPages + 1);

        var r = await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken);

        Veredicto(r).Reason.Should().Be("excede_tamano");
        await NingunaLlamada();
    }

    [Fact]
    public async Task WEBP_no_se_lee_con_OCR_y_queda_no_disponible()
    {
        var r = await Paso().EjecutarAsync(Entrada(mime: "image/webp"), TestContext.Current.CancellationToken);

        (r.OcrState, Veredicto(r).Reason).Should().Be((CargaDocumentosOcrEstado.NoDisponible, "ilegible"));
        await NingunaLlamada();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sin_tramite_o_no_editable_no_se_gasta_OCR(bool sinTramite)
    {
        var r = await Paso().EjecutarAsync(
            Entrada(tramite: sinTramite ? null : Tramite(editable: false), sinTramite: sinTramite), TestContext.Current.CancellationToken);

        r.OcrState.Should().Be(CargaDocumentosOcrEstado.NoDisponible);
        Veredicto(r).Codigo.Should().Be(VeredictoOcrCodigo.SinTramite);
        await NingunaLlamada();
    }

    [Fact]
    public async Task AC_consumo_de_IA_se_registra_como_en_el_tramite_ocr_documento_con_placa_y_entidad()
    {
        AnalizadorResponde(Doc());

        await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken);

        _consumo.Received(1).Abrir(IaProcesosTramites.OcrDocumento, "ABC123", IaProcesosTramites.EntidadTramite, TramiteId.ToString());
    }

    [Fact]
    public async Task El_analisis_no_guarda_el_recorte_de_paginas_del_tramite()
    {
        var data = Doc();
        data["_paginas_extraidas"] = true;
        AnalizadorResponde(data);

        var r = await Paso().EjecutarAsync(Entrada(), TestContext.Current.CancellationToken);

        r.DataJson.Should().NotContain("_paginas_extraidas");
    }

    [Fact]
    public void Leer_sin_veredicto_guardado_devuelve_OCR_no_disponible_y_los_estados_del_worker_se_proyectan()
    {
        VeredictoOcrArchivo.Leer(CargaDocumentosOcrEstado.Ok, null, null).Reason.Should().Be("analisis_fallido");
        VeredictoOcrArchivo.Leer(CargaDocumentosOcrEstado.Ok, "{no es json", null).Reason.Should().Be("analisis_fallido");
        VeredictoOcrArchivo.Leer(CargaDocumentosOcrEstado.OmitidoInterruptor, null, null).Codigo.Should().Be(VeredictoOcrCodigo.OcrApagado);
        VeredictoOcrArchivo.Leer(CargaDocumentosOcrEstado.SinPrompt, null, null).Codigo.Should().Be(VeredictoOcrCodigo.SinOcr);
        var f = new CargaDocumentosFile { OcrState = CargaDocumentosOcrEstado.NoDisponible, OcrMessage = "excede_tamano" };
        VeredictoOcrArchivo.Leer(f).Reason.Should().Be("excede_tamano");
    }

    [Fact]
    public async Task El_handler_del_worker_pasa_su_presupuesto_al_paso()
    {
        var ocr = new OcrPasoFalso();
        var lote = new CargaDocumentosBatch { Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), OcrApplied = true, DekWrapped = [9] };
        var archivo = new CargaDocumentosFile
        {
            Id = Guid.NewGuid(), TenantId = lote.TenantId, BatchId = lote.Id, OriginalName = "soat.pdf", Mimetype = "application/pdf",
            SizeBytes = 8, Sha256 = "x", StoragePath = "tmp/x",
        };
        var temporales = new TemporalesLectura();
        temporales.Contenido[archivo.Id] = Pdf;
        var cache = new CargaDocumentosContextoCache();
        await cache.ObtenerAsync(lote.Id, () => Task.FromResult(new CargaDocumentosContextoLote(lote.Id, new Dictionary<Guid, TramiteContextoLote>())));
        var handler = new AnalizarArchivoCargaDocumentosHandler(
            new ProcesoRepoFalso(), temporales, ocr, cache, new CargaDocumentosContextoLoteCargador(null!, null!, null!));

        await handler.HandleAsync(new ArchivoLoteReclamado(lote, archivo), TimeSpan.FromSeconds(126), TestContext.Current.CancellationToken);

        ocr.Entradas.Single().Presupuesto.Should().Be(TimeSpan.FromSeconds(126));
    }

    private async Task NingunaLlamada()
    {
        await _analizador.DidNotReceiveWithAnyArgs().AnalyzeAsync(default!, default, default!, default);
        await _clasificador.DidNotReceiveWithAnyArgs().ClassifyAsync(default!, default, default!, default);
        _consumo.DidNotReceiveWithAnyArgs().Abrir(default!);
    }
}

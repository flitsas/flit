using System.Security.Cryptography;
using FluentAssertions;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>Repositorio del worker en memoria: reproduce «solo si sigue analizando» para probar la idempotencia.</summary>
internal sealed class ProcesoRepoFalso : ICargaDocumentosProcesoRepository
{
    public List<(Guid Tenant, Guid Lote, Guid Archivo, ResultadoAnalisisArchivo R)> Guardados { get; } = [];
    public List<(Guid Tenant, Guid Lote, Guid Archivo, string Codigo)> Errores { get; } = [];
    public HashSet<Guid> Cerrados { get; } = [];
    public bool Cancelado { get; set; }

    public Task<IniciarLoteCargaEstado> IniciarAsync(Guid loteId, Guid tenantId, Guid principalKey, DateTimeOffset ahora, CancellationToken ct = default) =>
        Task.FromResult(IniciarLoteCargaEstado.Iniciado);

    public Task<ArchivoLoteReclamado?> ReclamarSiguienteArchivoAsync(string reclamante, int leaseSegundos, CancellationToken ct = default) =>
        Task.FromResult<ArchivoLoteReclamado?>(null);

    public Task<bool> GuardarAnalisisAsync(Guid tenantId, Guid loteId, Guid archivoId, ResultadoAnalisisArchivo resultado, DateTimeOffset ahora, CancellationToken ct = default)
    {
        if (Cancelado || !Cerrados.Add(archivoId))
            return Task.FromResult(false);
        Guardados.Add((tenantId, loteId, archivoId, resultado));
        return Task.FromResult(true);
    }

    public Task<bool> MarcarErrorAsync(Guid tenantId, Guid loteId, Guid archivoId, string codigo, short intentos, DateTimeOffset ahora, CancellationToken ct = default)
    {
        if (Cancelado || !Cerrados.Add(archivoId))
            return Task.FromResult(false);
        Errores.Add((tenantId, loteId, archivoId, codigo));
        return Task.FromResult(true);
    }

    public Task<bool> ReprogramarAsync(Guid tenantId, Guid loteId, Guid archivoId, short intentos, DateTimeOffset reintentoEn, CancellationToken ct = default) =>
        Task.FromResult(true);

    public Task<IReadOnlyList<LoteAnalisisCerrado>> CerrarLotesAnalizadosAsync(int max, int retencionHoras, DateTimeOffset ahora, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LoteAnalisisCerrado>>([]);

    public List<ProcedureInstanceRef> Referencias { get; } = [];
    public List<(Guid Lote, Guid Tenant)> ConsultasReferencias { get; } = [];

    public Task<IReadOnlyList<ProcedureInstanceRef>> ObtenerReferenciasDelLoteAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
    {
        ConsultasReferencias.Add((loteId, tenantId));
        return Task.FromResult<IReadOnlyList<ProcedureInstanceRef>>([.. Referencias]);
    }
}

/// <summary>Temporales que devuelven los bytes configurados por archivo (o fallan como un archivo dañado).</summary>
internal sealed class TemporalesLectura : ICargaDocumentosTemporales
{
    public Dictionary<Guid, byte[]> Contenido { get; } = [];
    public HashSet<Guid> Danados { get; } = [];
    public List<(Guid Lote, Guid Archivo, byte[]? Dek)> Lecturas { get; } = [];

    public byte[] GenerarDekEnvuelta() => [1];

    public Task<StoredFile> GuardarAsync(byte[] dekEnvuelta, Guid loteId, Guid archivoId, Stream contenidoEnClaro, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public void Descartar(IEnumerable<string> storagePaths) { }

    public async Task<bool> LeerAsync(byte[]? dekEnvuelta, Guid loteId, Guid archivoId, string storagePath, Stream destinoEnClaro, CancellationToken ct = default)
    {
        Lecturas.Add((loteId, archivoId, dekEnvuelta));
        if (Danados.Contains(archivoId))
            throw new AuthenticationTagMismatchException();
        if (!Contenido.TryGetValue(archivoId, out var bytes))
            return false;
        await destinoEnClaro.WriteAsync(bytes, ct);
        return true;
    }
}

internal sealed class OcrPasoFalso(OcrPasoResultado? resultado = null) : ICargaDocumentosOcrPaso
{
    public List<OcrPasoEntrada> Entradas { get; } = [];

    public Task<OcrPasoResultado> EjecutarAsync(OcrPasoEntrada entrada, CancellationToken ct = default)
    {
        Entradas.Add(entrada);
        return Task.FromResult(resultado ?? new OcrPasoResultado(CargaDocumentosOcrEstado.Ok));
    }
}

/// <summary>HU #15001 — nombre → tipo, clasificación y conflictos de un archivo del lote (reglas puras).</summary>
public sealed class CargaDocumentosClasificacionTests
{
    private static readonly Guid Tramite1 = Guid.NewGuid();

    private static FaltanteDocumentalDto Falta(string tipo, bool cargable = true, string origen = FaltanteOrigen.Checklist) =>
        new(tipo, tipo, true, origen, cargable, cargable ? null : "motivo", $"{tipo}.pdf", true);

    private static TramiteContextoLote Ctx(
        IEnumerable<FaltanteDocumentalDto>? faltantes = null, IEnumerable<DocumentoYaCargadoDto>? cargados = null,
        bool editable = true, int prendas = 0) =>
        new(new ProcedureInstanceRef(Tramite1, Guid.NewGuid(), "FLT-001", "ABC123"), editable, [.. faltantes ?? []], [.. cargados ?? []], prendas);

    private static ClasificacionArchivo Clasificar(string nombre, TramiteContextoLote? t, Guid? target = null, string? carpeta = null, string? ocr = null) =>
        CargaDocumentosClasificador.Clasificar(
            target ?? t?.Ref.Id, carpeta,
            CargaDocumentosNombreTipo.Proponer(nombre, CargaDocumentosClasificador.TiposConocidos(t)), ocr, t);

    [Theory]
    [InlineData("soat.pdf", "soat")]
    [InlineData("SOAT.PDF", "soat")]
    [InlineData("Soat (1).pdf", "soat")]
    [InlineData("ABC123_soat_2.pdf", "soat")]
    [InlineData("liquidación impuesto.pdf", "liquidacion_impuesto")]
    [InlineData("liquidacion-impuesto.pdf", "liquidacion_impuesto")]
    [InlineData("escritura_representante_vendedor.pdf", "escritura_representante_vendedor")]
    [InlineData("escritura_representante.pdf", "escritura_representante")]
    [InlineData("otro.pdf", "otro")]
    [InlineData("otro_documento.pdf", null)]
    [InlineData("scan01.pdf", null)]
    [InlineData("", null)]
    [InlineData("12345.pdf", null)]
    public void Nombre_a_tipo(string nombre, string? esperado) =>
        CargaDocumentosNombreTipo.Proponer(nombre, CargaDocumentosNombreTipo.Base).Should().Be(esperado);

    [Fact]
    public void Un_nombre_ambiguo_entre_dos_tipos_no_propone_ninguno() =>
        CargaDocumentosNombreTipo.Proponer("soat_rtm.pdf", CargaDocumentosNombreTipo.Base).Should().BeNull();

    [Fact]
    public void AC_tipo_por_nombre_sugerido_queda_marcado_con_fuente_nombre()
    {
        var c = Clasificar("soat.pdf", Ctx([Falta("soat")]));

        c.DocTipo.Should().Be("soat");
        c.Source.Should().Be("nombre");
        c.MotivoCodigo.Should().BeNull();
        c.MarcadoPorDefecto.Should().BeTrue();
    }

    [Fact]
    public void AC_tipo_desconocido_queda_sin_asignar_y_desmarcado()
    {
        var c = Clasificar("scan01.pdf", Ctx([Falta("soat"), Falta("rtm")]));

        c.DocTipo.Should().BeNull();
        c.Source.Should().BeNull();
        c.MotivoCodigo.Should().Be(CargaDocumentosMotivos.SinTipo);
        c.MarcadoPorDefecto.Should().BeFalse();
    }

    [Fact]
    public void AC_tipo_que_el_tramite_no_necesita_queda_desmarcado_con_su_motivo()
    {
        var c = Clasificar("rtm.pdf", Ctx([Falta("soat")]));

        c.DocTipo.Should().Be("rtm");
        c.MotivoCodigo.Should().Be(CargaDocumentosMotivos.TramiteNoNecesita);
        c.MarcadoPorDefecto.Should().BeFalse();
    }

    [Fact]
    public void AC_documento_ya_cargado_queda_desmarcado_como_ya_cargado_opcion_C()
    {
        var t = Ctx([Falta("soat")], [new DocumentoYaCargadoDto("liquidacion_impuesto", Guid.NewGuid(), "x.pdf", "user", false)]);

        var c = Clasificar("liquidacion_impuesto.pdf", t);

        c.MotivoCodigo.Should().Be(CargaDocumentosMotivos.YaCargado);
        c.MarcadoPorDefecto.Should().BeFalse();
    }

    [Fact]
    public void Lo_cargado_por_FLITO_nunca_se_reemplaza_y_se_distingue_del_ya_cargado()
    {
        var t = Ctx([], [new DocumentoYaCargadoDto("liquidacion_impuesto", Guid.NewGuid(), "x.pdf", "api", true)]);

        Clasificar("liquidacion_impuesto.pdf", t).MotivoCodigo.Should().Be(CargaDocumentosMotivos.YaCargadoFlito);
    }

    [Theory]
    [InlineData("otro.pdf", "otro")]
    [InlineData("anexos_generales.pdf", "anexos_generales")]
    public void Las_bolsas_acumulan_sin_conflicto_aunque_ya_haya_una(string nombre, string tipo)
    {
        var t = Ctx([], [new DocumentoYaCargadoDto(tipo, Guid.NewGuid(), "a.pdf", "user", false)]);

        var c = Clasificar(nombre, t);

        c.DocTipo.Should().Be(tipo);
        c.MotivoCodigo.Should().BeNull();
        c.MarcadoPorDefecto.Should().BeTrue();
    }

    [Fact]
    public void AC_carpeta_no_seleccionada_queda_sin_asignar()
    {
        var c = CargaDocumentosClasificador.Clasificar(null, "FLT-999_ABC", "soat", null, null);

        c.TargetInstanceId.Should().BeNull();
        c.MotivoCodigo.Should().Be(CargaDocumentosMotivos.CarpetaNoSeleccionada);
        c.MarcadoPorDefecto.Should().BeFalse();
    }

    [Fact]
    public void Un_archivo_sin_tramite_ni_carpeta_queda_sin_tramite() =>
        CargaDocumentosClasificador.Clasificar(null, null, null, null, null).MotivoCodigo.Should().Be(CargaDocumentosMotivos.SinTramite);

    [Theory]
    [InlineData("prenda_registro.pdf")]
    [InlineData("prenda_solicitud.pdf")]
    public void AC_prenda_sin_decision_no_se_adjuntara(string nombre)
    {
        // Con gravamen sin decisión el faltante existe pero no es cargable; sin ese faltante el tipo tampoco se carga.
        var conGravamen = Ctx([Falta("prenda_registro", cargable: false, origen: FaltanteOrigen.Gravamen)], prendas: 0);
        var sinNada = Ctx([Falta("soat")], prendas: 0);

        Clasificar(nombre, conGravamen).MotivoCodigo.Should().Be(CargaDocumentosMotivos.PrendaSinDecision);
        Clasificar(nombre, sinNada).MotivoCodigo.Should().Be(CargaDocumentosMotivos.PrendaSinDecision);
    }

    [Fact]
    public void Prenda_con_decision_vigente_que_pide_ese_documento_queda_marcada()
    {
        var t = Ctx([Falta("prenda_registro", origen: FaltanteOrigen.Prenda)], prendas: 1);

        Clasificar("prenda_registro.pdf", t).MarcadoPorDefecto.Should().BeTrue();
    }

    [Fact]
    public void Prenda_con_decision_que_no_pide_ese_documento_es_un_tipo_que_el_tramite_no_necesita()
    {
        var t = Ctx([Falta("prenda_registro", origen: FaltanteOrigen.Prenda)], prendas: 1);

        Clasificar("prenda_levantamiento.pdf", t).MotivoCodigo.Should().Be(CargaDocumentosMotivos.TramiteNoNecesita);
    }

    [Fact]
    public void AC_estado_cambio_a_no_editable_bloquea_sus_items_incluso_con_tipo_valido()
    {
        var c = Clasificar("soat.pdf", Ctx([Falta("soat")], editable: false));

        c.MotivoCodigo.Should().Be(CargaDocumentosMotivos.EstadoNoEditable);
        c.MarcadoPorDefecto.Should().BeFalse();
    }

    [Fact]
    public void Un_faltante_que_no_se_puede_cargar_en_lote_queda_desmarcado_con_su_motivo()
    {
        var t = Ctx([Falta("soporte_cambio_color", cargable: false)]);

        Clasificar("soporte_cambio_color.pdf", t).MotivoCodigo.Should().Be(CargaDocumentosMotivos.TipoNoCargable);
    }

    [Fact]
    public void El_tipo_del_OCR_solo_se_usa_si_el_nombre_no_lo_dice()
    {
        var t = Ctx([Falta("soat"), Falta("rtm")]);

        var porOcr = CargaDocumentosClasificador.Clasificar(t.Ref.Id, null, null, "rtm", t);
        var gana = CargaDocumentosClasificador.Clasificar(t.Ref.Id, null, "soat", "rtm", t);

        (porOcr.DocTipo, porOcr.Source).Should().Be(("rtm", "ocr"));
        (gana.DocTipo, gana.Source).Should().Be(("soat", "nombre"));
    }

    [Fact]
    public void Un_tramite_que_ya_no_existe_en_el_lote_queda_desmarcado_con_su_motivo() =>
        CargaDocumentosClasificador.Clasificar(Guid.NewGuid(), null, "soat", null, null)
            .MotivoCodigo.Should().Be(CargaDocumentosMotivos.TramiteNoDisponible);
}

/// <summary>HU #15001 — analizar un archivo reclamado: lectura, OCR (extensión), clasificación y cierre idempotente.</summary>
public sealed class AnalizarArchivoCargaDocumentosHandlerTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid TramiteId = Guid.NewGuid();
    private static readonly byte[] Pdf = "%PDF-1.4 contenido"u8.ToArray();

    private readonly ProcesoRepoFalso _repo = new();
    private readonly TemporalesLectura _temporales = new();
    private readonly CargaDocumentosContextoCache _cache = new();

    private static CargaDocumentosBatch Lote(bool ocr = true) => new()
    {
        Id = Guid.NewGuid(), TenantId = Tenant, Status = CargaDocumentosLoteEstado.Analizando, OcrApplied = ocr, DekWrapped = [9, 9],
    };

    private static CargaDocumentosFile Archivo(CargaDocumentosBatch l, string nombre, Guid? target = null, string? carpeta = null, string mime = "application/pdf") => new()
    {
        Id = Guid.NewGuid(), TenantId = l.TenantId, BatchId = l.Id, OriginalName = nombre, TargetInstanceId = target, FolderCode = carpeta,
        Mimetype = mime, SizeBytes = 10, Sha256 = "x", StoragePath = "tmp/x", AnalysisStatus = CargaDocumentosAnalisisEstado.Analizando,
    };

    private AnalizarArchivoCargaDocumentosHandler Handler(ICargaDocumentosOcrPaso? ocr = null) =>
        new(_repo, _temporales, ocr ?? new SinOcrCargaDocumentosPaso(), _cache,
            new CargaDocumentosContextoLoteCargador(null!, null!, null!));

    private Task<CargaDocumentosContextoLote> Sembrar(CargaDocumentosBatch lote, TramiteContextoLote? t = null) =>
        _cache.ObtenerAsync(lote.Id, () => Task.FromResult(new CargaDocumentosContextoLote(
            lote.Id, new Dictionary<Guid, TramiteContextoLote> { [TramiteId] = t ?? Tramite() })));

    private static TramiteContextoLote Tramite(bool editable = true) =>
        new(new ProcedureInstanceRef(TramiteId, Tenant, "FLT-1", "ABC123"), editable,
            [new FaltanteDocumentalDto("soat", "SOAT", true, FaltanteOrigen.Checklist, true, null, "soat.pdf", true)], [], 0);

    [Fact]
    public async Task Clasifica_guarda_con_el_tenant_y_lote_del_archivo_reclamado_y_lee_con_la_DEK_del_lote()
    {
        var lote = Lote();
        var a = Archivo(lote, "soat.pdf", TramiteId);
        _temporales.Contenido[a.Id] = Pdf;
        await Sembrar(lote);

        var r = await Handler().HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken);

        r.Should().Be(AnalisisArchivoDesenlace.Analizado);
        var g = _repo.Guardados.Should().ContainSingle().Subject;
        (g.Tenant, g.Lote, g.Archivo).Should().Be((Tenant, lote.Id, a.Id));
        (g.R.TargetInstanceId, g.R.DocTipo, g.R.DocTipoSource, g.R.MotivoCodigo).Should().Be((TramiteId, "soat", "nombre", null));
        _temporales.Lecturas.Should().ContainSingle().Which.Dek.Should().Equal(9, 9);
    }

    [Fact]
    public async Task OCR_apagado_en_el_lote_no_llama_al_proveedor_y_queda_omitido_por_interruptor()
    {
        var lote = Lote(ocr: false);
        var a = Archivo(lote, "scan01.pdf", TramiteId);
        _temporales.Contenido[a.Id] = Pdf;
        await Sembrar(lote);

        await Handler().HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken);

        var g = _repo.Guardados.Single().R;
        g.OcrState.Should().Be(CargaDocumentosOcrEstado.OmitidoInterruptor);
        g.MotivoCodigo.Should().Be(CargaDocumentosMotivos.SinTipo);
    }

    [Fact]
    public async Task Sin_prompt_de_OCR_queda_sin_prompt_y_con_OCR_encendido_pendiente_queda_no_disponible()
    {
        var lote = Lote();
        var prenda = Archivo(lote, "prenda_solicitud.pdf", TramiteId);
        var soat = Archivo(lote, "soat.pdf", TramiteId);
        _temporales.Contenido[prenda.Id] = Pdf;
        _temporales.Contenido[soat.Id] = Pdf;
        await Sembrar(lote);

        await Handler().HandleAsync(new ArchivoLoteReclamado(lote, prenda), TestContext.Current.CancellationToken);
        await Handler().HandleAsync(new ArchivoLoteReclamado(lote, soat), TestContext.Current.CancellationToken);

        _repo.Guardados.Single(g => g.Archivo == prenda.Id).R.OcrState.Should().Be(CargaDocumentosOcrEstado.SinPrompt);
        _repo.Guardados.Single(g => g.Archivo == soat.Id).R.OcrState.Should().Be(CargaDocumentosOcrEstado.NoDisponible);
    }

    [Fact]
    public async Task El_paso_de_OCR_recibe_el_contenido_en_claro_y_su_tipo_se_usa_cuando_el_nombre_no_lo_dice()
    {
        var lote = Lote();
        var a = Archivo(lote, "scan01.pdf", TramiteId);
        _temporales.Contenido[a.Id] = Pdf;
        await Sembrar(lote);
        var ocr = new OcrPasoFalso(new OcrPasoResultado(CargaDocumentosOcrEstado.Ok, TipoPropuesto: "soat", Ok: true));

        await Handler(ocr).HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken);

        ocr.Entradas.Single().Contenido.ToArray().Should().Equal(Pdf);
        ocr.Entradas.Single().TipoPorNombre.Should().BeNull();
        var g = _repo.Guardados.Single().R;
        (g.DocTipo, g.DocTipoSource, g.MotivoCodigo, g.OcrOk).Should().Be(("soat", "ocr", null, true));
    }

    [Fact]
    public async Task AC_archivo_corrupto_queda_con_error_y_motivo_exacto_sin_lanzar()
    {
        var lote = Lote();
        var a = Archivo(lote, "soat.pdf", TramiteId);
        _temporales.Danados.Add(a.Id);
        await Sembrar(lote);

        var r = await Handler().HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken);

        r.Should().Be(AnalisisArchivoDesenlace.ConError);
        _repo.Errores.Should().ContainSingle().Which.Codigo.Should().Be(CargaDocumentosMotivos.ArchivoCorrupto);
        _repo.Guardados.Should().BeEmpty();
    }

    [Theory]
    [InlineData("pdf-pero-es-texto")]
    [InlineData("vacio")]
    public async Task Un_contenido_que_no_es_el_formato_recibido_o_esta_vacio_es_corrupto(string caso)
    {
        var lote = Lote();
        var a = Archivo(lote, "soat.pdf", TramiteId);
        _temporales.Contenido[a.Id] = caso == "vacio" ? [] : "hola mundo"u8.ToArray();
        await Sembrar(lote);

        (await Handler().HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken))
            .Should().Be(AnalisisArchivoDesenlace.ConError);

        _repo.Errores.Single().Codigo.Should().Be(CargaDocumentosMotivos.ArchivoCorrupto);
    }

    [Fact]
    public async Task Un_objeto_temporal_ausente_es_archivo_no_encontrado()
    {
        var lote = Lote();
        var a = Archivo(lote, "soat.pdf", TramiteId);
        await Sembrar(lote);

        await Handler().HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken);

        _repo.Errores.Single().Codigo.Should().Be(CargaDocumentosMotivos.ArchivoNoEncontrado);
    }

    [Fact]
    public async Task AC_reintento_un_archivo_ya_cerrado_no_se_duplica()
    {
        var lote = Lote();
        var a = Archivo(lote, "soat.pdf", TramiteId);
        _temporales.Contenido[a.Id] = Pdf;
        await Sembrar(lote);
        var h = Handler();

        var primero = await h.HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken);
        var segundo = await h.HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken);

        (primero, segundo).Should().Be((AnalisisArchivoDesenlace.Analizado, AnalisisArchivoDesenlace.NoAplicado));
        _repo.Guardados.Should().HaveCount(1);
    }

    [Fact]
    public async Task Un_lote_cancelado_a_mitad_no_recibe_el_resultado()
    {
        var lote = Lote();
        var a = Archivo(lote, "soat.pdf", TramiteId);
        _temporales.Contenido[a.Id] = Pdf;
        await Sembrar(lote);
        _repo.Cancelado = true;

        (await Handler().HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken))
            .Should().Be(AnalisisArchivoDesenlace.NoAplicado);
    }

    [Fact]
    public async Task AC_estado_cambio_el_tramite_no_editable_bloquea_el_item()
    {
        var lote = Lote();
        var a = Archivo(lote, "soat.pdf", TramiteId);
        _temporales.Contenido[a.Id] = Pdf;
        await Sembrar(lote, Tramite(editable: false));

        await Handler().HandleAsync(new ArchivoLoteReclamado(lote, a), TestContext.Current.CancellationToken);

        _repo.Guardados.Single().R.MotivoCodigo.Should().Be(CargaDocumentosMotivos.EstadoNoEditable);
    }

    [Fact]
    public async Task Un_archivo_de_carpeta_sin_tramite_se_guarda_sin_asignar_y_lee_el_contexto_una_sola_vez_por_lote()
    {
        var lote = Lote();
        var a1 = Archivo(lote, "soat.pdf", null, "FLT-999_ZZZ");
        var a2 = Archivo(lote, "soat.pdf", TramiteId);
        _temporales.Contenido[a1.Id] = Pdf;
        _temporales.Contenido[a2.Id] = Pdf;
        var cargas = 0;
        var cache = new CargaDocumentosContextoCache();
        var h = new AnalizarArchivoCargaDocumentosHandler(
            _repo, _temporales, new SinOcrCargaDocumentosPaso(), cache, new CargaDocumentosContextoLoteCargador(null!, null!, null!));
        await cache.ObtenerAsync(lote.Id, () => { cargas++; return Task.FromResult(new CargaDocumentosContextoLote(lote.Id, new Dictionary<Guid, TramiteContextoLote> { [TramiteId] = Tramite() })); });

        await h.HandleAsync(new ArchivoLoteReclamado(lote, a1), TestContext.Current.CancellationToken);
        await h.HandleAsync(new ArchivoLoteReclamado(lote, a2), TestContext.Current.CancellationToken);

        cargas.Should().Be(1);
        var sin = _repo.Guardados.Single(g => g.Archivo == a1.Id).R;
        (sin.TargetInstanceId, sin.MotivoCodigo).Should().Be((null, CargaDocumentosMotivos.CarpetaNoSeleccionada));
        _repo.Guardados.Single(g => g.Archivo == a2.Id).R.MotivoCodigo.Should().BeNull();
    }
}

/// <summary>HU #15001 — la foto del lote: una lectura de estados y una de faltantes para todos los trámites (sin N+1) y vigencia.</summary>
public sealed class CargaDocumentosContextoCacheTests
{
    private sealed class Reloj : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    [Fact]
    public async Task Varias_peticiones_concurrentes_comparten_una_sola_carga_y_vence_con_la_vigencia()
    {
        var reloj = new Reloj();
        var cache = new CargaDocumentosContextoCache(reloj, TimeSpan.FromMinutes(2));
        var lote = Guid.NewGuid();
        var cargas = 0;
        Task<CargaDocumentosContextoLote> Cargar() { Interlocked.Increment(ref cargas); return Task.FromResult(new CargaDocumentosContextoLote(lote, new Dictionary<Guid, TramiteContextoLote>())); }

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => cache.ObtenerAsync(lote, Cargar)));
        cargas.Should().Be(1);

        reloj.Ahora = reloj.Ahora.AddMinutes(3);
        await cache.ObtenerAsync(lote, Cargar);
        cargas.Should().Be(2, "la foto venció y el estado de los trámites se relee");
    }

    [Fact]
    public async Task Una_carga_fallida_no_se_queda_en_memoria()
    {
        var cache = new CargaDocumentosContextoCache();
        var lote = Guid.NewGuid();

        var act = async () => await cache.ObtenerAsync(lote, () => throw new InvalidOperationException("boom"));
        await act.Should().ThrowAsync<InvalidOperationException>();

        var ok = await cache.ObtenerAsync(lote, () => Task.FromResult(new CargaDocumentosContextoLote(lote, new Dictionary<Guid, TramiteContextoLote>())));
        ok.LoteId.Should().Be(lote);
    }
}

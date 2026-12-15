using System.Diagnostics;
using FluentAssertions;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.ConsolidadoLotes;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #14992 — consulta de faltantes documentales por lote (checklist, prenda, transformaciones, Cámara/escritura).</summary>
public sealed class GetFaltantesDocumentalesHandlerTests
{
    private static readonly Guid Compania = Guid.NewGuid();
    private static readonly CargaDocumentosPrincipal Principal =
        CargaDocumentosPrincipal.DeUsuario(Guid.NewGuid(), CargaDocumentosPerfil.Gestor, Compania);

    private readonly IResolvedChecklistMatrixProvider _matriz = Substitute.For<IResolvedChecklistMatrixProvider>();
    private readonly IDocumentTypeCatalog _catalogo = Substitute.For<IDocumentTypeCatalog>();
    private readonly ISignatureVaultPolicy _baul = Substitute.For<ISignatureVaultPolicy>();
    private readonly IProcedureDeedResolver _escrituras = Substitute.For<IProcedureDeedResolver>();

    public GetFaltantesDocumentalesHandlerTests()
    {
        // Matriz del gestor: SOAT y liquidación de impuesto obligatorios (typo y catálogo ya conocidos).
        SetMatriz(new ResolvedChecklistDoc("soat", "SOAT", true, 1), new ResolvedChecklistDoc("liquidacion_impuesto", "Liquidación de impuesto", true, 2));
        _catalogo.ListSystemGeneratedCodesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "mandato" }));
        _catalogo.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult<DocumentTypeRule?>(
                ci.Arg<string>() is "soat" or "liquidacion_impuesto"
                    ? new DocumentTypeRule(ci.Arg<string>(), [], 0)
                    : null));
        _escrituras.ResolvePresenceForActorsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<ProcedureInstanceActor>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ActorDeedPresence>>([]));
    }

    private void SetMatriz(params ResolvedChecklistDoc[] docs) =>
        _matriz.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ResolvedChecklistDoc>>([.. docs]));

    private static ProcedureInstance Tramite(string n, string estado = TramiteEstado.Borrador) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Compania,
        ProcedureType = ProcedureTypeFixture.Traspaso,
        ProcedureTypeId = ProcedureTypeFixture.Traspaso.Id,
        ReferenceNumber = $"FLT-{n}",
        Plate = $"ABC{n}",
        Status = estado,
        ChecklistEstado = "{}",
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static void Campo(ProcedureInstance t, string clave, string valor) =>
        t.FieldValues.Add(new ProcedureInstanceFieldValue { FieldKey = clave, ValueText = valor });

    private static void Adjunto(ProcedureInstance t, string tipo, string? provider = null) =>
        t.Attachments.Add(new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(), Tipo = tipo, Filename = $"{tipo}.pdf", Source = "user", Provider = provider,
        });

    private static ProcedureInstancePrenda Prenda(ProcedureInstance t, string decision) =>
        new() { Id = Guid.NewGuid(), TenantId = t.TenantId, ProcedureInstanceId = t.Id, Decision = decision };

    private static void Actor(ProcedureInstance t, string rol, string tipoDoc, string numero) =>
        t.Actors.Add(new ProcedureInstanceActor
        {
            Id = Guid.NewGuid(), TenantId = t.TenantId, ProcedureInstanceId = t.Id,
            ActorType = rol, DocumentType = tipoDoc, DocumentNumber = numero, PersonType = tipoDoc == "NIT" ? "juridica" : "natural",
        });

    private (GetFaltantesDocumentalesHandler Handler, FaltantesReaderFalso Lector, EstadoReaderFalso Estados) Crear(
        params TramiteParaFaltantes[] datos)
    {
        var refs = datos.Select(d => new ProcedureInstanceRef(d.Instancia.Id, d.Instancia.TenantId, d.Instancia.ReferenceNumber, d.Instancia.Plate)).ToArray();
        var estados = new EstadoReaderFalso(datos.Select(d => new TramiteEstadoLectura(d.Instancia.Id, d.Instancia.Status, d.Instancia.SubsanacionActiva)).ToArray());
        var visibilidad = new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen(
            [new ResolverFalso(ConsolidadoExportOrigin.Tramites, refs)]));
        var lector = new FaltantesReaderFalso(datos);
        var handler = new GetFaltantesDocumentalesHandler(
            new ResolverTramitesCargablesHandler(visibilidad, estados),
            lector,
            new CamaraComercioRequirementResolver(_baul, _escrituras),
            _matriz,
            _catalogo);
        return (handler, lector, estados);
    }

    private static TramiteParaFaltantes Dato(ProcedureInstance t, params ProcedureInstancePrenda[] prendas) => new(t, prendas);

    private static Task<FaltantesDocumentalesResponse> Consultar(GetFaltantesDocumentalesHandler h, params ProcedureInstance[] ts) =>
        h.HandleAsync(Principal, [.. ts.Select(t => t.Id)], TestContext.Current.CancellationToken);

    // ── AC: faltantes básicos del checklist ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Faltantes_basicos_del_checklist_con_origen_obligatorio_cargable_y_sugerencia()
    {
        var t = Tramite("001");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        var item = r.Items.Should().ContainSingle().Subject;
        item.ProcedureId.Should().Be("TRASPASO_STANDARD");
        item.Id.Should().Be("FLT-001");
        item.Placa.Should().Be("ABC001");
        item.Faltantes.Select(f => f.DocTipo).Should().BeEquivalentTo(["soat", "liquidacion_impuesto"]);
        item.Faltantes.Should().OnlyContain(f =>
            f.Origen == FaltanteOrigen.Checklist && f.Obligatorio && f.CargableEnLote && f.MotivoNoCargable == null);
        item.Faltantes.Should().OnlyContain(f => f.SugerenciaNombreArchivo == f.DocTipo + ".pdf");
    }

    // ── AC: prenda ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Prenda_con_decision_registrar_incluye_el_documento_que_dicta_DocTipoFor()
    {
        var t = Tramite("001");
        var (handler, _, _) = Crear(Dato(t, Prenda(t, "registrar")));

        var r = await Consultar(handler, t);

        var prenda = r.Items.Single().Faltantes.Single(f => f.Origen == FaltanteOrigen.Prenda);
        prenda.DocTipo.Should().Be("prenda_registro");
        prenda.Obligatorio.Should().BeTrue();
        prenda.CargableEnLote.Should().BeTrue();
    }

    [Fact]
    public async Task Prenda_omitir_no_pide_documento()
    {
        var t = Tramite("001");
        var (handler, _, _) = Crear(Dato(t, Prenda(t, "omitir")));

        var r = await Consultar(handler, t);

        r.Items.Single().Faltantes.Should().NotContain(f => f.DocTipo.StartsWith("prenda_"));
    }

    [Fact]
    public async Task Prenda_sin_decision_vigente_con_gravamen_del_RUNT_no_es_cargable_y_los_demas_si_Bug_13240()
    {
        var t = Tramite("001");
        Campo(t, "runt_tiene_prendas", "SI");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        var faltantes = r.Items.Single().Faltantes;
        var prenda = faltantes.Single(f => f.DocTipo.StartsWith("prenda_"));
        prenda.Origen.Should().Be(FaltanteOrigen.Gravamen);
        prenda.CargableEnLote.Should().BeFalse();
        prenda.MotivoNoCargable.Should().Contain("decisión de prenda");
        faltantes.Where(f => f.Origen == FaltanteOrigen.Checklist).Should().OnlyContain(f => f.CargableEnLote);
    }

    [Fact]
    public async Task Sin_gravamen_ni_decision_no_aparece_ningun_documento_de_prenda()
    {
        var t = Tramite("001");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        r.Items.Single().Faltantes.Should().NotContain(f => f.DocTipo.StartsWith("prenda_"));
    }

    // ── AC: transformaciones ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Transformacion_de_carroceria_incluye_la_factura_con_origen_transformacion()
    {
        var t = Tramite("001");
        Campo(t, "cambio_carroceria", "true");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        var factura = r.Items.Single().Faltantes.Single(f => f.DocTipo == "factura_carroceria");
        factura.Origen.Should().Be(FaltanteOrigen.Transformacion);
        factura.Obligatorio.Should().BeTrue();
        factura.CargableEnLote.Should().BeTrue();
        // El mismo documento no sale dos veces aunque la regla condicional del checklist también lo exija.
        r.Items.Single().Faltantes.Count(f => f.DocTipo == "factura_carroceria").Should().Be(1);
    }

    [Fact]
    public async Task Soporte_de_color_y_combustible_aparece_como_opcional()
    {
        var t = Tramite("001");
        Campo(t, "cambio_color", "true");
        Campo(t, "cambio_combustible", "true");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        var soportes = r.Items.Single().Faltantes.Where(f => f.Origen == FaltanteOrigen.Transformacion).ToList();
        soportes.Select(s => s.DocTipo).Should().BeEquivalentTo(["soporte_cambio_color", "soporte_conversion_combustible"]);
        soportes.Should().OnlyContain(s => !s.Obligatorio);
    }

    [Fact]
    public async Task Soporte_de_color_que_la_matriz_marca_obligatorio_sale_opcional_por_regla_de_UI()
    {
        SetMatriz(new ResolvedChecklistDoc("soporte_cambio_color", "Soporte cambio de color", true, 1));
        var t = Tramite("001");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        r.Items.Single().Faltantes.Single(f => f.DocTipo == "soporte_cambio_color").Obligatorio.Should().BeFalse();
    }

    // ── AC: Cámara de Comercio y escritura por rol ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Propietario_persona_juridica_sin_firma_ni_escritura_pide_camara_y_escritura_con_el_rol_en_el_nombre()
    {
        var t = Tramite("001");
        Actor(t, "vendedor", "NIT", "900123456");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        var faltantes = r.Items.Single().Faltantes;
        var camara = faltantes.Single(f => f.Origen == FaltanteOrigen.CamaraComercio);
        camara.DocTipo.Should().Be("camara_comercio_vendedor");
        camara.Obligatorio.Should().BeTrue();
        camara.SugerenciaNombreArchivo.Should().Be("camara_comercio_vendedor.pdf");
        var escritura = faltantes.Single(f => f.Origen == FaltanteOrigen.Escritura);
        escritura.DocTipo.Should().Be("escritura_representante_vendedor");
        escritura.SugerenciaNombreArchivo.Should().Contain("vendedor");
    }

    [Fact]
    public async Task Persona_natural_no_pide_camara_ni_escritura()
    {
        var t = Tramite("001");
        Actor(t, "vendedor", "CC", "1000");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        r.Items.Single().Faltantes.Should().NotContain(f => f.Origen == FaltanteOrigen.CamaraComercio || f.Origen == FaltanteOrigen.Escritura);
    }

    // ── AC: ya cargado, OCR, estado ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Documento_ya_cargado_no_es_faltante_pero_se_informa_como_ya_cargado()
    {
        var t = Tramite("001");
        Adjunto(t, "soat");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        var item = r.Items.Single();
        item.Faltantes.Should().NotContain(f => f.DocTipo == "soat");
        item.YaCargados.Should().ContainSingle(y => y.DocTipo == "soat" && !y.EsFlito);
    }

    [Fact]
    public async Task Documento_cargado_por_FLITO_se_informa_para_no_reemplazarlo()
    {
        var t = Tramite("001");
        Adjunto(t, "liquidacion_impuesto", provider: "flito");
        var (handler, _, _) = Crear(Dato(t));

        var r = await Consultar(handler, t);

        r.Items.Single().YaCargados.Should().ContainSingle(y => y.DocTipo == "liquidacion_impuesto" && y.EsFlito);
        r.Items.Single().Faltantes.Should().NotContain(f => f.DocTipo == "liquidacion_impuesto");
    }

    [Fact]
    public async Task Tipo_sin_prompt_de_OCR_es_cargable_y_se_indica_que_va_sin_validacion()
    {
        var t = Tramite("001");
        var (handler, _, _) = Crear(Dato(t, Prenda(t, "solicitar")));

        var r = await Consultar(handler, t);

        var faltantes = r.Items.Single().Faltantes;
        var solicitud = faltantes.Single(f => f.DocTipo == "prenda_solicitud");
        solicitud.CargableEnLote.Should().BeTrue();
        solicitud.TieneOcr.Should().BeFalse();
        faltantes.Single(f => f.DocTipo == "soat").TieneOcr.Should().BeTrue();
    }

    [Fact]
    public async Task Tramite_no_editable_no_se_calcula_y_se_informa_como_no_elegible()
    {
        var editable = Tramite("001");
        var radicado = Tramite("002", TramiteEstado.Asignado);
        var (handler, lector, _) = Crear(Dato(editable), Dato(radicado));

        var r = await Consultar(handler, editable, radicado);

        r.Items.Select(i => i.InstanceId).Should().Equal(editable.Id);
        r.NoDisponibles.Should().ContainSingle()
            .Which.Should().Be(new TramiteNoDisponible(radicado.Id, CargaDocumentosNoDisponible.NoEditable, CargaDocumentosNoDisponible.MotivoNoEditable));
        lector.Llamadas.Should().Be(1);
    }

    [Fact]
    public async Task Tramite_ajeno_o_inexistente_sale_como_no_encontrado_sin_leer_su_grafo()
    {
        var propio = Tramite("001");
        var ajeno = Tramite("002");
        ajeno.TenantId = Guid.NewGuid();
        // El resolver devuelve ambos (fuga simulada): la defensa por tenant deja solo el propio.
        var refs = new[]
        {
            new ProcedureInstanceRef(propio.Id, propio.TenantId, "FLT-001", "ABC001"),
            new ProcedureInstanceRef(ajeno.Id, ajeno.TenantId, "FLT-002", "ABC002"),
        };
        var estados = new EstadoReaderFalso(new TramiteEstadoLectura(propio.Id, "borrador", false));
        var lector = new FaltantesReaderFalso(Dato(propio), Dato(ajeno));
        var handler = new GetFaltantesDocumentalesHandler(
            new ResolverTramitesCargablesHandler(
                new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen(
                    [new ResolverFalso(ConsolidadoExportOrigin.Tramites, refs) { Filtra = false }])),
                estados),
            lector, new CamaraComercioRequirementResolver(_baul, _escrituras), _matriz, _catalogo);

        var r = await handler.HandleAsync(Principal, [propio.Id, ajeno.Id, Guid.NewGuid()], TestContext.Current.CancellationToken);

        r.Items.Select(i => i.InstanceId).Should().Equal(propio.Id);
        r.NoDisponibles.Should().HaveCount(2);
        r.NoDisponibles.Should().OnlyContain(n => n.Codigo == CargaDocumentosNoDisponible.NoEncontrado);
    }

    // ── AC: sin N+1 con 100 trámites y tope ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cien_tramites_no_aumentan_las_consultas_y_responden_en_menos_de_2_segundos()
    {
        var tramites = Enumerable.Range(1, 100).Select(i => Tramite(i.ToString("D3"))).ToArray();
        foreach (var t in tramites)
        {
            Campo(t, "cambio_color", "true");
            Actor(t, "vendedor", "CC", "1000");
        }

        var (handler, lector, estados) = Crear([.. tramites.Select(t => Dato(t))]);
        var reloj = Stopwatch.StartNew();

        var r = await Consultar(handler, tramites);

        reloj.Stop();
        r.Items.Should().HaveCount(100);
        lector.Llamadas.Should().Be(1);
        estados.Llamadas.Should().Be(1);
        await _matriz.Received(1).GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>());
        await _catalogo.Received(1).ListSystemGeneratedCodesAsync(Arg.Any<CancellationToken>());
        await _escrituras.DidNotReceiveWithAnyArgs().ResolvePresenceForActorsAsync(default, default!, TestContext.Current.CancellationToken);
        reloj.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Cien_tramites_de_la_misma_persona_juridica_consultan_Camara_una_sola_vez()
    {
        var tramites = Enumerable.Range(1, 100).Select(i => Tramite(i.ToString("D3"))).ToArray();
        foreach (var t in tramites)
            Actor(t, "vendedor", "NIT", "900123456");

        var (handler, _, _) = Crear([.. tramites.Select(t => Dato(t))]);

        var r = await Consultar(handler, tramites);

        r.Items.Should().HaveCount(100);
        r.Items.Should().OnlyContain(i => i.Faltantes.Any(f => f.DocTipo == "camara_comercio_vendedor"));
        await _escrituras.ReceivedWithAnyArgs(1).ResolvePresenceForActorsAsync(default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Mas_de_100_tramites_no_se_calcula_nada()
    {
        var (handler, lector, estados) = Crear();
        var ids = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToList();

        var act = () => handler.HandleAsync(Principal, ids, TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ExcedeTopeTramitesException>()).Which.Pedidos.Should().Be(101);
        lector.Llamadas.Should().Be(0);
        estados.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task Ids_repetidos_se_procesan_una_sola_vez()
    {
        var t = Tramite("001");
        var (handler, _, _) = Crear(Dato(t));

        var r = await handler.HandleAsync(Principal, [t.Id, t.Id], TestContext.Current.CancellationToken);

        r.Items.Should().ContainSingle();
    }
}

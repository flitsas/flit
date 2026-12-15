using FluentAssertions;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>
/// HU #15003 (Épica #14676, Feature #15000) — consulta de la revisión y guardado de decisiones. Repositorios y foto del lote en
/// memoria: se prueban las reglas (marcado por defecto, opciones válidas, FLITO nunca reemplazable, todo o nada, dueño).
/// </summary>
public sealed class CargaDocumentosRevisionTests
{
    private static readonly Guid Compania = Guid.Parse("15003000-0000-4000-8000-0000000000c1");
    private static readonly Guid Usuario = Guid.Parse("15003000-0000-4000-8000-0000000000a1");
    private static readonly Guid Otro = Guid.Parse("15003000-0000-4000-8000-0000000000a2");
    private static readonly Guid T1 = Guid.Parse("15003000-0000-4000-8000-000000000011");
    private static readonly Guid T2 = Guid.Parse("15003000-0000-4000-8000-000000000012");
    private static readonly Guid Ajeno = Guid.Parse("15003000-0000-4000-8000-0000000000ff");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CargaDocumentosPrincipal Principal(Guid? usuario = null) =>
        CargaDocumentosPrincipal.DeUsuario(usuario ?? Usuario, CargaDocumentosPerfil.Gestor, Compania);

    private sealed class RevisionFalsa(List<CargaDocumentosFile> archivos) : ICargaDocumentosRevisionRepository
    {
        public int Lecturas { get; private set; }
        public List<(IReadOnlyList<DecisionArchivoAplicar> Decisiones, DateTimeOffset Ahora)> Guardados { get; } = [];
        public GuardarDecisionesEstado Estado { get; set; } = GuardarDecisionesEstado.Guardado;

        public Task<IReadOnlyList<CargaDocumentosFile>> ObtenerArchivosAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
        {
            Lecturas++;
            return Task.FromResult<IReadOnlyList<CargaDocumentosFile>>(archivos.Where(a => a.BatchId == loteId && a.TenantId == tenantId).ToList());
        }

        public Task<GuardarDecisionesEstado> GuardarDecisionesAsync(
            Guid loteId, Guid tenantId, Guid principalKey, IReadOnlyList<DecisionArchivoAplicar> decisiones, DateTimeOffset ahora, CancellationToken ct = default)
        {
            Guardados.Add((decisiones, ahora));
            return Task.FromResult(Estado);
        }
    }

    private sealed class ContextoFalso(CargaDocumentosContextoLote foto) : ICargaDocumentosContextoProveedor
    {
        public int Cargas { get; private set; }

        public Task<CargaDocumentosContextoLote> CargarAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
        {
            Cargas++;
            return Task.FromResult(foto);
        }
    }

    private static FaltanteDocumentalDto Faltante(string tipo, bool cargable = true) =>
        new(tipo, tipo.ToUpperInvariant(), true, FaltanteOrigen.Checklist, cargable, cargable ? null : "Complétalo en el trámite.", $"{tipo}.pdf", true);

    private sealed class Escenario
    {
        public required RepositorioLoteFalso Lotes { get; init; }
        public required RevisionFalsa Revision { get; init; }
        public required ContextoFalso Contexto { get; init; }
        public required CargaDocumentosBatch Lote { get; init; }
        public required List<CargaDocumentosFile> Archivos { get; init; }

        public ConsultarRevisionLoteCargaDocumentosHandler Consulta() => new(Lotes, Revision, Contexto);

        public GuardarDecisionesRevisionCargaDocumentosHandler Guarda() => new(Lotes, Revision, Contexto);
    }

    /// <summary>T1 con faltantes soat/rtm y un impuesto ya cargado por FLITO; T2 con tarjeta ya cargada por el gestor.</summary>
    private static Escenario Armar(string estado = CargaDocumentosLoteEstado.ListoRevision, DateTimeOffset? purgado = null)
    {
        var lote = new CargaDocumentosBatch
        {
            Id = Guid.Parse("15003000-0000-4000-8000-000000000001"),
            TenantId = Compania,
            PrincipalKey = Usuario,
            RequestedByUserId = Usuario,
            Status = estado,
            PurgedAt = purgado,
            OcrApplied = true,
            TotalTramites = 2,
            FilesCount = 0,
        };
        var lotes = new RepositorioLoteFalso();
        lotes.Lotes.Add(lote);
        lotes.Tramites.Add(new CargaDocumentosBatchTramite { Id = Guid.NewGuid(), TenantId = Compania, BatchId = lote.Id, ProcedureInstanceId = T1, TramiteCode = "FT1-0000101", Plate = "ABC123", ProcedureId = "traspaso" });
        lotes.Tramites.Add(new CargaDocumentosBatchTramite { Id = Guid.NewGuid(), TenantId = Compania, BatchId = lote.Id, ProcedureInstanceId = T2, TramiteCode = "FT1-0000102", Plate = "XYZ987", ProcedureId = "traspaso" });

        var foto = new CargaDocumentosContextoLote(lote.Id, new Dictionary<Guid, TramiteContextoLote>
        {
            [T1] = new(new ProcedureInstanceRef(T1, Compania, "FT1-0000101", "ABC123"), true,
                [Faltante("soat"), Faltante("rtm"), Faltante("acreedor", cargable: false)],
                [new DocumentoYaCargadoDto("liquidacion_impuesto", Guid.Parse("15003000-0000-4000-8000-0000000000d1"), "impuesto.pdf", "flito", true)], 0),
            [T2] = new(new ProcedureInstanceRef(T2, Compania, "FT1-0000102", "XYZ987"), true,
                [Faltante("soat")],
                [new DocumentoYaCargadoDto("factura", Guid.Parse("15003000-0000-4000-8000-0000000000d2"), "factura.pdf", "manual", false)], 0),
        });

        var archivos = new List<CargaDocumentosFile>();
        var revision = new RevisionFalsa(archivos);
        return new Escenario { Lotes = lotes, Revision = revision, Contexto = new ContextoFalso(foto), Lote = lote, Archivos = archivos };
    }

    private static CargaDocumentosFile Archivo(
        Escenario e, string nombre, Guid? instancia, string? tipo, string? motivo = null, string estado = CargaDocumentosAnalisisEstado.Analizado, string? carpeta = null)
    {
        var f = new CargaDocumentosFile
        {
            Id = Guid.NewGuid(),
            TenantId = Compania,
            BatchId = e.Lote.Id,
            OriginalName = nombre,
            Mimetype = "application/pdf",
            SizeBytes = 1000,
            TargetInstanceId = instancia,
            ProposedDocTipo = tipo,
            DocTipoSource = tipo is null ? null : "nombre",
            AnalysisStatus = estado,
            ErrorCode = motivo,
            FolderCode = carpeta,
        };
        e.Archivos.Add(f);
        e.Lote.FilesCount++;
        return f;
    }

    private static ItemRevisionDto Item(RevisionLoteCargaDocumentosDto r, Guid archivoId) =>
        r.Tramites.SelectMany(t => t.Archivos).Concat(r.SinAsignar).Single(i => i.ArchivoId == archivoId);

    [Fact]
    public async Task Revision_agrupa_por_tramite_y_marca_por_defecto_solo_lo_que_llena_un_faltante()
    {
        var e = Armar();
        var ok = Archivo(e, "soat.pdf", T1, "soat");
        var yaCargado = Archivo(e, "factura.pdf", T2, "factura", CargaDocumentosMotivos.YaCargado);
        var flito = Archivo(e, "impuesto.pdf", T1, "liquidacion_impuesto", CargaDocumentosMotivos.YaCargadoFlito);
        var sinTipo = Archivo(e, "scan.pdf", T1, null, CargaDocumentosMotivos.SinTipo);
        var suelto = Archivo(e, "otro.pdf", null, "soat", CargaDocumentosMotivos.CarpetaNoSeleccionada, carpeta: "FT9-0000999_QQQ111");
        var danado = Archivo(e, "roto.pdf", T2, null, CargaDocumentosMotivos.ArchivoCorrupto, CargaDocumentosAnalisisEstado.Error);
        var bolsa = Archivo(e, "anexo.pdf", T2, "otro");

        var r = await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Ok.Should().BeTrue();
        var rev = r.Valor!;
        rev.Tramites.Select(t => t.Id).Should().Equal("FT1-0000101", "FT1-0000102");
        rev.Tramites[0].Archivos.Select(a => a.ArchivoId).Should().BeEquivalentTo([ok.Id, flito.Id, sinTipo.Id]);
        rev.SinAsignar.Select(a => a.ArchivoId).Should().Equal(suelto.Id);

        Item(rev, ok.Id).Should().Match<ItemRevisionDto>(i => i.Marcado && i.Marcable && !i.Reemplazar && i.MotivoCodigo == null);
        Item(rev, bolsa.Id).Marcado.Should().BeTrue("las bolsas se agregan sin reparos");

        var ya = Item(rev, yaCargado.Id);
        ya.Marcado.Should().BeFalse("opción C: desmarcado por defecto");
        ya.Marcable.Should().BeTrue();
        ya.Conflicto.Should().Match<ConflictoRevisionDto>(c => c.Reemplazable && !c.EsFlito);
        ya.Motivo.Should().Contain("reemplazarlo");

        var fl = Item(rev, flito.Id);
        fl.Marcado.Should().BeFalse();
        fl.Marcable.Should().BeFalse("lo cargado por FLITO nunca se reemplaza");
        fl.Conflicto.Should().Match<ConflictoRevisionDto>(c => c.EsFlito && !c.Reemplazable);

        var st = Item(rev, sinTipo.Id);
        st.Marcable.Should().BeFalse();
        st.PuedeElegirTipo.Should().BeTrue();

        var sa = Item(rev, suelto.Id);
        sa.PuedeElegirTramite.Should().BeTrue();
        sa.Marcado.Should().BeFalse();

        var er = Item(rev, danado.Id);
        er.EsError.Should().BeTrue();
        er.Marcable.Should().BeFalse();
        er.PuedeElegirTipo.Should().BeFalse();
        er.PuedeElegirTramite.Should().BeFalse();

        rev.Resumen.Should().BeEquivalentTo(new ResumenRevisionDto(7, 2, 5, 2, 1, 2, 0, 2));
    }

    [Fact]
    public async Task Las_opciones_de_tipo_son_los_faltantes_cargables_mas_las_bolsas()
    {
        var e = Armar();
        Archivo(e, "soat.pdf", T1, "soat");

        var r = await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Valor!.Tramites[0].OpcionesTipo.Select(o => o.DocTipo).Should().Equal("soat", "rtm", "otro", "anexos_generales");
        r.Valor.Tramites[0].OpcionesTipo.Where(o => o.EsBolsa).Should().HaveCount(2);
        r.Valor.Tramites[0].Faltantes.Should().Contain(f => f.DocTipo == "acreedor" && !f.CargableEnLote);
    }

    [Fact]
    public async Task La_prenda_sin_decision_deja_un_aviso_de_grupo_y_no_se_puede_marcar()
    {
        var e = Armar();
        var prenda = Archivo(e, "prenda.pdf", T1, "prenda_registro", CargaDocumentosMotivos.PrendaSinDecision);

        var r = await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Valor!.Tramites[0].Avisos.Should().ContainSingle(a => a.Codigo == "prenda_sin_decision");
        Item(r.Valor, prenda.Id).Marcable.Should().BeFalse();
    }

    [Fact]
    public async Task Una_sola_carga_de_la_foto_sin_importar_cuantos_archivos()
    {
        var e = Armar();
        for (var i = 0; i < 50; i++)
            Archivo(e, $"a{i}.pdf", i % 2 == 0 ? T1 : T2, "soat");

        await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct);

        e.Contexto.Cargas.Should().Be(1);
        e.Revision.Lecturas.Should().Be(1);
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Subiendo, "lote_no_listo")]
    [InlineData(CargaDocumentosLoteEstado.EnCola, "lote_no_listo")]
    [InlineData(CargaDocumentosLoteEstado.Analizando, "lote_no_listo")]
    [InlineData(CargaDocumentosLoteEstado.Confirmando, "lote_no_listo")]
    [InlineData(CargaDocumentosLoteEstado.Completado, "lote_no_listo")]
    [InlineData(CargaDocumentosLoteEstado.Cancelado, "lote_no_listo")]
    [InlineData(CargaDocumentosLoteEstado.Expirado, "lote_expirado")]
    public async Task Fuera_de_listo_revision_responde_el_codigo_estable_y_no_lee_archivos(string estado, string codigo)
    {
        var e = Armar(estado, purgado: estado is CargaDocumentosLoteEstado.Expirado or CargaDocumentosLoteEstado.Cancelado ? DateTimeOffset.UtcNow : null);

        var r = await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Ok.Should().BeFalse();
        r.Error!.Codigo.Should().Be(codigo);
        e.Revision.Lecturas.Should().Be(0, "no se sirve ni se descifra un lote que no está listo o fue purgado");
        e.Contexto.Cargas.Should().Be(0);
    }

    [Fact]
    public async Task Un_lote_en_revision_ya_purgado_no_se_sirve()
    {
        var e = Armar(purgado: DateTimeOffset.UtcNow);

        var r = await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Error!.Codigo.Should().Be("lote_expirado");
        e.Revision.Lecturas.Should().Be(0);
    }

    [Fact]
    public async Task Un_lote_ajeno_o_sin_compania_es_no_encontrado()
    {
        var e = Armar();

        (await e.Consulta().HandleAsync(Principal(Otro), e.Lote.Id, Ct)).Error!.Codigo.Should().Be("lote_no_encontrado");
        (await e.Consulta().HandleAsync(CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.Gestor, Ajeno), e.Lote.Id, Ct))
            .Error!.Codigo.Should().Be("lote_no_encontrado");
        (await e.Consulta().HandleAsync(CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.SuperAdmin, null), e.Lote.Id, Ct))
            .Error!.Codigo.Should().Be("lote_no_encontrado");
        (await e.Guarda().HandleAsync(Principal(Otro), e.Lote.Id, [new(Guid.NewGuid(), true, null, null, null)], Ct))
            .Error!.Codigo.Should().Be("lote_no_encontrado");
        e.Revision.Lecturas.Should().Be(0);
        e.Revision.Guardados.Should().BeEmpty();
    }

    // ── Decisiones ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Asignar_un_tipo_valido_marca_el_archivo_y_refresca_la_actividad()
    {
        var e = Armar();
        var f = Archivo(e, "scan.pdf", T1, null, CargaDocumentosMotivos.SinTipo);
        var ahora = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var guarda = new GuardarDecisionesRevisionCargaDocumentosHandler(e.Lotes, e.Revision, e.Contexto, new FakeTime(ahora));

        var r = await guarda.HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, " RTM ", null, null)], Ct);

        r.Ok.Should().BeTrue(r.Error?.Mensaje);
        var guardada = e.Revision.Guardados.Single();
        guardada.Ahora.Should().Be(ahora);
        guardada.Decisiones.Should().ContainSingle().Which.Should().Be(new DecisionArchivoAplicar(f.Id, null, "rtm", null, false));
        var item = r.Valor!.Actualizados.Single();
        item.DocTipo.Should().Be("rtm");
        item.OrigenTipo.Should().Be("manual");
        item.Marcado.Should().BeTrue("al elegir el tipo, el archivo queda sin motivo y se marca por defecto");
        r.Valor.Resumen.Marcados.Should().Be(1);
    }

    [Fact]
    public async Task Un_tipo_que_no_es_opcion_del_tramite_es_invalido_y_no_se_guarda_nada()
    {
        var e = Armar();
        var bueno = Archivo(e, "scan.pdf", T1, null, CargaDocumentosMotivos.SinTipo);
        var malo = Archivo(e, "scan2.pdf", T1, null, CargaDocumentosMotivos.SinTipo);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id,
            [new(bueno.Id, null, "rtm", null, null), new(malo.Id, null, "acreedor", null, null)], Ct);

        r.Error!.Codigo.Should().Be("decision_tipo_invalido");
        e.Revision.Guardados.Should().BeEmpty("todo o nada");
    }

    [Theory]
    [InlineData("tipo_que_no_existe")]
    [InlineData("")]
    [InlineData("liquidacion_impuesto")]
    public async Task Tipos_fuera_de_los_faltantes_y_las_bolsas_se_rechazan(string tipo)
    {
        var e = Armar();
        var f = Archivo(e, "scan.pdf", T1, null, CargaDocumentosMotivos.SinTipo);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, tipo, null, null)], Ct);

        r.Error!.Codigo.Should().Be("decision_tipo_invalido");
    }

    [Fact]
    public async Task Elegir_tipo_sin_tramite_asignado_se_rechaza()
    {
        var e = Armar();
        var f = Archivo(e, "suelto.pdf", null, null, CargaDocumentosMotivos.SinTramite);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, "soat", null, null)], Ct);

        r.Error!.Codigo.Should().Be("decision_tipo_invalido");
    }

    [Fact]
    public async Task Asignar_un_tramite_del_lote_reubica_el_archivo_y_lo_reevalua()
    {
        var e = Armar();
        var f = Archivo(e, "soat.pdf", null, "soat", CargaDocumentosMotivos.CarpetaNoSeleccionada, carpeta: "FT9-0000999");

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, null, T2, null)], Ct);

        r.Ok.Should().BeTrue(r.Error?.Mensaje);
        var item = r.Valor!.Actualizados.Single();
        item.InstanceId.Should().Be(T2);
        item.MotivoCodigo.Should().BeNull();
        item.Marcado.Should().BeTrue();
        item.PuedeElegirTipo.Should().BeTrue();
    }

    [Fact]
    public async Task Un_tramite_fuera_del_conjunto_congelado_se_rechaza()
    {
        var e = Armar();
        var f = Archivo(e, "soat.pdf", null, "soat", CargaDocumentosMotivos.CarpetaNoSeleccionada);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, null, Ajeno, null)], Ct);

        r.Error!.Codigo.Should().Be("decision_tramite_invalido");
        e.Revision.Guardados.Should().BeEmpty();
    }

    [Fact]
    public async Task Marcar_un_ya_cargado_es_reemplazarlo_y_desmarcar_lo_deja_como_estaba()
    {
        var e = Armar();
        var f = Archivo(e, "factura.pdf", T2, "factura", CargaDocumentosMotivos.YaCargado);

        var marca = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, true, null, null, null)], Ct);

        marca.Ok.Should().BeTrue(marca.Error?.Mensaje);
        e.Revision.Guardados.Single().Decisiones.Single().Should().Be(new DecisionArchivoAplicar(f.Id, true, null, null, true));
        marca.Valor!.Actualizados.Single().Should().Match<ItemRevisionDto>(i => i.Marcado && i.Reemplazar);
        marca.Valor.Resumen.Reemplazos.Should().Be(1);

        var quita = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, false, null, null, null)], Ct);
        quita.Valor!.Actualizados.Single().Should().Match<ItemRevisionDto>(i => !i.Marcado && !i.Reemplazar);
    }

    [Fact]
    public async Task Reemplazar_verdadero_implica_marcar()
    {
        var e = Armar();
        var f = Archivo(e, "factura.pdf", T2, "factura", CargaDocumentosMotivos.YaCargado);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, null, null, true)], Ct);

        r.Valor!.Actualizados.Single().Should().Match<ItemRevisionDto>(i => i.Marcado && i.Reemplazar);
    }

    [Fact]
    public async Task Lo_cargado_por_FLITO_nunca_se_marca_ni_se_reemplaza()
    {
        var e = Armar();
        var f = Archivo(e, "impuesto.pdf", T1, "liquidacion_impuesto", CargaDocumentosMotivos.YaCargadoFlito);

        (await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, true, null, null, null)], Ct))
            .Error!.Codigo.Should().Be("decision_no_marcable");
        (await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, null, null, true)], Ct))
            .Error!.Codigo.Should().Be("decision_no_reemplazable");
        e.Revision.Guardados.Should().BeEmpty();
    }

    [Fact]
    public async Task Reemplazar_algo_que_no_existe_se_rechaza()
    {
        var e = Armar();
        var f = Archivo(e, "soat.pdf", T1, "soat");

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, null, null, true)], Ct);

        r.Error!.Codigo.Should().Be("decision_no_reemplazable");
    }

    [Theory]
    [InlineData(CargaDocumentosMotivos.SinTipo)]
    [InlineData(CargaDocumentosMotivos.PrendaSinDecision)]
    [InlineData(CargaDocumentosMotivos.EstadoNoEditable)]
    [InlineData(CargaDocumentosMotivos.TipoNoCargable)]
    public async Task No_se_marca_lo_que_no_es_marcable(string motivo)
    {
        var e = Armar();
        var f = Archivo(e, "x.pdf", T1, motivo == CargaDocumentosMotivos.SinTipo ? null : "prenda_registro", motivo);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, true, null, null, null)], Ct);

        r.Error!.Codigo.Should().Be("decision_no_marcable");
    }

    [Fact]
    public async Task Un_archivo_con_error_no_se_puede_cambiar()
    {
        var e = Armar();
        var f = Archivo(e, "roto.pdf", T1, null, CargaDocumentosMotivos.ArchivoCorrupto, CargaDocumentosAnalisisEstado.Error);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, true, null, null, null)], Ct);

        r.Error!.Codigo.Should().Be("decision_no_marcable");
    }

    [Fact]
    public async Task Archivo_ajeno_al_lote_o_repetido_se_rechaza()
    {
        var e = Armar();
        var f = Archivo(e, "soat.pdf", T1, "soat");

        (await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(Guid.NewGuid(), true, null, null, null)], Ct))
            .Error!.Codigo.Should().Be("decision_archivo_invalido");
        (await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, true, null, null, null), new(f.Id, false, null, null, null)], Ct))
            .Error!.Codigo.Should().Be("decision_archivo_invalido");
    }

    [Fact]
    public async Task Sin_decisiones_es_decisiones_vacias()
    {
        var e = Armar();

        (await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [], Ct)).Error!.Codigo.Should().Be("decisiones_vacias");
        (await e.Guarda().HandleAsync(Principal(), e.Lote.Id, null, Ct)).Error!.Codigo.Should().Be("decisiones_vacias");
    }

    [Theory]
    [InlineData(GuardarDecisionesEstado.LoteNoListo, "lote_no_listo")]
    [InlineData(GuardarDecisionesEstado.LoteExpirado, "lote_expirado")]
    [InlineData(GuardarDecisionesEstado.LoteNoEncontrado, "lote_no_encontrado")]
    public async Task Si_el_lote_cambio_de_estado_durante_el_guardado_se_informa(GuardarDecisionesEstado estado, string codigo)
    {
        var e = Armar();
        e.Revision.Estado = estado;
        var f = Archivo(e, "soat.pdf", T1, "soat");

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, false, null, null, null)], Ct);

        r.Error!.Codigo.Should().Be(codigo);
    }

    [Fact]
    public async Task Guardar_en_un_lote_que_no_esta_listo_no_toca_nada()
    {
        var e = Armar(CargaDocumentosLoteEstado.Confirmando);
        var f = Archivo(e, "soat.pdf", T1, "soat");

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, false, null, null, null)], Ct);

        r.Error!.Codigo.Should().Be("lote_no_listo");
        e.Revision.Guardados.Should().BeEmpty();
    }

    // ── Veredicto OCR en la revisión (HU #15002 + #15003) ────────────────────────────────────────────────────────────

    private static CargaDocumentosFile ConVeredicto(CargaDocumentosFile f, string status, string? reason, string codigo, string? mensaje, bool desmarcar)
    {
        f.OcrState = CargaDocumentosOcrEstado.Ok;
        f.OcrOk = status == VeredictoOcrEstado.Verified;
        f.OcrData = new System.Text.Json.Nodes.JsonObject
        {
            [VeredictoOcrArchivo.Propiedad] = new System.Text.Json.Nodes.JsonObject
            {
                ["status"] = status, ["reason"] = reason, ["codigo"] = codigo, ["mensaje"] = mensaje, ["desmarcar"] = desmarcar,
            },
        }.ToJsonString();
        return f;
    }

    [Theory]
    [InlineData(VeredictoOcrCodigo.PlacaNoCoincide, "no_confirmado", "ocr_no_coincide")]
    [InlineData(VeredictoOcrCodigo.VinNoCoincide, "vin_mismatch", "ocr_no_coincide")]
    [InlineData(VeredictoOcrCodigo.TipoInvalido, "tipo_invalido", "ocr_tipo_invalido")]
    public async Task Un_veredicto_rechazado_desmarca_con_motivo_y_sigue_marcable(string codigo, string reason, string motivoEsperado)
    {
        var e = Armar();
        var f = ConVeredicto(Archivo(e, "soat.pdf", T1, "soat"), VeredictoOcrEstado.Rejected, reason, codigo, "El VIN del documento es X, no Y.", true);

        var item = Item((await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!, f.Id);

        item.Marcado.Should().BeFalse();
        item.Marcable.Should().BeTrue("la persona puede decidir incluirlo igual");
        item.MotivoCodigo.Should().Be(motivoEsperado);
        item.Motivo.Should().Be("El VIN del documento es X, no Y.");
        item.OcrStatus.Should().Be("rejected");
        item.OcrReason.Should().Be(reason);
        item.Ocr.Mensaje.Should().Be("El VIN del documento es X, no Y.");
    }

    [Fact]
    public async Task Varios_documentos_queda_desmarcado_pero_verificado()
    {
        var e = Armar();
        var f = ConVeredicto(Archivo(e, "soat.pdf", T1, "soat"), VeredictoOcrEstado.Verified, null, VeredictoOcrCodigo.VariosDocumentos, "Parece traer varios documentos.", true);

        var item = Item((await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!, f.Id);

        item.Marcado.Should().BeFalse();
        item.MotivoCodigo.Should().Be(CargaDocumentosMotivos.OcrVariosDocumentos);
        item.OcrStatus.Should().Be("verified");
    }

    [Fact]
    public async Task Un_motivo_previo_mas_fuerte_gana_sobre_el_del_ocr()
    {
        var e = Armar();
        var f = ConVeredicto(
            Archivo(e, "impuesto.pdf", T1, "liquidacion_impuesto", CargaDocumentosMotivos.YaCargadoFlito),
            VeredictoOcrEstado.Rejected, "no_confirmado", VeredictoOcrCodigo.PlacaNoCoincide, "x", true);

        var item = Item((await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!, f.Id);

        item.MotivoCodigo.Should().Be(CargaDocumentosMotivos.YaCargadoFlito);
        item.Marcable.Should().BeFalse();
    }

    [Fact]
    public async Task Un_veredicto_valido_o_sin_ocr_viene_marcado()
    {
        var e = Armar();
        var bueno = ConVeredicto(Archivo(e, "soat.pdf", T1, "soat"), VeredictoOcrEstado.Verified, null, VeredictoOcrCodigo.Ok, null, false);
        var sinOcr = Archivo(e, "rtm.pdf", T1, "rtm");

        var rev = (await e.Consulta().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!;

        Item(rev, bueno.Id).Should().Match<ItemRevisionDto>(i => i.Marcado && i.MotivoCodigo == null && i.OcrStatus == "verified");
        Item(rev, sinOcr.Id).Should().Match<ItemRevisionDto>(i => i.Marcado && i.OcrStatus == "skipped");
    }

    [Fact]
    public async Task Marcar_un_archivo_rechazado_por_el_ocr_lo_incluye_y_el_veredicto_se_conserva()
    {
        var e = Armar();
        var f = ConVeredicto(Archivo(e, "soat.pdf", T1, "soat"), VeredictoOcrEstado.Rejected, "no_confirmado", VeredictoOcrCodigo.PlacaNoCoincide, "m", true);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, true, null, null, null)], Ct);

        r.Ok.Should().BeTrue();
        var item = r.Valor!.Actualizados.Single();
        item.Marcado.Should().BeTrue();
        item.MotivoCodigo.Should().Be(CargaDocumentosMotivos.OcrNoCoincide, "el motivo sigue visible aunque la persona lo incluyó");
        item.OcrStatus.Should().Be("rejected");
    }

    [Fact]
    public async Task Cambiar_de_tramite_no_recalcula_el_ocr_y_deja_de_desmarcar()
    {
        var e = Armar();
        var f = ConVeredicto(Archivo(e, "soat.pdf", T1, "soat"), VeredictoOcrEstado.Rejected, "no_confirmado", VeredictoOcrCodigo.PlacaNoCoincide, "m", true);

        var r = await e.Guarda().HandleAsync(Principal(), e.Lote.Id, [new(f.Id, null, null, T2, null)], Ct);

        r.Ok.Should().BeTrue();
        var item = r.Valor!.Actualizados.Single();
        item.InstanceId.Should().Be(T2);
        item.MotivoCodigo.Should().BeNull();
        item.Marcado.Should().BeTrue("el rechazo era contra el trámite anterior");
        item.OcrStatus.Should().Be("skipped");
        item.OcrReason.Should().BeNull();
        item.Ocr.Mensaje.Should().Be(CargaDocumentosRevisionRegla.MensajeNoVerificado);
    }

    private sealed class FakeTime(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }
}

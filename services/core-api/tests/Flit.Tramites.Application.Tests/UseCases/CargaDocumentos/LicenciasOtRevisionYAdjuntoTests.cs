using System.Text.Json.Nodes;
using FluentAssertions;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #15066 — decisiones de revisión (una licencia por trámite) y adjuntado por el camino de la LT individual.</summary>
public sealed class LicenciasOtRevisionYAdjuntoTests
{
    private static readonly Guid TenantOt = Guid.NewGuid();
    private static readonly Guid TenantCliente = Guid.NewGuid();
    private static readonly Guid Usuario = Guid.NewGuid();
    private static readonly Guid TramiteA = Guid.NewGuid();
    private static readonly Guid TramiteB = Guid.NewGuid();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Mundo
    {
        public RepositorioLoteFalso Lotes { get; } = new() { Settings = CargaDocumentosSettings.Default };
        public ICargaDocumentosProcesoRepository Proceso { get; } = Substitute.For<ICargaDocumentosProcesoRepository>();
        public ICargaDocumentosRevisionRepository Revision { get; } = Substitute.For<ICargaDocumentosRevisionRepository>();
        public ICargaLicenciasOtLector Lector { get; } = Substitute.For<ICargaLicenciasOtLector>();
        public ICargaLicenciasOtPuerto Puerto { get; } = Substitute.For<ICargaLicenciasOtPuerto>();
        public ICargaDocumentosConfirmacionRepository Confirmacion { get; } = Substitute.For<ICargaDocumentosConfirmacionRepository>();
        public ICargaDocumentosTemporales Temporales { get; } = Substitute.For<ICargaDocumentosTemporales>();
        public ICargaDocumentosAccesoDueno Acceso { get; } = Substitute.For<ICargaDocumentosAccesoDueno>();
        public CargaDocumentosBatch Lote { get; } = new()
        {
            Id = Guid.NewGuid(),
            TenantId = TenantOt,
            RequestedByUserId = Usuario,
            PrincipalKey = Usuario,
            Kind = CargaDocumentosTipoLote.LicenciasOt,
            Status = CargaDocumentosLoteEstado.ListoRevision,
            DekWrapped = [1],
            ConfirmedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
        };
        public List<CargaDocumentosFile> Archivos { get; } = [];
        public string EstadoA { get; set; } = "entregado";
        public LicenciaVigenteLectura? VigenteA { get; set; }

        public Mundo()
        {
            Lotes.Lotes.Add(Lote);
            foreach (var (id, code, placa) in new[] { (TramiteA, "FT2-0000001", "ABC123"), (TramiteB, "FT2-0000002", "XYZ987") })
                Lotes.Tramites.Add(new CargaDocumentosBatchTramite
                {
                    Id = Guid.NewGuid(), TenantId = TenantOt, BatchId = Lote.Id, ProcedureInstanceId = id, TramiteCode = code, Plate = placa,
                    ProcedureId = "traspaso",
                });
            Proceso.ObtenerReferenciasDelLoteAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ =>
                (IReadOnlyList<ProcedureInstanceRef>)[new(TramiteA, TenantCliente, "FT2-0000001", "ABC123"), new(TramiteB, TenantCliente, "FT2-0000002", "XYZ987")]);
            Revision.ObtenerArchivosAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(_ => (IReadOnlyList<CargaDocumentosFile>)Archivos.ToList());
            Lector.LeerAsync(Arg.Any<IReadOnlyCollection<ProcedureInstanceRef>>(), Arg.Any<CancellationToken>()).Returns(_ =>
                (IReadOnlyList<LicenciaTramiteLectura>)[
                    new(TramiteA, TenantCliente, EstadoA, VigenteA), new(TramiteB, TenantCliente, "aprobado", null)]);
            Revision.GuardarDecisionesAsync(default, default, default, default!, default, default).ReturnsForAnyArgs(GuardarDecisionesEstado.Guardado);
            Acceso.TieneAccesoAsync(default!, default, default, default).ReturnsForAnyArgs(true);
            Puerto.QuipuxSoloLecturaAsync(default, default).ReturnsForAnyArgs(false);
            Puerto.AdjuntarAsync(default, default, default, default!, default, default!, default)
                .ReturnsForAnyArgs(new AdjuntoLicenciaResultado(Guid.NewGuid(), null));
            Confirmacion.GuardarConfirmacionAsync(default, default, default, default!, default, default).ReturnsForAnyArgs(true);
            Temporales.LeerAsync(default, default, default, default!, default!, default).ReturnsForAnyArgs(async ci =>
            {
                await ci.ArgAt<Stream>(4).WriteAsync("%PDF-1.4 x"u8.ToArray());
                return true;
            });
        }

        public CargaDocumentosFile Archivo(Guid? tramite, bool? incluir = null, bool reemplazar = false)
        {
            var f = new CargaDocumentosFile
            {
                Id = Guid.NewGuid(), TenantId = TenantOt, BatchId = Lote.Id, OriginalName = "lt.pdf", TargetInstanceId = tramite,
                AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado, OcrState = CargaDocumentosOcrEstado.NoDisponible,
                StoragePath = "tmp/x", SizeBytes = 10, DecisionInclude = incluir, DecisionReplace = reemplazar,
                ConfirmStatus = CargaDocumentosConfirmEstado.Pendiente,
            };
            Archivos.Add(f);
            return f;
        }

        public LicenciasOtContextoCargador Cargador => new(Lotes, Proceso, Revision, Lector);

        public GuardarDecisionesLicenciasOtHandler Guardar => new(Lotes, Revision, Cargador);

        public AdjuntarLicenciaOtArchivoHandler Adjuntar =>
            new(Confirmacion, Temporales, new LicenciasOtContextoFresco(TimeProvider.System), Cargador, Acceso, Lector, Puerto);

        public CargaDocumentosPrincipal Principal => CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.Ot, TenantOt, Guid.NewGuid());
    }

    [Fact]
    public async Task Dos_archivos_al_mismo_tramite_marcar_uno_desmarca_al_otro()
    {
        var m = new Mundo();
        var uno = m.Archivo(TramiteA);
        var otro = m.Archivo(TramiteA, incluir: true); // la persona ya había marcado este

        var r = await m.Guardar.HandleAsync(m.Principal, m.Lote.Id, [new DecisionLicenciaEntrada(uno.Id, true, null, null)], Ct);

        r.Ok.Should().BeTrue();
        var aplicadas = (IReadOnlyList<DecisionArchivoAplicar>)m.Revision.ReceivedCalls().Last().GetArguments()[3]!;
        aplicadas.Single(a => a.ArchivoId == uno.Id).Incluir.Should().BeTrue();
        aplicadas.Single(a => a.ArchivoId == otro.Id).Incluir.Should().BeFalse();
    }

    [Fact]
    public async Task Dos_archivos_marcados_a_la_vez_para_el_mismo_tramite_se_rechazan()
    {
        var m = new Mundo();
        var uno = m.Archivo(TramiteA);
        var otro = m.Archivo(TramiteA);

        var r = await m.Guardar.HandleAsync(
            m.Principal, m.Lote.Id, [new DecisionLicenciaEntrada(uno.Id, true, null, null), new DecisionLicenciaEntrada(otro.Id, true, null, null)], Ct);

        r.Ok.Should().BeFalse();
        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.DecisionNoMarcable);
    }

    [Fact]
    public async Task Elegir_un_tramite_fuera_del_lote_se_rechaza()
    {
        var m = new Mundo();
        var f = m.Archivo(null);

        var r = await m.Guardar.HandleAsync(m.Principal, m.Lote.Id, [new DecisionLicenciaEntrada(f.Id, true, Guid.NewGuid(), null)], Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.DecisionTramiteInvalido);
    }

    [Fact]
    public async Task Reemplazar_donde_no_hay_licencia_se_rechaza()
    {
        var m = new Mundo();
        var f = m.Archivo(TramiteA);

        var r = await m.Guardar.HandleAsync(m.Principal, m.Lote.Id, [new DecisionLicenciaEntrada(f.Id, null, null, true)], Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.DecisionNoReemplazable);
    }

    [Fact]
    public async Task Un_lote_de_documentos_no_se_revisa_por_la_ruta_de_licencias()
    {
        var m = new Mundo();
        m.Lote.Kind = CargaDocumentosTipoLote.Documentos;

        var r = await m.Guardar.HandleAsync(m.Principal, m.Lote.Id, [new DecisionLicenciaEntrada(Guid.NewGuid(), true, null, null)], Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
    }

    [Fact]
    public async Task Adjuntar_un_marcado_reusa_la_LT_individual_con_ocr_precomputado_y_no_toca_estados()
    {
        var m = new Mundo();
        var f = m.Archivo(TramiteA);

        var d = await m.Adjuntar.HandleAsync(new ArchivoLoteReclamado(m.Lote, f), Ct);

        d.Should().Be(AdjuntoArchivoDesenlace.Adjuntado);
        await m.Puerto.Received(1).AdjuntarAsync(
            TenantOt, TramiteA, TenantCliente, Arg.Is<UploadAttachmentInput>(i => i.Tipo == "licencia_transito"),
            Usuario, Arg.Is<JsonObject>(o => o.Count == 0), Arg.Any<CancellationToken>());
        await m.Confirmacion.Received(1).GuardarConfirmacionAsync(
            TenantOt, m.Lote.Id, f.Id, Arg.Is<ResultadoConfirmacionArchivo>(r => r.Estado == CargaDocumentosConfirmEstado.Adjuntado),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Adjuntar_un_desmarcado_lo_omite_sin_llamar_a_la_LT()
    {
        var m = new Mundo();
        var f = m.Archivo(TramiteA, incluir: false);

        var d = await m.Adjuntar.HandleAsync(new ArchivoLoteReclamado(m.Lote, f), Ct);

        d.Should().Be(AdjuntoArchivoDesenlace.Omitido);
        await m.Puerto.DidNotReceiveWithAnyArgs().AdjuntarAsync(default, default, default, default!, default, default!, default);
    }

    [Fact]
    public async Task Adjuntar_con_Quipux_falla_con_quipux_solo_lectura()
    {
        var m = new Mundo();
        m.Puerto.QuipuxSoloLecturaAsync(default, default).ReturnsForAnyArgs(true);
        var f = m.Archivo(TramiteA);

        var d = await m.Adjuntar.HandleAsync(new ArchivoLoteReclamado(m.Lote, f), Ct);

        d.Should().Be(AdjuntoArchivoDesenlace.Fallido);
        await m.Confirmacion.Received().GuardarConfirmacionAsync(
            TenantOt, m.Lote.Id, f.Id, Arg.Is<ResultadoConfirmacionArchivo>(r => r.Motivo == CargaDocumentosMotivos.QuipuxSoloLectura),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Adjuntar_con_el_tramite_que_dejo_de_estar_entregado_falla_con_estado_invalido()
    {
        var m = new Mundo { EstadoA = "en_revision" };
        var f = m.Archivo(TramiteA);

        var d = await m.Adjuntar.HandleAsync(new ArchivoLoteReclamado(m.Lote, f), Ct);

        d.Should().Be(AdjuntoArchivoDesenlace.Fallido);
        await m.Puerto.DidNotReceiveWithAnyArgs().AdjuntarAsync(default, default, default, default!, default, default!, default);
    }

    [Fact]
    public async Task Adjuntar_sin_reemplazar_sobre_una_LT_vigente_no_la_pisa()
    {
        var m = new Mundo
        {
            VigenteA = new LicenciaVigenteLectura(Guid.NewGuid(), "otra.pdf", 99, "user", null, DateTimeOffset.UtcNow.AddDays(-1), Guid.NewGuid()),
        };
        var f = m.Archivo(TramiteA, incluir: true, reemplazar: false);

        var d = await m.Adjuntar.HandleAsync(new ArchivoLoteReclamado(m.Lote, f), Ct);

        d.Should().Be(AdjuntoArchivoDesenlace.Fallido);
        await m.Puerto.DidNotReceiveWithAnyArgs().AdjuntarAsync(default, default, default, default!, default, default!, default);
    }

    [Fact]
    public async Task Adjuntar_con_reemplazar_marcado_llama_a_la_LT_individual()
    {
        var m = new Mundo
        {
            VigenteA = new LicenciaVigenteLectura(Guid.NewGuid(), "otra.pdf", 99, "user", null, DateTimeOffset.UtcNow.AddDays(-1), Guid.NewGuid()),
        };
        var f = m.Archivo(TramiteA, incluir: true, reemplazar: true);

        var d = await m.Adjuntar.HandleAsync(new ArchivoLoteReclamado(m.Lote, f), Ct);

        d.Should().Be(AdjuntoArchivoDesenlace.Adjuntado);
    }
}

/// <summary>HU #15066 (hallazgos de seguridad) — fallar cerrado, foto fresca y limpieza del OCR al terminar.</summary>
public sealed class LicenciasOtEndurecimientoTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Un_lote_de_licencias_sin_el_paso_de_licencias_falla_cerrado_y_no_cae_al_analisis_de_documentos()
    {
        var lote = new CargaDocumentosBatch
        {
            Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), Kind = CargaDocumentosTipoLote.LicenciasOt, DekWrapped = [1],
            Status = CargaDocumentosLoteEstado.Analizando,
        };
        var archivo = new CargaDocumentosFile { Id = Guid.NewGuid(), BatchId = lote.Id, TenantId = lote.TenantId, OriginalName = "x.pdf", StoragePath = "tmp/x", Mimetype = CargaDocumentosFormato.Pdf };
        var temporales = Substitute.For<ICargaDocumentosTemporales>();
        temporales.LeerAsync(default, default, default, default!, default!, default).ReturnsForAnyArgs(async ci =>
        {
            await ci.ArgAt<Stream>(4).WriteAsync("%PDF-1.4 x"u8.ToArray());
            return true;
        });
        var repo = Substitute.For<ICargaDocumentosProcesoRepository>();
        var ocr = Substitute.For<Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso.ICargaDocumentosOcrPaso>();
        var h = new Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso.AnalizarArchivoCargaDocumentosHandler(
            repo, temporales, ocr, new Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso.CargaDocumentosContextoCache(),
            new Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso.CargaDocumentosContextoLoteCargador(null!, null!, null!),
            null, null);

        var accion = async () => await h.HandleAsync(new ArchivoLoteReclamado(lote, archivo), Ct);

        await accion.Should().ThrowAsync<InvalidOperationException>();
        await ocr.DidNotReceiveWithAnyArgs().EjecutarAsync(default!, default);
        await repo.DidNotReceiveWithAnyArgs().GuardarAnalisisAsync(default, default, default, default!, default, default);
    }

    [Fact]
    public async Task La_foto_fresca_se_olvida_al_cancelar_y_las_vencidas_se_barren()
    {
        var reloj = new RelojManual();
        var fresco = new LicenciasOtContextoFresco(reloj, TimeSpan.FromSeconds(10));
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var cargas = 0;
        Task<LicenciasOtFoto> Cargar()
        {
            cargas++;
            return Task.FromResult(new LicenciasOtFoto(new Dictionary<Guid, TramiteLicenciaDatos>(), [], []));
        }

        await fresco.ObtenerAsync(a, Cargar);
        await fresco.ObtenerAsync(a, Cargar);
        cargas.Should().Be(1);

        fresco.Olvidar(a);
        await fresco.ObtenerAsync(a, Cargar);
        cargas.Should().Be(2, "olvidar fuerza una lectura nueva");

        reloj.Advance(TimeSpan.FromSeconds(11));
        await fresco.ObtenerAsync(b, Cargar);
        await fresco.ObtenerAsync(a, Cargar);
        cargas.Should().Be(4);
    }

    [Fact]
    public async Task Cancelar_un_lote_olvida_su_foto_fresca()
    {
        var repo = Substitute.For<ICargaDocumentosLoteRepository>();
        var fresco = new LicenciasOtContextoFresco();
        var loteId = Guid.NewGuid();
        var cargas = 0;
        Task<LicenciasOtFoto> Cargar() { cargas++; return Task.FromResult(new LicenciasOtFoto(new Dictionary<Guid, TramiteLicenciaDatos>(), [], [])); }
        await fresco.ObtenerAsync(loteId, Cargar);
        repo.CancelarAsync(default, default, default, default, default, default)
            .ReturnsForAnyArgs(new CancelarLoteCargaResultado(CancelarLoteCargaEstado.Cancelado, null));
        var h = new CancelarLoteCargaDocumentosHandler(repo, Substitute.For<ICargaDocumentosTemporales>(), null, fresco);
        var principal = CargaDocumentosPrincipal.DeUsuario(Guid.NewGuid(), CargaDocumentosPerfil.Ot, Guid.NewGuid(), Guid.NewGuid());

        await h.HandleAsync(principal, loteId, Ct);
        await fresco.ObtenerAsync(loteId, Cargar);

        cargas.Should().Be(2);
    }
}

internal sealed class RelojManual : TimeProvider
{
    private DateTimeOffset _ahora = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _ahora;

    public void Advance(TimeSpan t) => _ahora += t;
}

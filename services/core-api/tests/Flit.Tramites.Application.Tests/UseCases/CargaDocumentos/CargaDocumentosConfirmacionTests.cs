using System.Text;
using FluentAssertions;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.ExternalSync;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>Confirmación en memoria: reproduce «solo si sigue pendiente» para probar que un archivo no se cierra dos veces.</summary>
internal sealed class ConfirmacionRepoFalso : ICargaDocumentosConfirmacionRepository
{
    public ConfirmarLoteEstado Estado { get; set; } = ConfirmarLoteEstado.Confirmado;
    public List<int> Confirmaciones { get; } = [];
    public List<(Guid Archivo, ResultadoConfirmacionArchivo R)> Guardados { get; } = [];
    public List<AdjuntoVigenteTramite> Vigentes { get; } = [];
    public AvanceConfirmacionLote Avance { get; set; } = new(0, 0, 0);

    public Task<ConfirmarLoteEstado> ConfirmarAsync(Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, int marcados, DateTimeOffset ahora, CancellationToken ct = default)
    {
        Confirmaciones.Add(marcados);
        return Task.FromResult(Estado);
    }

    public Task<ArchivoLoteReclamado?> ReclamarSiguienteConfirmacionAsync(string reclamante, int leaseSegundos, CancellationToken ct = default) =>
        Task.FromResult<ArchivoLoteReclamado?>(null);

    public Task<bool> GuardarConfirmacionAsync(Guid tenantId, Guid loteId, Guid archivoId, ResultadoConfirmacionArchivo resultado, DateTimeOffset ahora, CancellationToken ct = default)
    {
        if (Guardados.Any(g => g.Archivo == archivoId))
            return Task.FromResult(false);
        Guardados.Add((archivoId, resultado));
        return Task.FromResult(true);
    }

    public Task<bool> ReprogramarConfirmacionAsync(Guid tenantId, Guid loteId, Guid archivoId, DateTimeOffset reintentoEn, CancellationToken ct = default) =>
        Task.FromResult(true);

    public Task<IReadOnlyList<LoteConfirmacionCerrado>> CerrarLotesConfirmadosAsync(int max, int retencionHoras, DateTimeOffset ahora, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LoteConfirmacionCerrado>>([]);

    public Task<AvanceConfirmacionLote> ObtenerAvanceConfirmacionAsync(Guid loteId, Guid tenantId, CancellationToken ct = default) =>
        Task.FromResult(Avance);

    public Task<IReadOnlyList<AdjuntoVigenteTramite>> ObtenerAdjuntosVigentesAsync(Guid instanceId, Guid tenantId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AdjuntoVigenteTramite>>([.. Vigentes]);
}

internal sealed class AccesoDuenoFalso(bool acceso = true) : ICargaDocumentosAccesoDueno
{
    public bool Acceso { get; set; } = acceso;
    public int Consultas { get; private set; }

    public Task<bool> TieneAccesoAsync(CargaDocumentosBatch lote, Guid instanceId, Guid instanceTenantId, CancellationToken ct = default)
    {
        Consultas++;
        return Task.FromResult(Acceso);
    }
}

internal sealed class ContextoLoteFalso(CargaDocumentosContextoLote foto) : ICargaDocumentosContextoProveedor
{
    public int Cargas { get; private set; }

    public Task<CargaDocumentosContextoLote> CargarAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
    {
        Cargas++;
        return Task.FromResult(foto);
    }
}

/// <summary>
/// HU #15004 (Épica #14676, Feature #15000) — confirmar el lote y adjuntar por el camino del trámite. El <c>UploadAttachmentHandler</c>
/// es el REAL (con repositorio y almacenamiento simulados): se prueba que el lote lo usa y no escribe adjuntos por su cuenta.
/// </summary>
public sealed class CargaDocumentosConfirmacionTests
{
    private static readonly Guid Compania = Guid.Parse("15004000-0000-4000-8000-0000000000c1");
    private static readonly Guid Dueno = Guid.Parse("15004000-0000-4000-8000-0000000000a1");
    private static readonly Guid Otro = Guid.Parse("15004000-0000-4000-8000-0000000000a2");
    private static readonly Guid T1 = Guid.Parse("15004000-0000-4000-8000-000000000011");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FaltanteDocumentalDto Faltante(string tipo, bool cargable = true) =>
        new(tipo, tipo.ToUpperInvariant(), true, FaltanteOrigen.Checklist, cargable, cargable ? null : "Complétalo en el trámite.", $"{tipo}.pdf", true);

    private sealed class Escenario
    {
        public required CargaDocumentosBatch Lote { get; init; }
        public required List<CargaDocumentosFile> Archivos { get; init; }
        public required ConfirmacionRepoFalso Confirmacion { get; init; }
        public required AccesoDuenoFalso Acceso { get; init; }
        public required TemporalesLectura Temporales { get; init; }
        public required ProcedureInstance Tramite { get; init; }
        public required IProcedureInstanceRepository RepoTramite { get; init; }
        public required IAttachmentStorage Almacen { get; init; }
        public required CargaDocumentosContextoLote Foto { get; init; }

        public AdjuntarArchivoCargaDocumentosHandler Adjunta() => new(
            Confirmacion, Temporales, new CargaDocumentosContextoFresco(), new ContextoLoteFalso(Foto), Acceso,
            new UploadAttachmentHandler(RepoTramite, Almacen));

        public Task<AdjuntoArchivoDesenlace> Adjuntar(CargaDocumentosFile f) =>
            Adjunta().HandleAsync(new ArchivoLoteReclamado(Lote, f), Ct);

        public ResultadoConfirmacionArchivo Cierre(CargaDocumentosFile f) => Confirmacion.Guardados.Single(g => g.Archivo == f.Id).R;
    }

    private static Escenario Armar(
        string estadoTramite = TramiteEstado.Borrador,
        bool editable = true,
        int prendas = 0,
        IEnumerable<DocumentoYaCargadoDto>? yaCargados = null,
        IEnumerable<FaltanteDocumentalDto>? faltantes = null,
        bool acceso = true)
    {
        var lote = new CargaDocumentosBatch
        {
            Id = Guid.Parse("15004000-0000-4000-8000-000000000001"),
            TenantId = Compania,
            PrincipalKey = Dueno,
            RequestedByUserId = Dueno,
            Status = CargaDocumentosLoteEstado.Confirmando,
            DekWrapped = [1],
            ConfirmedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            TotalTramites = 1,
        };
        var foto = new CargaDocumentosContextoLote(lote.Id, new Dictionary<Guid, TramiteContextoLote>
        {
            [T1] = new(new ProcedureInstanceRef(T1, Compania, "FT1-0000101", "ABC123"), editable,
                [.. faltantes ?? [Faltante("soat"), Faltante("rtm"), Faltante("factura")]], [.. yaCargados ?? []], prendas),
        });

        var tramite = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = T1,
            TenantId = Compania,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "FT1-0000101",
            Status = estadoTramite,
            ChecklistEstado = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var repo = Substitute.For<IProcedureInstanceRepository>();
        repo.GetByIdWithAttachmentsAsync(T1, Compania, Arg.Any<CancellationToken>()).Returns(tramite);
        var almacen = Substitute.For<IAttachmentStorage>();
        almacen.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(ci => new StoredFile($"{ci.ArgAt<Guid>(0):D}/x.pdf", "deadbeef", 17));

        return new Escenario
        {
            Lote = lote,
            Archivos = [],
            Confirmacion = new ConfirmacionRepoFalso(),
            Acceso = new AccesoDuenoFalso(acceso),
            Temporales = new TemporalesLectura(),
            Tramite = tramite,
            RepoTramite = repo,
            Almacen = almacen,
            Foto = foto,
        };
    }

    private static CargaDocumentosFile Archivo(
        Escenario e, string tipo = "soat", string nombre = "soat.pdf", string? motivo = null, bool? incluir = null,
        string ocrState = CargaDocumentosOcrEstado.SinPrompt, string? ocrData = null, short intentos = 1)
    {
        var f = new CargaDocumentosFile
        {
            Id = Guid.NewGuid(),
            TenantId = Compania,
            BatchId = e.Lote.Id,
            OriginalName = nombre,
            Mimetype = "application/pdf",
            SizeBytes = 1000,
            StoragePath = $"tmp/{Guid.NewGuid():N}",
            TargetInstanceId = T1,
            ProposedDocTipo = tipo,
            DocTipoSource = "nombre",
            AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado,
            ErrorCode = motivo,
            DecisionInclude = incluir,
            OcrState = ocrState,
            OcrData = ocrData,
            Attempts = intentos,
        };
        e.Temporales.Contenido[f.Id] = Encoding.UTF8.GetBytes("%PDF-1.4 contenido");
        e.Archivos.Add(f);
        return f;
    }

    // ── Adjuntar: el camino del trámite ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC_adjunta_lo_marcado_por_UploadAttachmentHandler_con_la_identidad_del_dueno_y_la_bitacora()
    {
        var e = Armar();
        var f = Archivo(e);

        var r = await e.Adjuntar(f);

        r.Should().Be(AdjuntoArchivoDesenlace.Adjuntado);
        var adjunto = e.Tramite.Attachments.Should().ContainSingle().Subject;
        adjunto.Tipo.Should().Be("soat");
        adjunto.Filename.Should().Be("soat.pdf");
        adjunto.UploadedBy.Should().Be(Dueno, "el adjunto lleva al dueño del lote, no a un usuario de sistema");
        adjunto.Source.Should().Be("user");
        e.Cierre(f).Should().BeEquivalentTo(new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Adjuntado, null, adjunto.Id));
        // El camino del trámite: bitácora de documento y un solo SaveChanges del trámite.
        await e.RepoTramite.Received(1).AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
        await e.RepoTramite.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        e.Temporales.Lecturas.Should().ContainSingle(l => l.Dek != null && l.Dek.SequenceEqual(new byte[] { 1 }), "descifra con la DEK del lote");
    }

    [Theory]
    [InlineData("SuperAdmin", true)]
    [InlineData("AdminCompany", false)]
    public async Task HU15251_la_primera_carga_masiva_del_SuperAdmin_queda_protegida(string rol, bool protegida)
    {
        var e = Armar();
        e.Lote.RequestedRoleCode = rol;

        (await e.Adjuntar(Archivo(e))).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Tramite.Attachments.Should().ContainSingle().Which.IsSuperAdminUpload.Should().Be(protegida);
    }

    [Fact]
    public async Task AC_el_veredicto_OCR_del_analisis_queda_en_el_adjunto()
    {
        var e = Armar();
        var veredicto = """{"_veredicto":{"status":"rejected","reason":"vin_mismatch","codigo":"vin_no_coincide","mensaje":"x","desmarcar":true}}""";
        // Rechazado por el OCR: queda desmarcado por defecto; la persona lo marcó a propósito.
        var f = Archivo(e, ocrState: CargaDocumentosOcrEstado.Ok, ocrData: veredicto, incluir: true);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        var adjunto = e.Tramite.Attachments.Single();
        adjunto.OcrStatus.Should().Be("rejected");
        adjunto.OcrReason.Should().Be("vin_mismatch");
    }

    [Fact]
    public async Task AC_veredicto_valido_y_no_disponible()
    {
        var e = Armar();
        var ok = Archivo(e, tipo: "soat", ocrState: CargaDocumentosOcrEstado.Ok,
            ocrData: """{"_veredicto":{"status":"verified","codigo":"ok","desmarcar":false}}""");
        var apagado = Archivo(e, tipo: "rtm", nombre: "rtm.pdf", ocrState: CargaDocumentosOcrEstado.OmitidoInterruptor);

        await e.Adjuntar(ok);
        await e.Adjuntar(apagado);

        e.Tramite.Attachments.Single(a => a.Tipo == "soat").OcrStatus.Should().Be("verified");
        var rtm = e.Tramite.Attachments.Single(a => a.Tipo == "rtm");
        rtm.OcrStatus.Should().Be("skipped");
        rtm.OcrReason.Should().BeNull("OCR apagado no es un motivo del catálogo del adjunto");
    }

    [Fact]
    public async Task Si_la_persona_cambio_el_tipo_el_veredicto_no_aplica_y_viaja_skipped_sin_motivo()
    {
        var e = Armar();
        var f = Archivo(e, tipo: "soat", ocrState: CargaDocumentosOcrEstado.Ok,
            ocrData: """{"_veredicto":{"status":"verified","codigo":"ok","desmarcar":false}}""");
        f.DecisionDocTipo = "rtm";

        await e.Adjuntar(f);

        var adjunto = e.Tramite.Attachments.Single();
        adjunto.Tipo.Should().Be("rtm");
        adjunto.OcrStatus.Should().Be("skipped");
        adjunto.OcrReason.Should().BeNull();
    }

    [Fact]
    public async Task AC_lo_desmarcado_no_se_adjunta_y_figura_con_su_motivo()
    {
        var e = Armar();
        var f = Archivo(e, incluir: false);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Omitido);

        e.Tramite.Attachments.Should().BeEmpty();
        e.Cierre(f).Should().BeEquivalentTo(new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Omitido, CargaDocumentosMotivos.DesmarcadoPorUsuario));
        await e.Almacen.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, Ct);
    }

    [Fact]
    public async Task Un_archivo_que_nacio_desmarcado_por_el_analisis_queda_omitido_con_ese_motivo()
    {
        var e = Armar(yaCargados: [new DocumentoYaCargadoDto("soat", Guid.NewGuid(), "viejo.pdf", "user", false)]);
        var f = Archivo(e, motivo: CargaDocumentosMotivos.YaCargado);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Omitido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.YaCargado);
        e.Tramite.Attachments.Should().BeEmpty();
    }

    [Fact]
    public async Task AC_estado_cambio_a_radicado_el_item_falla_con_motivo_claro_y_el_resto_sigue()
    {
        // La foto aún dice «editable» (puede tener hasta 10 s), pero el trámite ya pasó a preparado: lo ataja el handler del trámite.
        var e = Armar(estadoTramite: TramiteEstado.Preparado);
        var f1 = Archivo(e, tipo: "soat");
        var f2 = Archivo(e, tipo: "rtm", nombre: "rtm.pdf");

        (await e.Adjuntar(f1)).Should().Be(AdjuntoArchivoDesenlace.Fallido);
        (await e.Adjuntar(f2)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f1).Should().BeEquivalentTo(new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Fallido, CargaDocumentosMotivos.EstadoNoEditable));
        e.Cierre(f2).Motivo.Should().Be(CargaDocumentosMotivos.EstadoNoEditable);
        e.Tramite.Attachments.Should().BeEmpty();
        await e.Almacen.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, Ct);
    }

    [Fact]
    public async Task Revalida_el_estado_editable_con_la_foto_fresca_antes_de_abrir_el_archivo()
    {
        var e = Armar(editable: false);
        var f = Archivo(e, incluir: true);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.EstadoNoEditable);
        e.Temporales.Lecturas.Should().BeEmpty("ni siquiera se descifra el archivo");
    }

    [Fact]
    public async Task AC_gate_FLITO_del_handler_del_tramite_queda_no_cargado_con_el_motivo_del_gate()
    {
        var e = Armar();
        // La foto no lo sabía: FLITO cargó el soat mientras se revisaba.
        e.Tramite.Attachments.Add(new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(), TenantId = Compania, ProcedureInstanceId = T1, Tipo = "soat", Filename = "flito.pdf", Mimetype = "application/pdf",
            SizeBytes = 5, Sha256 = "x", StoragePath = "x", Source = "user", Provider = "flito", UploadedAt = DateTimeOffset.UtcNow,
        });
        var f = Archivo(e);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.YaCargadoFlito);
        e.Tramite.Attachments.Should().ContainSingle(a => a.Filename == "flito.pdf");
    }

    [Fact]
    public async Task Lo_que_otra_persona_cargo_mientras_se_revisaba_no_se_reemplaza()
    {
        var e = Armar();
        e.Confirmacion.Vigentes.Add(new AdjuntoVigenteTramite(Guid.NewGuid(), "soat", "otro.pdf", 9, "user", null, DateTimeOffset.UtcNow, Otro));
        var f = Archivo(e);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.YaCargado);
        e.RepoTramite.DidNotReceive().RemoveAttachment(Arg.Any<ProcedureInstanceAttachment>());
    }

    [Fact]
    public async Task AC_FLITO_nunca_se_reemplaza_aunque_el_usuario_lo_haya_marcado()
    {
        var e = Armar(yaCargados: [new DocumentoYaCargadoDto("soat", Guid.NewGuid(), "flito.pdf", "user", true)]);
        e.Confirmacion.Vigentes.Add(new AdjuntoVigenteTramite(Guid.NewGuid(), "soat", "flito.pdf", 9, "user", "flito", DateTimeOffset.UtcNow, null));
        var f = Archivo(e, motivo: CargaDocumentosMotivos.YaCargadoFlito, incluir: true);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.YaCargadoFlito);
        e.Tramite.Attachments.Should().BeEmpty();
    }

    /// <summary>Un «ya cargado» del trámite de <paramref name="tipo"/>, en la foto y en lo vigente (y, si se pide, en el trámite real).</summary>
    private static ProcedureInstanceAttachment YaCargadoPor(Escenario e, string tipo, string nombre, Guid? usuario, string? provider = null, string source = "user")
    {
        var previo = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(), TenantId = Compania, ProcedureInstanceId = T1, Tipo = tipo, Filename = nombre, Mimetype = "application/pdf",
            SizeBytes = 5, Sha256 = "x", StoragePath = $"viejo/{nombre}", Source = source, Provider = provider, UploadedAt = DateTimeOffset.UtcNow,
            UploadedBy = usuario,
        };
        e.Tramite.Attachments.Add(previo);
        e.Confirmacion.Vigentes.Add(new AdjuntoVigenteTramite(previo.Id, tipo, nombre, 5, source, provider, previo.UploadedAt, usuario));
        return previo;
    }

    [Fact]
    public async Task AC_reemplazo_explicito_reemplaza_por_el_camino_del_tramite_con_bitacora()
    {
        var e = Armar(yaCargados: [new DocumentoYaCargadoDto("soat", Guid.NewGuid(), "viejo.pdf", "user", false)]);
        var previo = YaCargadoPor(e, "soat", "viejo.pdf", Otro);
        var f = Archivo(e, motivo: CargaDocumentosMotivos.YaCargado, incluir: true);
        f.DecisionReplace = true;

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        var nuevo = e.Tramite.Attachments.Should().ContainSingle().Subject;
        nuevo.Should().NotBeSameAs(previo);
        nuevo.Filename.Should().Be("soat.pdf");
        nuevo.UploadedBy.Should().Be(Dueno);
        e.RepoTramite.Received(1).RemoveAttachment(previo);
        // Bitácora del reemplazo y un solo guardado del trámite (mismo camino que la carga individual).
        await e.RepoTramite.Received(1).AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
        await e.RepoTramite.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        e.Cierre(f).Should().BeEquivalentTo(new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Adjuntado, null, nuevo.Id));
    }

    [Fact]
    public async Task AC_sin_marca_de_reemplazo_no_reemplaza_y_dice_ya_cargado()
    {
        var e = Armar(yaCargados: [new DocumentoYaCargadoDto("soat", Guid.NewGuid(), "viejo.pdf", "user", false)]);
        var previo = YaCargadoPor(e, "soat", "viejo.pdf", Otro);
        // Incluido a mano pero sin marcar «reemplazar»: no basta.
        var f = Archivo(e, motivo: CargaDocumentosMotivos.YaCargado, incluir: true);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.YaCargado);
        e.Tramite.Attachments.Should().ContainSingle().Which.Should().BeSameAs(previo);
        e.RepoTramite.DidNotReceive().RemoveAttachment(Arg.Any<ProcedureInstanceAttachment>());
        await e.Almacen.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, Ct);
    }

    [Fact]
    public async Task AC_gana_quien_carga_primero_FLITO_no_se_reemplaza_aunque_este_marcado_para_reemplazar()
    {
        var e = Armar();
        // La foto no lo sabía: FLITO cargó el soat mientras se revisaba y la persona había marcado reemplazar.
        var flito = YaCargadoPor(e, "soat", "flito.pdf", null, provider: "flito");
        var f = Archivo(e, motivo: CargaDocumentosMotivos.YaCargado, incluir: true);
        f.DecisionReplace = true;

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.YaCargadoFlito);
        e.Tramite.Attachments.Should().ContainSingle().Which.Should().BeSameAs(flito);
        e.RepoTramite.DidNotReceive().RemoveAttachment(Arg.Any<ProcedureInstanceAttachment>());
    }

    [Fact]
    public async Task AC_carrera_con_otra_persona_sin_marca_de_reemplazo_no_pisa_lo_que_cargo()
    {
        // Al revisar no había conflicto (marcado por defecto); otra persona cargó el soat antes de confirmar.
        var e = Armar();
        var deOtro = YaCargadoPor(e, "soat", "otro.pdf", Otro);
        var f = Archivo(e);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.YaCargado);
        e.Tramite.Attachments.Should().ContainSingle().Which.Should().BeSameAs(deOtro);
    }

    [Fact]
    public async Task AC_carrera_con_otra_persona_y_marca_explicita_reemplaza_lo_vigente_al_confirmar()
    {
        // La persona marcó reemplazar sobre un «ya cargado»; antes de confirmar otra persona lo volvió a cargar: se reemplaza lo vigente.
        var e = Armar(yaCargados: [new DocumentoYaCargadoDto("soat", Guid.NewGuid(), "viejo.pdf", "user", false)]);
        var deOtro = YaCargadoPor(e, "soat", "mas-nuevo.pdf", Otro);
        var f = Archivo(e, motivo: CargaDocumentosMotivos.YaCargado, incluir: true);
        f.DecisionReplace = true;

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Tramite.Attachments.Should().ContainSingle().Which.Filename.Should().Be("soat.pdf");
        e.RepoTramite.Received(1).RemoveAttachment(deOtro);
    }

    [Fact]
    public async Task Marca_de_reemplazo_cuando_el_ya_cargado_desaparecio_simplemente_agrega()
    {
        var e = Armar();
        var f = Archivo(e, motivo: CargaDocumentosMotivos.YaCargado, incluir: true);
        f.DecisionReplace = true;

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Tramite.Attachments.Should().ContainSingle();
        e.RepoTramite.DidNotReceive().RemoveAttachment(Arg.Any<ProcedureInstanceAttachment>());
    }

    [Fact]
    public async Task AC_bolsas_y_tipos_multiples_se_agregan_aunque_vengan_marcadas_para_reemplazar()
    {
        // «anexos_generales» pasa por el validador del catálogo (BD) y se cubre en la prueba de integración.
        const string bolsa = "otro";
        var e = Armar();
        var existente = YaCargadoPor(e, bolsa, "viejo.pdf", Otro);
        var f = Archivo(e, tipo: bolsa, nombre: "nuevo.pdf", incluir: true);
        f.DecisionReplace = true;

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Tramite.Attachments.Should().HaveCount(2).And.Contain(existente);
        e.RepoTramite.DidNotReceive().RemoveAttachment(Arg.Any<ProcedureInstanceAttachment>());
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(true, false, CargaDocumentosMotivos.YaCargado)]
    [InlineData(true, true, null)]
    public void ResolverYaCargado_decide_con_lo_vigente_y_la_marca(bool hayVigente, bool marcado, string? esperado)
    {
        var vigentes = hayVigente
            ? new List<AdjuntoVigenteTramite> { new(Guid.NewGuid(), "soat", "a.pdf", 1, "user", null, DateTimeOffset.UtcNow, Otro) }
            : [];

        AdjuntarArchivoCargaDocumentosHandler.ResolverYaCargado("soat", vigentes, marcado).Should().Be(esperado);
    }

    [Theory]
    [InlineData("otro")]
    [InlineData("anexos_generales")]
    public void ResolverYaCargado_las_bolsas_nunca_hacen_conflicto(string bolsa)
    {
        List<AdjuntoVigenteTramite> vigentes = [new(Guid.NewGuid(), bolsa, "a.pdf", 1, "user", "flito", DateTimeOffset.UtcNow, Otro)];

        AdjuntarArchivoCargaDocumentosHandler.ResolverYaCargado(bolsa, vigentes, reemplazoMarcado: false).Should().BeNull();
        AdjuntarArchivoCargaDocumentosHandler.ResolverYaCargado(bolsa, vigentes, reemplazoMarcado: true).Should().BeNull();
    }

    [Fact]
    public void ResolverYaCargado_FLITO_gana_siempre_incluso_con_marca()
    {
        List<AdjuntoVigenteTramite> vigentes = [new(Guid.NewGuid(), "soat", "a.pdf", 1, "user", "flito", DateTimeOffset.UtcNow, null)];

        AdjuntarArchivoCargaDocumentosHandler.ResolverYaCargado("soat", vigentes, reemplazoMarcado: true)
            .Should().Be(CargaDocumentosMotivos.YaCargadoFlito);
    }

    [Fact]
    public async Task AC_prenda_sin_decision_no_se_adjunta_aunque_este_marcada()
    {
        var e = Armar(prendas: 0, faltantes: [Faltante("prenda_solicitud", cargable: false)]);
        var f = Archivo(e, tipo: "prenda_solicitud", nombre: "prenda.pdf", incluir: true);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.PrendaSinDecision);
        e.Tramite.Attachments.Should().BeEmpty();
    }

    [Fact]
    public async Task AC_tramite_que_el_dueno_ya_no_ve_no_se_adjunta_y_el_motivo_no_revela_su_existencia()
    {
        var e = Armar(acceso: false);
        var f = Archivo(e);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Fallido);

        e.Cierre(f).Motivo.Should().Be(CargaDocumentosMotivos.TramiteNoDisponible);
        e.Tramite.Attachments.Should().BeEmpty();
        await e.RepoTramite.DidNotReceiveWithAnyArgs().GetByIdWithAttachmentsAsync(default, default, Ct);
    }

    [Fact]
    public async Task Un_reintento_reconoce_el_adjunto_que_dejo_el_intento_anterior_y_no_duplica()
    {
        var e = Armar();
        var previoId = Guid.NewGuid();
        // El intento anterior creó el adjunto (después de confirmar) pero murió antes de cerrar el archivo.
        e.Confirmacion.Vigentes.Add(new AdjuntoVigenteTramite(
            previoId, "soat", "soat.pdf", 1000, "user", null, e.Lote.ConfirmedAt!.Value.AddSeconds(5), Dueno));
        var f = Archivo(e, intentos: 2);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Cierre(f).AdjuntoId.Should().Be(previoId);
        e.Tramite.Attachments.Should().BeEmpty("no se vuelve a subir");
        await e.Almacen.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, Ct);
    }

    [Fact]
    public async Task Un_reintento_manual_con_intentos_en_cero_reconoce_el_adjunto_del_fallo_anterior_y_no_duplica()
    {
        var e = Armar();
        var previoId = Guid.NewGuid();
        e.Confirmacion.Vigentes.Add(new AdjuntoVigenteTramite(
            previoId, "soat", "soat.pdf", 1000, "user", null, e.Lote.ConfirmedAt!.Value.AddSeconds(5), Dueno));
        // Reintento manual (AC «Fallo parcial»): vuelve a pendiente con intentos 0 y conserva el motivo técnico del fallo.
        var f = Archivo(e, intentos: 1);
        f.ConfirmReasonCode = CargaDocumentosMotivos.ErrorAlmacenamiento;

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Cierre(f).AdjuntoId.Should().Be(previoId);
        e.Tramite.Attachments.Should().BeEmpty("no se vuelve a subir");
        await e.Almacen.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, Ct);
    }

    [Fact]
    public async Task Un_reintento_manual_sin_adjunto_previo_adjunta_normalmente()
    {
        var e = Armar();
        var f = Archivo(e, intentos: 1);
        f.ConfirmReasonCode = CargaDocumentosMotivos.ErrorAlmacenamiento;

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Tramite.Attachments.Should().ContainSingle(a => a.Tipo == "soat");
    }

    [Fact]
    public async Task Dos_archivos_iguales_en_la_primera_ejecucion_no_se_toman_por_reintento()
    {
        var e = Armar();
        // Bolsa «otro»: dos archivos del mismo nombre y tamaño son dos adjuntos.
        e.Confirmacion.Vigentes.Add(new AdjuntoVigenteTramite(
            Guid.NewGuid(), "otro", "otro.pdf", 1000, "user", null, e.Lote.ConfirmedAt!.Value.AddSeconds(5), Dueno));
        var f = Archivo(e, tipo: "otro", nombre: "otro.pdf", intentos: 1);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Tramite.Attachments.Should().ContainSingle(a => a.Tipo == "otro");
    }

    [Fact]
    public async Task AC_bolsas_se_agregan_sin_reemplazar_y_sin_conflicto()
    {
        var e = Armar();
        var existente = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(), TenantId = Compania, ProcedureInstanceId = T1, Tipo = "otro", Filename = "viejo.pdf", Mimetype = "application/pdf",
            SizeBytes = 5, Sha256 = "x", StoragePath = "x", Source = "user", UploadedAt = DateTimeOffset.UtcNow,
        };
        e.Tramite.Attachments.Add(existente);
        e.Confirmacion.Vigentes.Add(new AdjuntoVigenteTramite(existente.Id, "otro", "viejo.pdf", 5, "user", null, DateTimeOffset.UtcNow, null));
        var f = Archivo(e, tipo: "otro", nombre: "nuevo.pdf");

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Adjuntado);

        e.Tramite.Attachments.Should().HaveCount(2).And.Contain(existente);
    }

    [Fact]
    public async Task AC_fallo_de_almacenamiento_se_propaga_para_que_el_procesador_reintente_y_no_cierra_el_archivo()
    {
        var e = Armar();
        e.Almacen.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns<StoredFile>(_ => throw new IOException("bucket caído"));
        var f = Archivo(e);

        var accion = () => e.Adjuntar(f);

        await accion.Should().ThrowAsync<IOException>();
        e.Confirmacion.Guardados.Should().BeEmpty("el archivo sigue pendiente: se puede reintentar");
        e.Tramite.Attachments.Should().BeEmpty();
    }

    [Fact]
    public async Task Archivo_danado_o_ausente_es_un_resultado_del_archivo_no_un_fallo_tecnico()
    {
        var e = Armar();
        var danado = Archivo(e, tipo: "soat");
        e.Temporales.Danados.Add(danado.Id);
        var ausente = Archivo(e, tipo: "rtm", nombre: "rtm.pdf");
        e.Temporales.Contenido.Remove(ausente.Id);

        await e.Adjuntar(danado);
        await e.Adjuntar(ausente);

        e.Cierre(danado).Motivo.Should().Be(CargaDocumentosMotivos.ArchivoCorrupto);
        e.Cierre(ausente).Motivo.Should().Be(CargaDocumentosMotivos.ArchivoNoEncontrado);
        e.Tramite.Attachments.Should().BeEmpty();
    }

    [Fact]
    public async Task Un_archivo_ya_cerrado_por_otra_ejecucion_no_se_aplica_dos_veces()
    {
        var e = Armar();
        var f = Archivo(e, incluir: false);

        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.Omitido);
        (await e.Adjuntar(f)).Should().Be(AdjuntoArchivoDesenlace.NoAplicado);

        e.Confirmacion.Guardados.Should().ContainSingle();
    }

    [Theory]
    [InlineData("not_draft", CargaDocumentosMotivos.EstadoNoEditable)]
    [InlineData("not_found", CargaDocumentosMotivos.TramiteNoDisponible)]
    [InlineData("invalid_tipo", CargaDocumentosMotivos.TipoNoCargable)]
    [InlineData("invalid_mime", CargaDocumentosMotivos.TipoNoCargable)]
    [InlineData("file_too_large", CargaDocumentosMotivos.TipoNoCargable)]
    [InlineData("algo_raro", CargaDocumentosMotivos.ErrorTecnico)]
    [InlineData(null, CargaDocumentosMotivos.ErrorTecnico)]
    public void Errores_del_handler_del_tramite_se_traducen_a_motivos_del_catalogo(string? error, string esperado) =>
        AdjuntarArchivoCargaDocumentosHandler.MotivoDe(error).Should().Be(esperado);

    [Fact]
    public void El_gate_FLITO_del_tramite_se_traduce_a_ya_cargado_flito() =>
        AdjuntarArchivoCargaDocumentosHandler.MotivoDe(ExternalAttachmentRules.BlockedCode).Should().Be(CargaDocumentosMotivos.YaCargadoFlito);

    // ── Confirmar ───────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class EscenarioConfirmar
    {
        public required RepositorioLoteFalso Lotes { get; init; }
        public required ConfirmacionRepoFalso Confirmacion { get; init; }
        public required CargaDocumentosBatch Lote { get; init; }
        public required List<CargaDocumentosFile> Archivos { get; init; }

        public ConfirmarLoteCargaDocumentosHandler Handler() => new(
            Lotes,
            new RevisionLista(Archivos),
            new ContextoLoteFalso(new CargaDocumentosContextoLote(Lote.Id, new Dictionary<Guid, TramiteContextoLote>
            {
                [T1] = new(new ProcedureInstanceRef(T1, Compania, "FT1-0000101", "ABC123"), true, [Faltante("soat"), Faltante("rtm")], [], 0),
            })),
            Confirmacion,
            new GetLoteCargaDocumentosHandler(Lotes, new OcrSwitchFalso(), Confirmacion));
    }

    private sealed class RevisionLista(List<CargaDocumentosFile> archivos) : ICargaDocumentosRevisionRepository
    {
        public Task<IReadOnlyList<CargaDocumentosFile>> ObtenerArchivosAsync(Guid loteId, Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CargaDocumentosFile>>([.. archivos]);

        public Task<GuardarDecisionesEstado> GuardarDecisionesAsync(
            Guid loteId, Guid tenantId, Guid principalKey, IReadOnlyList<DecisionArchivoAplicar> decisiones, DateTimeOffset ahora, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static EscenarioConfirmar ArmarConfirmar(
        string estado = CargaDocumentosLoteEstado.ListoRevision, string modo = CargaDocumentosConfirmacion.Manual, int marcados = 2)
    {
        var lote = new CargaDocumentosBatch
        {
            Id = Guid.Parse("15004000-0000-4000-8000-000000000002"),
            TenantId = Compania,
            PrincipalKey = Dueno,
            RequestedByUserId = Dueno,
            Status = estado,
            ConfirmationMode = modo,
            TotalTramites = 1,
        };
        var lotes = new RepositorioLoteFalso();
        lotes.Lotes.Add(lote);
        var archivos = new List<CargaDocumentosFile>();
        for (var i = 0; i < marcados; i++)
            archivos.Add(new CargaDocumentosFile
            {
                Id = Guid.NewGuid(), TenantId = Compania, BatchId = lote.Id, OriginalName = $"f{i}.pdf", Mimetype = "application/pdf", SizeBytes = 10,
                TargetInstanceId = T1, ProposedDocTipo = i == 0 ? "soat" : "rtm", AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado,
            });
        return new EscenarioConfirmar { Lotes = lotes, Confirmacion = new ConfirmacionRepoFalso(), Lote = lote, Archivos = archivos };
    }

    private static CargaDocumentosPrincipal Principal(Guid? usuario = null) =>
        CargaDocumentosPrincipal.DeUsuario(usuario ?? Dueno, CargaDocumentosPerfil.Gestor, Compania);

    [Fact]
    public async Task AC_confirmar_con_marcados_encola_el_adjuntado_con_los_conteos()
    {
        var e = ArmarConfirmar();

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Ok.Should().BeTrue();
        e.Confirmacion.Confirmaciones.Should().Equal(2);
    }

    [Fact]
    public async Task Confirmar_solo_cuenta_lo_marcado()
    {
        var e = ArmarConfirmar();
        e.Archivos[1].DecisionInclude = false;

        await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        e.Confirmacion.Confirmaciones.Should().Equal(1);
    }

    [Fact]
    public async Task Nada_marcado_es_un_error_claro_y_no_cambia_el_lote()
    {
        var e = ArmarConfirmar();
        e.Archivos.ForEach(a => a.DecisionInclude = false);

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.SinDocumentosMarcados);
        e.Confirmacion.Confirmaciones.Should().BeEmpty();
    }

    [Fact]
    public async Task AC_modo_automatico_se_rechaza_con_mensaje_claro()
    {
        var e = ArmarConfirmar(modo: CargaDocumentosConfirmacion.AutomaticaPorRegla);

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ConfirmacionAutomaticaNoHabilitada);
        e.Confirmacion.Confirmaciones.Should().BeEmpty();
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Analizando, CargaDocumentosErrores.LoteNoListo)]
    [InlineData(CargaDocumentosLoteEstado.EnCola, CargaDocumentosErrores.LoteNoListo)]
    [InlineData(CargaDocumentosLoteEstado.Cancelado, CargaDocumentosErrores.LoteNoListo)]
    [InlineData(CargaDocumentosLoteEstado.Fallido, CargaDocumentosErrores.LoteNoListo)]
    [InlineData(CargaDocumentosLoteEstado.Expirado, CargaDocumentosErrores.LoteExpirado)]
    public async Task Solo_se_confirma_desde_listo_revision(string estado, string codigo)
    {
        var e = ArmarConfirmar(estado);

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Error!.Codigo.Should().Be(codigo);
        e.Confirmacion.Confirmaciones.Should().BeEmpty();
    }

    [Fact]
    public async Task Un_lote_ajeno_o_inexistente_responde_no_encontrado()
    {
        var e = ArmarConfirmar();

        (await e.Handler().HandleAsync(Principal(Otro), e.Lote.Id, Ct)).Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
        (await e.Handler().HandleAsync(Principal(), Guid.NewGuid(), Ct)).Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
        (await e.Handler().HandleAsync(Principal() with { TenantId = null }, e.Lote.Id, Ct)).Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
        e.Confirmacion.Confirmaciones.Should().BeEmpty();
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Confirmando)]
    [InlineData(CargaDocumentosLoteEstado.Completado)]
    [InlineData(CargaDocumentosLoteEstado.CompletadoParcial)]
    public async Task AC_idempotencia_confirmar_de_nuevo_devuelve_el_mismo_lote_sin_encolar_otra_vez(string estado)
    {
        var e = ArmarConfirmar(estado);
        e.Confirmacion.Avance = new AvanceConfirmacionLote(3, 1, 0);
        e.Lote.ConfirmedAt = DateTimeOffset.UtcNow;

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Ok.Should().BeTrue();
        r.Valor!.Estado.Should().Be(estado);
        r.Valor.Avance.ArchivosAdjuntados.Should().Be(3);
        r.Valor.Avance.ArchivosNoCargados.Should().Be(1);
        e.Confirmacion.Confirmaciones.Should().BeEmpty();
    }

    [Fact]
    public async Task La_carrera_de_dos_confirmaciones_devuelve_el_lote_sin_error()
    {
        var e = ArmarConfirmar();
        e.Confirmacion.Estado = ConfirmarLoteEstado.YaConfirmado;

        (await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct)).Ok.Should().BeTrue();
    }

    [Theory]
    [InlineData(ConfirmarLoteEstado.NoEncontrado, CargaDocumentosErrores.LoteNoEncontrado)]
    [InlineData(ConfirmarLoteEstado.NoListo, CargaDocumentosErrores.LoteNoListo)]
    [InlineData(ConfirmarLoteEstado.Expirado, CargaDocumentosErrores.LoteExpirado)]
    public async Task El_estado_del_repositorio_bajo_el_lock_manda(ConfirmarLoteEstado estado, string codigo)
    {
        var e = ArmarConfirmar();
        e.Confirmacion.Estado = estado;

        (await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct)).Error!.Codigo.Should().Be(codigo);
    }

    [Fact]
    public void El_avance_de_confirmacion_usa_el_contador_del_lote_o_el_conteo_agregado()
    {
        var lote = new CargaDocumentosBatch { Id = Guid.NewGuid(), ConfirmedCount = 4, FilesCount = 6 };

        LoteCargaDocumentosDto.Desde(lote, CargaDocumentosSettings.Default, 200).Avance.ArchivosAdjuntados.Should().Be(4);
        LoteCargaDocumentosDto.Desde(lote, CargaDocumentosSettings.Default, 200, new AvanceConfirmacionLote(5, 1, 0))
            .Avance.Should().Match<AvanceLoteCargaDocumentosDto>(a => a.ArchivosAdjuntados == 5 && a.ArchivosNoCargados == 1 && a.ArchivosPorConfirmar == 0);
    }
}

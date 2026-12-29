using System.Text;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15315 — el PDF que Operaciones carga en «Gestionar consolidado» también es el que ve el organismo (OT):
/// la carga escribe los dos consolidados, el generador del maestro no lo pisa y solo una acción explícita del
/// admin lo descarta. Generadores y handlers REALES sobre repositorio sustituto y storage en memoria.
/// <para>Uso de ejemplo:
/// <c>await Cargar(); (await VerComoOt(force: true)).Should().Be(PdfManual);</c></para>
/// </summary>
public sealed class ConsolidadoManualOtTests
{
    private const string PdfManual = "%PDF-cargado-por-operaciones";

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IMaestroRadicadoLookup _radicado = Substitute.For<IMaestroRadicadoLookup>();
    private readonly IConsolidadoMaestroPrecedenciaProvider _precedencia = Substitute.For<IConsolidadoMaestroPrecedenciaProvider>();
    private readonly MemStorage _storage = new();
    private readonly FakeMerger _merger = new();
    private readonly ProcedureInstance _instance;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ConsolidadoManualOtTests()
    {
        _instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            ProcedureTypeId = Guid.NewGuid(),
            TransitOfficeId = Guid.NewGuid(),
            ReferenceNumber = "FT1-0009999",
            Plate = "ABC123",
            Status = TramiteEstado.Entregado,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Adjuntar("fur");
        Adjuntar("factura");
        _repo.GetByIdWithAttachmentsAsync(_instance.Id, _instance.TenantId, Arg.Any<CancellationToken>()).Returns(_instance);
        _repo.GetByIdWithChecklistGraphAsync(_instance.Id, _instance.TenantId, Arg.Any<CancellationToken>()).Returns(_instance);
        _radicado.AttachmentRadicadoAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _radicado.AttachmentsProtegidosAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid>());
        _precedencia.ResolverAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<string>)[]);
    }

    // ── El OT ve el PDF cargado ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cargar_ElOtVeElPdfCargado_ConYSinForce(bool force)
    {
        var generadoAntes = Adjuntar("consolidado_maestro");
        _instance.ConsolidadoMaestroVigente = true;

        await Cargar();

        (await VerComoOt(force)).Should().Be(PdfManual);
        _instance.Attachments.Should().NotContain(generadoAntes, "el maestro que armó FLIT se sustituye");
    }

    [Fact]
    public async Task Cargar_YLuegoCambiaElExpediente_ElOtSigueViendoElPdfCargado()
    {
        await Cargar();
        _instance.InvalidarConsolidados();
        _instance.ExpedienteActualizadoEn = DateTimeOffset.UtcNow.AddMinutes(1);

        (await VerComoOt(force: false)).Should().Be(PdfManual);
    }

    [Fact]
    public async Task Cargar_GuardaLosDosConsolidadosDelUsuario_EnUnSoloGuardado_CadaUnoConSuBinario()
    {
        var antes = DateTimeOffset.UtcNow;

        var cargado = await Cargar();

        var gestor = _instance.Attachments.Single(a => a.Tipo == "consolidado");
        var ot = _instance.Attachments.Single(a => a.Tipo == "consolidado_maestro");
        cargado.AttachmentId.Should().Be(gestor.Id);
        cargado.Avisos.Should().BeEmpty();
        gestor.Source.Should().Be("user");
        ot.Source.Should().Be("user");
        gestor.StoragePath.Should().NotBe(ot.StoragePath);
        Contenido(gestor).Should().Be(PdfManual);
        Contenido(ot).Should().Be(PdfManual);
        gestor.Filename.Should().Be("consolidado-corregido.pdf");
        ot.Filename.Should().Be("consolidado_maestro_FT1-0009999_ABC123.pdf");
        _instance.ConsolidadoWizardVigente.Should().BeTrue();
        _instance.ConsolidadoMaestroVigente.Should().BeTrue();
        _instance.ConsolidadoMaestroGeneradoEn.Should().Be(ot.UploadedAt).And.BeOnOrAfter(antes);
        await _repo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        // Id ya asignado: sin el Add explícito EF no inserta la fila.
        _repo.Received(1).Add(gestor);
        _repo.Received(1).Add(ot);
        await _repo.Received(1).AddEventAsync(
            Arg.Is<ProcedureInstanceEvent>(e => e.Tipo == "consolidado_cargado_admin"
                && e.Payload!.Contains(gestor.Id.ToString()) && e.Payload.Contains(ot.Id.ToString())),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(TramiteEstado.Aprobado)]
    [InlineData(TramiteEstado.Anulado)]
    [InlineData(TramiteEstado.Revocado)]
    public async Task Cargar_EnUnTramiteCerrado_ElOtTambienLoVe(string estado)
    {
        // Acordado en el bug: en estados finales Operaciones puede cargar y el OT ve ese PDF (salvo migrados de V1).
        Adjuntar("consolidado_maestro");
        _instance.Status = estado;

        await Cargar();

        (await VerComoOt(force: true)).Should().Be(PdfManual);
    }

    [Theory]
    [InlineData("consolidado_maestro", false)]
    [InlineData("consolidado_maestro", true)]
    [InlineData("consolidado", false)]
    [InlineData("consolidado", true)]
    public async Task Cargar_MientrasOtroRegeneraElFur_NoPisaElPdfRecienCargado(string generador, bool force)
    {
        Adjuntar("consolidado");
        Adjuntar("consolidado_maestro");
        _instance.ExpedienteActualizadoEn = DateTimeOffset.UtcNow; // FUR anterior al último cambio
        var hotDocs = Substitute.For<IExpedienteHotDocumentsRegenerator>();
        hotDocs.RegenerateHotDocumentsAsync(_instance.Id, _instance.TenantId, Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await Cargar();
                return (string?)null;
            });

        var (result, error) = generador == "consolidado"
            ? await new GenerarConsolidadoHandler(_repo, _merger, _storage, hotDocsRegenerator: hotDocs)
                .HandleAsync(_instance.Id, _instance.TenantId, userId: null, force, Ct)
            : await new GenerarConsolidadoMaestroHandler(_repo, _merger, _storage, maestroRadicado: _radicado, hotDocsRegenerator: hotDocs)
                .HandleAsync(_instance.Id, _instance.TenantId, matrizPrecedencia: null, force: force, ct: Ct);

        error.Should().BeNull();
        await hotDocs.Received(1).RegenerateHotDocumentsAsync(_instance.Id, _instance.TenantId, Arg.Any<CancellationToken>());
        result!.Regenerado.Should().BeFalse();
        foreach (var tipo in new[] { "consolidado", "consolidado_maestro" })
            Contenido(_instance.Attachments.Single(a => a.Tipo == tipo)).Should().Be(PdfManual, tipo);
    }

    [Fact]
    public async Task Cargar_LuegoSeAsignaPlaca_ElOtLoRecibeConLaPlacaActual()
    {
        _instance.Plate = null;
        await Cargar();
        _instance.Plate = "XYZ987";

        var (result, _) = await Maestro().HandleRespetandoRadicacionAsync(
            _instance.Id, _instance.TenantId, matrizPrecedencia: null, force: false, Ct);

        result!.Document.Filename.Should().Be("consolidado_maestro_FT1-0009999_XYZ987.pdf");
    }

    [Fact]
    public async Task Cargar_ElCanalQuipuxRadicaElPdfCargado()
    {
        await Cargar();
        _instance.InvalidarConsolidados();

        // Misma llamada que QuipuxConsolidadoMaestroAdapter.
        var (result, error) = await Maestro().HandleAsync(_instance.Id, _instance.TenantId, matrizPrecedencia: null, ct: Ct);

        error.Should().BeNull();
        result!.Regenerado.Should().BeFalse();
        Contenido(_instance.Attachments.Single(a => a.Id == result.Document.AttachmentId)).Should().Be(PdfManual);
    }

    [Fact]
    public async Task Cargar_DosVeces_QuedaElUltimoPdf_SinFilasNiBinariosSobrantes()
    {
        await Cargar();
        var primeros = _storage.Saved.ToList();

        await Cargar();

        _instance.Attachments.Where(a => a.Tipo.StartsWith("consolidado", StringComparison.Ordinal)).Should().HaveCount(2);
        _storage.Deleted.Should().BeEquivalentTo(primeros);
    }

    // ── Quipux ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cargar_ConElMaestroRadicadoEnQuipux_NoLoToca_YAvisa()
    {
        var radicado = Adjuntar("consolidado_maestro");
        Radicar(radicado);

        var cargado = await Cargar();

        cargado.Avisos.Should().ContainSingle().Which.Codigo.Should().Be("maestro_radicado_conservado");
        _instance.Attachments.Where(a => a.Tipo == "consolidado_maestro").Should().Equal(radicado);
        _instance.Attachments.Single(a => a.Tipo == "consolidado").Source.Should().Be("user");
        _instance.ConsolidadoMaestroVigente.Should().BeFalse("la marca del maestro no cambia");
        _storage.Deleted.Should().BeEmpty();
        (await VerComoOt(force: true)).Should().Be("%PDF-consolidado_maestro");
    }

    [Fact]
    public async Task Cargar_ConUnaRadicacionEnCurso_ConservaEseAdjunto_YElOtVeElCargado()
    {
        var enCurso = Adjuntar("consolidado_maestro");
        _radicado.AttachmentsProtegidosAsync(_instance.TenantId, _instance.Id, Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid> { enCurso.Id });

        _radicado.HayRadicacionEnCursoAsync(_instance.TenantId, _instance.Id, Arg.Any<CancellationToken>()).Returns(true);

        var cargado = await Cargar();

        cargado.Avisos.Should().ContainSingle().Which.Codigo.Should().Be("maestro_radicacion_en_curso",
            "si ese envío se completa, el OT pasa a ver el expediente radicado");
        _instance.Attachments.Should().Contain(enCurso, "Quipux puede estar recibiéndolo");
        _storage.Files.Should().ContainKey(enCurso.StoragePath);
        (await VerComoOt(force: false)).Should().Be(PdfManual);
    }

    // ── Fallos: o quedan los dos, o ninguno ─────────────────────────────────────────────────────

    [Fact]
    public async Task Cargar_FallaLaSubidaDelDelOt_NoCambiaNada_NiDejaHuerfanos()
    {
        var gestorAntes = Adjuntar("consolidado");
        var otAntes = Adjuntar("consolidado_maestro");
        _storage.FallarTipo = "consolidado_maestro";

        var accion = () => Cargar();

        await accion.Should().ThrowAsync<IOException>();
        _instance.Attachments.Should().Contain([gestorAntes, otAntes]);
        _storage.Deleted.Should().Equal(_storage.Saved);
        _instance.ConsolidadoWizardVigente.Should().BeFalse();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cargar_FallaElGuardado_ConservaLosDosAnteriores_YBorraLosDosNuevos()
    {
        var gestorAntes = Adjuntar("consolidado");
        var otAntes = Adjuntar("consolidado_maestro");
        _repo.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("db caída"));

        var accion = () => Cargar();

        await accion.Should().ThrowAsync<InvalidOperationException>();
        _instance.Attachments.Where(a => a.Tipo.StartsWith("consolidado", StringComparison.Ordinal))
            .Should().BeEquivalentTo([gestorAntes, otAntes]);
        _storage.Saved.Should().HaveCount(2);
        _storage.Deleted.Should().BeEquivalentTo(_storage.Saved);
        _instance.ConsolidadoWizardVigente.Should().BeFalse();
        _instance.ConsolidadoMaestroVigente.Should().BeFalse();
    }

    // ── Limpiar: la acción explícita que lo descarta ────────────────────────────────────────────

    [Fact]
    public async Task Limpiar_TrasUnaCargaManual_ElGestorYElOtVuelvenAlDeFlit()
    {
        Adjuntar("soat");
        await Cargar();
        _precedencia.ResolverAsync(_instance.ProcedureTypeId, _instance.TransitOfficeId, Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<string>)["soat", "factura"]);

        var (result, error) = await Limpiar();

        error.Should().BeNull();
        result!.Avisos.Should().BeEmpty();
        _instance.Attachments.Single(a => a.Tipo == "consolidado").Source.Should().Be("system");
        _instance.Attachments.Single(a => a.Tipo == "consolidado_maestro").Source.Should().Be("system");
        (await VerComoOt(force: false)).Should().Be("%PDF-fur%PDF-soat%PDF-factura", "se rearma con el orden de la matriz del OT");
    }

    [Fact]
    public async Task Limpiar_SinConfirmarQueSeDescarta_NoTocaElPdfCargado()
    {
        await Cargar();
        var antes = _instance.Attachments.ToList();
        _repo.ClearReceivedCalls();

        var (result, error) = await Limpiar(descartarManual: false);

        error.Should().Be("consolidado_manual_sin_confirmar");
        result.Should().BeNull();
        _instance.Attachments.Should().Equal(antes);
        (await VerComoOt(force: true)).Should().Be(PdfManual);
        await _repo.DidNotReceive().AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Limpiar_SiCarganOtroPdfAntesDeRearmarElDelOt_NoLoDescarta()
    {
        await Cargar();
        _repo.AddEventAsync(Arg.Is<ProcedureInstanceEvent>(e => e.Tipo == "consolidado_limpiado_admin"), Arg.Any<CancellationToken>())
            .Returns(async _ => { await Cargar(); });

        var (result, error) = await Limpiar();

        error.Should().BeNull();
        result!.Avisos.Should().BeEmpty();
        (await VerComoOt(force: true)).Should().Be(PdfManual);
    }

    [Fact]
    public async Task Limpiar_ConUnaRadicacionEnCurso_Avisa()
    {
        await Cargar();
        _radicado.HayRadicacionEnCursoAsync(_instance.TenantId, _instance.Id, Arg.Any<CancellationToken>()).Returns(true);

        var (result, error) = await Limpiar();

        error.Should().BeNull();
        result!.Avisos.Should().ContainSingle().Which.Codigo.Should().Be("maestro_radicacion_en_curso");
        _instance.Attachments.Single(a => a.Tipo == "consolidado_maestro").Source.Should().Be("system");
    }

    [Fact]
    public async Task Limpiar_ConMaestroDelSistema_NoLoRearmaAqui()
    {
        var delSistema = Adjuntar("consolidado_maestro");
        Adjuntar("consolidado", "user");

        var (result, error) = await Limpiar();

        error.Should().BeNull();
        result!.Avisos.Should().BeEmpty();
        _instance.Attachments.Should().Contain(delSistema, "queda invalidado y se rearma al abrirlo, como antes");
        _instance.ConsolidadoMaestroVigente.Should().BeFalse();
    }

    [Fact]
    public async Task Limpiar_SiFallaElDelOt_Avisa_YRepetirLaAccionLoCompleta()
    {
        await Cargar();
        var mergerDelOt = new FakeMerger { Fallar = true };

        var (result, error) = await Limpiar(mergerDelOt);

        error.Should().BeNull("el del gestor ya se regeneró");
        result!.Avisos.Should().ContainSingle().Which.Codigo.Should().Be("maestro_fallo");
        _instance.Attachments.Single(a => a.Tipo == "consolidado").Source.Should().Be("system");
        (await VerComoOt(force: false)).Should().Be(PdfManual);

        (result, _) = await Limpiar();

        result!.Avisos.Should().BeEmpty();
        _instance.Attachments.Single(a => a.Tipo == "consolidado_maestro").Source.Should().Be("system");
    }

    [Fact]
    public async Task Limpiar_SiElDelOtDevuelveError_TambienAvisa()
    {
        await Cargar();
        // El maestro no encuentra los binarios de los documentos: error de negocio, no excepción.
        var (result, error) = await Limpiar(storageDelOt: new MemStorage());

        error.Should().BeNull();
        result!.Avisos.Should().ContainSingle().Which.Codigo.Should().Be("maestro_fallo");
        (await VerComoOt(force: false)).Should().Be(PdfManual);
    }

    [Fact]
    public async Task Limpiar_ConElPdfCargadoYaRadicado_ElOtLoConserva_YAvisa()
    {
        await Cargar();
        Radicar(_instance.Attachments.Single(a => a.Tipo == "consolidado_maestro"));

        var (result, error) = await Limpiar();

        error.Should().BeNull();
        result!.Avisos.Should().ContainSingle().Which.Codigo.Should().Be("maestro_radicado_conservado");
        _instance.Attachments.Single(a => a.Tipo == "consolidado").Source.Should().Be("system");
        (await VerComoOt(force: true)).Should().Be(PdfManual);
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────────────

    private GenerarConsolidadoMaestroHandler Maestro() => new(_repo, _merger, _storage, maestroRadicado: _radicado);

    private void Radicar(ProcedureInstanceAttachment maestro)
    {
        _radicado.AttachmentRadicadoAsync(_instance.TenantId, _instance.Id, Arg.Any<CancellationToken>())
            .Returns((Guid?)maestro.Id);
        _radicado.AttachmentsProtegidosAsync(_instance.TenantId, _instance.Id, Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid> { maestro.Id });
    }

    private Task<(LimpiarConsolidadoResult? Result, string? Error)> Limpiar(
        FakeMerger? mergerDelOt = null, MemStorage? storageDelOt = null, bool descartarManual = true) =>
        new LimpiarConsolidadoHandler(
                _repo,
                new GenerarConsolidadoHandler(_repo, _merger, _storage),
                new GenerarConsolidadoMaestroHandler(_repo, mergerDelOt ?? _merger, storageDelOt ?? _storage, maestroRadicado: _radicado),
                _precedencia,
                maestroRadicado: _radicado)
            .HandleAsync(_instance.Id, _instance.TenantId, Guid.NewGuid(), descartarManual, Ct);

    private async Task<ConsolidadoCargadoDto> Cargar()
    {
        var (result, error) = await new CargarConsolidadoExternoHandler(_repo, _storage, maestroRadicado: _radicado)
            .HandleAsync(_instance.Id, _instance.TenantId, Pdf(), Guid.NewGuid(), Ct);
        error.Should().BeNull();
        return result!;
    }

    /// <summary>Contenido del PDF que abre el OT con «Ver consolidado» (POST consolidado-maestro).</summary>
    private async Task<string> VerComoOt(bool force)
    {
        var (result, error) = await Maestro().HandleRespetandoRadicacionAsync(
            _instance.Id, _instance.TenantId, matrizPrecedencia: null, force, Ct);
        error.Should().BeNull();
        return Contenido(_instance.Attachments.Single(a => a.Id == result!.Document.AttachmentId));
    }

    private string Contenido(ProcedureInstanceAttachment adjunto) => Encoding.UTF8.GetString(_storage.Files[adjunto.StoragePath]);

    private static CargarConsolidadoExternoInput Pdf()
    {
        var bytes = Encoding.UTF8.GetBytes(PdfManual);
        return new CargarConsolidadoExternoInput("consolidado-corregido.pdf", "application/pdf", bytes.Length, new MemoryStream(bytes));
    }

    private ProcedureInstanceAttachment Adjuntar(string tipo, string source = "system")
    {
        var path = $"{_instance.Id:D}/{tipo}-{Guid.NewGuid():N}";
        _storage.Files[path] = Encoding.UTF8.GetBytes($"%PDF-{tipo}");
        var adjunto = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = _instance.TenantId,
            ProcedureInstanceId = _instance.Id,
            Tipo = tipo,
            Filename = $"{tipo}.pdf",
            Mimetype = "application/pdf",
            SizeBytes = 10,
            Sha256 = $"sha-{tipo}",
            StoragePath = path,
            Source = source,
            UploadedAt = DateTimeOffset.UtcNow.AddHours(-1),
        };
        _instance.Attachments.Add(adjunto);
        return adjunto;
    }

    private sealed class FakeMerger : IExpedienteConsolidadoMerger
    {
        public bool Fallar { get; set; }

        public byte[] NormalizeToPdf(byte[] content, string mimetype) => content;

        public byte[] Merge(IReadOnlyList<byte[]> pdfParts) => pdfParts.SelectMany(x => x).ToArray();

        public byte[] Compose(MergeRequest request) => Fallar
            ? throw new InvalidOperationException("compositor caído")
            : Merge(request.Parts.Select(p => p.Pdf).ToList());
    }

    private sealed class MemStorage : IAttachmentStorage
    {
        public List<string> Saved { get; } = [];
        public List<string> Deleted { get; } = [];
        public Dictionary<string, byte[]> Files { get; } = new();

        /// <summary>Tipo cuya subida falla (p. ej. la segunda de las dos de la carga manual).</summary>
        public string? FallarTipo { get; set; }

        public async Task<StoredFile> SaveAsync(
            Guid procedureInstanceId, string tipo, string originalFilename, Stream content, CancellationToken ct = default)
        {
            if (string.Equals(tipo, FallarTipo, StringComparison.Ordinal))
                throw new IOException("storage caído");
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            var path = $"{procedureInstanceId:D}/{tipo}_saved_{Saved.Count}";
            Files[path] = ms.ToArray();
            Saved.Add(path);
            return new StoredFile(path, $"sha-{tipo}-{Saved.Count}", ms.Length);
        }

        public Task<PresignedUpload> CreatePresignedUploadAsync(
            Guid procedureInstanceId, string tipo, string originalFilename, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public void Delete(string storagePath)
        {
            Deleted.Add(storagePath);
            Files.Remove(storagePath);
        }

        public Task<Stream?> OpenReadAsync(string storagePath, CancellationToken ct = default) =>
            Task.FromResult<Stream?>(Files.TryGetValue(storagePath, out var bytes) ? new MemoryStream(bytes) : null);

        public Task<(string Url, DateTimeOffset ExpiresAt)?> GetPresignedViewUrlAsync(
            string storagePath, CancellationToken ct = default) =>
            Task.FromResult<(string Url, DateTimeOffset ExpiresAt)?>(null);
    }
}

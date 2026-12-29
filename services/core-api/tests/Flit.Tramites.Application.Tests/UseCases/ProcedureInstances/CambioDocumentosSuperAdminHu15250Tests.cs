using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ExternalSync;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #15250 — el Super Admin cambia cualquier documento del trámite con motivo, y por las vías del asistente no puede
/// reemplazar ni eliminar sin dejar motivo y versión.
/// </summary>
public sealed class CambioDocumentosSuperAdminHu15250Tests
{
    private static readonly byte[] Pdf = "%PDF-1.7 sintetico"u8.ToArray();

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IResolvedChecklistMatrixProvider _matrix = Substitute.For<IResolvedChecklistMatrixProvider>();
    private readonly IDocumentTypeCatalog _catalog = Substitute.For<IDocumentTypeCatalog>();
    private readonly IAttachmentStorage _storage = Substitute.For<IAttachmentStorage>();
    private readonly List<ProcedureInstanceAttachmentVersion> _versiones = [];
    private readonly List<ProcedureInstanceEvent> _events = [];
    private readonly List<Guid> _deRevocatoria = [];
    private readonly Guid _id = Guid.NewGuid();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public CambioDocumentosSuperAdminHu15250Tests()
    {
        _repo.AddEventAsync(Arg.Do<ProcedureInstanceEvent>(e => _events.Add(e)), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _repo.When(r => r.Add(Arg.Any<ProcedureInstanceAttachmentVersion>()))
            .Do(c => _versiones.Add(c.Arg<ProcedureInstanceAttachmentVersion>()));
        _repo.ListAttachmentIdsReferencedByRevocationAsync(_id, _tenant, Arg.Any<CancellationToken>())
            .Returns(_deRevocatoria);
        _catalog.ListSystemGeneratedCodesAsync(Arg.Any<CancellationToken>())
            .Returns(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "fur", "mandato" });
        _catalog.ListNamesAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["fur"] = "Formulario único" });
        _matrix.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ResolvedChecklistDoc> { new("soat", "SOAT", false, 0), new("otro", "Otros documentos", false, 1) });
        _storage.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFile("ruta/nueva", "hash-servidor", Pdf.Length));
    }

    private ProcedureInstance Instance(string status, params ProcedureInstanceAttachment[] adjuntos)
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = _id,
            TenantId = _tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000002",
            Status = status,
            ChecklistEstado = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        foreach (var a in adjuntos)
            instance.Attachments.Add(a);
        _repo.GetByIdWithAttachmentsAsync(_id, _tenant, _ct).Returns(instance);
        _repo.GetByIdWithChecklistGraphAsync(_id, _tenant, _ct).Returns(instance);
        return instance;
    }

    private ProcedureInstanceAttachment Adjunto(string tipo, string source = "user", string? provider = null) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = _tenant,
        ProcedureInstanceId = _id,
        Tipo = tipo,
        Filename = $"{tipo}_previo.pdf",
        Mimetype = "application/pdf",
        Source = source,
        Provider = provider,
        StoragePath = $"ruta/{Guid.NewGuid():N}",
        UploadedAt = DateTimeOffset.UtcNow.AddDays(-1),
    };

    private AdminDocumentoTiposHandler Tipos() =>
        new(new GetChecklistHandler(_repo, _matrix, _catalog), _repo, _catalog);

    private Task<(AdminCargarDocumentoResult? Result, string? Error)> CargarAsync(
        string tipo, Guid? attachmentId = null, byte[]? bytes = null, string mime = "application/pdf")
    {
        var content = bytes ?? Pdf;
        return new AdminCargarDocumentoHandler(
            _repo, _storage, Tipos(), new RegistroCambioDocumentoFalso(_repo), new AttachmentValidator(_catalog)).HandleAsync(
            _id,
            _tenant,
            new AdminCargarDocumentoInput(
                tipo, "Corrección del expediente", "nuevo.pdf", mime, content.Length, new MemoryStream(content), attachmentId),
            _userId,
            _ct);
    }

    // ── AC4: documentos generados, de la compañía, otros adjuntos y de FLITO ─────────────────────

    [Theory]
    [InlineData("fur", "system", null)]
    [InlineData("mandato", "company", null)]
    [InlineData("liquidacion_impuesto", "user", "flito")]
    [InlineData("certificado_identidad_vendedor", "system", null)]
    [InlineData("contrato_leasing", "ict", null)]
    public async Task CualquierDocumentoDelTramite_SeReemplaza_YQuedaUnSoloVigente(string tipo, string source, string? provider)
    {
        var anterior = Adjunto(tipo, source, provider);
        var instance = Instance(TramiteEstado.Aprobado, anterior);

        var (result, error) = await CargarAsync(tipo);

        error.Should().BeNull();
        instance.Status.Should().Be(TramiteEstado.Aprobado, "AC1: el estado no cambia");
        instance.Attachments.Should().ContainSingle(a => !a.IsHistorico).Which.Id.Should().Be(result!.AttachmentId);
        _versiones.Should().ContainSingle().Which.Id.Should().Be(anterior.Id);
        _repo.Received(1).RemoveAttachment(anterior);
        _storage.DidNotReceive().Delete(Arg.Any<string>());
    }

    [Theory]
    [InlineData("consolidado")]
    [InlineData("consolidado_maestro")]
    public async Task ElConsolidado_QuedaFuera_AunqueEsteEnElTramite(string tipo)
    {
        Instance(TramiteEstado.Aprobado, Adjunto(tipo, "system"));

        var (tipos, _) = await Tipos().HandleAsync(_id, _tenant, _ct);
        var (result, error) = await CargarAsync(tipo);

        tipos!.Select(t => t.Tipo).Should().NotContain(tipo);
        result.Should().BeNull();
        error.Should().Be(AdminCargarDocumentoHandler.TipoNoHabilitado);
        _versiones.Should().BeEmpty();
    }

    [Fact]
    public async Task Tipos_SumanALaMatrizLosDocumentosQueElTramiteYaTiene_ConNombre()
    {
        Instance(
            TramiteEstado.Aprobado,
            Adjunto("fur", "system"),
            Adjunto("SOAT"),
            Adjunto("liquidacion_impuesto", provider: ExternalAttachmentRules.Provider));

        var (tipos, error) = await Tipos().HandleAsync(_id, _tenant, _ct);

        error.Should().BeNull();
        tipos.Should().BeEquivalentTo(
        [
            new AdminDocumentoTipoDto("soat", "SOAT"),
            new AdminDocumentoTipoDto("otro", "Otros documentos"),
            new AdminDocumentoTipoDto("fur", "Formulario único"),
            new AdminDocumentoTipoDto("liquidacion_impuesto", "Liquidacion impuesto"),
        ]);
    }

    // ── Tipos múltiples: attachmentId opcional ──────────────────────────────────────────────────

    [Fact]
    public async Task ConAttachmentId_SoloSaleEseAdjunto_LosDemasSiguenVigentes()
    {
        var uno = Adjunto("otro");
        var dos = Adjunto("otro");
        var instance = Instance(TramiteEstado.Aprobado, uno, dos);

        var (result, error) = await CargarAsync("otro", attachmentId: dos.Id);

        error.Should().BeNull();
        result!.PreviousAttachmentIds.Should().Equal(dos.Id);
        instance.Attachments.Select(a => a.Id).Should().BeEquivalentTo([uno.Id, result.AttachmentId]);
        _versiones.Should().ContainSingle().Which.Id.Should().Be(dos.Id);
    }

    [Fact]
    public async Task ConAttachmentId_QueNoEsVigenteDeEseTipo_SeRechaza_SinGuardarNada()
    {
        var soat = Adjunto("soat");
        Instance(TramiteEstado.Aprobado, soat);

        var (result, error) = await CargarAsync("otro", attachmentId: soat.Id);

        result.Should().BeNull();
        error.Should().Be(AdminCargarDocumentoHandler.AdjuntoNoEncontrado);
        await _storage.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, TestContext.Current.CancellationToken);
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ── Nota técnica: el contenido debe corresponder al formato declarado ────────────────────────

    [Theory]
    [InlineData("MZ esto es un ejecutable", "application/pdf")]
    [InlineData("%PDF-1.7", "image/png")]
    public async Task ContenidoQueNoCorrespondeAlFormato_SeRechaza_SinGuardarNada(string contenido, string mime)
    {
        Instance(TramiteEstado.Aprobado, Adjunto("soat"));

        var (result, error) = await CargarAsync("soat", bytes: System.Text.Encoding.ASCII.GetBytes(contenido), mime: mime);

        result.Should().BeNull();
        error.Should().Be(AdminCargarDocumentoHandler.ContenidoInvalido);
        await _storage.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, TestContext.Current.CancellationToken);
        _versiones.Should().BeEmpty();
        _events.Should().BeEmpty();
    }

    // ── AC5: vías del asistente ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(TramiteEstado.Borrador)]
    [InlineData(TramiteEstado.Subsanacion)]
    public async Task SubidaDelAsistente_SuperAdmin_NoReemplazaSinMotivo(string estado)
    {
        var previo = Adjunto("soat");
        var instance = Instance(estado, previo);

        var (result, error) = await new UploadAttachmentHandler(_repo, _storage).HandleAsync(
            _id,
            _tenant,
            new UploadAttachmentInput("soat", "x.pdf", "application/pdf", 3, new MemoryStream(Pdf), ExigeMotivoParaReemplazar: true),
            _userId,
            _ct);

        result.Should().BeNull();
        error.Should().Be(AttachmentRules.MotivoRequerido);
        instance.Attachments.Should().ContainSingle().Which.Should().BeSameAs(previo);
        await _storage.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, TestContext.Current.CancellationToken);
        _storage.DidNotReceive().Delete(Arg.Any<string>());
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PresignYRegister_SuperAdmin_NoReemplazanSinMotivo()
    {
        var previo = Adjunto("soat");
        var instance = Instance(TramiteEstado.Borrador, previo);

        var (_, presign) = await new PresignAttachmentHandler(_repo, _storage).HandleAsync(
            _id, _tenant, new PresignAttachmentInput("soat", "x.pdf", "application/pdf", 3, ExigeMotivoParaReemplazar: true), _ct);
        var (_, register) = await new RegisterAttachmentHandler(_repo, _storage).HandleAsync(
            _id,
            _tenant,
            new RegisterAttachmentInput("soat", "x.pdf", "application/pdf", 3, "aa", "ruta/x", ExigeMotivoParaReemplazar: true),
            _userId,
            _ct);

        presign.Should().Be(AttachmentRules.MotivoRequerido);
        register.Should().Be(AttachmentRules.MotivoRequerido);
        instance.Attachments.Should().ContainSingle().Which.Should().BeSameAs(previo);
        await _storage.DidNotReceiveWithAnyArgs().CreatePresignedUploadAsync(default, default!, default!, TestContext.Current.CancellationToken);
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SubidaDelAsistente_SuperAdmin_SiNoHayNadaQueReemplazar_Adjunta()
    {
        var instance = Instance(TramiteEstado.Borrador, Adjunto("otro"));

        var (_, error) = await new UploadAttachmentHandler(_repo, _storage).HandleAsync(
            _id,
            _tenant,
            new UploadAttachmentInput("soat", "x.pdf", "application/pdf", 3, new MemoryStream(Pdf), ExigeMotivoParaReemplazar: true),
            _userId,
            _ct);

        error.Should().BeNull();
        instance.Attachments.Should().HaveCount(2);
    }

    private Task<string?> RetirarAsync(Guid attachmentId, string? motivo) =>
        new DeleteAttachmentHandler(_repo, _storage, registro: new RegistroCambioDocumentoFalso(_repo)).HandleAsync(
            _id, _tenant, attachmentId, _userId, new RetiroSuperAdmin(motivo), _ct);

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Borrado_SuperAdmin_SinMotivo_SeRechaza(string? motivo)
    {
        var previo = Adjunto("soat");
        var instance = Instance(TramiteEstado.Borrador, previo);

        var error = await RetirarAsync(previo.Id, motivo);

        error.Should().Be(AttachmentRules.MotivoRequerido);
        instance.Attachments.Should().ContainSingle();
        _storage.DidNotReceive().Delete(Arg.Any<string>());
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Borrado_SuperAdmin_MotivoMuyLargo_SeRechaza()
    {
        var previo = Adjunto("soat");
        Instance(TramiteEstado.Borrador, previo);

        var error = await RetirarAsync(previo.Id, new string('x', AdminCargarDocumentoHandler.MaxObservacion + 1));

        error.Should().Be(AdminCargarDocumentoHandler.ObservacionDemasiadoLarga);
    }

    [Theory]
    [InlineData(TramiteEstado.Borrador)]
    [InlineData(TramiteEstado.Subsanacion)]
    public async Task Borrado_SuperAdmin_ConMotivo_PasaAlAlmacen_YNoBorraElBinario(string estado)
    {
        var previo = Adjunto("soat");
        var instance = Instance(estado, previo);

        var error = await RetirarAsync(previo.Id, "  Se cargó al trámite equivocado ");

        error.Should().BeNull();
        instance.Attachments.Should().BeEmpty();
        var version = _versiones.Should().ContainSingle().Subject;
        version.Id.Should().Be(previo.Id);
        version.Motivo.Should().Be("Se cargó al trámite equivocado");
        version.ReplacedBy.Should().Be(_userId);
        version.ReplacementAttachmentId.Should().BeNull();
        _repo.Received(1).RemoveAttachment(previo);
        _storage.DidNotReceive().Delete(Arg.Any<string>());
        await _repo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Borrado_SuperAdmin_SoporteDeRevocatoria_Protegido()
    {
        var previo = Adjunto("soat");
        Instance(TramiteEstado.Borrador, previo);
        _deRevocatoria.Add(previo.Id);

        var error = await RetirarAsync(previo.Id, "motivo");

        error.Should().Be(DeleteAttachmentHandler.AdjuntoProtegido);
        _versiones.Should().BeEmpty();
    }

    [Fact]
    public async Task Borrado_OtrosRoles_NoCambia()
    {
        var previo = Adjunto("soat");
        Instance(TramiteEstado.Borrador, previo);

        var error = await new DeleteAttachmentHandler(_repo, _storage).HandleAsync(_id, _tenant, previo.Id, _userId, _ct);

        error.Should().BeNull();
        _versiones.Should().BeEmpty();
        _storage.Received(1).Delete(previo.StoragePath);
    }

    [Fact]
    public void CargaMasiva_DeUnSuperAdmin_NuncaReemplaza_AunqueLoMarque()
    {
        var vigentes = new List<Flit.Tramites.Domain.Repositories.AdjuntoVigenteTramite>();

        AdjuntarArchivoCargaDocumentosHandler.PuedeReemplazar("Operador,SuperAdmin").Should().BeFalse();
        AdjuntarArchivoCargaDocumentosHandler.PuedeReemplazar("AdminCompany").Should().BeTrue();
        AdjuntarArchivoCargaDocumentosHandler.PuedeReemplazar(null).Should().BeTrue();
        AdjuntarArchivoCargaDocumentosHandler.ResolverYaCargado("soat", vigentes, false).Should().BeNull();
    }
}

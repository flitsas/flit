using System.Text;
using Flit.Modules.Improntas.Domain;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Ocr;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.Tests.Identity;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #15251 — un documento puesto o reemplazado por el Super Admin no se pisa, duplica ni borra por procesos
/// posteriores; si una ruta legítima debe retirarlo, pasa al almacén de versiones.
/// </summary>
public sealed class ProteccionDocumentosSuperAdminHu15251Tests
{
    private static readonly byte[] Pdf = "%PDF-1.7 sintetico"u8.ToArray();

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IAttachmentStorage _storage = Substitute.For<IAttachmentStorage>();
    private readonly List<ProcedureInstanceAttachmentVersion> _versiones = [];
    private readonly Guid _id = Guid.NewGuid();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ProteccionDocumentosSuperAdminHu15251Tests()
    {
        _repo.AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _repo.When(r => r.Add(Arg.Any<ProcedureInstanceAttachmentVersion>()))
            .Do(c => _versiones.Add(c.Arg<ProcedureInstanceAttachmentVersion>()));
        _storage.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(c => new StoredFile($"ruta/nueva/{c.ArgAt<string>(1)}", "hash", 3));
    }

    private ProcedureInstance Instance(string status, params ProcedureInstanceAttachment[] adjuntos)
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = _id,
            TenantId = _tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000151",
            Status = status,
            ChecklistEstado = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        foreach (var a in adjuntos)
            instance.Attachments.Add(a);
        _repo.GetByIdWithAttachmentsAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns(instance);
        _repo.GetByIdWithFurGraphAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns(instance);
        _repo.GetByIdWithBiometricsAndActorsAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns(instance);
        return instance;
    }

    private ProcedureInstanceAttachment DeSuperAdmin(string tipo) => Adjunto(tipo, "user", superAdmin: true);

    private ProcedureInstanceAttachment Adjunto(string tipo, string source, bool superAdmin = false) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = _tenant,
        ProcedureInstanceId = _id,
        Tipo = tipo,
        Filename = $"{tipo}.pdf",
        Mimetype = "application/pdf",
        Sha256 = "aa",
        Source = source,
        IsSuperAdminUpload = superAdmin,
        StoragePath = $"ruta/{Guid.NewGuid():N}",
        UploadedAt = DateTimeOffset.UtcNow.AddDays(-1),
    };

    private void NadaSeBorro(ProcedureInstanceAttachment doc)
    {
        _repo.DidNotReceive().RemoveAttachment(doc);
        _storage.DidNotReceive().Delete(doc.StoragePath);
    }

    private static void Organismo(ProcedureInstance instance) =>
        instance.FieldValues.Add(new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(),
            TenantId = instance.TenantId,
            ProcedureInstanceId = instance.Id,
            FieldKey = "transit_office_code",
            ValueText = "11001000",
            Source = "user",
        });

    private GenerarFurHandler Fur() => new(
        _repo,
        new MockFurDocumentGenerator(),
        Substitute.For<IKyverumCertificateClient>(),
        Substitute.For<IRuesCertificateGenerator>(),
        Substitute.For<IRnmcCertificateGenerator>(),
        Substitute.For<IProcedureInstancePrendaRepository>(),
        _storage,
        NullLogger<GenerarFurHandler>.Instance,
        soatRtmGenerator: Substitute.For<ISoatRtmCertificateGenerator>());

    // ── AC1: regeneración ─────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("fur")]
    [InlineData("certificado_rues")]
    [InlineData("certificado_rues_vendedor")]
    [InlineData("certificado_rnmc")]
    [InlineData("certificado_soat_rtm")]
    [InlineData("escritura")]
    [InlineData("escritura_comprador")]
    [InlineData("certificado_identidad")]
    [InlineData("mandato")]
    public async Task Regenerar_ElDocumentoDelSuperAdmin_SigueSiendoElUnicoVigente(string tipo)
    {
        var doc = DeSuperAdmin(tipo);
        var instance = Instance(TramiteEstado.Borrador, doc);
        Organismo(instance);

        var (_, error) = await Fur().HandleAsync(_id, _tenant, _ct);

        error.Should().BeNull();
        instance.Attachments.Where(a => a.Tipo == tipo).Should().ContainSingle().Which.Should().BeSameAs(doc);
        NadaSeBorro(doc);
    }

    [Fact]
    public async Task Regenerar_ElResultadoIncluyeElFurDelSuperAdmin_YLosDemasSiSeReemplazan()
    {
        var fur = DeSuperAdmin("fur");
        var instance = Instance(TramiteEstado.Borrador, fur);
        Organismo(instance);

        var (result, _) = await Fur().HandleAsync(_id, _tenant, _ct);

        result!.Documents.Should().ContainSingle(d => d.Tipo == "fur").Which.AttachmentId.Should().Be(fur.Id);
        await _storage.DidNotReceive().SaveAsync(
            Arg.Any<Guid>(), "fur", Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RegenerarSoloElMandato_ConservaElDelSuperAdmin()
    {
        var mandato = DeSuperAdmin("mandato");
        var instance = Instance(TramiteEstado.Borrador, mandato);
        Organismo(instance);

        var (result, error) = await ((IMandatoRegenerador)Fur()).RegenerarMandatoAsync(_id, _tenant, _userId, _ct);

        error.Should().BeNull();
        result!.SuperAdminConservado.Should().BeTrue();
        result.AttachmentId.Should().Be(mandato.Id);
        instance.Attachments.Should().ContainSingle();
        NadaSeBorro(mandato);
    }

    [Fact]
    public void Consolidado_ConUnDuplicadoAnteriorDelSistema_TomaElDelSuperAdmin()
    {
        var admin = DeSuperAdmin("certificado_rnmc");
        var sistema = Adjunto("certificado_rnmc", "system");
        sistema.UploadedAt = DateTimeOffset.UtcNow;

        GenerarConsolidadoHandler.SanitizeConsolidadoParts([admin, sistema]).Should().Equal(admin);
    }

    [Fact]
    public async Task GenerarImpronta_ConLaDelSuperAdmin_NoCreaOtra()
    {
        var doc = DeSuperAdmin("impronta");
        var instance = Instance(TramiteEstado.Borrador, doc);

        var handler = new GenerarImprontaAttachmentHandler(
            _repo, Substitute.For<IImprontaExternalClient>(), new UploadAttachmentHandler(_repo, _storage));
        var (_, error) = await handler.HandleAsync(_id, _tenant, _userId, _ct);

        error.Should().Be("impronta_ya_existe");
        instance.Attachments.Should().ContainSingle();
    }

    [Fact]
    public async Task FirmaAutomaticaDeImpronta_NoReescribeLaDelSuperAdmin()
    {
        var doc = DeSuperAdmin("impronta");
        Instance(TramiteEstado.Borrador, doc);
        var ruta = doc.StoragePath;

        var handler = new FirmarImprontaManualSiListaHandler(
            _repo, Substitute.For<IExpedienteConsolidadoMerger>(), _storage, Substitute.For<IImprontaManualStamper>());
        var resultado = await handler.HandleAsync(_id, _tenant, "prueba", _ct);

        resultado.Estado.Should().Be(FirmaImprontaAutomaticaEstado.SinImprontaManual);
        doc.StoragePath.Should().Be(ruta);
        await _storage.DidNotReceive().OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ── Cargas del gestor, portal y lotes ─────────────────────────────────────────────────────────

    private static UploadAttachmentInput Archivo(string tipo, bool superAdmin = false) =>
        new(tipo, "gestor.pdf", "application/pdf", Pdf.Length, new MemoryStream(Pdf),
            ExigeMotivoParaReemplazar: superAdmin);

    [Fact]
    public async Task Gestor_SubirRegistrarYPresign_NoReemplazanElDelSuperAdmin()
    {
        var doc = DeSuperAdmin("soat");
        var instance = Instance(TramiteEstado.Borrador, doc);

        var (_, subir) = await new UploadAttachmentHandler(_repo, _storage)
            .HandleAsync(_id, _tenant, Archivo("soat"), _userId, ct: _ct);
        var (_, registrar) = await new RegisterAttachmentHandler(_repo, _storage).HandleAsync(
            _id, _tenant, new RegisterAttachmentInput("soat", "g.pdf", "application/pdf", 3, "bb", "ruta/s3"),
            _userId, _ct);
        var (_, presign) = await new PresignAttachmentHandler(_repo, _storage).HandleAsync(
            _id, _tenant, new PresignAttachmentInput("soat", "g.pdf", "application/pdf", 3), _ct);

        new[] { subir, registrar, presign }.Should().AllBe(AttachmentRules.ProtegidoSuperAdmin);
        instance.Attachments.Should().ContainSingle().Which.Should().BeSameAs(doc);
        NadaSeBorro(doc);
        await _storage.DidNotReceive().SaveAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Gestor_TipoConVariosAdjuntos_AgregaSinRetirarElDelSuperAdmin_PeroNoLoElimina()
    {
        var doc = DeSuperAdmin("otro");
        var instance = Instance(TramiteEstado.Borrador, doc);

        var (_, subir) = await new UploadAttachmentHandler(_repo, _storage)
            .HandleAsync(_id, _tenant, Archivo("otro"), _userId, ct: _ct);
        var borrar = await new DeleteAttachmentHandler(_repo, _storage).HandleAsync(_id, _tenant, doc.Id, _userId, _ct);

        subir.Should().BeNull();
        borrar.Should().Be(DeleteAttachmentHandler.AdjuntoProtegido);
        instance.Attachments.Should().Contain(doc).And.HaveCount(2);
        NadaSeBorro(doc);
    }

    [Fact]
    public async Task LoteExterno_NoAgregaOtroAlLadoDelDelSuperAdmin()
    {
        var doc = DeSuperAdmin("soat");
        var instance = Instance(TramiteEstado.Borrador, doc);

        var (registrados, avisos) = await new RegisterIntegrationAttachmentHandler(_repo).HandleBatchAsync(
            _id, _tenant,
            [new RegisterAttachmentInput("soat", "g.pdf", "application/pdf", 3, "bb", "ruta/s3")],
            "portal", ct: _ct);

        registrados.Should().BeEmpty();
        avisos.Should().Equal($"soat:{AttachmentRules.ProtegidoSuperAdmin}");
        instance.Attachments.Should().ContainSingle();
    }

    [Fact]
    public async Task Portal_NoAgregaOtroAlLadoDelDelSuperAdmin()
    {
        var doc = DeSuperAdmin("soat");
        var instance = Instance(TramiteEstado.Borrador, doc);
        _repo.GetParticipantByTokenHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ProcedureInstanceParticipant
            {
                TenantId = _tenant,
                ProcedureInstanceId = _id,
                ProcedureInstance = instance,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                Consent1581At = DateTimeOffset.UtcNow,
            });

        var (_, error) = await new SubirDocumentoPortalHandler(_repo, _storage)
            .HandleAsync("token", new SubirDocumentoPortalInput("soat", "p.pdf", "application/pdf", Pdf.Length, new MemoryStream(Pdf)), _ct);

        error.Should().Be(AttachmentRules.ProtegidoSuperAdmin);
        instance.Attachments.Should().ContainSingle();
    }

    [Fact]
    public void CargaMasiva_ElRechazoSeReportaComoYaCargado() =>
        AdjuntarArchivoCargaDocumentosHandler.MotivoDe(AttachmentRules.ProtegidoSuperAdmin)
            .Should().Be(Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosMotivos.YaCargado);

    // ── AC4: subsanación ──────────────────────────────────────────────────────────────────────────

    private ProcedureInstance Subsanando(string status, params ProcedureInstanceAttachment[] adjuntos)
    {
        var instance = Instance(status, adjuntos);
        instance.SubsanacionActiva = status == TramiteEstado.Rechazado;
        return instance;
    }

    private void ElDelSuperAdminPasoAVersiones(ProcedureInstanceAttachment doc, Guid nuevo)
    {
        var version = _versiones.Should().ContainSingle().Subject;
        version.Id.Should().Be(doc.Id);
        version.ReplacementAttachmentId.Should().Be(nuevo);
        version.ReplacedBy.Should().Be(_userId);
        version.Motivo.Should().NotBeNullOrWhiteSpace();
        _storage.DidNotReceive().Delete(doc.StoragePath);
    }

    [Theory]
    [InlineData(TramiteEstado.Subsanacion)]
    [InlineData(TramiteEstado.Rechazado)]
    public async Task Subsanacion_ElGestorSubeYReemplaza_YElDelSuperAdminPasaAVersiones(string estado)
    {
        var doc = DeSuperAdmin("soat");
        var instance = Subsanando(estado, doc);

        var (result, error) = await new UploadAttachmentHandler(_repo, _storage)
            .HandleAsync(_id, _tenant, Archivo("soat"), _userId, ct: _ct);

        error.Should().BeNull();
        var nuevo = instance.Attachments.Should().ContainSingle().Subject;
        nuevo.Id.Should().Be(result!.Id);
        nuevo.IsSuperAdminUpload.Should().BeFalse("lo del gestor vuelve a ser un documento corriente");
        ElDelSuperAdminPasoAVersiones(doc, nuevo.Id);
    }

    [Theory]
    [InlineData(TramiteEstado.Subsanacion)]
    [InlineData(TramiteEstado.Rechazado)]
    public async Task Subsanacion_ElGestorPidePresignYRegistra_YElDelSuperAdminPasaAVersiones(string estado)
    {
        var doc = DeSuperAdmin("soat");
        var instance = Subsanando(estado, doc);
        _storage.CreatePresignedUploadAsync(_id, "soat", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PresignedUpload("ruta/s3", "https://s3", new Dictionary<string, string>()));

        var (_, presign) = await new PresignAttachmentHandler(_repo, _storage).HandleAsync(
            _id, _tenant, new PresignAttachmentInput("soat", "g.pdf", "application/pdf", 3), _ct);
        var (result, error) = await new RegisterAttachmentHandler(_repo, _storage).HandleAsync(
            _id, _tenant, new RegisterAttachmentInput("soat", "g.pdf", "application/pdf", 3, "bb", "ruta/s3"),
            _userId, _ct);

        presign.Should().BeNull();
        error.Should().BeNull();
        instance.Attachments.Should().ContainSingle().Which.Id.Should().Be(result!.Id);
        ElDelSuperAdminPasoAVersiones(doc, result.Id);
    }

    [Fact]
    public async Task Subsanacion_LosProcesosAutomaticos_YElBorradoDelGestor_SiguenSinTocarlo()
    {
        var doc = DeSuperAdmin("soat");
        var fur = DeSuperAdmin("fur");
        var instance = Subsanando(TramiteEstado.Subsanacion, doc, fur);
        Organismo(instance);

        var (_, regenerar) = await Fur().HandleAsync(_id, _tenant, _ct);
        var (_, avisos) = await new RegisterIntegrationAttachmentHandler(_repo).HandleBatchAsync(
            _id, _tenant,
            [new RegisterAttachmentInput("soat", "g.pdf", "application/pdf", 3, "bb", "ruta/s3")],
            ct: _ct);
        var borrar = await new DeleteAttachmentHandler(_repo, _storage).HandleAsync(_id, _tenant, doc.Id, _userId, _ct);

        regenerar.Should().BeNull();
        avisos.Should().Equal($"soat:{AttachmentRules.ProtegidoSuperAdmin}");
        borrar.Should().Be(DeleteAttachmentHandler.AdjuntoProtegido);
        instance.Attachments.Where(a => a.Tipo is "soat" or "fur").Should().BeEquivalentTo([doc, fur]);
        _versiones.Should().BeEmpty();
    }

    // ── AC5: primera carga del Super Admin ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrimeraCarga_PorElAsistente_SoloLaDelSuperAdminQuedaProtegida(bool superAdmin)
    {
        var instance = Instance(TramiteEstado.Borrador);

        await new UploadAttachmentHandler(_repo, _storage)
            .HandleAsync(_id, _tenant, Archivo("soat", superAdmin), _userId, ct: _ct);
        await new RegisterAttachmentHandler(_repo, _storage).HandleAsync(
            _id, _tenant,
            new RegisterAttachmentInput("factura", "f.pdf", "application/pdf", 3, "bb", "ruta/s3",
                ExigeMotivoParaReemplazar: superAdmin),
            _userId, _ct);

        instance.Attachments.Should().HaveCount(2).And.OnlyContain(a => a.IsSuperAdminUpload == superAdmin);
        var (_, gestor) = await new UploadAttachmentHandler(_repo, _storage)
            .HandleAsync(_id, _tenant, Archivo("soat"), _userId, ct: _ct);
        gestor.Should().Be(superAdmin ? AttachmentRules.ProtegidoSuperAdmin : null);
    }

    // ── Licencia de tránsito, consolidado y prenda ────────────────────────────────────────────────

    [Fact]
    public async Task LicenciaTransito_NoReemplazaLaDelSuperAdmin()
    {
        var doc = DeSuperAdmin(AdjuntarLicenciaTransitoHandler.Tipo);
        var instance = Instance(TramiteEstado.Aprobado, doc);

        var (_, error, _) = await new AdjuntarLicenciaTransitoHandler(_repo, _storage)
            .HandleAsync(_id, _tenant, Archivo(AdjuntarLicenciaTransitoHandler.Tipo), ct: _ct);

        error.Should().Be(AttachmentRules.ProtegidoSuperAdmin);
        instance.Attachments.Should().ContainSingle().Which.Should().BeSameAs(doc);
        NadaSeBorro(doc);
    }

    [Fact]
    public async Task CargarConsolidado_NoTocaElDocumentoDelSuperAdmin()
    {
        var doc = DeSuperAdmin("fur");
        var instance = Instance(TramiteEstado.Entregado, doc);

        var (_, error) = await new CargarConsolidadoExternoHandler(_repo, _storage).HandleAsync(
            _id, _tenant,
            new CargarConsolidadoExternoInput("c.pdf", "application/pdf", Pdf.Length, new MemoryStream(Pdf)),
            _userId, _ct);

        error.Should().BeNull();
        instance.Attachments.Should().Contain(doc);
        NadaSeBorro(doc);
        _versiones.Should().BeEmpty();
    }

    [Fact]
    public async Task Prenda_CuandoElSoporteDejaDeExigirse_ElDelSuperAdminSeArchivaSinBorrarElArchivo()
    {
        var doc = DeSuperAdmin("prenda_registro");
        var instance = Instance(TramiteEstado.Borrador, doc);
        _repo.GetByIdAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns(instance);
        var prendas = Substitute.For<IProcedureInstancePrendaRepository>();
        prendas.GetVigentesAsync(_id, _tenant, Arg.Any<CancellationToken>())
            .Returns(new List<ProcedureInstancePrenda>());

        var (_, error) = await new RegistrarPrendaHandler(_repo, prendas, _storage)
            .HandleAsync(_id, _tenant, new RegistrarPrendaInput("omitir"), _userId, _ct);

        error.Should().BeNull();
        instance.Attachments.Should().BeEmpty();
        _versiones.Should().ContainSingle().Which.ReplacedBy.Should().Be(_userId);
        _versiones[0].Id.Should().Be(doc.Id);
        _storage.DidNotReceive().Delete(Arg.Any<string>());
    }

    // ── Cambio de actores ─────────────────────────────────────────────────────────────────────────

    private async Task<(ProcedureInstance Instance, string? Error)> CambiarCompradorAsync(
        string documento, params ProcedureInstanceAttachment[] adjuntos)
    {
        var instance = Instance(TramiteEstado.Borrador, adjuntos);
        instance.Actors.Add(new ProcedureInstanceActor
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant,
            ProcedureInstanceId = _id,
            ActorType = "comprador",
            DocumentType = "NIT",
            DocumentNumber = "900111",
            FullName = "Persona Anterior",
            Email = "a@x.com",
            Ordinal = 1,
        });
        var catalogo = Substitute.For<ICatalogRepository>();
        catalogo.GetProcedureEntityByCodeAsync("BUYER", Arg.Any<CancellationToken>())
            .Returns(new ProcedureEntity { Id = Guid.NewGuid(), Code = "BUYER", Name = "Comprador" });
        var kyverum = new IniciarKyverumVerifyHandler(
            _repo, Substitute.For<IKyverumVerifyClient>(), new FakeWebhookSecretProtector(),
            Substitute.For<IIdentityValidationEventPublisher>(), Substitute.For<IIdentityValidationAuditLog>());
        var put = new PutActorsHandler(
            _repo, catalogo, new BiometricsProviderOptions { Provider = BiometricProviders.Mock }, kyverum,
            Substitute.For<IPersonDataConsentRepository>());

        var (_, error) = await put.HandleAsync(
            _id, _tenant,
            new PutActorsRequest([new ActorInput("comprador", "NIT", documento, "Persona", "a@x.com", null)]),
            _userId, _ct);
        return (instance, error);
    }

    [Fact]
    public async Task CambioDeActor_ArchivaLosCertificadosDelSuperAdminDeLaPersonaAnterior()
    {
        var identidad = DeSuperAdmin("certificado_identidad");
        var rues = DeSuperAdmin("certificado_rues");
        var escritura = DeSuperAdmin("escritura_comprador");
        var factura = DeSuperAdmin("factura");

        var (instance, error) = await CambiarCompradorAsync("900222", identidad, rues, escritura, factura);

        error.Should().BeNull();
        instance.Attachments.Should().Equal(factura);
        _versiones.Select(v => v.Id).Should().BeEquivalentTo([identidad.Id, rues.Id, escritura.Id]);
        _versiones.Should().OnlyContain(v => v.ReplacedBy == _userId && v.ReplacementAttachmentId == null && v.Motivo != "");
        _storage.DidNotReceive().Delete(Arg.Any<string>());
    }

    [Fact]
    public async Task CambioDeActor_ConLaMismaPersona_NoArchivaNada()
    {
        var identidad = DeSuperAdmin("certificado_identidad");
        var rues = DeSuperAdmin("certificado_rues");

        var (instance, error) = await CambiarCompradorAsync("900111", identidad, rues);

        error.Should().BeNull();
        instance.Attachments.Should().BeEquivalentTo([identidad, rues]);
        _versiones.Should().BeEmpty();
    }
}

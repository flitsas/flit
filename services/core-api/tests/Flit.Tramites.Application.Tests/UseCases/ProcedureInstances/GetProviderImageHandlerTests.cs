using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #14951 (Feature #14943) — entrega de imágenes de una validación (Kyverum o manual), estado por imagen en el DTO y
/// backfill al abrir el detalle. Sin PII real: bytes sintéticos.
/// </summary>
public sealed class GetProviderImageHandlerTests
{
    private static readonly Guid User = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private const string RutaOpaca = "fm-ruta-opaca-secreta";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IAttachmentStorage _storage = Substitute.For<IAttachmentStorage>();
    private readonly IIdentityValidationAuditLog _audit = Substitute.For<IIdentityValidationAuditLog>();

    private GetProviderImageHandler Sut() => new(_repo, _storage, _audit);

    private static ProcedureInstanceBiometricValidation Validation(
        string provider = BiometricProviders.Kyverum, string status = BiometricEstados.Aprobado) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        Provider = provider,
        Status = status,
        KyverumVerificationId = provider == BiometricProviders.Kyverum ? "kv-1" : null,
        PartyRole = "comprador",
        Name = "Ana",
        DocumentType = "CC",
        DocumentNumber = "1001",
        Email = "a@x.co",
        TokenHash = "h",
        ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
        CreatedAt = DateTimeOffset.UtcNow,
    };

    [Theory]
    [InlineData("rostro")]
    [InlineData("FACE")]
    public async Task Kyverum_EntregaElRostro_ConSuContentType_YAuditaSinRutaNiPii(string kind)
    {
        var v = Validation();
        v.FacePhotoPath = RutaOpaca;
        _repo.GetBiometricByIdAsync(v.Id, Ct).Returns(v);
        _storage.OpenReadAsync(RutaOpaca, Arg.Any<CancellationToken>()).Returns(new MemoryStream(Jpeg));
        IdentityValidationAuditEntry? entrada = null;
        await _audit.LogAsync(Arg.Do<IdentityValidationAuditEntry>(e => entrada = e), Arg.Any<CancellationToken>());

        var (result, error) = await Sut().HandleAsync(new GetProviderImageQuery(v.Id, kind, User), Ct);

        error.Should().BeNull();
        result!.ContentType.Should().Be("image/jpeg");
        result.Content.Should().Equal(Jpeg);
        entrada!.Stage.Should().Be("manual_imagenes_consultadas");
        entrada.TenantId.Should().Be(v.TenantId);
        entrada.Detail.Should().Be($"usuario={User}; recurso=imagen:rostro; origen=kyverum");
        (entrada.Message + entrada.Detail).Should().NotContain(RutaOpaca).And.NotContain("1001").And.NotContain("Ana");
    }

    [Theory]
    [InlineData("anverso", "front")]
    [InlineData("reverso", "back")]
    [InlineData("firma", "signature")]
    public async Task Los_alias_en_ingles_equivalen_a_los_kinds(string kind, string alias)
    {
        var v = Validation();
        v.IdFrontPhotoPath = "p-front";
        v.IdBackPhotoPath = "p-back";
        v.SignatureImagePath = "p-sig";
        _repo.GetBiometricByIdAsync(v.Id, Ct).Returns(v);
        _storage.OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => new MemoryStream(Jpeg));

        var (a, _) = await Sut().HandleAsync(new GetProviderImageQuery(v.Id, kind, User), Ct);
        var (b, _) = await Sut().HandleAsync(new GetProviderImageQuery(v.Id, alias, User), Ct);

        a.Should().NotBeNull();
        b.Should().NotBeNull();
        GetProviderImageHandler.NormalizeKind(alias).Should().Be(kind);
    }

    [Theory]
    [InlineData("otro")]
    [InlineData("")]
    [InlineData("../rostro")]
    public async Task KindInvalido_NotFound_SinConsultarElRepositorio(string kind)
    {
        var (result, error) = await Sut().HandleAsync(new GetProviderImageQuery(Guid.NewGuid(), kind, User), Ct);

        result.Should().BeNull();
        error.Should().Be("not_found");
        _repo.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task CertificadoSinEsaImagen_NotFound_YNoAudita()
    {
        var v = Validation();
        v.FacePhotoPath = RutaOpaca; // sin reverso: el certificado no lo devolvió
        _repo.GetBiometricByIdAsync(v.Id, Ct).Returns(v);

        var (_, error) = await Sut().HandleAsync(new GetProviderImageQuery(v.Id, "reverso", User), Ct);

        error.Should().Be("not_found");
        await _audit.DidNotReceiveWithAnyArgs().LogAsync(default!, Ct);
    }

    [Fact]
    public async Task ValidacionInexistente_NotFound()
    {
        _repo.GetBiometricByIdAsync(Arg.Any<Guid>(), Ct).Returns((ProcedureInstanceBiometricValidation?)null);

        (await Sut().HandleAsync(new GetProviderImageQuery(Guid.NewGuid(), "rostro", User), Ct)).Error.Should().Be("not_found");
    }

    [Fact]
    public async Task BinarioAusenteEnStorage_NotFound_YNoAudita()
    {
        var v = Validation();
        v.FacePhotoPath = RutaOpaca;
        _repo.GetBiometricByIdAsync(v.Id, Ct).Returns(v);
        _storage.OpenReadAsync(RutaOpaca, Arg.Any<CancellationToken>()).Returns((Stream?)null);

        (await Sut().HandleAsync(new GetProviderImageQuery(v.Id, "rostro", User), Ct)).Error.Should().Be("not_found");
        await _audit.DidNotReceiveWithAnyArgs().LogAsync(default!, Ct);
    }

    [Fact]
    public async Task Manual_ActivoConRutasDeUnCicloAnterior_NoSeEntrega()
    {
        var v = Validation(BiometricProviders.Manual, BiometricEstados.ManualActivo);
        v.FacePhotoPath = RutaOpaca;
        _repo.GetBiometricByIdAsync(v.Id, Ct).Returns(v);

        (await Sut().HandleAsync(new GetProviderImageQuery(v.Id, "rostro", User), Ct)).Error.Should().Be("not_found");
    }

    [Fact]
    public async Task Manual_PendienteDeRevision_EntregaLaImagen_ConElMismoContrato()
    {
        var v = Validation(BiometricProviders.Manual, BiometricEstados.PendienteRevisionManual);
        v.SignatureImagePath = RutaOpaca;
        _repo.GetBiometricByIdAsync(v.Id, Ct).Returns(v);
        _storage.OpenReadAsync(RutaOpaca, Arg.Any<CancellationToken>()).Returns(new MemoryStream(Jpeg));

        var (result, error) = await Sut().HandleAsync(new GetProviderImageQuery(v.Id, "firma", User), Ct);

        error.Should().BeNull();
        result!.Content.Should().Equal(Jpeg);
    }

    // ── Estado por imagen en el DTO (contrato uniforme) ────────────────────────────────────────────

    [Fact]
    public void Dto_Kyverum_MarcaDisponibleLoQueTieneRuta_Y_NoDevueltaLoQueNo()
    {
        var v = Validation();
        v.FacePhotoPath = "a";
        v.IdFrontPhotoPath = "b";
        v.SignatureImagePath = "d";

        var dto = IniciarBiometriaHandler.ToDto(v, DateTimeOffset.UtcNow);

        dto.Imagenes.Should().Be(new IdentityImagesStatusDto("disponible", "disponible", "no_devuelta", "disponible"));
    }

    [Fact]
    public void Dto_Manual_EnCicloAnterior_TodasNoDevueltas_AunqueHayaRutas()
    {
        var v = Validation(BiometricProviders.Manual, BiometricEstados.ManualActivo);
        v.FacePhotoPath = "a";
        v.IdFrontPhotoPath = "b";
        v.IdBackPhotoPath = "c";
        v.SignatureImagePath = "d";

        IniciarBiometriaHandler.ToDto(v, DateTimeOffset.UtcNow).Imagenes
            .Should().Be(new IdentityImagesStatusDto("no_devuelta", "no_devuelta", "no_devuelta", "no_devuelta"));
    }

    [Fact]
    public void Dto_Manual_PendienteDeRevision_ReflejaLasCuatro()
    {
        var v = Validation(BiometricProviders.Manual, BiometricEstados.PendienteRevisionManual);
        v.FacePhotoPath = "a";
        v.IdFrontPhotoPath = "b";
        v.IdBackPhotoPath = "c";
        v.SignatureImagePath = "d";

        IniciarBiometriaHandler.ToDto(v, DateTimeOffset.UtcNow).Imagenes
            .Should().Be(new IdentityImagesStatusDto("disponible", "disponible", "disponible", "disponible"));
    }

    // ── Backfill al abrir el detalle ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Detalle_AprobadaSinFotos_HaceBackfill_Persiste_YElDtoYaLasMuestra()
    {
        var v = Validation();
        _repo.GetBiometricByIdAsync(v.Id, Ct).Returns(v);
        _repo.ListLinkedProceduresByIdentityDocumentsAsync(
                Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<(string DocumentType, string DocumentNumber)>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, IReadOnlyList<Flit.Tramites.Domain.ReadModels.LinkedProcedureSummary>>());
        var capture = Substitute.For<IIdentitySignatureCapture>();
        capture.EnsureCapturesAsync(v, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            v.FacePhotoPath = "f";
            v.IdFrontPhotoPath = "a";
            return IdentitySignatureCaptureOutcome.Captured;
        });

        var (dto, error) = await new GetPrevalidacionDetailHandler(_repo, capture).HandleAsync(v.TenantId, v.Id, Ct);

        error.Should().BeNull();
        dto!.Imagenes!.Rostro.Should().Be("disponible");
        dto.Imagenes.Reverso.Should().Be("no_devuelta");
        await _repo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Detalle_SiElBackfillFalla_SeSirveIgual()
    {
        var v = Validation();
        _repo.GetBiometricByIdAsync(v.Id, Ct).Returns(v);
        _repo.ListLinkedProceduresByIdentityDocumentsAsync(
                Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<(string DocumentType, string DocumentNumber)>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, IReadOnlyList<Flit.Tramites.Domain.ReadModels.LinkedProcedureSummary>>());
        var capture = Substitute.For<IIdentitySignatureCapture>();
        capture.EnsureCapturesAsync(v, Arg.Any<CancellationToken>())
            .Returns<Task<IdentitySignatureCaptureOutcome>>(_ => throw new InvalidOperationException("boom"));

        var (dto, error) = await new GetPrevalidacionDetailHandler(_repo, capture).HandleAsync(v.TenantId, v.Id, Ct);

        error.Should().BeNull();
        dto.Should().NotBeNull();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}

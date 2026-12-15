using System.Text;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #15007 (Épica #14676, ADR-0100) — veredicto OCR opcional y aditivo en <see cref="UploadAttachmentInput"/>.
/// Incluye la regresión del camino actual (subida multipart y presign/register sin los campos nuevos).
/// </summary>
public sealed class UploadAttachmentOcrVerdictHu15007Tests
{
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IAttachmentStorage _storage = Substitute.For<IAttachmentStorage>();
    private readonly UploadAttachmentHandler _upload;
    private readonly RegisterAttachmentHandler _register;
    private readonly Guid _id = Guid.NewGuid();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly ProcedureInstance _instance;

    public UploadAttachmentOcrVerdictHu15007Tests()
    {
        _storage.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(ci => new StoredFile($"{ci.ArgAt<Guid>(0):D}/x.pdf", "deadbeef", 17));
        _upload = new UploadAttachmentHandler(_repo, _storage);
        _register = new RegisterAttachmentHandler(_repo);
        _instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = _id,
            TenantId = _tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000001",
            Status = TramiteEstado.Borrador,
            ChecklistEstado = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _repo.GetByIdWithAttachmentsAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns(_instance);
    }

    private static UploadAttachmentInput Input(string? ocrStatus = null, string? ocrReason = null) =>
        new("factura", "doc.pdf", "application/pdf", 1024,
            new MemoryStream(Encoding.UTF8.GetBytes("hello-pdf-content")),
            Provider: null, OcrStatus: ocrStatus, OcrReason: ocrReason);

    [Fact]
    public async Task Upload_SinCamposOcr_ComportamientoIdenticoAHoy()
    {
        var ct = TestContext.Current.CancellationToken;
        var (dto, error) = await _upload.HandleAsync(_id, _tenant, Input(), null, ct);

        error.Should().BeNull();
        var fila = _instance.Attachments.Should().ContainSingle().Subject;
        fila.OcrStatus.Should().BeNull();
        fila.OcrReason.Should().BeNull();
        fila.Source.Should().Be("user");
        dto!.OcrStatus.Should().BeNull();
        dto.OcrReason.Should().BeNull();
        await _repo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        _repo.Received(1).Add(fila);
        await _repo.Received(1).AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_ConVeredictoRejected_PersisteYExponeEnDto_ConBitacoraIntacta()
    {
        var ct = TestContext.Current.CancellationToken;
        var (dto, error) = await _upload.HandleAsync(_id, _tenant, Input("rejected", "vin_mismatch"), null, ct);

        error.Should().BeNull();
        var fila = _instance.Attachments.Should().ContainSingle().Subject;
        fila.OcrStatus.Should().Be("rejected");
        fila.OcrReason.Should().Be("vin_mismatch");
        dto!.OcrStatus.Should().Be("rejected");
        dto.OcrReason.Should().Be("vin_mismatch");
        await _repo.Received(1).AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
        await _repo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_ConVeredictoVerified_DescartaElMotivo()
    {
        var (dto, error) = await _upload.HandleAsync(
            _id, _tenant, Input(" VERIFIED ", "vin_mismatch"), null, TestContext.Current.CancellationToken);

        error.Should().BeNull();
        dto!.OcrStatus.Should().Be("verified");
        dto.OcrReason.Should().BeNull();
    }

    [Fact]
    public async Task Upload_ConVeredictoSkipped_ConservaMotivoConocido()
    {
        var (dto, error) = await _upload.HandleAsync(
            _id, _tenant, Input("skipped", "analisis_fallido"), null, TestContext.Current.CancellationToken);

        error.Should().BeNull();
        dto!.OcrStatus.Should().Be("skipped");
        dto.OcrReason.Should().Be("analisis_fallido");
    }

    [Fact]
    public async Task Upload_StatusFueraDelCatalogo_DevuelveErrorSinGuardarNada()
    {
        var (dto, error) = await _upload.HandleAsync(
            _id, _tenant, Input("inventado", "vin_mismatch"), null, TestContext.Current.CancellationToken);

        error.Should().Be("invalid_ocr_status");
        dto.Should().BeNull();
        _instance.Attachments.Should().BeEmpty();
        await _storage.DidNotReceiveWithAnyArgs().SaveAsync(
            default, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    // ── Regresión del camino actual de presign/register (sin tocar) ──────────

    [Fact]
    public async Task Register_SinOcr_SigueIgualQueHoy()
    {
        var input = new RegisterAttachmentInput("factura", "doc.pdf", "application/pdf", 1024, "abc123", "file_xyz");
        var (dto, error) = await _register.HandleAsync(_id, _tenant, input, null, TestContext.Current.CancellationToken);

        error.Should().BeNull();
        var fila = _instance.Attachments.Should().ContainSingle().Subject;
        fila.OcrStatus.Should().BeNull();
        fila.OcrReason.Should().BeNull();
        dto!.OcrStatus.Should().BeNull();
    }

    [Fact]
    public async Task Presign_SigueIgualQueHoy()
    {
        var presign = new PresignAttachmentHandler(_repo, _storage);
        _storage.CreatePresignedUploadAsync(_id, "factura", "doc.pdf", Arg.Any<CancellationToken>())
            .Returns(new PresignedUpload("p", "https://s3.test/u", new Dictionary<string, string>()));

        var (result, error) = await presign.HandleAsync(
            _id, _tenant, new PresignAttachmentInput("factura", "doc.pdf", "application/pdf", 1024),
            TestContext.Current.CancellationToken);

        error.Should().BeNull();
        result.Should().NotBeNull();
        _instance.Attachments.Should().BeEmpty();
    }
}

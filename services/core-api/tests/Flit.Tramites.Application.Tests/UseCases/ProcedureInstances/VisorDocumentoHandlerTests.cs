using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>Bug #14912 — el handler del visor entrega el PDF del consolidado con el tenant DEL TICKET y su nombre de entrega.</summary>
public sealed class VisorDocumentoHandlerTests
{
    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("c0000000-0000-4000-8000-0000000000b2");

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IAttachmentStorage _storage = Substitute.For<IAttachmentStorage>();
    private readonly VisorDocumentoHandler _handler;

    public VisorDocumentoHandlerTests() => _handler = new VisorDocumentoHandler(_repo, _storage);

    private ProcedureInstance Instancia(string tipo = "consolidado", string mime = "application/pdf", string filename = "5f2c9a.pdf")
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-014912",
            Plate = "ABC123",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        instance.Attachments.Add(new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureInstanceId = instance.Id,
            Tipo = tipo,
            Filename = filename,
            Mimetype = mime,
            Sha256 = "x",
            StoragePath = "x/y",
            Source = "system",
            UploadedAt = DateTimeOffset.UtcNow,
        });
        _repo.GetByIdWithAttachmentsAsync(instance.Id, TenantA, Arg.Any<CancellationToken>()).Returns(instance);
        return instance;
    }

    [Theory]
    [InlineData("consolidado")]
    [InlineData("consolidado_maestro")]
    public async Task TicketValido_EntregaElPdfConSuNombre(string tipo)
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Instancia(tipo);
        _storage.OpenReadAsync("x/y", Arg.Any<CancellationToken>()).Returns(new MemoryStream([1, 2, 3]));

        var (result, error) = await _handler.HandleAsync(new VisorDocumentoTicket(TenantA, i.Id, i.Attachments.Single().Id), ct);

        error.Should().BeNull();
        result!.Mimetype.Should().Be("application/pdf");
        result.Filename.Should().EndWith(".pdf").And.Contain("ABC123");
    }

    [Fact]
    public async Task AdjuntoDeOtroTenant_NotFound_ConsultaConElTenantDelTicket()
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Instancia();

        var (result, error) = await _handler.HandleAsync(new VisorDocumentoTicket(TenantB, i.Id, i.Attachments.Single().Id), ct);

        error.Should().Be("not_found");
        result.Should().BeNull();
        await _repo.Received(1).GetByIdWithAttachmentsAsync(i.Id, TenantB, Arg.Any<CancellationToken>());
        await _repo.DidNotReceive().GetByIdWithAttachmentsAsync(i.Id, TenantA, Arg.Any<CancellationToken>());
        await _storage.DidNotReceive().OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("factura", "application/pdf", "factura.pdf")]
    [InlineData("consolidado", "image/png", "foto.png")]
    public async Task AdjuntoQueNoEsConsolidadoPdf_NotFound(string tipo, string mime, string filename)
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Instancia(tipo, mime, filename);

        var (result, error) = await _handler.HandleAsync(new VisorDocumentoTicket(TenantA, i.Id, i.Attachments.Single().Id), ct);

        error.Should().Be("not_found");
        result.Should().BeNull();
        await _storage.DidNotReceive().OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BinarioPerdido_FileMissing()
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Instancia();
        _storage.OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((Stream?)null);

        var (_, error) = await _handler.HandleAsync(new VisorDocumentoTicket(TenantA, i.Id, i.Attachments.Single().Id), ct);

        error.Should().Be("file_missing");
    }
}

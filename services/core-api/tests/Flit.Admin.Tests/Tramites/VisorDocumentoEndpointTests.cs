using System.Net;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Infrastructure.Security;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Tramites;

/// <summary>
/// Bug #14912 — contrato HTTP de <c>GET /api/v1/visor-documento/{ticket}/{nombre}</c> (anónimo): ticket válido entrega el PDF con
/// sus cabeceras; vencido/alterado/de otro tenant → 404 <c>text/plain</c>; el tenant del ticket es el que consulta el repositorio.
/// Host real sin PostgreSQL: repositorio, scope de tenant y almacenamiento son dobles; el protector de tickets es el REAL
/// sobre Data Protection efímera.
/// <para>Uso de ejemplo: <c>GET /api/v1/visor-documento/{ticket}/fur.pdf</c> sin Authorization ⇒ 200 <c>application/pdf</c> inline.</para>
/// </summary>
public sealed class VisorDocumentoEndpointTests : IClassFixture<VisorDocumentoEndpointTests.Factory>
{
    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("c0000000-0000-4000-8000-0000000000b2");
    private static readonly byte[] Pdf = "%PDF-1.4 prueba"u8.ToArray();

    private readonly Factory _factory;

    public VisorDocumentoEndpointTests(Factory factory)
    {
        _factory = factory;
        _factory.Repo.ClearReceivedCalls();
        _factory.Storage.ClearReceivedCalls();
    }

    private ProcedureInstance Consolidado(string tipo = "consolidado")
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
            Filename = "5f2c9a.pdf",
            Mimetype = "application/pdf",
            Sha256 = "x",
            StoragePath = "x/y",
            Source = "system",
            UploadedAt = DateTimeOffset.UtcNow,
        });
        _factory.Repo.GetByIdWithAttachmentsAsync(instance.Id, TenantA, Arg.Any<CancellationToken>()).Returns(instance);
        _factory.Storage.OpenReadAsync("x/y", Arg.Any<CancellationToken>()).Returns(_ => new MemoryStream(Pdf));
        return instance;
    }

    private string Ticket(Guid tenant, ProcedureInstance i) =>
        _factory.Tickets.Issue(new VisorDocumentoTicket(tenant, i.Id, i.Attachments.Single().Id));

    [Fact]
    public async Task TicketValido_SinAuthorization_EntregaElPdfConSusCabeceras()
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Consolidado();

        var response = await _factory.CreateClient().GetAsync($"/api/v1/visor-documento/{Ticket(TenantA, i)}/lo-que-sea.pdf", ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsByteArrayAsync(ct)).Should().Equal(Pdf);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        var cd = response.Content.Headers.ContentDisposition?.ToString() ?? string.Join("", response.Content.Headers.GetValues("Content-Disposition"));
        cd.Should().StartWith("inline;").And.Contain("ABC123").And.Contain("filename*=UTF-8''");
        response.Headers.CacheControl!.ToString().Should().Be("no-store, private");
        response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        response.Headers.GetValues("Referrer-Policy").Should().Equal("no-referrer");
        response.Headers.GetValues("X-Robots-Tag").Should().Equal("noindex");
        await _factory.Repo.Received().GetByIdWithAttachmentsAsync(i.Id, TenantA, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TicketValido_SeUsaVariasVeces()
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Consolidado("consolidado_maestro");
        var url = $"/api/v1/visor-documento/{Ticket(TenantA, i)}/x.pdf";

        (await _factory.CreateClient().GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _factory.CreateClient().GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("basura")]
    [InlineData("AAAA")]
    public async Task TicketInvalido_404TextoPlano_SinDetalles(string ticket)
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _factory.CreateClient().GetAsync($"/api/v1/visor-documento/{ticket}/x.pdf", ct);

        await AssertNoDisponible(response, ct);
        await _factory.Repo.DidNotReceive().GetByIdWithAttachmentsAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TicketAlterado_404()
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Consolidado();
        var t = Ticket(TenantA, i);
        var alterado = t[..^2] + (t[^2] == 'A' ? 'B' : 'A') + t[^1];

        var response = await _factory.CreateClient().GetAsync($"/api/v1/visor-documento/{alterado}/x.pdf", ct);

        await AssertNoDisponible(response, ct);
    }

    [Fact]
    public async Task TicketVencido_404()
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Consolidado();
        var vencido = _factory.Provider.CreateProtector(DataProtectionVisorDocumentoTicketProtector.Purpose)
            .ToTimeLimitedDataProtector()
            .Protect($"{TenantA:N}.{i.Id:N}.{i.Attachments.Single().Id:N}", DateTimeOffset.UtcNow.AddSeconds(-1));

        var response = await _factory.CreateClient().GetAsync($"/api/v1/visor-documento/{vencido}/x.pdf", ct);

        await AssertNoDisponible(response, ct);
    }

    [Fact]
    public async Task AdjuntoDeOtroTenant_404_ConsultaConElTenantDelTicket()
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Consolidado(); // existe SOLO para TenantA

        var response = await _factory.CreateClient().GetAsync($"/api/v1/visor-documento/{Ticket(TenantB, i)}/x.pdf", ct);

        await AssertNoDisponible(response, ct);
        await _factory.Repo.Received(1).GetByIdWithAttachmentsAsync(i.Id, TenantB, Arg.Any<CancellationToken>());
        await _factory.Repo.DidNotReceive().GetByIdWithAttachmentsAsync(i.Id, TenantA, Arg.Any<CancellationToken>());
        await _factory.OtScope.Received().ExecuteInClientTenantScopeAsync(TenantB, Arg.Any<Func<Task<(Flit.Tramites.Application.UseCases.ProcedureInstances.AttachmentDownload?, string?)>>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AdjuntoNoConsolidado_404()
    {
        var ct = TestContext.Current.CancellationToken;
        var i = Consolidado("factura");

        var response = await _factory.CreateClient().GetAsync($"/api/v1/visor-documento/{Ticket(TenantA, i)}/x.pdf", ct);

        await AssertNoDisponible(response, ct);
    }

    private static async Task AssertNoDisponible(HttpResponseMessage response, CancellationToken ct)
    {
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
        (await response.Content.ReadAsStringAsync(ct)).Should().Be("El documento ya no está disponible. Vuelve a abrirlo desde FLIT.");
        response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
    }

    public sealed class Factory : WebApplicationFactory<Program>
    {
        public EphemeralDataProtectionProvider Provider { get; } = new EphemeralDataProtectionProvider();
        public IProcedureInstanceRepository Repo { get; } = Substitute.For<IProcedureInstanceRepository>();
        public IAttachmentStorage Storage { get; } = Substitute.For<IAttachmentStorage>();
        public IOtClientProcedureRepository OtScope { get; } = CrearOtScope();
        public IVisorDocumentoTicketProtector Tickets { get; }

        public Factory() => Tickets = new DataProtectionVisorDocumentoTicketProtector(Provider);

        private static IOtClientProcedureRepository CrearOtScope()
        {
            var repo = Substitute.For<IOtClientProcedureRepository>();
            repo.ExecuteInClientTenantScopeAsync(
                    Arg.Any<Guid>(),
                    Arg.Any<Func<Task<(AttachmentDownload?, string?)>>>(),
                    Arg.Any<CancellationToken>())
                .Returns(call => call.ArgAt<Func<Task<(AttachmentDownload?, string?)>>>(1)());
            return repo;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IVisorDocumentoTicketProtector>();
                services.AddSingleton(Tickets);
                services.AddScoped(_ => Repo);
                services.AddScoped(_ => Storage);
                services.AddScoped(_ => OtScope);
            });
        }
    }
}

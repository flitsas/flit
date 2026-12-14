using Flit.Infrastructure.Security;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace Flit.Infrastructure.Tests;

/// <summary>Bug #14912 — el ticket del visor: ida y vuelta, alterado, vencido y de otro propósito → null.</summary>
public sealed class VisorDocumentoTicketProtectorTests
{
    private readonly EphemeralDataProtectionProvider _provider = new EphemeralDataProtectionProvider();
    private readonly DataProtectionVisorDocumentoTicketProtector _protector;

    public VisorDocumentoTicketProtectorTests() => _protector = new DataProtectionVisorDocumentoTicketProtector(_provider);

    private static readonly VisorDocumentoTicket Ticket = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void IdaYVuelta_DevuelveElMismoContenido_YEsApoUrl()
    {
        var token = _protector.Issue(Ticket);

        token.Should().MatchRegex("^[A-Za-z0-9_-]+$");
        _protector.TryRead(token).Should().Be(Ticket);
        _protector.TryRead(token).Should().Be(Ticket, "se puede usar varias veces dentro de su vida");
    }

    [Fact]
    public void Alterado_Null()
    {
        var token = _protector.Issue(Ticket);
        var alterado = token[..^2] + (token[^2] == 'A' ? 'B' : 'A') + token[^1];

        _protector.TryRead(alterado).Should().BeNull();
        _protector.TryRead("basura").Should().BeNull();
        _protector.TryRead("").Should().BeNull();
    }

    [Fact]
    public void Vencido_Null()
    {
        var vencido = _provider.CreateProtector(DataProtectionVisorDocumentoTicketProtector.Purpose)
            .ToTimeLimitedDataProtector()
            .Protect($"{Ticket.TenantId:N}.{Ticket.InstanceId:N}.{Ticket.AttachmentId:N}", DateTimeOffset.UtcNow.AddSeconds(-1));

        _protector.TryRead(vencido).Should().BeNull();
    }

    [Fact]
    public void OtroPropósito_Null()
    {
        var ajeno = _provider.CreateProtector("otro.proposito")
            .ToTimeLimitedDataProtector()
            .Protect($"{Ticket.TenantId:N}.{Ticket.InstanceId:N}.{Ticket.AttachmentId:N}", TimeSpan.FromMinutes(5));

        _protector.TryRead(ajeno).Should().BeNull();
    }

    [Fact]
    public void VidaDelTicket_EsCincoMinutos() => VisorDocumentoTicket.Vida.Should().Be(TimeSpan.FromMinutes(5));
}

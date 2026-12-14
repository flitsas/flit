using Flit.Api.RateLimiting;
using Flit.Api.Visor;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Tramites;

/// <summary>Bug #14912 — ruta relativa del visor (sin host) y clave de IP del límite de tasa (M-2).</summary>
public sealed class VisorDocumentoLinkFactoryTests
{
    private static readonly VisorDocumentoTicket Ticket = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    private static VisorDocumentoLinkFactory Factory(string ticket = "TICKET-abc_123")
    {
        var tickets = Substitute.For<IVisorDocumentoTicketProtector>();
        tickets.Issue(Arg.Any<VisorDocumentoTicket>()).Returns(ticket);
        return new VisorDocumentoLinkFactory(tickets);
    }

    [Fact]
    public void Ruta_EsRelativa_SinEsquemaNiHost_ConElTicketSinEscapar()
    {
        var url = Factory().Create(Ticket, "consolidado_TRM-2026-000001_ABC123.pdf");

        url.Should().Be("/api/v1/visor-documento/TICKET-abc_123/consolidado_TRM-2026-000001_ABC123.pdf");
        url.Should().StartWith("/").And.NotContain("://");
    }

    [Fact]
    public void Nombre_SeEscapa_TildesEspaciosYEnie()
    {
        var url = Factory().Create(Ticket, "Expediente año ñandú 1.pdf");

        url.Should().Be("/api/v1/visor-documento/TICKET-abc_123/Expediente%20a%C3%B1o%20%C3%B1and%C3%BA%201.pdf");
    }

    [Fact]
    public void NombreConSeparadores_NoRompeLaRuta()
    {
        var url = Factory().Create(Ticket, "a/b?c#d.pdf")!;

        url.Should().EndWith("/a%2Fb%3Fc%23d.pdf");
        url.Split('/').Should().HaveCount(6, "/api/v1/visor-documento/{ticket}/{nombre}");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SinNombre_Null(string? nombre) => Factory().Create(Ticket, nombre!).Should().BeNull();

    // ── M-2: IP del cliente detrás de nginx + Gateway ─────────────────────────────────────────────
    private static HttpContext Ctx(string? xff, string? remote = "10.0.0.9")
    {
        var c = new DefaultHttpContext();
        if (xff is not null)
            c.Request.Headers["X-Forwarded-For"] = xff;
        if (remote is not null)
            c.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(remote);
        return c;
    }

    [Fact]
    public void Ip_UsaLaEntradaQueAgregoNginx_NoLaQueEscribeElCliente()
    {
        // cliente falsifica "1.2.3.4"; nginx agrega la IP real 203.0.113.7; el Gateway (YARP) agrega la de nginx 172.18.0.1.
        VisorDocumentoClientIp.Resolve(Ctx("1.2.3.4, 203.0.113.7, 172.18.0.1"), 1).Should().Be("203.0.113.7");
    }

    [Fact]
    public void Ip_FalsificarElPrimerHop_NoCambiaLaCubeta()
    {
        var a = VisorDocumentoClientIp.Resolve(Ctx("1.1.1.1, 203.0.113.7, 172.18.0.1"), 1);
        var b = VisorDocumentoClientIp.Resolve(Ctx("9.9.9.9, 203.0.113.7, 172.18.0.1"), 1);

        a.Should().Be(b);
    }

    [Fact]
    public void Ip_ClientesDistintos_CubetasDistintas_YNoLaDelGateway()
    {
        var uno = VisorDocumentoClientIp.Resolve(Ctx("203.0.113.7, 172.18.0.1"), 1);
        var dos = VisorDocumentoClientIp.Resolve(Ctx("198.51.100.4, 172.18.0.1"), 1);

        uno.Should().NotBe(dos);
        uno.Should().NotBe("172.18.0.1");
    }

    [Fact]
    public void Ip_SinCabecera_UsaLaConexion() =>
        VisorDocumentoClientIp.Resolve(Ctx(null, "198.51.100.4"), 1).Should().Be("198.51.100.4");

    [Fact]
    public void Ip_CabeceraCortaOHopsExcesivos_NoSaleDelArreglo() =>
        VisorDocumentoClientIp.Resolve(Ctx("203.0.113.7"), 5).Should().Be("203.0.113.7");
}

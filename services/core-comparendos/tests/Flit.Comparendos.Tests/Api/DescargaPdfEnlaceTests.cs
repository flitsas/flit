using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DNS de prueba: «interno.*» resuelve a una IP privada; lo demás, a una pública.</summary>
public sealed class DnsDePrueba : IResolutorDns
{
    public ConcurrentDictionary<string, IPAddress[]> PorHost { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<IPAddress[]> ResolverAsync(string host, CancellationToken ct) =>
        Task.FromResult(PorHost.TryGetValue(host, out var ips) ? ips
            : host.StartsWith("interno.", StringComparison.OrdinalIgnoreCase) ? [IPAddress.Parse("10.0.0.5")] : [IPAddress.Parse("93.184.216.34")]);
}

/// <summary>Servidor web de prueba: responde lo registrado por URL y anota cada pedido.</summary>
public sealed class WebDePrueba : HttpMessageHandler
{
    public ConcurrentDictionary<string, Func<HttpResponseMessage>> PorUrl { get; } = new(StringComparer.Ordinal);
    public ConcurrentQueue<string> Pedidos { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        Pedidos.Enqueue(url);
        return Task.FromResult(PorUrl.TryGetValue(url, out var r) ? r() : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public static HttpResponseMessage Pdf(string marcador) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes($"%PDF-1.4\n% {marcador}\n%%EOF\n")) };
}

/// <summary>Segunda vuelta B2: defensas contra SSRF del PDF por enlace.</summary>
public sealed class DescargaPdfEnlaceTests
{
    private static readonly string[] Medellin = ["medellin.gov.co"];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("https://docs.medellin.gov.co/r/1.pdf", null)]
    [InlineData("https://medellin.gov.co/r/1.pdf", null)]
    [InlineData("http://docs.medellin.gov.co/r/1.pdf", "solo https")]
    [InlineData("https://user:clave@docs.medellin.gov.co/1.pdf", "la URL trae credenciales")]
    [InlineData("https://docs.medellin.gov.co:8443/1.pdf", "puerto no permitido")]
    [InlineData("https://10.0.0.5/1.pdf", "el host es una IP")]
    [InlineData("https://[::1]/1.pdf", "el host es una IP")]
    [InlineData("https://localhost/1.pdf", "host local")]
    [InlineData("https://medellin.gov.co.atacante.com/1.pdf", "el host no es del organismo")]
    [InlineData("https://falsomedellin.gov.co/1.pdf", "el host no es del organismo")]
    [InlineData("https://r.us-east-1.awstrack.me/L0/https:%2F%2Fservice-mail.gse.com.co%2F1.pdf", "el host no es del organismo")]
    public void MotivoUrl(string url, string? esperado) => DescargaPdfEnlace.MotivoUrl(new Uri(url), Medellin).Should().Be(esperado);

    [Theory]
    [InlineData("10.1.2.3", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("192.168.1.10", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("93.184.216.34", true)]
    [InlineData("2800:3f0:4005:800::200e", true)]
    public void EsPublica(string ip, bool esperado) => DescargaPdfEnlace.EsPublica(IPAddress.Parse(ip)).Should().Be(esperado);

    private static (DescargaPdfEnlace D, WebDePrueba Web, DnsDePrueba Dns) Armar()
    {
        var web = new WebDePrueba();
        var dns = new DnsDePrueba();
        return (new DescargaPdfEnlace(new HttpClient(web), dns), web, dns);
    }

    [Fact]
    public async Task Baja_ElPdfDelOrganismo()
    {
        var (d, web, _) = Armar();
        web.PorUrl["https://docs.medellin.gov.co/r/202500000000001.pdf"] = () => WebDePrueba.Pdf("ok");
        var (pdf, motivo) = await d.BajarAsync("Adjuntos: * 202500000000001.pdf [descargar] <https://docs.medellin.gov.co/r/202500000000001.pdf>", Medellin, Ct);
        motivo.Should().BeNull();
        pdf!.Nombre.Should().Be("202500000000001.pdf");
        Encoding.ASCII.GetString(pdf.Contenido).Should().StartWith("%PDF-");
    }

    [Fact]
    public async Task DnsPrivado_NoConecta()
    {
        var (d, web, _) = Armar();
        var (pdf, motivo) = await d.BajarAsync("https://interno.medellin.gov.co/1.pdf", Medellin, Ct);
        pdf.Should().BeNull();
        motivo.Should().Contain("IP pública");
        web.Pedidos.Should().BeEmpty("no se conecta a un host que resuelve a una red privada");
    }

    [Fact]
    public async Task UnaIpPrivadaEntreVarias_NoConecta()
    {
        var (d, web, dns) = Armar();
        dns.PorHost["docs.medellin.gov.co"] = [IPAddress.Parse("93.184.216.34"), IPAddress.Parse("169.254.169.254")];
        (await d.BajarAsync("https://docs.medellin.gov.co/1.pdf", Medellin, Ct)).Pdf.Should().BeNull();
        web.Pedidos.Should().BeEmpty();
    }

    [Fact]
    public async Task RedireccionAOtroHost_NoSeSigue_YAlMismoHostSi()
    {
        var (d, web, _) = Armar();
        web.PorUrl["https://docs.medellin.gov.co/a.pdf"] = () => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://169.254.169.254/latest/meta-data") } };
        web.PorUrl["https://docs.medellin.gov.co/b.pdf"] = () => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("/c.pdf", UriKind.Relative) } };
        web.PorUrl["https://docs.medellin.gov.co/c.pdf"] = () => WebDePrueba.Pdf("c");

        var (a, motivoA) = await d.BajarAsync("https://docs.medellin.gov.co/a.pdf", Medellin, Ct);
        a.Should().BeNull();
        motivoA.Should().Be("redirección no permitida: el host es una IP");
        web.Pedidos.Should().NotContain(p => p.Contains("169.254", StringComparison.Ordinal));
        (await d.BajarAsync("https://docs.medellin.gov.co/b.pdf", Medellin, Ct)).Pdf!.Nombre.Should().Be("c.pdf");
    }

    [Fact]
    public async Task NoPdf_OMuyGrande_SeRechaza()
    {
        var (d, web, _) = Armar();
        web.PorUrl["https://docs.medellin.gov.co/html.pdf"] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>login</html>") };
        web.PorUrl["https://docs.medellin.gov.co/grande.pdf"] = () =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("%PDF-"u8.ToArray()) };
            r.Content.Headers.ContentLength = 25L * 1024 * 1024;
            return r;
        };
        (await d.BajarAsync("https://docs.medellin.gov.co/html.pdf", Medellin, Ct)).Pdf.Should().BeNull();
        (await d.BajarAsync("https://docs.medellin.gov.co/grande.pdf", Medellin, Ct)).Motivo.Should().Contain("20 MB");
    }

    // ---------------- HU #15049: rastreador + servidor de descarga aprendido (caso Medellín) ----------------

    private const string Rastreo = "https://abc.r.us-east-1.awstrack.me/L0/https:%2F%2Fservice-mail.gse.com.co%2Fd%2F1.pdf/1/xyz";
    private const string Final = "https://service-mail.gse.com.co/d/1.pdf";
    private static readonly string[] Awstrack = ["awstrack.me"];

    private static HttpResponseMessage Redirigir(string a) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(a) } };

    [Fact]
    public async Task Rastreador_HaciaServidorNoAprendido_NoSePide_YDevuelveElHost()
    {
        var (d, web, _) = Armar();
        web.PorUrl[Rastreo] = () => Redirigir(Final);
        web.PorUrl[Final] = () => WebDePrueba.Pdf("medellin");

        var r = await d.BajarAsync($"Adjuntos: * documento.pdf [descargar] <{Rastreo}>", new HostsPermitidos(Medellin, [], Awstrack), Ct);

        r.Pdf.Should().BeNull();
        r.Motivo.Should().Be("redirección a otro host");
        r.HostNoConfiable.Should().Be("service-mail.gse.com.co");
        web.Pedidos.Should().Equal(Rastreo);
    }

    [Fact]
    public async Task Rastreador_HaciaServidorAprendido_BajaElPdf()
    {
        var (d, web, _) = Armar();
        web.PorUrl[Rastreo] = () => Redirigir(Final);
        web.PorUrl[Final] = () => WebDePrueba.Pdf("medellin");

        var r = await d.BajarAsync($"<{Rastreo}>", new HostsPermitidos(Medellin, ["service-mail.gse.com.co"], Awstrack), Ct);

        r.Motivo.Should().BeNull();
        r.Pdf!.Url.Should().Be(Final);
        web.Pedidos.Should().Equal(Rastreo, Final);
    }

    [Fact]
    public void ServidorAprendido_EsHostExacto_NoSusSubdominiosNiElPadre()
    {
        var p = new HostsPermitidos(Medellin, ["service-mail.gse.com.co"], Awstrack);
        DescargaPdfEnlace.Clasificar(new Uri("https://service-mail.gse.com.co/x.pdf"), p).Should().Be(DescargaPdfEnlace.TipoHost.Destino);
        DescargaPdfEnlace.Clasificar(new Uri("https://gse.com.co/x.pdf"), p).Should().Be(DescargaPdfEnlace.TipoHost.Ajeno);
        DescargaPdfEnlace.Clasificar(new Uri("https://otro.service-mail.gse.com.co/x.pdf"), p).Should().Be(DescargaPdfEnlace.TipoHost.Ajeno);
        DescargaPdfEnlace.Clasificar(new Uri("https://abc.r.us-east-1.awstrack.me/L0"), p).Should().Be(DescargaPdfEnlace.TipoHost.Rastreador);
        DescargaPdfEnlace.Clasificar(new Uri("https://awstrack.me.atacante.com/L0"), p).Should().Be(DescargaPdfEnlace.TipoHost.Ajeno);
    }

    [Fact]
    public async Task Rastreador_NuncaEsDestino_NiSeLeeSuContenido()
    {
        var (d, web, _) = Armar();
        web.PorUrl[Rastreo] = () => WebDePrueba.Pdf("del-rastreador");
        var r = await d.BajarAsync(Rastreo, new HostsPermitidos(Medellin, ["service-mail.gse.com.co"], Awstrack), Ct);
        r.Pdf.Should().BeNull();
        r.Motivo.Should().Be("un rastreador de clics no puede ser el destino");
    }

    [Fact]
    public async Task Rastreador_HaciaIpInterna_OHttp_OCredenciales_NoSeSigue()
    {
        var (d, web, dns) = Armar();
        var permitidos = new HostsPermitidos(Medellin, ["service-mail.gse.com.co", "interno.medellin.gov.co"], Awstrack);
        foreach (var (destino, motivo) in new[]
        {
            ("https://169.254.169.254/latest", "redirección no permitida: el host es una IP"),
            ("http://service-mail.gse.com.co/1.pdf", "redirección no permitida: solo https"),
            ("https://u:p@service-mail.gse.com.co/1.pdf", "redirección no permitida: la URL trae credenciales"),
            ("https://service-mail.gse.com.co:8443/1.pdf", "redirección no permitida: puerto no permitido"),
        })
        {
            web.PorUrl[Rastreo] = () => Redirigir(destino);
            (await d.BajarAsync(Rastreo, permitidos, Ct)).Motivo.Should().Be(motivo);
        }

        // Destino aprendido que resuelve a una IP privada: no se conecta.
        web.PorUrl[Rastreo] = () => Redirigir("https://interno.medellin.gov.co/1.pdf");
        (await d.BajarAsync(Rastreo, permitidos, Ct)).Motivo.Should().Contain("IP pública");
        web.Pedidos.Should().OnlyContain(p => p == Rastreo);
        dns.PorHost.Should().BeEmpty();
    }

    [Fact]
    public async Task RastreadorNoListado_NoSePide()
    {
        var (d, web, _) = Armar();
        (await d.BajarAsync("https://click.otro-rastreador.com/x", new HostsPermitidos(Medellin, ["service-mail.gse.com.co"], Awstrack), Ct)).Motivo
            .Should().Be("el host no es del organismo");
        web.Pedidos.Should().BeEmpty();
    }

    [Fact]
    public async Task Rastreadores_EnCadena_TopeDeRedirecciones()
    {
        var (d, web, _) = Armar();
        for (var i = 0; i < 6; i++)
        {
            var siguiente = $"https://r{i + 1}.awstrack.me/x";
            web.PorUrl[$"https://r{i}.awstrack.me/x"] = () => Redirigir(siguiente);
        }
        (await d.BajarAsync("https://r0.awstrack.me/x", new HostsPermitidos(Medellin, [], Awstrack), Ct)).Motivo.Should().Be("demasiadas redirecciones");
        web.Pedidos.Should().HaveCount(DescargaPdfEnlace.MaxRedirecciones + 1);
    }

    [Fact]
    public async Task HostAjeno_NoSePide()
    {
        var (d, web, _) = Armar();
        (await d.BajarAsync("Descargue aquí: https://atacante.example.com/1.pdf y http://docs.medellin.gov.co/2.pdf", Medellin, Ct)).Pdf.Should().BeNull();
        web.Pedidos.Should().BeEmpty();
    }
}

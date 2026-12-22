using Flit.Gateway.Logging;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace Flit.Gateway.Tests;

/// <summary>
/// Bug #14912 (H-1) — el ticket del visor es una credencial en la RUTA: el log de peticiones del Gateway no puede escribirlo
/// ni escribir el nombre (radicado y placa). Se monta el mismo <c>UseSerilogRequestLogging</c> y el mismo filtro que el Gateway.
/// </summary>
public sealed class VisorDocumentoLogMaskingTests
{
    private const string Ticket = "CfDJ8SECRETO-del-ticket_123";
    private const string Nombre = "consolidado_TRM-2026-000001_ABC123.pdf";

    private sealed class Sink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) { lock (Events) Events.Add(logEvent); }
    }

    private static async Task<(Sink Sink, HttpResponseMessage Response)> RunAsync(string path)
    {
        var sink = new Sink();
        var logger = new LoggerConfiguration()
            .Filter.ByExcluding(VisorDocumentoLogMasking.LlevaTicket)
            .WriteTo.Sink(sink)
            .CreateLogger();

        using var host = await new HostBuilder()
            .UseSerilog(logger)
            .ConfigureWebHost(web => web
                .UseTestServer()
                .Configure(app =>
                {
                    app.UseSerilogRequestLogging(o =>
                    {
                        o.Logger = logger;
                        o.GetMessageTemplateProperties = VisorDocumentoLogMasking.TemplateProperties;
                    });
                    app.Run(ctx => ctx.Response.WriteAsync("ok"));
                }))
            .StartAsync(TestContext.Current.CancellationToken);

        var response = await host.GetTestClient().GetAsync(path, TestContext.Current.CancellationToken);
        // Simula el «Proxying to {targetUrl}» de YARP, que sí lleva la URL completa.
        logger.Information("Proxying to {targetUrl}", $"http://core-api:4003{path}");
        return (sink, response);
    }

    [Fact]
    public async Task RutaDelVisor_NiElTicketNiElNombreLlegaAlLog()
    {
        var (sink, response) = await RunAsync($"/api/v1/visor-documento/{Ticket}/{Uri.EscapeDataString(Nombre)}");

        response.IsSuccessStatusCode.Should().BeTrue();
        sink.Events.Should().NotBeEmpty("el log de la petición se sigue escribiendo");
        var todo = string.Join("\n", sink.Events.Select(e => e.RenderMessage() + string.Join(",", e.Properties.Values)));
        todo.Should().Contain("/api/v1/visor-documento/***");
        todo.Should().NotContain(Ticket).And.NotContain("ABC123").And.NotContain("TRM-2026");
        sink.Events.Should().NotContain(e => e.MessageTemplate.Text.StartsWith("Proxying", StringComparison.Ordinal),
            "el evento de YARP con la URL completa se descarta");
    }

    [Fact]
    public async Task OtraRuta_SeRegistraIntacta()
    {
        var (sink, _) = await RunAsync("/api/v1/tramites/instances");

        var todo = string.Join("\n", sink.Events.Select(e => e.RenderMessage()));
        todo.Should().Contain("/api/v1/tramites/instances");
        sink.Events.Should().Contain(e => e.MessageTemplate.Text.StartsWith("Proxying", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/api/v1/visor-documento/x/y.pdf", "/api/v1/visor-documento/***")]
    [InlineData("/API/V1/VISOR-DOCUMENTO/x/y.pdf", "/api/v1/visor-documento/***")]
    [InlineData("/api/v1/tramites", "/api/v1/tramites")]
    [InlineData(null, "")]
    public void Mask(string? path, string esperado) => VisorDocumentoLogMasking.Mask(path).Should().Be(esperado);
}

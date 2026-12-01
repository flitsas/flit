using System.Net;
using System.Text;
using System.Text.Json;
using Flit.DrFlit.Application.SupportCases;
using Flit.Infrastructure.DrFlit;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Flit.Infrastructure.Tests.DrFlit;

/// <summary>
/// Épica #14777 — <see cref="AzureDevOpsSupportCaseClient.AddCommentAsync"/> (comentario en un Bug ya radicado) y el origen propio del
/// ticket de la solicitud de ayuda de identidad (prefijo y línea «Origen» distintos de DR. FLIT).
/// <para>Uso: <c>var r = await client.AddCommentAsync(13001, "&lt;p&gt;hola&lt;/p&gt;", ct); // r.Added, r.ErrorCode</c></para>
/// </summary>
[Collection(DrFlitEnvVarsTestGroup.Name)]
public sealed class AzureDevOpsSupportCaseClientCommentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AzureDevOpsSupportCaseClient Client(RecordingHandler handler, AzureDevOpsOptions? ado = null) =>
        new(
            new HttpClient(handler),
            Options.Create(ado ?? new AzureDevOpsOptions { Pat = "pat-de-prueba", TimeoutSeconds = 1 }),
            Options.Create(new DrFlitFieldMappingOptions()),
            NullLogger<AzureDevOpsSupportCaseClient>.Instance);

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Comenta_el_work_item_con_POST_al_endpoint_de_comentarios_y_el_texto_en_el_cuerpo()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, """{"id":1,"text":"ok"}"""));

        var result = await Client(handler).AddCommentAsync(13001, "<p>Nueva <b>novedad</b></p>", Ct);

        result.Should().Be(DrFlitCommentResult.Ok);
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Post);
        request.Uri.AbsoluteUri.Should().StartWith("https://dev.azure.com/FlitDevOps/FLIT%20-%20SOPORTE/_apis/wit/workItems/13001/comments?api-version=7.1-preview");
        using var doc = JsonDocument.Parse(request.Body!);
        doc.RootElement.GetProperty("text").GetString().Should().Be("<p>Nueva <b>novedad</b></p>");
        request.Authorization.Should().Be("Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(":pat-de-prueba")));
    }

    [Fact]
    public async Task Sin_PAT_no_llama_a_Azure_DevOps_y_reporta_not_configured()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}"));

        var result = await Client(handler, new AzureDevOpsOptions { Pat = "" }).AddCommentAsync(13001, "<p>x</p>", Ct);

        result.Should().Be(DrFlitCommentResult.Failed("not_configured"));
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Un_4xx_se_reporta_sin_reintentar_y_un_5xx_se_reintenta_una_vez()
    {
        var client4 = new RecordingHandler(_ => Json(HttpStatusCode.NotFound, "{}"));
        (await Client(client4).AddCommentAsync(13001, "<p>x</p>", Ct)).Should().Be(DrFlitCommentResult.Failed("http_404"));
        client4.Requests.Should().HaveCount(1);

        var client5 = new RecordingHandler(_ => Json(HttpStatusCode.ServiceUnavailable, "{}"));
        (await Client(client5).AddCommentAsync(13001, "<p>x</p>", Ct)).Should().Be(DrFlitCommentResult.Failed("http_503"));
        client5.Requests.Should().HaveCount(2, "un reintento ante 5xx, igual que la creación");
    }

    [Fact]
    public async Task Un_id_de_work_item_invalido_no_llama_a_nadie()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}"));

        (await Client(handler).AddCommentAsync(0, "<p>x</p>", Ct)).Should().Be(DrFlitCommentResult.Failed("invalid_work_item"));
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task El_ticket_con_origen_propio_usa_su_prefijo_y_su_linea_de_origen()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, """{"id":13001,"rev":1}"""));
        var ticket = new DrFlitSupportTicket(
            "Solicitud de ayuda en validación de identidad · FT1-0000012", "Ana <b>Prueba</b>", "ana@example.test", null, "Compañía Demo",
            "[01/12/2026 10:00] Paso: Firma\nNo puedo firmar", "Contactar al cliente", DrFlitCaseFrequency.UnaVez, DrFlitCasePriority.Media,
            DrFlitDeployEnvironment.DEV, "Validación de Identidad", new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero),
            OriginPrefix: "[ Validación de identidad ]", OriginDescription: "Solicitud de ayuda del cliente en la captura de identidad");

        var result = await Client(handler).CreateBugAsync(ticket, [], Ct);

        result.Created.Should().BeTrue();
        using var doc = JsonDocument.Parse(handler.Requests.Single().Body!);
        var fields = doc.RootElement.EnumerateArray()
            .Where(op => op.GetProperty("path").GetString()!.StartsWith("/fields/", StringComparison.Ordinal))
            .ToDictionary(op => op.GetProperty("path").GetString()!["/fields/".Length..], op => op.GetProperty("value").Clone());
        fields["System.Title"].GetString().Should().StartWith("[ Validación de identidad ] Solicitud de ayuda");
        fields["Custom.AffectedModule"].GetString().Should().Be("Validación de Identidad");
        var html = fields["Microsoft.VSTS.TCM.ReproSteps"].GetString()!;
        html.Should().Contain("Origen: Solicitud de ayuda del cliente en la captura de identidad")
            .And.NotContain("DR. FLIT (chat de la plataforma)")
            .And.NotContain("<b>Prueba</b>", "el nombre del cliente va codificado");
    }

    [Fact]
    public async Task El_ticket_sin_origen_propio_conserva_el_prefijo_y_el_origen_de_DR_FLIT()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, """{"id":13001,"rev":1}"""));
        var ticket = new DrFlitSupportTicket(
            "No puedo subir la factura", "Ana", "ana@example.test", null, "Demo", "Detalle", "Esperado",
            DrFlitCaseFrequency.Siempre, DrFlitCasePriority.Alta, DrFlitDeployEnvironment.QA, null, DateTimeOffset.UtcNow);

        await Client(handler).CreateBugAsync(ticket, [], Ct);

        using var doc = JsonDocument.Parse(handler.Requests.Single().Body!);
        var body = doc.RootElement.ToString();
        body.Should().Contain("[ DR. FLIT ] No puedo subir la factura").And.Contain("DR. FLIT (chat de la plataforma)");
    }

    internal sealed record Recorded(HttpMethod Method, Uri Uri, string? Body, string? Authorization);

    private sealed class RecordingHandler(Func<Recorded, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<Recorded> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var recorded = new Recorded(request.Method, request.RequestUri!, body, request.Headers.Authorization?.ToString());
            Requests.Add(recorded);
            return responder(recorded);
        }
    }
}

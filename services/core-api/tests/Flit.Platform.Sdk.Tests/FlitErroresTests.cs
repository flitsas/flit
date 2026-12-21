using System.Net;
using Flit.Api.Telemetry;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace Flit.Platform.Sdk.Tests;

/// <summary>Los errores no controlados no muestran detalle interno, tampoco con el ambiente en Development.</summary>
public sealed class FlitErroresTests
{
    private sealed record Cuerpo(string Dato);

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task ErrorNoControlado_Responde500SinDetalle(string ambiente)
    {
        await using var app = await AppAsync(ambiente);

        var respuesta = await app.GetTestClient().GetAsync(new Uri("/falla", UriKind.Relative), TestContext.Current.CancellationToken);

        respuesta.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        respuesta.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await respuesta.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .Should().NotContain("dato interno").And.NotContain("InvalidOperationException").And.NotContain(" at ");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task CuerpoIlegible_Responde400SinDetalle(string ambiente)
    {
        await using var app = await AppAsync(ambiente);
        using var contenido = new StringContent("{", System.Text.Encoding.UTF8, "application/json");

        var respuesta = await app.GetTestClient().PostAsync(new Uri("/cuerpo", UriKind.Relative), contenido, TestContext.Current.CancellationToken);

        respuesta.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await respuesta.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().NotContain("Exception");
    }

    private static async Task<WebApplication> AppAsync(string ambiente)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = ambiente });
        builder.WebHost.UseTestServer();
        var app = builder.Build();
        app.UseFlitErrores();
        app.MapGet("/falla", string () => throw new InvalidOperationException("dato interno"));
        app.MapPost("/cuerpo", (Cuerpo c) => c.Dato);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Admin.Tests.Companies;
using Flit.Api.Authorization;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>SQL directo, por su propia conexión, contra la base que usa el API en la prueba.</summary>
internal sealed class SqlDirecto(string cadena)
{
    public static SqlDirecto De(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        return new SqlDirecto(scope.ServiceProvider.GetRequiredService<FlitDbContext>().Database.GetConnectionString()!);
    }

    public async Task<NpgsqlConnection> AbrirAsync(CancellationToken ct)
    {
        var conexion = new NpgsqlConnection(cadena);
        await conexion.OpenAsync(ct);
        return conexion;
    }

    public async Task EjecutarAsync(string sql, CancellationToken ct)
    {
        await using var conexion = await AbrirAsync(ct);
        await using var comando = new NpgsqlCommand(sql, conexion);
        await comando.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Primera columna de la primera fila, o el valor por omisión de <typeparamref name="T"/> si es null o no hay filas.</summary>
    public async Task<T?> EscalarAsync<T>(string sql, CancellationToken ct)
    {
        await using var conexion = await AbrirAsync(ct);
        await using var comando = new NpgsqlCommand(sql, conexion);
        return await comando.ExecuteScalarAsync(ct) is T valor ? valor : default;
    }

    /// <summary>Espera a que otra sesión quede bloqueada en <paramref name="fragmento"/>, o a que termine <paramref name="peticion"/>.</summary>
    public async Task<bool> QuedaBloqueadaAsync(string fragmento, Task peticion, CancellationToken ct)
    {
        for (var i = 0; i < 200 && !peticion.IsCompleted; i++)
        {
            var bloqueadas = await EscalarAsync<long>(
                $"""
                SELECT count(*) FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE '%{fragmento}%'
                """,
                ct);
            if (bloqueadas > 0)
                return true;
            await Task.Delay(50, ct);
        }

        return false;
    }
}

internal static class MontosAnualesTestSupport
{
    public static readonly string[] RolesSinAcceso = ["AdminCompany", "ot_admin", "Gerente", "Gestor"];

    public static HttpClient ClienteAdmin(WebApplicationFactory<Program> factory, Guid? usuario = null) =>
        CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateSuperAdminToken(usuario ?? Guid.NewGuid()));

    public static Task<HttpResponseMessage> PutJsonAsync(HttpClient client, string ruta, string json, CancellationToken ct) =>
        client.PutAsync(ruta, new StringContent(json, Encoding.UTF8, "application/json"), ct);

    public static async Task<JsonElement> OkAsync(
        HttpResponseMessage response, CancellationToken ct, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(status, body);
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    public static async Task ErrorAsync(
        HttpResponseMessage response, HttpStatusCode status, string error, int? itemIndex, CancellationToken ct)
    {
        var cuerpo = await CotizacionTestSupport.EsperarErrorAsync(response, status, error, ct);
        if (itemIndex is { } i)
            cuerpo.GetProperty("itemIndex").GetInt32().Should().Be(i);
        else
            cuerpo.TryGetProperty("itemIndex", out _).Should().BeFalse();
        cuerpo.EnumerateObject().Count().Should().Be(itemIndex is null ? 1 : 2, "nada más sale al cliente");
    }

    /// <summary>SF-1: 401 sin token, 403 a los demás roles, en cada verbo; y la política está en todas las rutas.</summary>
    public static async Task SoloSuperAdminAsync(
        WebApplicationFactory<Program> factory,
        Func<string, bool> esRuta,
        int rutasEsperadas,
        IReadOnlyList<(HttpMethod Metodo, string Ruta, object? Cuerpo)> peticiones,
        CancellationToken ct)
    {
        var rutas = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => esRuta(e.RoutePattern.RawText ?? string.Empty))
            .ToList();
        rutas.Should().HaveCount(rutasEsperadas);
        rutas.Should().OnlyContain(r => r.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Any(a => a.Policy == AdminAuthorization.SuperAdminPolicy));

        foreach (var (metodo, ruta, cuerpo) in peticiones)
        {
            (await EnviarAsync(null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{metodo} {ruta}");
            foreach (var rol in RolesSinAcceso)
                (await EnviarAsync(TestTokenFactory.CreateOtAdminToken(Guid.NewGuid(), rol)))
                    .StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{rol}: {metodo} {ruta}");

            async Task<HttpResponseMessage> EnviarAsync(string? token)
            {
                using var client = CotizacionTestSupport.Cliente(factory, token);
                using var peticion = new HttpRequestMessage(metodo, ruta)
                {
                    Content = cuerpo is null ? null : JsonContent.Create(cuerpo),
                };
                return await client.SendAsync(peticion, ct);
            }
        }
    }
}

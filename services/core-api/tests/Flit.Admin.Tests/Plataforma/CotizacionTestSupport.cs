using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Flit.Infrastructure.Persistence;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// Apoyo común de las pruebas del tarifario de compañía (Épica #15203): tokens sin actor,
/// interceptores de EF para simular cortes y carreras, y captura del SQL emitido.
/// </summary>
internal static class CotizacionTestSupport
{
    /// <summary>Valores de <c>sub</c> que no identifican a una persona: ausente y sin formato GUID.</summary>
    public static readonly string?[] SubsSinActor = [null, "no-es-guid"];

    public static string TokenConSub(string role, string? sub)
    {
        var claims = new List<Claim> { new("role", role) };
        if (sub is not null)
            claims.Add(new Claim("sub", sub));

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))),
                SecurityAlgorithms.HmacSha256),
        });
    }

    public static HttpClient Cliente(WebApplicationFactory<Program> factory, string? token)
    {
        var client = factory.CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static WebApplicationFactory<Program> ConInterceptores(
        WebApplicationFactory<Program> factory,
        params IInterceptor[] interceptores) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureDbContext<FlitDbContext>(options => options.AddInterceptors(interceptores))));

    public static async Task<JsonElement> EsperarErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string error,
        CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(status, body);
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("error").GetString().Should().Be(error);
        return doc.RootElement.Clone();
    }
}

/// <summary>Guarda el SQL que EF envía a la base, para comprobar qué tablas toca un flujo.</summary>
internal sealed class CapturaSql : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _sql = new();

    public IReadOnlyCollection<string> Sql => _sql;

    public void Reiniciar() => _sql.Clear();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        _sql.Enqueue(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        _sql.Enqueue(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

/// <summary>
/// Corta la conexión una sola vez en el commit: antes de que la base lo aplique, o después (se aplicó
/// pero la respuesta se perdió). Solo cuenta el commit que guarda una entidad de
/// <paramref name="tabla"/>: los de otros servicios del host no gastan el corte (CR-2).
/// </summary>
internal sealed class CorteEnElCommit(bool despuesDeAplicado, string tabla = "transit_office_tariff_imports")
    : DbTransactionInterceptor
{
    private int _disparos;

    public int Disparos => _disparos;

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (!despuesDeAplicado)
            Cortar(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (despuesDeAplicado)
            Cortar(eventData.Context);
        return Task.CompletedTask;
    }

    private void Cortar(DbContext? context)
    {
        if (context?.ChangeTracker.Entries().Any(e => e.Metadata.GetTableName() == tabla) == true
            && Interlocked.Exchange(ref _disparos, 1) == 0)
            throw new NpgsqlException("corte simulado en el commit", new TimeoutException());
    }
}

/// <summary>
/// Ejecuta una acción una sola vez, justo antes del guardado que lleva una entidad de
/// <paramref name="tabla"/> en estado <paramref name="estado"/>.
/// </summary>
internal sealed class AccionAntesDeGuardar(string tabla, EntityState estado, Func<DbContext, Task> accion)
    : SaveChangesInterceptor
{
    private int _disparos;

    public int Disparos => _disparos;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var context = eventData.Context!;
        if (_disparos == 0
            && context.ChangeTracker.Entries().Any(e => e.State == estado && e.Metadata.GetTableName() == tabla))
        {
            Interlocked.Increment(ref _disparos);
            await accion(context);
        }

        return result;
    }

    /// <summary>Corte de red que Npgsql clasifica como transitorio y EF reintenta.</summary>
    public static Task CorteTransitorio(DbContext context) =>
        throw new NpgsqlException("corte simulado", new TimeoutException());

    /// <summary>Otra persona escribe por su propia conexión.</summary>
    public static Func<DbContext, Task> CambioAjeno(string sql) => async context =>
    {
        await using var connection = new NpgsqlConnection(context.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        (await command.ExecuteNonQueryAsync()).Should().BeGreaterThan(0, "el cambio ajeno debe ocurrir");
    };
}

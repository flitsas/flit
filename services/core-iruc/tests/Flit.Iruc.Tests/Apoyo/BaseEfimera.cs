using Flit.Iruc.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests.Apoyo;

/// <summary>
/// Base efímera propia por clase de pruebas, migrada con las migraciones reales, en el Postgres de
/// <c>ConnectionStrings__Core</c>. Sin motor se omite en local y falla en CI (mismo criterio que ServicioHostTests).
/// </summary>
public abstract class BaseEfimera : IAsyncLifetime
{
    private string _database = string.Empty;

    protected string? Omitir { get; private set; }

    protected string ConexionBase => _database;

    public async ValueTask InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__Core") ?? $"Host=127.0.0.1;Port=5432;Username={Environment.UserName}";
        _database = new NpgsqlConnectionStringBuilder(server) { Database = $"flit_iru_{Guid.NewGuid():N}"[..30] }.ConnectionString;
        try
        {
            await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{new NpgsqlConnectionStringBuilder(_database).Database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
        catch (NpgsqlException ex) when (!string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Omitir = $"Postgres no alcanzable: {ex.Message}";
            return;
        }

        await using var db = NuevoContexto();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (Omitir is not null)
            return;
        NpgsqlConnection.ClearAllPools();
        await using var db = NuevoContexto();
        await db.Database.EnsureDeletedAsync();
    }

    protected IrucDb NuevoContexto(ILoggerFactory? logs = null)
    {
        var options = new DbContextOptionsBuilder<IrucDb>();
        IrucDb.Configure(options, _database);
        if (logs is not null)
            options.UseLoggerFactory(logs);
        return new IrucDb(options.Options);
    }
}

/// <summary>Recoge todo lo que se registra (mensaje y excepción completa) para poder afirmar qué NO aparece en un log.</summary>
public sealed class RegistroCapturado : ILoggerProvider, ILogger
{
    private readonly List<string> _lineas = [];

    public IReadOnlyList<string> Lineas
    {
        get
        {
            lock (_lineas)
                return [.. _lineas];
        }
    }

    public string Todo => string.Join('\n', Lineas);

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var estructurado = state is IEnumerable<KeyValuePair<string, object?>> pares
            ? string.Join(' ', pares.Select(p => $"{p.Key}={p.Value}"))
            : string.Empty;
        var linea = $"{logLevel}: {formatter(state, exception)} | {estructurado} | {exception}";
        lock (_lineas)
            _lineas.Add(linea);
    }

    public void Dispose()
    {
    }

    public ILoggerFactory ComoFabrica() => LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(this));
}

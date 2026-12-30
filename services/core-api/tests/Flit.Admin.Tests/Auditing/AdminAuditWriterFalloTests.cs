using System.Collections.Concurrent;
using Flit.Admin.Application.Auditing;
using Flit.Infrastructure.Auditing;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Flit.Admin.Tests.Auditing;

/// <summary>
/// HU #15310 (SG-4) — si el rastro administrativo no se puede guardar, la operación sigue, pero queda un error en el log.
/// </summary>
public sealed class AdminAuditWriterFalloTests : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<(LogLevel Nivel, string Texto)> _log = new();

    [Fact]
    public async Task SG4_BaseCaida_NoLanza_YRegistraElErrorSinLosValores()
    {
        var servicios = new ServiceCollection()
            .AddLogging(l => l.AddProvider(this))
            .BuildServiceProvider();
        await using var _ = servicios;
        var escritor = ActivatorUtilities.CreateInstance<AdminAuditWriter>(servicios); // sin IIdentityDb: escribir falla
        var (actor, compania) = (Guid.NewGuid(), Guid.NewGuid());

        await escritor.WriteAsync(
            new AdminAuditEntry(
                compania, null, "tramites", "quote_simulation", "simulate", "success", null, actor, "COMPANY", compania,
                "CENTINELAIP", "CENTINELANAVEGADOR", NewValue: "CENTINELAVALOR"),
            TestContext.Current.CancellationToken);

        var (nivel, texto) = _log.Should().ContainSingle().Subject;
        nivel.Should().Be(LogLevel.Error);
        texto.Should().Contain("quote_simulation").And.Contain("simulate").And.Contain(actor.ToString()).And.Contain(compania.ToString())
            .And.Contain(nameof(InvalidOperationException)).And.NotContain("CENTINELA");
    }

    public ILogger CreateLogger(string categoryName) => this;

    public void Dispose()
    {
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _log.Enqueue((logLevel, $"{formatter(state, exception)} {exception}"));
}

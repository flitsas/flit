using Flit.Infrastructure.OtRules;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Infrastructure.Tests.OtRules;

/// <summary>
/// En InMemory no hay RLS: se afirma que, con fila, el switch ON se lee para el tenant del trámite
/// (el worker masivo debe ver lo mismo que el envío manual). Sin fila = apagado (bloquea).
/// </summary>
public sealed class SoatRuntValidationPolicyTests
{
    private static FlitDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"soat-runt-policy-{Guid.NewGuid():N}").Options);

    [Fact]
    public async Task CompaniaConOpcionActiva_PermiteContinuar()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        await using var db = NewDb();
        db.TenantOperationalPolicies.Add(new TenantOperationalPolicy
        {
            Id = Guid.NewGuid(),
            TenantId = tenant,
            ValidateSoatWithRunt = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);

        var activa = await new SoatRuntValidationPolicy(db).IsEnabledAsync(tenant, ct);

        activa.Should().BeTrue();
    }

    [Fact]
    public async Task SinFilaDePoliticas_QuedaApagada()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = NewDb();

        var activa = await new SoatRuntValidationPolicy(db).IsEnabledAsync(Guid.NewGuid(), ct);

        activa.Should().BeFalse();
    }

    [Fact]
    public async Task OpcionDeOtraCompania_NoSeAplica()
    {
        var ct = TestContext.Current.CancellationToken;
        var tramite = Guid.NewGuid();
        await using var db = NewDb();
        db.TenantOperationalPolicies.Add(new TenantOperationalPolicy
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            ValidateSoatWithRunt = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);

        var activa = await new SoatRuntValidationPolicy(db).IsEnabledAsync(tramite, ct);

        activa.Should().BeFalse();
    }
}

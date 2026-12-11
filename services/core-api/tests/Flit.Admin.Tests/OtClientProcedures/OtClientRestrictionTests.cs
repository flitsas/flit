using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>HU #14963 (A2) — contrato <see cref="OtClientRestriction"/> (Allows / Apply sobre lista y sobre IQueryable).</summary>
public sealed class OtClientRestrictionTests
{
    private static readonly Guid A = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000a1");
    private static readonly Guid B = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000b2");
    private static readonly Guid C = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000c3");

    [Fact]
    public void Specific_PermiteSoloLaLista_YApplyIntersecta()
    {
        var r = OtClientRestriction.Specific([A]);

        r.Allows(A).Should().BeTrue();
        r.Allows(B).Should().BeFalse();
        r.Apply([A, B, C]).Should().BeEquivalentTo([A]);
    }

    [Fact]
    public void ExceptReserved_ExcluyeLosReservados_YLosNuevosEntran()
    {
        var r = OtClientRestriction.ExceptReserved([A]);

        r.Allows(A).Should().BeFalse();
        r.Allows(B).Should().BeTrue();
        r.Allows(Guid.NewGuid()).Should().BeTrue("un cliente nuevo que nadie reservó entra solo (AC2)");
        r.Apply([A, B, C]).Should().BeEquivalentTo([B, C]);
    }

    [Fact]
    public void Specific_ListaVaciaOHuerfana_NoVeNada_FailClosed()
    {
        var r = OtClientRestriction.Specific([]);

        r.Allows(A).Should().BeFalse();
        r.Apply([A, B]).Should().BeEmpty();
    }

    [Fact]
    public void ExceptReserved_TodoReservado_NoVeNadaSinError()
    {
        var r = OtClientRestriction.ExceptReserved([A, B]);

        r.Apply([A, B]).Should().BeEmpty();
        r.Allows(A).Should().BeFalse();
    }

    [Fact]
    public void TipoDesconocido_FallaCerrado()
    {
        var r = new OtClientRestriction((OtClientRestrictionKind)99, [A]);

        r.Allows(A).Should().BeFalse();
        r.Allows(B).Should().BeFalse();
        r.Apply([A, B]).Should().BeEmpty();
    }

    [Theory]
    [InlineData(OtClientRestrictionKind.Specific, 1)]
    [InlineData(OtClientRestrictionKind.ExceptReserved, 2)]
    public async Task ApplySobreIQueryable_TraduceContainsYNotContains(OtClientRestrictionKind kind, int esperado)
    {
        await using var ctx = new FlitDbContext(
            new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = DateTimeOffset.UtcNow;
        foreach (var (id, code) in new[] { (A, "a"), (B, "b"), (C, "c") })
        {
            ctx.Tenants.Add(new Flit.Infrastructure.Persistence.Entities.Identity.Tenant
            {
                Id = id, Code = code, LegalName = code, TaxId = code, TenantType = "client", CreatedAt = now,
            });
        }

        await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);

        var r = new OtClientRestriction(kind, [A]);
        var ids = await r.Apply(ctx.Tenants.AsQueryable(), t => t.Id).Select(t => t.Id)
            .ToListAsync(TestContext.Current.CancellationToken);

        ids.Should().HaveCount(esperado);
        (kind == OtClientRestrictionKind.Specific ? ids.Contains(A) : !ids.Contains(A)).Should().BeTrue();
    }
}

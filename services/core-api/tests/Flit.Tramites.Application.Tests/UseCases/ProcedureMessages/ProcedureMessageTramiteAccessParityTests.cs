using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureMessages;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureMessages;

/// <summary>
/// Épica #14775 — HU #15073 (A2, CF-6) y #15079 (B2): el acceso al muro del gestor y de la red es el MISMO que el del
/// detalle del trámite (decisión D-quien). Para los cuatro casos (ok, otra familia, otro tenant, inexistente) el desenlace de
/// <see cref="ProcedureMessageTramiteAccess"/> coincide con el de <see cref="GetProcedureInstanceHandler"/> y
/// <see cref="NetworkGetProcedureInstanceHandler"/> sobre el mismo repositorio y el mismo gate de familia.
/// <para>Uso de ejemplo: <c>await new ProcedureMessageTramiteAccess(repo, gate).ForGestorAsync(id, tenant)</c> ⇒
/// <c>Error = "family_forbidden"</c> cuando el detalle también responde <c>family_forbidden</c>.</para>
/// </summary>
public sealed class ProcedureMessageTramiteAccessParityTests
{
    private static readonly Guid Empresa = Guid.Parse("c0000000-0000-4000-8000-000000000001");
    private static readonly Guid OtraEmpresa = Guid.Parse("c0000000-0000-4000-8000-000000000002");
    private static readonly Guid Cabeza = Guid.Parse("c0000000-0000-4000-8000-000000000003");
    private static readonly Guid TramiteTraspaso = Guid.Parse("c0000000-0001-4000-8000-000000000001");
    private static readonly Guid TramiteMatricula = Guid.Parse("c0000000-0001-4000-8000-000000000002");
    private static readonly Guid TramiteAjeno = Guid.Parse("c0000000-0001-4000-8000-000000000003");
    private static readonly Guid Inexistente = Guid.Parse("c0000000-0001-4000-8000-00000000ffff");

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IProcedureFamilyPermissionGate _gate = Substitute.For<IProcedureFamilyPermissionGate>();

    public ProcedureMessageTramiteAccessParityTests()
    {
        _gate.CanRead(Arg.Any<ProcedureFamily>()).Returns(call => call.Arg<ProcedureFamily>() != ProcedureFamily.Matriculas);

        var instancias = new[]
        {
            Instancia(TramiteTraspaso, Empresa, "TRASPASO"),
            Instancia(TramiteMatricula, Empresa, "MATRICULAS"),
            Instancia(TramiteAjeno, OtraEmpresa, "TRASPASO"),
        };

        // Mismo predicado de tenant que el repositorio real: Id + TenantId (o alcance) + no eliminado.
        _repo.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(c => instancias.FirstOrDefault(i => i.Id == c.ArgAt<Guid>(0) && i.TenantId == c.ArgAt<Guid>(1)));
        _repo.GetByIdWithDetailsAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(c => instancias.FirstOrDefault(i => i.Id == c.ArgAt<Guid>(0) && i.TenantId == c.ArgAt<Guid>(1)));
        _repo.GetByIdInScopeAsync(Arg.Any<Guid>(), Arg.Any<TenantScope>(), Arg.Any<CancellationToken>())
            .Returns(c => instancias.FirstOrDefault(i => i.Id == c.ArgAt<Guid>(0) && c.ArgAt<TenantScope>(1).CanRead(i.TenantId)));
        _repo.GetByIdWithDetailsAsync(Arg.Any<Guid>(), Arg.Any<TenantScope>(), Arg.Any<CancellationToken>())
            .Returns(c => instancias.FirstOrDefault(i => i.Id == c.ArgAt<Guid>(0) && c.ArgAt<TenantScope>(1).CanRead(i.TenantId)));
        _repo.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, Guid, string?> Casos() => new()
    {
        { "ok", TramiteTraspaso, null },
        { "otra familia", TramiteMatricula, "family_forbidden" },
        { "otro tenant", TramiteAjeno, "not_found" },
        { "inexistente", Inexistente, "not_found" },
    };

    [Theory]
    [MemberData(nameof(Casos))]
    public async Task Gestor_MismoDesenlaceQueGetProcedureInstanceHandler(string caso, Guid id, string? esperado)
    {
        var detalle = await new GetProcedureInstanceHandler(_repo, familyPermissions: _gate).HandleAsync(id, Empresa, Ct);
        var muro = await new ProcedureMessageTramiteAccess(_repo, _gate).ForGestorAsync(id, Empresa, Ct);

        detalle.Error.Should().Be(esperado, caso);
        muro.Error.Should().Be(detalle.Error, $"paridad con el detalle: {caso}");
        if (esperado is null)
            muro.ProcedureTenantId.Should().Be(Empresa);
    }

    [Theory]
    [MemberData(nameof(Casos))]
    public async Task Red_MismoDesenlaceQueNetworkGetProcedureInstanceHandler(string caso, Guid id, string? esperado)
    {
        var scope = TenantScope.Group(Cabeza, [Empresa], GroupKind.MarcaBlanca);

        var detalle = await new NetworkGetProcedureInstanceHandler(_repo, _gate).HandleAsync(id, scope, Ct);
        var muro = await new ProcedureMessageTramiteAccess(_repo, _gate).ForRedAsync(id, scope, Ct);

        detalle.Error.Should().Be(esperado, caso);
        muro.Error.Should().Be(detalle.Error, $"paridad con el detalle de red: {caso}");
    }

    [Fact]
    public async Task Red_SinAlcanceDeGrupo_MismoRechazoQueElDetalleDeRed()
    {
        var scope = TenantScope.Single(Empresa);

        var detalle = await new NetworkGetProcedureInstanceHandler(_repo, _gate).HandleAsync(TramiteTraspaso, scope, Ct);
        var muro = await new ProcedureMessageTramiteAccess(_repo, _gate).ForRedAsync(TramiteTraspaso, scope, Ct);
        var sinScope = await new ProcedureMessageTramiteAccess(_repo, _gate).ForRedAsync(TramiteTraspaso, null, Ct);

        detalle.Error.Should().Be(NetworkScopePolicy.ScopeRequired);
        muro.Error.Should().Be(detalle.Error);
        sinScope.Error.Should().Be(NetworkScopePolicy.ScopeRequired);
    }

    private static ProcedureInstance Instancia(Guid id, Guid tenant, string familia)
    {
        var tipo = new ProcedureType { Id = Guid.NewGuid(), Code = familia, Name = familia, Family = familia };
        return new ProcedureInstance
        {
            Id = id,
            TenantId = tenant,
            ProcedureTypeId = tipo.Id,
            ProcedureType = tipo,
            ReferenceNumber = "FT1-1",
            Status = TramiteEstado.Entregado,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}

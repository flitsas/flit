using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence;

/// <summary>
/// HU #14965 (M4) — dos primeras escrituras concurrentes del alcance de un mismo (usuario, organismo) chocan con
/// <c>uq_ot_user_client_scopes_user_office</c> (23505): el segundo guardado se reintenta UNA vez como update, no es 500.
/// InMemory + un interceptor que simula la violación en el primer <c>SaveChanges</c>.
/// </summary>
public sealed class OtUserClientScopeRepositorySetRetryTests
{
    private static readonly Guid Ot = Guid.NewGuid();
    private static readonly Guid Office = Guid.NewGuid();
    private static readonly Guid User = Guid.NewGuid();
    private static readonly Guid Actor = Guid.NewGuid();

    private static DbUpdateException Violation(string constraint) =>
        new("save", new PostgresException("dup", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: constraint));

    private sealed class FailFirstSave(int failures, string constraint) : SaveChangesInterceptor
    {
        public int Calls { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Calls <= failures)
                throw Violation(constraint);
            return ValueTask.FromResult(result);
        }
    }

    private static (FlitDbContext Db, OtUserClientScopeRepository Repo, FailFirstSave Interceptor) Build(int failures, string constraint)
    {
        var interceptor = new FailFirstSave(failures, constraint);
        var db = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(interceptor)
            .Options);
        return (db, new OtUserClientScopeRepository(db), interceptor);
    }

    [Fact]
    public async Task Set_ViolacionDelIndiceUsuarioOrganismo_ReintentaUnaVezYGuarda()
    {
        var (db, repo, interceptor) = Build(failures: 1, OtUserClientScopeRepository.UniqueUserOfficeIndex);
        await using var _ = db;

        await repo.SetAsync(Ot, Office, User, OtClientScopeModes.Todos, [], Actor, TestContext.Current.CancellationToken);

        interceptor.Calls.Should().Be(2, "primer intento falla (23505) y el reintento guarda");
        (await db.OtUserClientScopes.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task Set_ViolacionPersistente_SePropagaTrasUnSoloReintento()
    {
        var (db, repo, interceptor) = Build(failures: 5, OtUserClientScopeRepository.UniqueUserOfficeIndex);
        await using var _ = db;

        var act = () => repo.SetAsync(Ot, Office, User, OtClientScopeModes.Todos, [], Actor, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<DbUpdateException>();
        interceptor.Calls.Should().Be(2, "reintenta exactamente una vez");
    }

    [Fact]
    public async Task Set_OtraViolacionUnica_NoSeReintenta()
    {
        var (db, repo, interceptor) = Build(failures: 5, "otro_indice");
        await using var _ = db;

        var act = () => repo.SetAsync(Ot, Office, User, OtClientScopeModes.Todos, [], Actor, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<DbUpdateException>();
        interceptor.Calls.Should().Be(1);
    }
}

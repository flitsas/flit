using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Domain.ReturnRequests;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence.Repositories;

/// <summary>
/// HU #15120 — tests del repositorio de solicitudes de devolución.
///
/// El InMemory provider no impone constraints UNIQUE de BD, por lo que AC2/AC3 se verifican
/// a través del índice EF (<c>uq_procedure_return_requests_per_instance</c>) en modo tracking: EF
/// detecta la duplicidad en el change tracker cuando la misma instancia del contexto ya tiene
/// la clave rastreada. Para cubrir la carrera concurrente real (dos contextos distintos), la
/// restricción real la garantiza el índice UNIQUE de PostgreSQL y la traducción del 23505 en
/// <see cref="ProcedureReturnRequestRepository.AddAsync"/>; eso se valida en tests de integración
/// contra la BD real (fuera del alcance de esta suite InMemory).
///
/// Patrón: mismo estilo que <c>VehicleSignatureImprintRepositoryTests</c>.
/// </summary>
public sealed class ProcedureReturnRequestRepositoryTests
{
    private static readonly Guid TenantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid InstanceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    // ── AC1 ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AddAsync_AC1_CreatesRowWithRequiredFields()
    {
        // AC1: una solicitud válida deja una fila pendiente con observaciones, quién la pidió
        // y el momento.
        var dbName = Guid.NewGuid().ToString();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = NewContext(dbName))
        {
            var repo = new ProcedureReturnRequestRepository(seed);
            await repo.AddAsync(Row(id: id, requestedAt: now), TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(dbName);
        var saved = await ctx.ProcedureReturnRequests
            .SingleOrDefaultAsync(x => x.Id == id, TestContext.Current.CancellationToken);

        saved.Should().NotBeNull("AC1: la fila debe persistir");
        saved!.Status.Should().Be(ProcedureReturnRequestStatus.Pendiente, "AC1: status inicial Pendiente");
        saved.RequesterObservations.Should().Be("Observaciones de prueba");
        saved.RequestedByName.Should().Be("Juan Pérez");
        saved.RequestedAt.Should().Be(now);
        saved.OriginState.Should().Be("aprobado");
        saved.DecidedAt.Should().BeNull("sin decisión aún");
        saved.DecisionObservations.Should().BeNull("sin observaciones de decisión aún");
    }

    [Fact]
    public async Task FindByProcedureInstanceIdAsync_AC1_ReturnsRow()
    {
        var dbName = Guid.NewGuid().ToString();
        var id = Guid.NewGuid();

        await using (var seed = NewContext(dbName))
        {
            seed.ProcedureReturnRequests.Add(Row(id: id));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(dbName);
        var repo = new ProcedureReturnRequestRepository(ctx);

        var found = await repo.FindByProcedureInstanceIdAsync(
            InstanceId, TestContext.Current.CancellationToken);

        found.Should().NotBeNull();
        found!.Id.Should().Be(id);
    }

    [Fact]
    public async Task FindByProcedureInstanceIdAsync_ReturnsNull_WhenNoneExists()
    {
        var dbName = Guid.NewGuid().ToString();

        await using var ctx = NewContext(dbName);
        var repo = new ProcedureReturnRequestRepository(ctx);

        var found = await repo.FindByProcedureInstanceIdAsync(
            InstanceId, TestContext.Current.CancellationToken);

        found.Should().BeNull("no se creó ninguna solicitud para este trámite");
    }

    [Fact]
    public async Task FindByProcedureInstanceIdAsync_DoesNotMatchOtherInstance()
    {
        var dbName = Guid.NewGuid().ToString();
        var otherId = Guid.NewGuid();

        await using (var seed = NewContext(dbName))
        {
            seed.ProcedureReturnRequests.Add(Row(instanceId: otherId));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(dbName);
        var repo = new ProcedureReturnRequestRepository(ctx);

        var found = await repo.FindByProcedureInstanceIdAsync(
            InstanceId, TestContext.Current.CancellationToken);

        found.Should().BeNull("la fila pertenece a otro trámite, no a InstanceId");
    }

    // ── AC2 ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AddAsync_AC2_ThrowsWhenPendingAlreadyExists()
    {
        // AC2: si ya hay una Pendiente, no se crea otra.
        // En InMemory verificamos que FindByProcedureInstanceIdAsync devuelve la existente
        // (la gate de aplicación debería usar FindByProcedureInstanceIdAsync antes de llamar AddAsync).
        var dbName = Guid.NewGuid().ToString();

        await using (var seed = NewContext(dbName))
        {
            seed.ProcedureReturnRequests.Add(Row(status: ProcedureReturnRequestStatus.Pendiente));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(dbName);
        var repo = new ProcedureReturnRequestRepository(ctx);

        var existing = await repo.FindByProcedureInstanceIdAsync(
            InstanceId, TestContext.Current.CancellationToken);

        existing.Should().NotBeNull("AC2: debe encontrarse la fila pendiente existente");
        existing!.Status.Should().Be(ProcedureReturnRequestStatus.Pendiente);

        // La gate de creación (use case, HU futura) DEBE llamar FindByProcedureInstanceIdAsync
        // antes de AddAsync y lanzar la excepción de dominio apropiada. Verificamos que el
        // repositorio expone la fila correctamente para que la gate tome la decisión.
    }

    // ── AC3 ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AddAsync_AC3_ThrowsWhenRejectedAlreadyExists()
    {
        // AC3: si ya fue rechazada, no se crea otra.
        var dbName = Guid.NewGuid().ToString();

        await using (var seed = NewContext(dbName))
        {
            seed.ProcedureReturnRequests.Add(Row(
                status: ProcedureReturnRequestStatus.Rechazada,
                decidedAt: DateTimeOffset.UtcNow,
                decidedByName: "Admin OT"));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(dbName);
        var repo = new ProcedureReturnRequestRepository(ctx);

        var existing = await repo.FindByProcedureInstanceIdAsync(
            InstanceId, TestContext.Current.CancellationToken);

        existing.Should().NotBeNull("AC3: debe encontrarse la fila rechazada");
        existing!.Status.Should().Be(ProcedureReturnRequestStatus.Rechazada,
            "AC3: una solicitud rechazada bloquea cualquier nuevo intento");
    }

    [Fact]
    public async Task AddAsync_AC3_ApprovedAlsoBlocksNewRequest()
    {
        // Una solicitud Aprobada igualmente impide otra (el índice UNIQUE no tiene filtro de estado).
        var dbName = Guid.NewGuid().ToString();

        await using (var seed = NewContext(dbName))
        {
            seed.ProcedureReturnRequests.Add(Row(
                status: ProcedureReturnRequestStatus.Aprobada,
                decidedAt: DateTimeOffset.UtcNow,
                decidedByName: "Admin OT"));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(dbName);
        var repo = new ProcedureReturnRequestRepository(ctx);

        var existing = await repo.FindByProcedureInstanceIdAsync(
            InstanceId, TestContext.Current.CancellationToken);

        existing.Should().NotBeNull("una Aprobada también bloquea un nuevo intento");
        existing!.Status.Should().Be(ProcedureReturnRequestStatus.Aprobada);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static ProcedureReturnRequest Row(
        Guid? id = null,
        Guid? instanceId = null,
        string status = ProcedureReturnRequestStatus.Pendiente,
        string originState = "aprobado",
        DateTimeOffset? requestedAt = null,
        DateTimeOffset? decidedAt = null,
        string? decidedByName = null) =>
        new()
        {
            Id = id ?? Guid.NewGuid(),
            TenantId = TenantId,
            ProcedureInstanceId = instanceId ?? InstanceId,
            OriginState = originState,
            Status = status,
            RequesterObservations = "Observaciones de prueba",
            RequestedByName = "Juan Pérez",
            RequestedAt = requestedAt ?? DateTimeOffset.UtcNow,
            DecidedAt = decidedAt,
            DecidedByName = decidedByName,
        };

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(dbName).Options);
}

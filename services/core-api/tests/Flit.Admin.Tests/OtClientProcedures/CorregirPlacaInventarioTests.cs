using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.PlatePreassign;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>
/// Bug #14904 — «Corregir placa» (HU #12167) debe mover el inventario del OT (admin.plate_range_details):
/// la placa anterior se libera (revocada, sin trámite), la nueva queda preasignada al trámite, y al aprobar
/// se marca utilizada la placa VIGENTE. Además solo se corrige en estado Asignado.
/// <para>Uso de ejemplo: asignar ABC123, corregir a ABC124 ⇒ ABC123 «revocada» sin trámite y otro trámite
/// puede asignarse ABC123.</para>
/// </summary>
public sealed class CorregirPlacaInventarioTests
{
    private static readonly Guid OtTenant = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaa4904");
    private static readonly Guid ClientTenant = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbb4904");
    private static readonly Guid TransitOffice = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeee4904");
    private static readonly Guid ProcedureType = Guid.Parse("11111111-1111-1111-1111-111111114904");
    private static readonly Guid Approver = Guid.Parse("44444444-4444-4444-4444-444444444904");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Corregir_LiberaLaAnteriorYReservaLaNueva()
    {
        var (db, a, _) = await SeedAsync();
        (await AssignAsync(db, a, "ABC123")).Succeeded.Should().BeTrue();

        var result = await UpdateAsync(db, a, "ABC124");

        result.Succeeded.Should().BeTrue(result.Failure + " " + result.Detail);
        await using var verify = NewContext(db);
        var vieja = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC123", Ct);
        vieja.State.Should().Be(PlateState.Revocada);
        vieja.ProcedureInstanceId.Should().BeNull();
        vieja.ReservedAt.Should().BeNull();
        var nueva = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC124", Ct);
        nueva.State.Should().Be(PlateState.Preasignada);
        nueva.ProcedureInstanceId.Should().Be(a);
    }

    [Fact]
    public async Task Corregir_OtroTramiteDelMismoOt_PuedeAsignarLaPlacaLiberada()
    {
        var (db, a, b) = await SeedAsync();
        (await AssignAsync(db, a, "ABC123")).Succeeded.Should().BeTrue();
        (await UpdateAsync(db, a, "ABC124")).Succeeded.Should().BeTrue();

        var result = await AssignAsync(db, b, "ABC123");

        result.Succeeded.Should().BeTrue(result.Failure + " " + result.Detail);
        await using var verify = NewContext(db);
        var fila = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC123", Ct);
        fila.State.Should().Be(PlateState.Preasignada);
        fila.ProcedureInstanceId.Should().Be(b);
    }

    [Fact]
    public async Task Corregir_LuegoAprobar_MarcaUtilizadaLaVigenteYNoTocaLaAnterior()
    {
        var (db, a, _) = await SeedAsync();
        (await AssignAsync(db, a, "ABC123")).Succeeded.Should().BeTrue();
        (await UpdateAsync(db, a, "ABC124")).Succeeded.Should().BeTrue();
        await using (var ctx = NewContext(db))
        {
            var p = await ctx.ProcedureInstances.SingleAsync(x => x.Id == a, Ct);
            p.Status = TramiteEstado.Entregado;
            await ctx.SaveChangesAsync(Ct);
        }

        await using (var ctx = NewContext(db))
        {
            var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
            var aprobado = await repo.ApproveAsync(OtTenant, a, Approver, "ot_console", cancellationToken: Ct);
            aprobado.Should().NotBeNull();
        }

        await using var verify = NewContext(db);
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC124", Ct)).State.Should().Be(PlateState.Utilizada);
        var vieja = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC123", Ct);
        vieja.State.Should().Be(PlateState.Revocada);
        vieja.ProcedureInstanceId.Should().BeNull();
    }

    [Fact]
    public async Task Corregir_APlacaOcupadaPorOtroTramiteVivo_FallaYNoConsumeLaCorreccion()
    {
        var (db, a, b) = await SeedAsync();
        (await AssignAsync(db, a, "ABC123")).Succeeded.Should().BeTrue();
        (await AssignAsync(db, b, "ABC125")).Succeeded.Should().BeTrue();

        var result = await UpdateAsync(db, a, "ABC125");

        result.Succeeded.Should().BeFalse();
        await using var verify = NewContext(db);
        var instance = await verify.ProcedureInstances.SingleAsync(p => p.Id == a, Ct);
        instance.Plate.Should().Be("ABC123");
        instance.PlateUpdatedAt.Should().BeNull("la corrección no se consume si la placa nueva no se puede reservar");
        (await verify.ProcedureInstanceFieldValues.SingleAsync(f => f.ProcedureInstanceId == a && f.FieldKey == "plate", Ct))
            .ValueText.Should().Be("ABC123");
        var original = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC123", Ct);
        original.State.Should().Be(PlateState.Preasignada);
        original.ProcedureInstanceId.Should().Be(a);
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC125", Ct)).ProcedureInstanceId.Should().Be(b);
    }

    [Fact]
    public async Task Corregir_ConInventarioOcupadoSinTramiteVivo_FallaSinConsumir()
    {
        // Placa del inventario que quedó utilizada/bloqueada (no recuperable): la reserva falla, no hay escritura.
        var (db, a, _) = await SeedAsync();
        (await AssignAsync(db, a, "ABC123")).Succeeded.Should().BeTrue();
        await using (var ctx = NewContext(db))
        {
            var rango = new PlateRangeEntity
            {
                Id = Guid.NewGuid(), TenantId = ClientTenant, TransitOfficeId = TransitOffice,
                Prefix = "ABC", RangeFrom = 130, RangeTo = 130, EditableUntil = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow,
            };
            ctx.PlateRanges.Add(rango);
            ctx.PlateRangeDetails.Add(new PlateRangeDetailEntity
            {
                Id = Guid.NewGuid(), PlateRangeId = rango.Id, TenantId = ClientTenant, TransitOfficeId = TransitOffice,
                Plate = "ABC130", State = PlateState.Bloqueada, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        var result = await UpdateAsync(db, a, "ABC130");

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.PlateAlreadyAssigned);
        await using var verify = NewContext(db);
        (await verify.ProcedureInstances.SingleAsync(p => p.Id == a, Ct)).PlateUpdatedAt.Should().BeNull();
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC123", Ct)).State.Should().Be(PlateState.Preasignada);
    }

    [Theory]
    [InlineData(TramiteEstado.Entregado)]
    [InlineData(TramiteEstado.Aprobado)]
    public async Task Corregir_FueraDeAsignado_FallaConNotAssignedSinConsumir(string estado)
    {
        var (db, a, _) = await SeedAsync();
        (await AssignAsync(db, a, "ABC123")).Succeeded.Should().BeTrue();
        await using (var ctx = NewContext(db))
        {
            var p = await ctx.ProcedureInstances.SingleAsync(x => x.Id == a, Ct);
            p.Status = estado;
            await ctx.SaveChangesAsync(Ct);
        }

        var result = await UpdateAsync(db, a, "ABC124");

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.NotAssigned);
        await using var verify = NewContext(db);
        (await verify.ProcedureInstances.SingleAsync(p => p.Id == a, Ct)).PlateUpdatedAt.Should().BeNull();
        (await verify.PlateRangeDetails.AnyAsync(d => d.Plate == "ABC124", Ct)).Should().BeFalse();
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC123", Ct)).State.Should().Be(PlateState.Preasignada);
    }

    [Fact]
    public async Task Corregir_ALaMismaPlaca_NoTocaElInventario()
    {
        var (db, a, _) = await SeedAsync();
        (await AssignAsync(db, a, "ABC123")).Succeeded.Should().BeTrue();

        var result = await UpdateAsync(db, a, "abc123");

        result.Succeeded.Should().BeTrue(result.Failure + " " + result.Detail);
        await using var verify = NewContext(db);
        var fila = await verify.PlateRangeDetails.SingleAsync(Ct);
        fila.Plate.Should().Be("ABC123");
        fila.State.Should().Be(PlateState.Preasignada);
        fila.ProcedureInstanceId.Should().Be(a);
    }

    [Fact]
    public async Task Corregir_PlacaLegacySinFilaEnInventario_ReservaLaNuevaSinFallar()
    {
        // Dato legacy: trámite asignado cuya placa nunca quedó en el inventario (corrección previa al fix).
        var (db, a, _) = await SeedAsync();
        await using (var ctx = NewContext(db))
        {
            var p = await ctx.ProcedureInstances.SingleAsync(x => x.Id == a, Ct);
            p.Status = TramiteEstado.Asignado;
            p.Plate = "XYZ111";
            p.PlateAssignedAt = DateTimeOffset.UtcNow;
            ctx.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(), ProcedureInstanceId = a, TenantId = ClientTenant,
                FieldKey = "plate", ValueText = "XYZ111", Source = "ot",
            });
            await ctx.SaveChangesAsync(Ct);
        }

        var result = await UpdateAsync(db, a, "XYZ112");

        result.Succeeded.Should().BeTrue(result.Failure + " " + result.Detail);
        await using var verify = NewContext(db);
        var fila = await verify.PlateRangeDetails.SingleAsync(Ct);
        fila.Plate.Should().Be("XYZ112");
        fila.State.Should().Be(PlateState.Preasignada);
        fila.ProcedureInstanceId.Should().Be(a);
    }

    [Fact]
    public async Task Corregir_ConVariasFilasViejasColgadas_LasLiberaTodas()
    {
        // Liberación intencionalmente amplia: toda fila preasignada al trámite con placa distinta de la nueva.
        var (db, a, _) = await SeedAsync();
        (await AssignAsync(db, a, "ABC123")).Succeeded.Should().BeTrue();
        await using (var ctx = NewContext(db))
        {
            var rango = new PlateRangeEntity
            {
                Id = Guid.NewGuid(), TenantId = ClientTenant, TransitOfficeId = TransitOffice,
                Prefix = "ABC", RangeFrom = 120, RangeTo = 120, EditableUntil = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow,
            };
            ctx.PlateRanges.Add(rango);
            ctx.PlateRangeDetails.Add(new PlateRangeDetailEntity
            {
                Id = Guid.NewGuid(), PlateRangeId = rango.Id, TenantId = ClientTenant, TransitOfficeId = TransitOffice,
                Plate = "ABC120", State = PlateState.Preasignada, ProcedureInstanceId = a,
                ReservedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        (await UpdateAsync(db, a, "ABC124")).Succeeded.Should().BeTrue();

        await using var verify = NewContext(db);
        var viejas = await verify.PlateRangeDetails.Where(d => d.Plate == "ABC123" || d.Plate == "ABC120").ToListAsync(Ct);
        viejas.Should().HaveCount(2).And.OnlyContain(d => d.State == PlateState.Revocada && d.ProcedureInstanceId == null);
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC124", Ct)).ProcedureInstanceId.Should().Be(a);
    }

    private static async Task<PlateAssignmentOutcome> AssignAsync(string db, Guid id, string plate)
    {
        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        return await repo.AssignPlateAsync(OtTenant, id, plate, Approver, OtTransitionSource.OtAdmin, cancellationToken: Ct);
    }

    private static async Task<PlateAssignmentOutcome> UpdateAsync(string db, Guid id, string plate)
    {
        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        return await repo.UpdatePlateAsync(OtTenant, id, plate, Approver, "ot_console", Ct);
    }

    private static async Task<(string Db, Guid A, Guid B)> SeedAsync()
    {
        var db = $"flit-4904-{Guid.NewGuid()}";
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await using var ctx = NewContext(db);
        ctx.TransitOfficeProfiles.Add(new TransitOfficeProfile
        {
            Id = Guid.NewGuid(), TenantId = OtTenant, TransitOfficeId = TransitOffice,
            OperationMode = "dashboard", QuipuxReadOnly = false, CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
        {
            Id = Guid.NewGuid(), TenantId = ClientTenant, TransitOfficeId = TransitOffice,
            IsEnabled = true, CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.Users.Add(new User
        {
            Id = Approver, Email = "actor-4904@test.local", DisplayName = "Actor Test",
            Status = "active", CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.ProcedureTypes.Add(new ProcedureType
        {
            Id = ProcedureType,
            Code = "MATRICULA_NUEVA",
            Name = "Matrícula inicial",
            Family = "MATRICULAS",
            GateProfile = """{"entryMode":"VIN","requiresBuyer":true,"requiresPlateRequest":true}""",
            IsActive = true,
            PublicationStatus = PublicationStatus.Published,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        foreach (var (id, reference) in new[] { (a, "REF-4904-A"), (b, "REF-4904-B") })
        {
            ctx.ProcedureInstances.Add(new ProcedureInstance
            {
                Id = id,
                TenantId = ClientTenant,
                ProcedureTypeId = ProcedureType,
                ReferenceNumber = reference,
                Status = TramiteEstado.Preasignacion,
                TransitOfficeId = TransitOffice,
                CreatedByUserId = Approver,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        await ctx.SaveChangesAsync(Ct);
        return (db, a, b);
    }

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options);
}

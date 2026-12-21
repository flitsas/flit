using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.OtQueries;
using Flit.Api.UseCases.RevocationRequests;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.RevocationRequests;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>
/// HU #14964 (A3, Épica #14724) — bandeja, contadores, salud, filtro Empresa, placas, selección por lote y
/// revocatorias con una restricción <see cref="OtClientRestrictionKind.ExceptReserved"/>: el cliente reservado por otros
/// no aparece y la lista excluida NUNCA se trata como «sin restricción». Una prueba por consumidor migrado.
///
/// <para>Uso de ejemplo: <c>new FixedRestrictionResolver(OtClientRestriction.ExceptReserved([ClientA]))</c> = el usuario ve
/// todo menos la compañía A (reservada por otro usuario).</para>
/// </summary>
public sealed class OtAlcanceExceptoReservadosA3Tests
{
    private static readonly Guid OtTenant = Guid.Parse("b3b3b3b3-0000-4000-8000-000000000001");
    private static readonly Guid ClientA = Guid.Parse("b3b3b3b3-0000-4000-8000-0000000000a1");
    private static readonly Guid ClientB = Guid.Parse("b3b3b3b3-0000-4000-8000-0000000000b2");
    private static readonly Guid ClientC = Guid.Parse("b3b3b3b3-0000-4000-8000-0000000000c3");
    private static readonly Guid Office = Guid.Parse("b3b3b3b3-0000-4000-8000-0000000000e1");
    private static readonly Guid ProcType = Guid.Parse("b3b3b3b3-0000-4000-8000-0000000000f1");
    private static readonly Guid ProcA = Guid.Parse("b3b3b3b3-0000-4000-8000-00000000aa01");
    private static readonly Guid ProcB = Guid.Parse("b3b3b3b3-0000-4000-8000-00000000bb02");
    private static readonly Guid ProcC = Guid.Parse("b3b3b3b3-0000-4000-8000-00000000cc03");
    private static readonly Guid Actor = Guid.Parse("b3b3b3b3-0000-4000-8000-0000000000d1");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FixedRestrictionResolver Excepto(params Guid[] reservados) =>
        new FixedRestrictionResolver(OtClientRestriction.ExceptReserved(reservados));

    private static OtClientProcedureRepository Repo(FlitDbContext ctx, IOtUserClientScopeResolver? scope) =>
        new(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx), clientScope: scope);

    // ── AC1 — bandeja, contadores y salud ───────────────────────────────────────────────────────

    /// <summary>HU #14966 (A5): un trámite existente de un cliente fuera de alcance lanza 403 (antes: null/404).</summary>
    private static async Task FueraDeAlcanceAsync(Func<Task> accion) =>
        await accion.Should().ThrowAsync<Flit.Admin.Domain.OtClientProcedures.OtProcedureOutOfClientScopeException>();

    [Fact]
    public async Task AC1_Bandeja_ContadoresYSalud_ExcluyenAlClienteReservado()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, Excepto(ClientA));

        var page = await repo.ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct);
        var counters = await repo.GetBandejaCountersAsync(OtTenant, null, cancellationToken: Ct);
        var health = await repo.GetDeliveryHealthAsync(OtTenant, cancellationToken: Ct);

        page.Items.Select(i => i.Id).Should().BeEquivalentTo([ProcB, ProcC]);
        counters!.PorDecidir.Should().Be(2);
        health!.DeliveredTotal.Should().Be(2);
        await FueraDeAlcanceAsync(() => repo.GetByIdAsync(OtTenant, ProcA, Ct));
    }

    [Fact]
    public async Task AC1_ContadoresConFiltro_TambienExcluyenAlReservado()
    {
        var db = Seed();
        await using var ctx = NewContext(db);

        var counters = await Repo(ctx, Excepto(ClientA)).GetBandejaCountersAsync(
            OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct);

        counters!.PorDecidir.Should().Be(2);
    }

    // ── AC2 — filtro Empresa acotado ───────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_FiltroEmpresa_NoListaAlClienteReservado()
    {
        var db = Seed();
        await using var ctx = NewContext(db);

        var fields = await Repo(ctx, Excepto(ClientA)).GetBandejaFilterFieldsAsync(OtTenant, cancellationToken: Ct);

        var empresas = fields!.Single(f => f.Id == OtBandejaQueryFieldCatalog.Empresa).Options!;
        empresas.Select(o => o.Value).Should().BeEquivalentTo([ClientB.ToString(), ClientC.ToString()]);
    }

    // ── AC3 — usuario específicos: sin cambio de comportamiento ────────────────────────────────

    [Fact]
    public async Task AC3_Especificos_SoloVeSusClientes()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, new FixedRestrictionResolver(OtClientRestriction.Specific([ClientA])));

        var page = await repo.ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct);
        var empresas = (await repo.GetBandejaFilterFieldsAsync(OtTenant, cancellationToken: Ct))!
            .Single(f => f.Id == OtBandejaQueryFieldCatalog.Empresa).Options!;

        page.Items.Select(i => i.Id).Should().BeEquivalentTo([ProcA]);
        empresas.Select(o => o.Value).Should().BeEquivalentTo([ClientA.ToString()]);
    }

    // ── AC4/AC9 — placas, selección por lote y acciones ────────────────────────────────────────

    [Fact]
    public async Task AC4_PlacaEnUso_NoRevelaElRadicadoDelClienteReservado()
    {
        var db = Seed();
        await using (var seed = NewContext(db))
        {
            (await seed.ProcedureInstances.SingleAsync(p => p.Id == ProcA, Ct)).Plate = "ABC123";
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var result = await Repo(ctx, Excepto(ClientA))
            .AssignPlateAsync(OtTenant, ProcB, "ABC123", Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct);

        result.Failure.Should().Be(PlateAssignmentFailure.PlateInUseByAnotherProcedure);
        result.Detail.Should().NotContain("R-A").And.NotContain(TramiteEstado.Entregado);
    }

    [Fact]
    public async Task AC4_PlacaEnUso_ConClienteNoReservado_InformaElRadicado()
    {
        var db = Seed();
        await using (var seed = NewContext(db))
        {
            (await seed.ProcedureInstances.SingleAsync(p => p.Id == ProcC, Ct)).Plate = "ABC123";
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var result = await Repo(ctx, Excepto(ClientA))
            .AssignPlateAsync(OtTenant, ProcB, "ABC123", Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct);

        result.Detail.Should().Contain("R-C");
    }

    [Fact]
    public async Task AC4_SeleccionPorLote_YAcciones_NoAlcanzanAlReservado()
    {
        var db = Seed();
        await using (var ctx = NewContext(db))
        {
            var repo = Repo(ctx, Excepto(ClientA));

            (await repo.ListAccessibleRefsAsync(OtTenant, null, [ProcA, ProcB, ProcC], cancellationToken: Ct))
                .Select(r => r.Id).Should().BeEquivalentTo([ProcB, ProcC]);
            (await repo.ListAccessibleRefsAsync(OtTenant, new OtClientProcedureFilter(), null, cancellationToken: Ct))
                .Select(r => r.Id).Should().BeEquivalentTo([ProcB, ProcC]);
            (await repo.CountAccessibleRefsAsync(OtTenant, new OtClientProcedureFilter(), null, cancellationToken: Ct)).Should().Be(2);
            await FueraDeAlcanceAsync(() => repo.ApproveAsync(OtTenant, ProcA, Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct));
        }

        await using var verify = NewContext(db);
        (await verify.ProcedureInstances.AsNoTracking().SingleAsync(p => p.Id == ProcA, Ct))
            .Status.Should().Be(TramiteEstado.Entregado, "el trámite reservado no se tocó");
    }

    // ── AC5 — fail-closed ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC5_ExceptReservedSinIds_NoEsSinRestriccion_PeroNoExcluyeNada()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var scope = Excepto();

        (await scope.GetRestrictionAsync(Office, Ct)).Should().NotBeNull();
        (await Repo(ctx, scope).ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct))
            .Items.Should().HaveCount(3);
    }

    [Fact]
    public void AC5_TipoDesconocido_FallaCerrado()
    {
        var raro = new OtClientRestriction((OtClientRestrictionKind)99, [ClientA]);

        raro.Allows(ClientB).Should().BeFalse();
        raro.Apply([ClientA, ClientB]).Should().BeEmpty();
    }

    // ── AC6 — histórico fuera de convenio ──────────────────────────────────────────────────────

    [Fact]
    public async Task AC6_HistoricoDeClienteSinConvenio_NoReservado_SigueVisible()
    {
        var db = Seed();
        await using (var seed = NewContext(db))
        {
            var grant = await seed.TenantTransitOfficeGrants.SingleAsync(g => g.TenantId == ClientB, Ct);
            grant.IsEnabled = false;
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);

        (await Repo(ctx, Excepto(ClientA)).GetByIdAsync(OtTenant, ProcB, Ct)).Should().NotBeNull();
    }

    // ── AC7 — todo reservado ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC7_TodoReservado_ListasVacias_ContadoresEnCero_SinError()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, Excepto(ClientA, ClientB, ClientC));

        (await repo.ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct)).Items.Should().BeEmpty();
        (await repo.GetBandejaCountersAsync(OtTenant, null, cancellationToken: Ct))!.PorDecidir.Should().Be(0);
        (await repo.GetDeliveryHealthAsync(OtTenant, cancellationToken: Ct))!.DeliveredTotal.Should().Be(0);
        var fields = await repo.GetBandejaFilterFieldsAsync(OtTenant, cancellationToken: Ct);
        // HU #14969 AC6: Empresa se ofrece vacía (la UI dice «Sin empresas en tu alcance»), no se oculta.
        fields!.Single(f => f.Id == OtBandejaQueryFieldCatalog.Empresa).Options.Should().BeEmpty();
    }

    // ── AC8 — Inicio OT (métricas) ────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC8_InicioOt_MetricasNoContabilizanAlReservado()
    {
        var db = Seed(atrasados: true);
        await using var ctx = NewContext(db);

        var snap = await new OtMetricsReadRepository(ctx, null, Excepto(ClientA))
            .GetAlertSnapshotAsync(OtTenant, windowMinutes: 1440, cancellationToken: Ct);

        snap!.StuckCount.Should().Be(2);
    }

    // ── Revocatorias (AC4) ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC4_Revocatorias_ExceptReserved_NoListaLasDelReservado()
    {
        var db = Seed();
        await using (var seed = NewContext(db))
        {
            AddRevocation(seed, ProcA, ClientA);
            AddRevocation(seed, ProcB, ClientB);
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtRevocationRequestsHandler(
            Repo(ctx, null), new ProcedureRevocationRequestRepository(ctx), Excepto(ClientA));

        var result = await handler.HandleAsync(
            new ListOtRevocationRequestsQuery(OtTenant, null, null, null, null, null, null), Ct);

        result.Items.Should().ContainSingle().Which.ProcedureInstanceId.Should().Be(ProcB);
        result.Total.Should().Be(1);
    }

    [Fact]
    public async Task AC3_Revocatorias_Especificos_SoloListaLasDeSusClientes()
    {
        var db = Seed();
        await using (var seed = NewContext(db))
        {
            AddRevocation(seed, ProcA, ClientA);
            AddRevocation(seed, ProcB, ClientB);
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtRevocationRequestsHandler(
            Repo(ctx, null), new ProcedureRevocationRequestRepository(ctx),
            new FixedRestrictionResolver(OtClientRestriction.Specific([ClientA])));

        var result = await handler.HandleAsync(
            new ListOtRevocationRequestsQuery(OtTenant, null, null, null, null, null, null), Ct);

        result.Items.Should().ContainSingle().Which.ProcedureInstanceId.Should().Be(ProcA);
    }

    [Fact]
    public async Task AC4_RevocatoriasRepositorio_ExcludedClientTenantIds_ExcluyeYVacioNoExcluye()
    {
        var db = Seed();
        await using (var seed = NewContext(db))
        {
            AddRevocation(seed, ProcA, ClientA);
            AddRevocation(seed, ProcB, ClientB);
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var repo = new ProcedureRevocationRequestRepository(ctx);

        var excluyendo = await repo.ListForTransitOfficeAsync(
            Office, new RevocationRequestListFilter { ExcludedClientTenantIds = [ClientA], Take = 50 }, Ct);
        var sinLista = await repo.ListForTransitOfficeAsync(
            Office, new RevocationRequestListFilter { ExcludedClientTenantIds = [], Take = 50 }, Ct);

        excluyendo.Items.Select(i => i.ProcedureInstanceId).Should().BeEquivalentTo([ProcB]);
        sinLista.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task AC7_Revocatorias_TodoReservado_ListaVaciaSinError()
    {
        var db = Seed();
        await using (var seed = NewContext(db))
        {
            AddRevocation(seed, ProcA, ClientA);
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtRevocationRequestsHandler(
            Repo(ctx, null), new ProcedureRevocationRequestRepository(ctx), Excepto(ClientA, ClientB, ClientC));

        var result = await handler.HandleAsync(
            new ListOtRevocationRequestsQuery(OtTenant, null, null, null, null, null, null), Ct);

        result.Items.Should().BeEmpty();
        result.Total.Should().Be(0);
    }

    // ── Soporte ──────────────────────────────────────────────────────────────────────────────

    private static void AddRevocation(FlitDbContext ctx, Guid procedureId, Guid tenantId) =>
        ctx.ProcedureRevocationRequests.Add(new ProcedureRevocationRequest
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = procedureId,
            AttemptNumber = 1,
            Status = ProcedureRevocationRequestStatus.Solicitada,
            Reason = "El trámite se aprobó con datos incorrectos.",
            RequestedBy = Actor,
            RequestedAt = DateTimeOffset.UtcNow,
        });

    /// <summary>OT con tres compañías cliente (A, B y C) con convenio y un trámite entregado de cada una.</summary>
    private static string Seed(bool atrasados = false)
    {
        var db = Guid.NewGuid().ToString();
        using var ctx = NewContext(db);
        var now = DateTimeOffset.UtcNow;

        ctx.TransitOfficeProfiles.Add(new TransitOfficeProfile
        {
            Id = Guid.NewGuid(), TenantId = OtTenant, TransitOfficeId = Office, OperationMode = "dashboard", CreatedAt = now,
        });
        ctx.ProcedureTypes.Add(new ProcedureType
        {
            Id = ProcType, Code = "matricula_inicial", Name = "Matrícula inicial", Family = "MATRICULAS", IsActive = true,
            PublicationStatus = PublicationStatus.Published, CreatedAt = now,
        });

        foreach (var (id, code, nit, procId, reference) in new[]
                 {
                     (ClientA, "cli-a", "900000011", ProcA, "R-A"),
                     (ClientB, "cli-b", "900000012", ProcB, "R-B"),
                     (ClientC, "cli-c", "900000013", ProcC, "R-C"),
                 })
        {
            ctx.Tenants.Add(new Tenant
            {
                Id = id, Code = code, LegalName = $"Compañía {code}", TaxId = nit, TenantType = "client", CreatedAt = now,
            });
            ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = id, TransitOfficeId = Office, IsEnabled = true, CreatedAt = now,
            });
            ctx.ProcedureInstances.Add(new ProcedureInstance
            {
                Id = procId, TenantId = id, ProcedureTypeId = ProcType, ReferenceNumber = reference, Status = TramiteEstado.Entregado,
                TransitOfficeId = Office, CreatedByUserId = Guid.NewGuid(), CreatedAt = now,
            });
            if (atrasados)
            {
                ctx.ProcedureInstanceStatusHistories.Add(new ProcedureInstanceStatusHistory
                {
                    Id = Guid.NewGuid(), TenantId = id, ProcedureInstanceId = procId, FromStatus = TramiteEstado.Preparado,
                    ToStatus = TramiteEstado.Entregado, ChangedAt = now.AddDays(-9),
                });
            }
        }

        ctx.SaveChanges();
        return db;
    }

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(dbName).Options);
}

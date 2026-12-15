using System.Text.Json;
using Flit.Admin.Application.OtClientProcedures.GetOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.ListOtClientProcedures;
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

/// <summary>Épica #14676 — la fila de la bandeja OT trae <c>subsanacionActiva</c> con la regla de la carga masiva.</summary>
public sealed class OtSubsanacionActivaTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static readonly Guid OtTenant = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaa45");
    private static readonly Guid ClientTenant = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb45");
    private static readonly Guid TransitOffice = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeee45");
    private static readonly Guid TipoMatricula = Guid.Parse("11111111-1111-1111-1111-111111111145");
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Lista_SoloSubsanacionActivaYEditables_DanTrue()
    {
        var activa = Guid.NewGuid();
        var definitivo = Guid.NewGuid();
        var entregado = Guid.NewGuid();
        var aprobado = Guid.NewGuid();
        var legado = Guid.NewGuid();
        var db = await SembrarAsync(
            (activa, TramiteEstado.Rechazado, true),
            (definitivo, TramiteEstado.Rechazado, false),
            (entregado, TramiteEstado.Entregado, true),
            (aprobado, TramiteEstado.Aprobado, false),
            (legado, TramiteEstado.Subsanacion, false));

        var lista = await ListarAsync(db);

        lista.Data.Single(p => p.Id == activa).SubsanacionActiva.Should().BeTrue();
        lista.Data.Single(p => p.Id == definitivo).SubsanacionActiva.Should().BeFalse();
        lista.Data.Single(p => p.Id == entregado).SubsanacionActiva.Should().BeFalse();
        lista.Data.Single(p => p.Id == aprobado).SubsanacionActiva.Should().BeFalse();
        lista.Data.Single(p => p.Id == legado).SubsanacionActiva.Should().BeTrue();
    }

    [Fact]
    public async Task Lista_SerializaCamelCase()
    {
        var activa = Guid.NewGuid();
        var db = await SembrarAsync((activa, TramiteEstado.Rechazado, true));

        var lista = await ListarAsync(db);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(lista.Data.Single(), WebJson));
        json.RootElement.GetProperty("subsanacionActiva").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Detalle_MismaRegla()
    {
        var activa = Guid.NewGuid();
        var definitivo = Guid.NewGuid();
        var db = await SembrarAsync((activa, TramiteEstado.Rechazado, true), (definitivo, TramiteEstado.Rechazado, false));

        (await DetalleAsync(db, activa)).Procedure!.SubsanacionActiva.Should().BeTrue();
        (await DetalleAsync(db, definitivo)).Procedure!.SubsanacionActiva.Should().BeFalse();
    }

    private static async Task<ListOtClientProceduresResult> ListarAsync(string db)
    {
        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        return await new ListOtClientProceduresHandler(repo).HandleAsync(
            new ListOtClientProceduresQuery { OtTenantId = OtTenant },
            TestContext.Current.CancellationToken);
    }

    private static async Task<GetOtClientProcedureResult> DetalleAsync(string db, Guid id)
    {
        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        return await new GetOtClientProcedureHandler(repo).HandleAsync(
            new GetOtClientProcedureQuery { OtTenantId = OtTenant, ProcedureInstanceId = id },
            TestContext.Current.CancellationToken);
    }

    private static async Task<string> SembrarAsync(
        params (Guid Id, string Status, bool Subsanacion)[] procedures)
    {
        var db = Guid.NewGuid().ToString();
        await using var ctx = NewContext(db);

        ctx.TransitOfficeProfiles.Add(new TransitOfficeProfile
        {
            Id = Guid.NewGuid(),
            TenantId = OtTenant,
            TransitOfficeId = TransitOffice,
            OperationMode = "dashboard",
            QuipuxReadOnly = false,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
        {
            Id = Guid.NewGuid(),
            TenantId = ClientTenant,
            TransitOfficeId = TransitOffice,
            IsEnabled = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.Tenants.Add(new Tenant
        {
            Id = ClientTenant,
            Code = "cli14945",
            LegalName = "Empresa Demo FLIT",
            TaxId = "900014945",
            TenantType = "client",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.ProcedureTypes.Add(new ProcedureType
        {
            Id = TipoMatricula,
            Code = "matricula_inicial",
            Name = "Matrícula inicial",
            Family = "MATRICULAS",
            IsActive = true,
            PublicationStatus = PublicationStatus.Published,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        var n = 0;
        foreach (var (id, status, subsanacion) in procedures)
        {
            n++;
            ctx.ProcedureInstances.Add(new ProcedureInstance
            {
                Id = id,
                TenantId = ClientTenant,
                ProcedureTypeId = TipoMatricula,
                ReferenceNumber = $"FT1-00145{n}",
                Consecutivo = 1450 + n,
                Status = status,
                SubsanacionActiva = subsanacion,
                TransitOfficeId = TransitOffice,
                CreatedByUserId = Guid.NewGuid(),
                CreatedAt = T0.AddDays(-1),
                UpdatedAt = T0,
            });
        }

        await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        return db;
    }

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options);
}

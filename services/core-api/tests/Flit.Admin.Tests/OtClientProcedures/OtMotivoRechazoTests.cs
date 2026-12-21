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

/// <summary>
/// HU #14945 (Feature #14941) — el organismo ve el motivo del rechazo en la lista y en el detalle:
/// <c>motivoRechazo</c> = Reason de la última fila del historial a <c>rechazado</c>, solo si el estado
/// actual es <c>rechazado</c>; null si no está rechazado o se rechazó sin motivo (no se inventa texto).
/// La lista lo trae en la misma consulta de las filas (subconsulta correlacionada, sin N+1).
/// </summary>
public sealed class OtMotivoRechazoTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static readonly Guid OtTenant = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaa45");
    private static readonly Guid ClientTenant = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb45");
    private static readonly Guid TransitOffice = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeee45");
    private static readonly Guid TipoMatricula = Guid.Parse("11111111-1111-1111-1111-111111111145");
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private const string MotivoLargo =
        "La licencia de tránsito está ilegible y el VIN no coincide con el RUNT; adjuntar copia a color " +
        "de la tarjeta de propiedad y corregir el número de motor antes de volver a radicar el trámite.";

    [Fact] // AC1: rechazado con motivo → la lista trae el motivo completo (sin recortar)
    public async Task AC1_Lista_Rechazado_TraeMotivoCompleto()
    {
        var rechazado = Guid.NewGuid();
        var db = await SembrarAsync(
            (rechazado, TramiteEstado.Rechazado, [Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0, MotivoLargo)]));

        var lista = await ListarAsync(db);

        lista.Data.Single(p => p.Id == rechazado).MotivoRechazo.Should().Be(MotivoLargo);
    }

    [Fact] // AC1: rechazo desde preasignación también queda en el historial → mismo motivo
    public async Task AC1_Lista_RechazoDesdePreasignacion_TraeMotivo()
    {
        var rechazado = Guid.NewGuid();
        var db = await SembrarAsync(
            (rechazado, TramiteEstado.Rechazado, [Hist("preasignado", TramiteEstado.Rechazado, T0, "Placa fuera de rango")]));

        var lista = await ListarAsync(db);

        lista.Data.Single(p => p.Id == rechazado).MotivoRechazo.Should().Be("Placa fuera de rango");
    }

    [Fact] // AC2: no rechazado → null aunque el historial tenga un rechazo viejo con motivo
    public async Task AC2_Lista_NoRechazado_MotivoVacio_AunConRechazoPrevioEnHistorial()
    {
        var entregado = Guid.NewGuid();
        var aprobado = Guid.NewGuid();
        var db = await SembrarAsync(
            (entregado, TramiteEstado.Entregado, []),
            (aprobado, TramiteEstado.Aprobado,
            [
                Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0, "Rechazo viejo"),
                Hist(TramiteEstado.Rechazado, TramiteEstado.Aprobado, T0.AddHours(1), "Aprobado por OT"),
            ]));

        var lista = await ListarAsync(db);

        lista.Data.Single(p => p.Id == entregado).MotivoRechazo.Should().BeNull();
        lista.Data.Single(p => p.Id == aprobado).MotivoRechazo.Should().BeNull();
    }

    [Theory] // AC3: rechazado sin motivo (null o en blanco) → null, no se inventa texto
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AC3_Lista_RechazadoSinMotivo_MotivoVacio(string? reason)
    {
        var rechazado = Guid.NewGuid();
        var db = await SembrarAsync(
            (rechazado, TramiteEstado.Rechazado, [Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0, reason)]));

        var lista = await ListarAsync(db);

        lista.Data.Single(p => p.Id == rechazado).MotivoRechazo.Should().BeNull();
    }

    [Fact] // AC4: varias filas en una sola consulta; cada una con su motivo, y el último rechazo gana
    public async Task AC4_Lista_VariasFilas_CadaUnaConSuMotivo_UltimoRechazoGana()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var db = await SembrarAsync(
            (a, TramiteEstado.Rechazado,
            [
                Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0, "Primer rechazo"),
                Hist(TramiteEstado.Rechazado, TramiteEstado.Entregado, T0.AddHours(1), "Re-radicado"),
                Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0.AddHours(2), "Segundo rechazo"),
            ]),
            (b, TramiteEstado.Rechazado, [Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0, "Motivo de B")]),
            (c, TramiteEstado.Entregado, []));

        var lista = await ListarAsync(db);

        lista.Data.Should().HaveCount(3);
        lista.Data.Single(p => p.Id == a).MotivoRechazo.Should().Be("Segundo rechazo");
        lista.Data.Single(p => p.Id == b).MotivoRechazo.Should().Be("Motivo de B");
        lista.Data.Single(p => p.Id == c).MotivoRechazo.Should().BeNull();
    }

    [Fact] // Detalle: mismo contrato que la lista
    public async Task Detalle_Rechazado_TraeMotivo_YSerializaCamelCase()
    {
        var rechazado = Guid.NewGuid();
        var db = await SembrarAsync(
            (rechazado, TramiteEstado.Rechazado, [Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0, MotivoLargo)]));

        var detalle = await DetalleAsync(db, rechazado);

        detalle.Status.Should().Be(GetOtClientProcedureStatus.Found);
        detalle.Procedure!.MotivoRechazo.Should().Be(MotivoLargo);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(detalle.Procedure, WebJson));
        json.RootElement.GetProperty("motivoRechazo").GetString().Should().Be(MotivoLargo);
    }

    [Fact]
    public async Task Detalle_RechazadoSinMotivo_Null_YNoRechazado_Null()
    {
        var sinMotivo = Guid.NewGuid();
        var aprobado = Guid.NewGuid();
        var db = await SembrarAsync(
            (sinMotivo, TramiteEstado.Rechazado, [Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0, null)]),
            (aprobado, TramiteEstado.Aprobado, [Hist(TramiteEstado.Entregado, TramiteEstado.Rechazado, T0, "Viejo")]));

        (await DetalleAsync(db, sinMotivo)).Procedure!.MotivoRechazo.Should().BeNull();
        (await DetalleAsync(db, aprobado)).Procedure!.MotivoRechazo.Should().BeNull();
    }

    private static ProcedureInstanceStatusHistory Hist(string from, string to, DateTimeOffset at, string? reason) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = ClientTenant,
            FromStatus = from,
            ToStatus = to,
            ChangedAt = at,
            Reason = reason,
            Metadata = "{}",
        };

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
        params (Guid Id, string Status, ProcedureInstanceStatusHistory[] History)[] procedures)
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
        foreach (var (id, status, history) in procedures)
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
                TransitOfficeId = TransitOffice,
                CreatedByUserId = Guid.NewGuid(),
                CreatedAt = T0.AddDays(-1),
                UpdatedAt = T0,
            });
            foreach (var h in history)
            {
                h.ProcedureInstanceId = id;
                ctx.ProcedureInstanceStatusHistories.Add(h);
            }
        }

        await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        return db;
    }

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options);
}

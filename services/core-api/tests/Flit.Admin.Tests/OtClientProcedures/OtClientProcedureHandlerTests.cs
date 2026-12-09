using Flit.Admin.Application.OtClientProcedures;
using Flit.Admin.Application.OtClientProcedures.ApproveOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.GetOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.ListOtClientProcedures;
using Flit.Admin.Application.OtClientProcedures.RejectOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.RevokeOtClientProcedure;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.OtProfile;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>Tests tenant admin OT — trámites de clientes (HU #10217) AC1–AC5.</summary>
public sealed class OtClientProcedureHandlerTests
{
    private static readonly Guid OtTenant = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OtherOtTenant = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid ClientTenant = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid UnlinkedClient = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid TransitOffice = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private static readonly Guid OtherOffice = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
    private static readonly Guid ProcedureTypeA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProcedureTypeB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ActorUser = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Approver = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact]
    public async Task AC1_ListPendingOt_ReturnsOnlyGrantedClientProcedures()
    {
        var db = NewDbName();
        var pendingId = Guid.NewGuid();
        var otherClientProcedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice, isEnabled: true);
            SeedGrant(seed, UnlinkedClient, OtherOffice, isEnabled: true);
            SeedCatalog(seed, ClientTenant, ProcedureTypeA, "Flota Andina S.A.S.", "Matrícula inicial");
            SeedProcedure(seed, pendingId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            SeedProcedure(seed, otherClientProcedureId, UnlinkedClient, OtherOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtClientProceduresHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));
        var result = await handler.HandleAsync(new ListOtClientProceduresQuery
        {
            OtTenantId = OtTenant,
            Status = TramiteEstado.Entregado,
        }, TestContext.Current.CancellationToken);

        result.Data.Should().ContainSingle();
        result.Data[0].ProcedureTypeName.Should().Be("Matrícula inicial");
        result.Data[0].ClientTenantName.Should().Be("Flota Andina S.A.S.");
        result.Data[0].Id.Should().Be(pendingId);
        result.Data[0].ClientTenantId.Should().Be(ClientTenant);
    }

    [Fact]
    public async Task List_ProyectaVinPlacaActoresYGestor_YFiltraPorPlaca()
    {
        var db = NewDbName();
        var matchId = Guid.NewGuid();
        var otherId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedCatalog(seed, ClientTenant, ProcedureTypeA, "Flota Andina S.A.S.", "Matrícula inicial");
            SeedActorUser(seed, ActorUser);
            // DisplayName del gestor = "Actor Test" (SeedActorUser).
            SeedProcedure(seed, matchId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado,
                reference: "REF-MATCH", plate: "ABC123");
            SeedProcedure(seed, otherId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado,
                reference: "REF-OTHER", plate: "XYZ999");

            var match = seed.ProcedureInstances.Single(p => p.Id == matchId);
            match.Vin = "9BWZZZ377VT004251";
            match.CompradorNombre = "Luis Comprador";
            match.VendedorNombre = "Ana Vendedora";
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtClientProceduresHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));

        var filtered = await handler.HandleAsync(new ListOtClientProceduresQuery
        {
            OtTenantId = OtTenant,
            Placa = "ABC",
            SortBy = "placa",
            SortDir = "asc",
        }, TestContext.Current.CancellationToken);

        filtered.Data.Should().ContainSingle();
        filtered.Data[0].Id.Should().Be(matchId);
        filtered.Data[0].Placa.Should().Be("ABC123");
        filtered.Data[0].Vin.Should().Be("9BWZZZ377VT004251");
        filtered.Data[0].CompradorNombre.Should().Be("Luis Comprador");
        filtered.Data[0].VendedorNombre.Should().Be("Ana Vendedora");
        filtered.Data[0].GestorNombre.Should().Be("Actor Test");
    }

    [Fact]
    public async Task AC2_Approve_PersistsApprovedOtAndAuditTrail()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var handler = NewApproveHandler(ctx);
        var result = await handler.HandleAsync(new ApproveOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            ApprovedBy = Approver,
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(ApproveOtClientProcedureStatus.Approved);
        result.Procedure!.Status.Should().Be(TramiteEstado.Aprobado);

        await using var verify = NewContext(db);
        var history = await verify.ProcedureInstanceStatusHistories
            .SingleAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        history.ToStatus.Should().Be(TramiteEstado.Aprobado);
        history.ChangedBy.Should().Be(Approver);
        history.Metadata.Should().Contain(OtTenant.ToString());
    }

    [Fact] // La bandeja sustituye la fila por la respuesta de la decisión: si viniera recortada, el
           // operador vería desaparecer el gestor y los badges de «Enviar al OT» justo tras decidir.
    public async Task Decision_LaRespuestaTraeLaMismaFilaQueLaGrilla()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedActorUser(seed, ActorUser);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            seed.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(),
                ProcedureInstanceId = procedureId,
                TenantId = ClientTenant,
                FieldKey = Flit.Tramites.Domain.Tramites.Estados.EnvioOtCheckFields.SoatPagado,
                ValueText = "true",
            });
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var handler = NewApproveHandler(ctx);
        var result = await handler.HandleAsync(new ApproveOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            ApprovedBy = Approver,
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(ApproveOtClientProcedureStatus.Approved);
        result.Procedure!.GestorNombre.Should().Be("Actor Test");
        result.Procedure.SoatPagado.Should().BeTrue();
        result.Procedure.ImpuestoDepartamentalPagado.Should().BeFalse();
        result.Procedure.ClientTenantName.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task AC3_Reject_PersistsReasonAndRejectedOt()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();
        const string reason = "Documentacion incompleta";

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var handler = NewRejectHandler(ctx);
        var result = await handler.HandleAsync(new RejectOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            RejectedBy = Approver,
            Request = new() { Reason = reason },
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(RejectOtClientProcedureStatus.Rejected);
        result.Procedure!.Status.Should().Be(TramiteEstado.Rechazado);

        await using var verify = NewContext(db);
        var history = await verify.ProcedureInstanceStatusHistories
            .SingleAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        history.Reason.Should().Be(reason);
    }

    // ---------- HU #12166 (Feature #12156): revocar un trámite Aprobado ----------

    [Fact]
    public async Task AC1_Revoke_TransicionaARevocado_LiberaPlacaYMarcaAdjuntosHistoricos()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();
        var attachmentId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Aprobado,
                plate: "ABC123");
            seed.ProcedureInstanceAttachments.Add(new ProcedureInstanceAttachment
            {
                Id = attachmentId,
                TenantId = ClientTenant,
                ProcedureInstanceId = procedureId,
                Tipo = "fur",
                Filename = "fur.pdf",
                Mimetype = "application/pdf",
                SizeBytes = 1,
                Sha256 = "x",
                StoragePath = "/x",
                UploadedAt = DateTimeOffset.UtcNow,
            });
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var handler = NewRevokeHandler(ctx);
        var result = await handler.HandleAsync(new RevokeOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            RevokedBy = Approver,
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(RevokeOtClientProcedureStatus.Revoked);
        result.Procedure!.Status.Should().Be(TramiteEstado.Revocado);

        await using var verify = NewContext(db);
        var history = await verify.ProcedureInstanceStatusHistories
            .SingleAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        history.FromStatus.Should().Be(TramiteEstado.Aprobado);
        history.ToStatus.Should().Be(TramiteEstado.Revocado);
        history.ChangedBy.Should().Be(Approver);

        var attachment = await verify.ProcedureInstanceAttachments
            .SingleAsync(a => a.Id == attachmentId, cancellationToken: TestContext.Current.CancellationToken);
        attachment.IsHistorico.Should().BeTrue();

        // AC1 + memoria de decisión — 'revocado' libera la placa: el mismo chequeo que usa
        // AssignPlateAsync (EstadosQueLiberanPlaca) ya no la cuenta como ocupada.
        TramiteEstado.OcupaPlaca(TramiteEstado.Revocado).Should().BeFalse();
    }

    [Fact]
    public async Task Revocado_SigueVisibleParaElOt_ParaFiltrarloEnLaBandeja()
    {
        // A pedido del usuario (filtro "Revocados" en la bandeja, HU #12168): a diferencia de
        // Anulado, un trámite Revocado NO desaparece de lo que el OT puede ver/listar — es una
        // decisión que el propio organismo tomó, y su única transición posible (aprobado→revocado)
        // garantiza que siempre pasó por 'entregado' (TramiteEstado.RecibidosPorOrganismo).
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Aprobado);
        }

        await using (var ctx = NewContext(db))
        {
            var revokeHandler = NewRevokeHandler(ctx);
            var revokeResult = await revokeHandler.HandleAsync(new RevokeOtClientProcedureCommand
            {
                OtTenantId = OtTenant,
                ProcedureInstanceId = procedureId,
                RevokedBy = Approver,
            }, TestContext.Current.CancellationToken);
            revokeResult.Status.Should().Be(RevokeOtClientProcedureStatus.Revoked);
        }

        await using var ctx2 = NewContext(db);
        var getHandler = new GetOtClientProcedureHandler(new OtClientProcedureRepository(ctx2, new NullTramiteTransitionPublisher()));
        var getResult = await getHandler.HandleAsync(new GetOtClientProcedureQuery
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
        }, TestContext.Current.CancellationToken);

        getResult.Status.Should().Be(GetOtClientProcedureStatus.Found);
        getResult.Procedure!.Status.Should().Be(TramiteEstado.Revocado);

        var listHandler = new ListOtClientProceduresHandler(new OtClientProcedureRepository(ctx2, new NullTramiteTransitionPublisher()));
        var listResult = await listHandler.HandleAsync(new ListOtClientProceduresQuery
        {
            OtTenantId = OtTenant,
            Status = TramiteEstado.Revocado,
        }, TestContext.Current.CancellationToken);
        listResult.Data.Should().ContainSingle(p => p.Id == procedureId);
    }

    [Theory]
    [InlineData(TramiteEstado.Entregado)]
    [InlineData(TramiteEstado.Rechazado)]
    // 'anulado' NO entra aquí: queda fuera de TramiteEstado.RecibidosPorOrganismo (decisión de producto
    // ya existente, ajena a esta HU) y por eso el OT ni siquiera lo encuentra (NotFound, no InvalidState).
    public async Task AC2_Revoke_FueraDeAprobado_InvalidState(string estadoActual)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, estadoActual);
        }

        await using var ctx = NewContext(db);
        var handler = NewRevokeHandler(ctx);
        var result = await handler.HandleAsync(new RevokeOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            RevokedBy = Approver,
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(RevokeOtClientProcedureStatus.InvalidState);
    }

    // ---------- HU #12167 (Feature #12156): corregir placa dentro de la ventana de 1 hora ----------

    [Fact]
    public async Task AC1_UpdatePlate_DentroDeLaVentana_ActualizaYRegistraEvento()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Asignado, // Bug #14904: corregir placa solo aplica en Asignado
                plate: "ABC123");
            var proc = seed.ProcedureInstances.Single(p => p.Id == procedureId);
            proc.PlateAssignedAt = DateTimeOffset.UtcNow.AddMinutes(-30);
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var outcome = await repo.UpdatePlateAsync(
            OtTenant, procedureId, "XYZ987", Approver, "ot_console", TestContext.Current.CancellationToken);

        outcome.Succeeded.Should().BeTrue();
        outcome.Procedure!.Status.Should().Be(TramiteEstado.Asignado);

        await using var verify = NewContext(db);
        // El denormalizado `Plate` lo escribe un trigger de Postgres (no simulado por el proveedor
        // InMemory); la fuente de verdad que sí escribe este método es field_values, igual que
        // AssignPlateAsync (ver AssignPlate_Preasignado_ReservaPlacaYAvanzaSubEstado).
        (await verify.ProcedureInstanceFieldValues.AnyAsync(
            f => f.ProcedureInstanceId == procedureId && f.FieldKey == "plate" && f.ValueText == "XYZ987",
            TestContext.Current.CancellationToken)).Should().BeTrue();
        var updated = await verify.ProcedureInstances
            .SingleAsync(p => p.Id == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        updated.PlateUpdatedAt.Should().NotBeNull();

        var evt = await verify.ProcedureInstanceEvents
            .SingleAsync(e => e.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        evt.Tipo.Should().Be("placa_corregida_ot");
        evt.Payload.Should().Contain("ABC123").And.Contain("XYZ987");
    }

    [Fact]
    public async Task AC2_UpdatePlate_PasadaLaHora_RechazaConWindowExpired()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado,
                plate: "ABC123");
            var proc = seed.ProcedureInstances.Single(p => p.Id == procedureId);
            proc.PlateAssignedAt = DateTimeOffset.UtcNow.AddHours(-2);
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var outcome = await repo.UpdatePlateAsync(
            OtTenant, procedureId, "XYZ987", Approver, "ot_console", TestContext.Current.CancellationToken);

        outcome.Succeeded.Should().BeFalse();
        outcome.Failure.Should().Be(PlateAssignmentFailure.PlateUpdateWindowExpired);
    }

    [Fact]
    public async Task AC3_UpdatePlate_SegundoIntentoDentroDeLaHora_RechazaConAlreadyUsed()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado,
                plate: "ABC123");
            var proc = seed.ProcedureInstances.Single(p => p.Id == procedureId);
            proc.PlateAssignedAt = DateTimeOffset.UtcNow.AddMinutes(-10);
            // Ya usó su única oportunidad, aunque siga dentro de la hora.
            proc.PlateUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var outcome = await repo.UpdatePlateAsync(
            OtTenant, procedureId, "XYZ987", Approver, "ot_console", TestContext.Current.CancellationToken);

        outcome.Succeeded.Should().BeFalse();
        outcome.Failure.Should().Be(PlateAssignmentFailure.PlateUpdateAlreadyUsed);
    }

    // ---------- HU #10871 (AC1): observación subsanable del OT (entregado→subsanacion) ----------

    [Theory] // ADR-0059 (HU #12598) — el handler no repite el literal 'entregado': rechazar sale también de Preasignación.
    [InlineData(TramiteEstado.Preasignacion)]
    [InlineData(TramiteEstado.Entregado)]
    public async Task Adr0059_Reject_DesdePreasignacionOEntregado_RechazaYGuardaElOrigen(string estadoActual)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, estadoActual);
        }

        await using var ctx = NewContext(db);
        var handler = NewRejectHandler(ctx);
        var result = await handler.HandleAsync(new RejectOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            RejectedBy = Approver,
            Request = new() { Reason = "Falta la factura electrónica de compra" },
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(RejectOtClientProcedureStatus.Rejected);
        result.Procedure!.Status.Should().Be(TramiteEstado.Rechazado);

        await using var verify = NewContext(db);
        var entity = await verify.ProcedureInstances
            .SingleAsync(p => p.Id == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        entity.RejectedFrom.Should().Be(estadoActual);
    }

    [Theory] // ADR-0059 — la política sigue mandando: desde Asignado o Aprobado el OT no rechaza.
    [InlineData(TramiteEstado.Asignado)]
    [InlineData(TramiteEstado.Aprobado)]
    public async Task Adr0059_Reject_DesdeEstadoSinArista_InvalidState(string estadoActual)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, estadoActual);
        }

        await using var ctx = NewContext(db);
        var handler = NewRejectHandler(ctx);
        var result = await handler.HandleAsync(new RejectOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            RejectedBy = Approver,
            Request = new() { Reason = "motivo" },
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(RejectOtClientProcedureStatus.InvalidState);
    }

    [Fact] // AC1 — con ítems del checklist, la decisión OT observa (subsanacion) en vez de rechazar.
    public async Task Ac1_Reject_ConItems_TransicionaASubsanacionConChecklistHibridoEnMetadata()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();
        const string reason = "Faltan documentos y la placa no coincide";

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var handler = NewRejectHandler(ctx);
        var result = await handler.HandleAsync(new RejectOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            RejectedBy = Approver,
            Request = new()
            {
                Reason = reason,
                Items =
                [
                    new OtProcedureObservationItem { Campo = "factura", Detalle = "Falta la factura de compra" },
                    new OtProcedureObservationItem { Campo = "plate", Detalle = "La placa no coincide con el RUNT" },
                ],
            },
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(RejectOtClientProcedureStatus.Rejected);
        result.Procedure!.Status.Should().Be(TramiteEstado.Rechazado);

        await using var verify = NewContext(db);
        var history = await verify.ProcedureInstanceStatusHistories
            .SingleAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        history.FromStatus.Should().Be(TramiteEstado.Entregado);
        history.ToStatus.Should().Be(TramiteEstado.Rechazado);
        history.Reason.Should().Be(reason);
        history.Metadata.Should().Contain("factura").And.Contain("plate").And.Contain(OtTransitionSource.OtAdmin);
    }

    [Fact] // AC1 (regresión) — sin ítems, la decisión OT sigue siendo rechazo definitivo (comportamiento previo).
    public async Task Ac1_Reject_SinItems_SigueTransicionandoARechazado()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();
        const string reason = "Documentacion incompleta";

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var handler = NewRejectHandler(ctx);
        var result = await handler.HandleAsync(new RejectOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            RejectedBy = Approver,
            Request = new() { Reason = reason, Items = [] },
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(RejectOtClientProcedureStatus.Rejected);
        result.Procedure!.Status.Should().Be(TramiteEstado.Rechazado);
    }

    [Fact] // AC1 — el repositorio persiste el checklist HÍBRIDO (motivo + items) en metadata al observar.
    public async Task Ac1_ObserveAsync_PersisteChecklistHibridoEnMetadata()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var updated = await repo.ObserveAsync(
            OtTenant, procedureId, "Revisar el checklist",
            [new OtProcedureObservationItem { Campo = "aduana", Detalle = "Documento vencido" }],
            Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().NotBeNull();
        updated!.Status.Should().Be(TramiteEstado.Rechazado);

        await using var verify = NewContext(db);
        var history = await verify.ProcedureInstanceStatusHistories
            .SingleAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        history.ToStatus.Should().Be(TramiteEstado.Rechazado);
        history.ChangedBy.Should().Be(Approver);
        history.Metadata.Should().Contain("aduana").And.Contain("Documento vencido").And.Contain("Revisar el checklist");
    }

    [Fact] // HU #10872 (AC1) — ObserveAsync captura el snapshot de field_values AL ENTRAR a subsanación.
    public async Task Ac1_ObserveAsync_CapturaSnapshotDeFieldValuesEnMetadata()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            seed.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(),
                ProcedureInstanceId = procedureId,
                TenantId = ClientTenant,
                FieldKey = "vin",
                ValueText = "1HGCM82633A004352",
            });
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var updated = await repo.ObserveAsync(
            OtTenant, procedureId, "Corregir el VIN",
            [new OtProcedureObservationItem { Campo = "vin", Detalle = "No coincide con el RUNT" }],
            Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().NotBeNull();

        await using var verify = NewContext(db);
        var history = await verify.ProcedureInstanceStatusHistories
            .SingleAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        var observation = SubsanacionObservation.FromJson(history.Metadata);
        observation.Should().NotBeNull();
        observation!.FieldSnapshot.Should().NotBeNull();
        observation.FieldSnapshot!["vin"].Should().Be("1HGCM82633A004352");
    }

    [Fact] // Bug #11584 — el detalle del trámite del OT no muestra el año del modelo del vehículo.
    public async Task Bug11584_GetById_ProyectaModeloDesdeVehicleYear()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedCatalog(seed, ClientTenant, ProcedureTypeA, "Flota Andina S.A.S.", "Matrícula inicial");
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            // VerifikResultMapper.MapHydratedFields persiste el año bajo "vehicle_year"
            // (services/core-api/src/Flit.Modules.Consultas/Contracts/VerifikResultMapper.cs).
            // "vehicle_model" nunca se escribe en runtime.
            seed.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(),
                ProcedureInstanceId = procedureId,
                TenantId = ClientTenant,
                FieldKey = "vehicle_year",
                ValueText = "2026",
            });
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var handler = new GetOtClientProcedureHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));
        var result = await handler.HandleAsync(new GetOtClientProcedureQuery
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(GetOtClientProcedureStatus.Found);
        result.Procedure!.Modelo.Should().Be("2026");
    }

    /// <summary>Alta de un field_value del trámite; azúcar para los tests del detalle (HU #11929).</summary>
    private static void SeedField(FlitDbContext ctx, Guid procedureId, string key, string value) =>
        ctx.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(),
            ProcedureInstanceId = procedureId,
            TenantId = ClientTenant,
            FieldKey = key,
            ValueText = value,
        });

    [Fact] // HU #11929 AC1 — el detalle del OT trae las especificaciones técnicas del vehículo.
    public async Task Hu11929_GetById_ProyectaEspecificacionesTecnicasDelVehiculo()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedCatalog(seed, ClientTenant, ProcedureTypeA, "Flota Andina S.A.S.", "Traspaso");
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            SeedField(seed, procedureId, VehicleFieldKeys.EngineDisplacement, "1600");
            SeedField(seed, procedureId, VehicleFieldKeys.BodyType, "SEDAN");
            SeedField(seed, procedureId, VehicleFieldKeys.Passengers, "5");
            SeedField(seed, procedureId, VehicleFieldKeys.Axles, "2");
            SeedField(seed, procedureId, VehicleFieldKeys.State, "ACTIVO");
            SeedField(seed, procedureId, VehicleFieldKeys.EngineNumber, "MOT-123");
            SeedField(seed, procedureId, VehicleFieldKeys.Chassis, "CHA-456");
            SeedField(seed, procedureId, VehicleFieldKeys.Series, "SER-789");
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var result = await GetDetailAsync(ctx, procedureId);

        result.Status.Should().Be(GetOtClientProcedureStatus.Found);
        var procedure = result.Procedure!;
        procedure.Cilindraje.Should().Be("1600");
        procedure.Carroceria.Should().Be("SEDAN");
        procedure.Capacidad.Should().Be("5");
        procedure.Ejes.Should().Be("2");
        procedure.EstadoVehiculo.Should().Be("ACTIVO");
        procedure.NumeroMotor.Should().Be("MOT-123");
        procedure.NumeroChasis.Should().Be("CHA-456");
        procedure.NumeroSerie.Should().Be("SER-789");
    }

    [Fact] // HU #11929 AC2 — el OT ve el valor del RUNT junto al efectivo, no solo el efectivo.
    public async Task Hu11929_GetById_ProyectaSnapshotRuntYBanderasDeTransformacion()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedCatalog(seed, ClientTenant, ProcedureTypeA, "Flota Andina S.A.S.", "Traspaso");
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            // El gestor declaró un cambio de color: el efectivo ya es el NUEVO y el RUNT conserva el original.
            SeedField(seed, procedureId, VehicleFieldKeys.Color, "ROJO");
            SeedField(seed, procedureId, VehicleFieldKeys.ColorRunt, "PLATA");
            SeedField(seed, procedureId, "cambio_color", "true");
            // Combustible y carrocería sin transformar: efectivo y RUNT coinciden.
            SeedField(seed, procedureId, VehicleFieldKeys.Fuel, "GASOLINA");
            SeedField(seed, procedureId, VehicleFieldKeys.FuelRunt, "GASOLINA");
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var result = await GetDetailAsync(ctx, procedureId);

        var procedure = result.Procedure!;
        procedure.Color.Should().Be("ROJO");
        procedure.RuntSnapshot.Should().NotBeNull();
        procedure.RuntSnapshot!.Color.Should().Be("PLATA");
        procedure.RuntSnapshot.Combustible.Should().Be("GASOLINA");
        procedure.RuntSnapshot.Carroceria.Should().BeNull();
        procedure.TransformacionesDeclaradas.Color.Should().BeTrue();
        procedure.TransformacionesDeclaradas.Combustible.Should().BeFalse();
        procedure.TransformacionesDeclaradas.Carroceria.Should().BeFalse();
    }

    [Fact] // HU #11929 AC3 — datos comerciales y decisión de prenda en el detalle del OT.
    public async Task Hu11929_GetById_ProyectaComercialYPrenda()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedCatalog(seed, ClientTenant, ProcedureTypeA, "Flota Andina S.A.S.", "Traspaso");
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            seed.ProcedureInstanceCommercials.Add(new ProcedureInstanceCommercial
            {
                Id = Guid.NewGuid(),
                TenantId = ClientTenant,
                ProcedureInstanceId = procedureId,
                ValorVenta = 45_000_000m,
                Causal = "COMPRAVENTA",
                TasaImpuesto = 1.5m,
                Derechos = 120_000m,
                MetodoPago = "TRANSFERENCIA",
            });
            seed.ProcedureInstancePrendas.Add(new ProcedureInstancePrenda
            {
                Id = Guid.NewGuid(),
                TenantId = ClientTenant,
                ProcedureInstanceId = procedureId,
                Decision = "levantar",
                Estado = "vigente",
                AcreedorNombre = "Banco Ejemplo",
                AcreedorDocumento = "900123456",
                LevantamientoEntidad = "Banco Ejemplo",
            });
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var result = await GetDetailAsync(ctx, procedureId);

        var procedure = result.Procedure!;
        procedure.Comercial.Should().NotBeNull();
        procedure.Comercial!.ValorVenta.Should().Be(45_000_000m);
        procedure.Comercial.Causal.Should().Be("COMPRAVENTA");
        procedure.Comercial.TasaImpuesto.Should().Be(1.5m);
        procedure.Comercial.Derechos.Should().Be(120_000m);
        procedure.Comercial.MetodoPago.Should().Be("TRANSFERENCIA");
        procedure.Prenda.Should().NotBeNull();
        procedure.Prenda!.Decision.Should().Be("levantar");
        procedure.Prenda.Estado.Should().Be("vigente");
        procedure.Prenda.AcreedorNombre.Should().Be("Banco Ejemplo");
        procedure.Prenda.AcreedorDocumento.Should().Be("900123456");
        procedure.Prenda.LevantamientoEntidad.Should().Be("Banco Ejemplo");
    }

    /// <summary>
    /// Bug #13164 — el detalle del OT leía CUALQUIER fila de prenda (sin filtrar vigente ni ordenar):
    /// devolvía la <c>solicitar</c> reemplazada con su acreedor. Ahora toma la vigente más reciente y,
    /// con <c>omitir</c>, no expone el acreedor residual (Habeas Data, Ley 1581) aunque la fila lo
    /// tenga. Con <c>registrar</c> vigente (regresión) el acreedor se conserva.
    /// </summary>
    [Theory]
    [InlineData("omitir", false, true)]
    [InlineData("omitir", false, false)]
    [InlineData("registrar", true, true)]
    [InlineData("registrar", true, false)]
    public async Task DetallePrenda_ConReemplazadaYOmitirVigente_DevuelveVigenteSinAcreedor(
        string decisionVigente, bool exponeAcreedor, bool reemplazadaPrimero)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();
        var creada = DateTimeOffset.UtcNow.AddDays(-2);

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedCatalog(seed, ClientTenant, ProcedureTypeA, "Flota Andina S.A.S.", "Matrícula inicial");
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            // Se siembra en los dos órdenes: sin filtro de vigente, el defecto devuelve la primera fila
            // que el proveedor encuentre, así que alguno de los dos órdenes lo deja en evidencia.
            var reemplazada = new ProcedureInstancePrenda
            {
                // Id mínimo y CreatedAt más nuevo: sin el filtro de vigente, cualquier orden la elige.
                Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
                TenantId = ClientTenant,
                ProcedureInstanceId = procedureId,
                Decision = "solicitar",
                Estado = "reemplazada",
                AcreedorNombre = "Banco Viejo",
                AcreedorDocumento = "900111222",
                CreatedAt = creada.AddDays(2),
            };
            var vigente = new ProcedureInstancePrenda
            {
                Id = Guid.NewGuid(),
                TenantId = ClientTenant,
                ProcedureInstanceId = procedureId,
                Decision = decisionVigente,
                Estado = "vigente",
                AcreedorNombre = "Banco Residual",
                AcreedorDocumento = "900333444",
                LevantamientoEntidad = "Oficina Norte",
                CreatedAt = creada.AddDays(1),
            };
            seed.ProcedureInstancePrendas.AddRange(
                reemplazadaPrimero ? [reemplazada, vigente] : [vigente, reemplazada]);
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var result = await GetDetailAsync(ctx, procedureId);

        var prenda = result.Procedure!.Prenda;
        prenda.Should().NotBeNull();
        prenda!.Decision.Should().Be(decisionVigente);
        prenda.Estado.Should().Be("vigente");
        if (exponeAcreedor)
        {
            prenda.AcreedorNombre.Should().Be("Banco Residual");
            prenda.AcreedorDocumento.Should().Be("900333444");
            prenda.LevantamientoEntidad.Should().Be("Oficina Norte");
        }
        else
        {
            prenda.AcreedorNombre.Should().BeNull();
            prenda.AcreedorDocumento.Should().BeNull();
            prenda.LevantamientoEntidad.Should().BeNull();
        }
    }

    [Fact] // HU #11929 AC4 — lo ausente se devuelve vacío y ningún valor se sustituye por otro.
    public async Task Hu11929_GetById_SinDatos_DejaAtributosVaciosYNoSustituyeValores()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedCatalog(seed, ClientTenant, ProcedureTypeA, "Flota Andina S.A.S.", "Traspaso");
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            // Solo el color efectivo: sin consulta al RUNT no hay snapshot que mostrar.
            SeedField(seed, procedureId, VehicleFieldKeys.Color, "ROJO");
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var result = await GetDetailAsync(ctx, procedureId);

        var procedure = result.Procedure!;
        procedure.Color.Should().Be("ROJO");
        // Sin ninguna clave *_runt el snapshot es nulo: "el RUNT no se consultó" no es lo mismo que
        // "el RUNT no tiene color", y el efectivo NUNCA se copia al snapshot para rellenarlo.
        procedure.RuntSnapshot.Should().BeNull();
        procedure.Cilindraje.Should().BeNull();
        procedure.Carroceria.Should().BeNull();
        procedure.NumeroMotor.Should().BeNull();
        procedure.Comercial.Should().BeNull();
        procedure.Prenda.Should().BeNull();
        procedure.TransformacionesDeclaradas.Color.Should().BeFalse();
    }

    private static Task<GetOtClientProcedureResult> GetDetailAsync(FlitDbContext ctx, Guid procedureId)
    {
        var handler = new GetOtClientProcedureHandler(
            new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));

        return handler.HandleAsync(new GetOtClientProcedureQuery
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC4_GetById_ReturnsNotFoundForUnlinkedClient()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedOt(seed, OtherOtTenant, OtherOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            // N 03: el OT solo decide sobre 'entregado'; un borrador NO es aprobable.
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Borrador);
        }

        await using var ctx = NewContext(db);
        var handler = new GetOtClientProcedureHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));
        var result = await handler.HandleAsync(new GetOtClientProcedureQuery
        {
            OtTenantId = OtherOtTenant,
            ProcedureInstanceId = procedureId,
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(GetOtClientProcedureStatus.NotFound);
    }

    [Fact]
    public async Task AC5_List_FiltersByProcedureTypeAndPaginates()
    {
        var db = NewDbName();
        var typeA1 = Guid.NewGuid();
        var typeA2 = Guid.NewGuid();
        var typeB1 = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedProcedure(seed, typeA1, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado, "REF-A1");
            SeedProcedure(seed, typeA2, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado, "REF-A2");
            SeedProcedure(seed, typeB1, ClientTenant, TransitOffice, ProcedureTypeB, TramiteEstado.Entregado, "REF-B1");
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtClientProceduresHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));
        var result = await handler.HandleAsync(new ListOtClientProceduresQuery
        {
            OtTenantId = OtTenant,
            ProcedureTypeId = ProcedureTypeA,
            Page = 1,
            PageSize = 20,
        }, TestContext.Current.CancellationToken);

        result.TotalCount.Should().Be(2);
        result.Data.Should().OnlyContain(p => p.ProcedureTypeId == ProcedureTypeA);
        result.Page.Should().Be(1);
        result.PageSize.Should().Be(20);
    }

    // HU #12350 AC7 — lo ya entregado al organismo sigue en la bandeja aunque el grant esté
    // deshabilitado o retirado: deshabilitar un convenio no oculta trámites ya recibidos.
    [Fact]
    public async Task AC1_KeepsDeliveredProceduresWhenGrantDisabled()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice, isEnabled: false);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtClientProceduresHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));
        var result = await handler.HandleAsync(new ListOtClientProceduresQuery { OtTenantId = OtTenant }, TestContext.Current.CancellationToken);

        result.Data.Should().ContainSingle(p => p.Id == procedureId);
    }

    [Fact] // HU #10432 AC1 — transición manual: source=ot_admin + changed_by sellado
    public async Task Approve_ManualSource_RecordsOtAdminAndChangedBy()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var updated = await repo.ApproveAsync(
            OtTenant, procedureId, Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().NotBeNull();
        await using var verify = NewContext(db);
        var history = await verify.ProcedureInstanceStatusHistories
            .SingleAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        history.ToStatus.Should().Be(TramiteEstado.Aprobado);
        history.ChangedBy.Should().Be(Approver);
        history.Metadata.Should().Contain("source").And.Contain(OtTransitionSource.OtAdmin);
    }

    [Fact] // HU #10432 AC1 — transición por webhook: source=quipux_webhook, changed_by null (sistema)
    public async Task Reject_WebhookSource_RecordsQuipuxWebhookAndNullChangedBy()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            // N 03: el webhook Quipux decide sobre un trámite 'entregado'.
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var updated = await repo.RejectAsync(
            OtTenant, procedureId, "Rechazado vía integración Quipux", rejectedBy: null,
            OtTransitionSource.QuipuxWebhook, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().NotBeNull();
        await using var verify = NewContext(db);
        var history = await verify.ProcedureInstanceStatusHistories
            .SingleAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        history.ToStatus.Should().Be(TramiteEstado.Rechazado);
        history.ChangedBy.Should().BeNull();
        history.Metadata.Should().Contain("source").And.Contain(OtTransitionSource.QuipuxWebhook);
    }

    [Fact] // HU #10432 AC2 (negativo) — transición inválida (origen != pending_ot) no inserta fila
    public async Task Approve_WhenNotPendingOt_ReturnsNullAndNoHistory()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            // N 03: el OT solo decide sobre 'entregado'; un borrador NO es aprobable.
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Borrador);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var updated = await repo.ApproveAsync(
            OtTenant, procedureId, Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().BeNull();
        await using var verify = NewContext(db);
        var hasHistory = await verify.ProcedureInstanceStatusHistories
            .AnyAsync(h => h.ProcedureInstanceId == procedureId, cancellationToken: TestContext.Current.CancellationToken);
        hasHistory.Should().BeFalse();
    }

    [Fact] // Consolidado/LT OT — el acceso puntual soporta el override de organismo del SuperAdmin.
    public async Task GetById_ConOverrideDeOrganismo_ResuelveSinPerfilOtDelTenant()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();
        var superAdminTenant = Guid.NewGuid(); // sin TransitOfficeProfile

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());

        // Sin override, un tenant sin perfil OT no ve nada (el bug que ocultaba los entregados).
        var sinOverride = await repo.GetByIdAsync(
            superAdminTenant, procedureId, TestContext.Current.CancellationToken);
        sinOverride.Should().BeNull();

        // Con override del organismo, el SuperAdmin accede al trámite del cliente.
        var conOverride = await repo.GetByIdAsync(
            superAdminTenant, procedureId, TransitOffice, TestContext.Current.CancellationToken);
        conOverride.Should().NotBeNull();
        conOverride!.ClientTenantId.Should().Be(ClientTenant);
        conOverride.Status.Should().Be(TramiteEstado.Entregado);
    }

    [Fact] // El executor de scope cliente ejecuta la acción (passthrough en InMemory, RLS en Postgres).
    public async Task ExecuteInClientTenantScope_EjecutaLaAccion()
    {
        var db = NewDbName();
        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());

        var ran = await repo.ExecuteInClientTenantScopeAsync(
            ClientTenant,
            () => Task.FromResult(42),
            TestContext.Current.CancellationToken);

        ran.Should().Be(42);
    }

    // ---------- HU #10654 (Feature #10587): el OT asigna placa a un trámite en preasignado ----------

    [Fact] // HU #12598 AC2 (ADR-0059) — preasignacion → asignado por la política única, con historial y PlateAssignedAt.
    public async Task AssignPlate_Preasignacion_ReservaPlacaYTransicionaAAsignado()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
            await new PlateRangeRepository(seed).CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        var result = await repo.AssignPlateAsync(OtTenant, procedureId, "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue();
        result.Failure.Should().Be(PlateAssignmentFailure.None);
        await using var verify = NewContext(db);
        var instance = await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken);
        instance.Status.Should().Be(TramiteEstado.Asignado);
        instance.PlateAssignedAt.Should().NotBeNull();
        (await verify.ProcedureInstanceStatusHistories
            .Where(h => h.ProcedureInstanceId == procedureId)
            .ToListAsync(TestContext.Current.CancellationToken))
            .Should().ContainSingle(h => h.FromStatus == TramiteEstado.Preasignacion && h.ToStatus == TramiteEstado.Asignado);
        var detail = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        detail.State.Should().Be("preasignada");
        detail.ProcedureInstanceId.Should().Be(procedureId);
        (await verify.ProcedureInstanceFieldValues.AnyAsync(
            f => f.ProcedureInstanceId == procedureId && f.FieldKey == "plate" && f.ValueText == "ABC100",
            TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    [Theory] // HU #12598 AC3 — la asignación exige 'preasignacion': asignado y entregado la rechazan con not_preassigned.
    [InlineData(TramiteEstado.Asignado)]
    [InlineData(TramiteEstado.Entregado)]
    public async Task AssignPlate_FueraDePreasignacion_NotPreassigned(string estado)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, estado);
            await new PlateRangeRepository(seed).CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        var result = await repo.AssignPlateAsync(OtTenant, procedureId, "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.NotPreassigned);
    }

    // El motivo por el que no se pudo asignar tiene que llegar nombrado hasta el endpoint: el OT
    // reportó que el sistema no le decía que la placa ya estaba tomada, solo no lo dejaba avanzar.

    [Fact]
    public async Task AssignPlate_PlacaYaAsignadaAOtroTramite_LoDistingueDeNoDisponible()
    {
        var db = NewDbName();
        var primero = Guid.NewGuid();
        var segundo = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, primero, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
            SeedProcedure(seed, segundo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
            await new PlateRangeRepository(seed).CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));

        var primera = await repo.AssignPlateAsync(OtTenant, primero, "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);
        primera.Succeeded.Should().BeTrue();

        // Segundo trámite, misma placa: ya está viva en el primero. La regla global ("una placa no
        // puede estar viva en dos trámites") corre ANTES que el inventario y es la que responde —
        // igual que en PostgreSQL, donde el trigger de denormalización deja la placa en la columna.
        var segunda = await repo.AssignPlateAsync(OtTenant, segundo, "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        segunda.Succeeded.Should().BeFalse();
        segunda.Failure.Should().Be(PlateAssignmentFailure.PlateInUseByAnotherProcedure);
        segunda.Detail.Should().Contain("REF-001");
        segunda.Procedure.Should().BeNull();
    }

    // Una placa viva en otro trámite no se puede reasignar, aunque ese trámite sea de otra compañía u
    // otro OT y aunque la placa no esté en el inventario de rangos (caso reportado en DEV con QXU030).
    [Theory]
    [InlineData(TramiteEstado.Borrador)]
    [InlineData(TramiteEstado.Entregado)]
    [InlineData(TramiteEstado.Aprobado)]
    public async Task AssignPlate_PlacaEnTramiteVivoDeOtraCompania_LoBloquea(string estadoDelOtro)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();
        var otroTramite = Guid.NewGuid();
        var otraCompania = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
            SeedProcedure(seed, otroTramite, otraCompania, TransitOffice, ProcedureTypeA, estadoDelOtro, reference: "TRM-2026-000018", plate: "ABC100");
            await new PlateRangeRepository(seed).CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        var result = await repo.AssignPlateAsync(OtTenant, procedureId, "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.PlateInUseByAnotherProcedure);
        // El operador tiene que poder ir a mirar el trámite que la retiene.
        result.Detail.Should().Contain("TRM-2026-000018");

        await using var verify = NewContext(db);
        var instance = await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken);
        instance.Status.Should().Be(TramiteEstado.Preasignacion);
    }

    [Theory] // Rechazado y anulado liberan la placa: el vehículo puede volver a tramitarse con ella.
    [InlineData(TramiteEstado.Rechazado)]
    [InlineData(TramiteEstado.Anulado)]
    public async Task AssignPlate_PlacaEnTramiteCerrado_PermiteAsignar(string estadoDelOtro)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();
        var otroTramite = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
            SeedProcedure(seed, otroTramite, ClientTenant, TransitOffice, ProcedureTypeA, estadoDelOtro, reference: "TRM-2026-000019", plate: "ABC100");
            await new PlateRangeRepository(seed).CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        var result = await repo.AssignPlateAsync(OtTenant, procedureId, "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue();
    }

    [Fact] // La placa que ya está en el propio trámite no se bloquea a sí misma (reintento idempotente).
    public async Task AssignPlate_PlacaDelMismoTramite_NoSeBloqueaASiMisma()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, plate: "ABC100");
            await new PlateRangeRepository(seed).CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        var result = await repo.AssignPlateAsync(OtTenant, procedureId, "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue();
    }

    // HU12849_AC1 — la consola de rangos se retiró (Feature #12846, Épica #12751): AssignPlateAsync
    // ignora el flag outOfRange recibido y SIEMPRE reserva fuera de rango (ReserveOutOfRangePlateAsync),
    // sin invocar TryReservePlateAsync bajo ninguna condición. Una placa fuera de cualquier rango
    // configurado (ZZZ999) ya no falla con PlateNotAvailable: se registra como rango ad-hoc de 1 placa.
    [Fact]
    public async Task HU12849_AC1_AssignPlate_PlacaFueraDeLosRangos_SeReservaFueraDeRango()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
            await new PlateRangeRepository(seed).CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));

        // ZZZ999 no pertenece a ningún rango del OT y outOfRange=false (valor por defecto, IGNORADO):
        // la asignación igual reserva fuera de rango.
        var result = await repo.AssignPlateAsync(OtTenant, procedureId, "ZZZ999", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue(result.Failure + " " + result.Detail);
        result.Procedure!.Status.Should().Be(TramiteEstado.Asignado);

        await using var verify = NewContext(db);
        var detail = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ZZZ999", TestContext.Current.CancellationToken);
        detail.State.Should().Be("preasignada");
        detail.ProcedureInstanceId.Should().Be(procedureId);
        // Registrada como rango ad-hoc de 1 placa (ZZZ, 999, 999), igual que ReserveOutOfRangePlateAsync
        // ya hacía para el flujo explícito "fuera de rango" antes de esta HU.
        var range = await verify.PlateRanges.SingleAsync(r => r.Id == detail.PlateRangeId, TestContext.Current.CancellationToken);
        range.Prefix.Should().Be("ZZZ");
        range.RangeFrom.Should().Be(999);
        range.RangeTo.Should().Be(999);
    }

    // HU12849_AC1 — outOfRange=true en la request no cambia nada: es el comportamiento por defecto.
    [Fact]
    public async Task HU12849_AC1_AssignPlate_OutOfRangeTrue_MismoResultadoQueDefault()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));

        var result = await repo.AssignPlateAsync(
            OtTenant, procedureId, "ZZZ999", Approver, OtTransitionSource.OtAdmin, outOfRange: true,
            cancellationToken: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue(result.Failure + " " + result.Detail);
    }

    [Fact]
    public async Task AssignPlate_SinPlaca_LoInformaComoDatoFaltante()
    {
        var db = NewDbName();
        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));

        var result = await repo.AssignPlateAsync(OtTenant, Guid.NewGuid(), "   ", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        result.Failure.Should().Be(PlateAssignmentFailure.MissingPlate);
    }

    [Fact]
    public async Task AssignPlate_TramiteSinGrantVigente_LoInformaComoNoAccesible()
    {
        var db = NewDbName();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            await new PlateRangeRepository(seed).CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));

        // El trámite no existe para este OT.
        var result = await repo.AssignPlateAsync(OtTenant, Guid.NewGuid(), "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.ProcedureNotAccessible);
    }

    // ---------- HU #10655: aprobar RUNT (placa utilizada) / revocar (placa revocada) ----------

    [Fact] // Aprobar desde entregado con placa de rango reservada: la placa pasa a utilizada.
    public async Task Approve_EntregadoConPlacaReservada_MarcaPlacaUtilizada()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            var plateRepo = new PlateRangeRepository(seed);
            await plateRepo.CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
            await plateRepo.TryReservePlateAsync(ClientTenant, TransitOffice, "ABC100", procedureId, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        var updated = await repo.ApproveAsync(OtTenant, procedureId, Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().NotBeNull();
        await using var verify = NewContext(db);
        var instance = await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken);
        instance.Status.Should().Be(TramiteEstado.Aprobado);
        instance.RejectedFrom.Should().BeNull();
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken))
            .State.Should().Be("utilizada");
    }

    [Fact] // HU #12598 AC4 (ADR-0059) — «Liberar placa»: asignado → preasignacion; la placa sigue en el
           // expediente (HU #12077) y la reserva del inventario queda revocada.
    public async Task ReleasePlate_Asignado_VuelveAPreasignacionYConservaLaPlaca()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Asignado, plate: "ABC100");
            var plateRepo = new PlateRangeRepository(seed);
            await plateRepo.CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
            await plateRepo.TryReservePlateAsync(ClientTenant, TransitOffice, "ABC100", procedureId, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        var updated = await repo.ReleasePlateAsync(OtTenant, procedureId, "Error en la placa", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().NotBeNull();
        updated!.Status.Should().Be(TramiteEstado.Preasignacion);
        await using var verify = NewContext(db);
        var instance = await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken);
        instance.Status.Should().Be(TramiteEstado.Preasignacion);
        instance.Plate.Should().Be("ABC100", "liberar no borra la placa del expediente (HU #12077)");
        (await verify.ProcedureInstanceStatusHistories
            .Where(h => h.ProcedureInstanceId == procedureId)
            .ToListAsync(TestContext.Current.CancellationToken))
            .Should().ContainSingle(h => h.FromStatus == TramiteEstado.Asignado && h.ToStatus == TramiteEstado.Preasignacion);
        var detail = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        detail.State.Should().Be("revocada");
        detail.ProcedureInstanceId.Should().BeNull();
    }

    // ---------- Bug #14795: la placa de un trámite anulado/revocado/liberado vuelve a poder asignarse ----------

    /// <summary>Siembra la fila de inventario de "ABC100" reservada a <paramref name="ownerId"/> y la deja en <paramref name="state"/>.</summary>
    private static async Task SeedPlateRowAsync(string db, Guid company, Guid ownerId, string state)
    {
        await using var seed = NewContext(db);
        (await new PlateRangeRepository(seed).ReserveOutOfRangePlateAsync(
            company, TransitOffice, "ABC100", ownerId, TestContext.Current.CancellationToken)).Success.Should().BeTrue();
        var row = await seed.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        row.State = state;
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<PlateAssignmentOutcome> AssignAbc100Async(string db, Guid procedureId)
    {
        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        return await repo.AssignPlateAsync(OtTenant, procedureId, "ABC100", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);
    }

    [Theory] // (a)+(b) el trámite dueño ya liberó la placa → se asigna a otro trámite de la misma compañía.
    [InlineData(TramiteEstado.Anulado, "preasignada")]
    [InlineData(TramiteEstado.Rechazado, "preasignada")]
    [InlineData(TramiteEstado.Revocado, "utilizada")]
    public async Task Bug14795_PlacaDeTramiteQueLiberoLaPlaca_SePuedeAsignarAOtro(string estadoDueno, string estadoFila)
    {
        var db = NewDbName();
        var dueno = Guid.NewGuid();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, dueno, ClientTenant, TransitOffice, ProcedureTypeA, estadoDueno, reference: "REF-OLD", plate: "ABC100");
            SeedProcedure(seed, nuevo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, reference: "REF-NEW");
        }
        await SeedPlateRowAsync(db, ClientTenant, dueno, estadoFila);

        var result = await AssignAbc100Async(db, nuevo);

        result.Succeeded.Should().BeTrue(result.Detail);
        await using var verify = NewContext(db);
        var row = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        row.State.Should().Be("preasignada");
        row.ProcedureInstanceId.Should().Be(nuevo);
    }

    [Fact] // La reserva apunta a un trámite que ya no existe (dato atascado) → recuperable.
    public async Task Bug14795_PlacaDeTramiteInexistente_SePuedeAsignar()
    {
        var db = NewDbName();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, nuevo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
        }
        await SeedPlateRowAsync(db, ClientTenant, Guid.NewGuid(), "preasignada");

        (await AssignAbc100Async(db, nuevo)).Succeeded.Should().BeTrue();
    }

    [Theory] // (e) trámite vivo dueño de la reserva (sin la placa en la columna, solo el inventario) → sigue fallando.
    [InlineData(TramiteEstado.Asignado, "preasignada")]
    [InlineData(TramiteEstado.Entregado, "preasignada")]
    [InlineData(TramiteEstado.Aprobado, "utilizada")]
    public async Task Bug14795_PlacaDeTramiteVivo_SigueFallando(string estadoDueno, string estadoFila)
    {
        var db = NewDbName();
        var dueno = Guid.NewGuid();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, dueno, ClientTenant, TransitOffice, ProcedureTypeA, estadoDueno, reference: "REF-OLD");
            SeedProcedure(seed, nuevo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, reference: "REF-NEW");
        }
        await SeedPlateRowAsync(db, ClientTenant, dueno, estadoFila);

        var result = await AssignAbc100Async(db, nuevo);

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.PlateAlreadyAssigned);
        await using var verify = NewContext(db);
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken))
            .ProcedureInstanceId.Should().Be(dueno);
    }

    [Fact] // (d) placa bloqueada nunca se recupera.
    public async Task Bug14795_PlacaBloqueada_SigueFallando()
    {
        var db = NewDbName();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, nuevo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
        }
        await SeedPlateRowAsync(db, ClientTenant, Guid.NewGuid(), "bloqueada");

        var result = await AssignAbc100Async(db, nuevo);

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.PlateAlreadyAssigned);
    }

    [Fact] // (c) tras «Liberar placa» la placa se puede asignar a otro trámite…
    public async Task Bug14795_TrasLiberarPlaca_SeAsignaAOtroTramite()
    {
        var db = NewDbName();
        var liberado = Guid.NewGuid();
        var otro = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, liberado, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Asignado, reference: "REF-OLD", plate: "ABC100");
            SeedProcedure(seed, otro, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, reference: "REF-NEW");
        }
        await SeedPlateRowAsync(db, ClientTenant, liberado, "preasignada");
        await using (var ctx = NewContext(db))
        {
            var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
            (await repo.ReleasePlateAsync(OtTenant, liberado, "x", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken))
                .Should().NotBeNull();
        }

        // El liberado conserva la placa en el expediente pero está en preasignación: no la retiene.
        (await AssignAbc100Async(db, otro)).Succeeded.Should().BeTrue();
    }

    [Fact] // (c) …y también de nuevo al mismo trámite.
    public async Task Bug14795_TrasLiberarPlaca_SeAsignaDeNuevoAlMismoTramite()
    {
        var db = NewDbName();
        var tramite = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, tramite, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Asignado, plate: "ABC100");
        }
        await SeedPlateRowAsync(db, ClientTenant, tramite, "preasignada");
        await using (var ctx = NewContext(db))
        {
            var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
            (await repo.ReleasePlateAsync(OtTenant, tramite, "x", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken))
                .Should().NotBeNull();
        }

        (await AssignAbc100Async(db, tramite)).Succeeded.Should().BeTrue();
        await using var verify = NewContext(db);
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken))
            .ProcedureInstanceId.Should().Be(tramite);
    }

    [Fact] // Revocar libera el inventario: fila utilizada → disponible y desvinculada.
    public async Task Bug14795_Revocar_LiberaLaFilaDelInventario()
    {
        var db = NewDbName();
        var tramite = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, tramite, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Aprobado, plate: "ABC100");
        }
        await SeedPlateRowAsync(db, ClientTenant, tramite, "utilizada");

        await using (var ctx = NewContext(db))
        {
            var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
            (await repo.RevokeAsync(OtTenant, tramite, "x", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken))
                .Should().NotBeNull();
        }

        await using var verify = NewContext(db);
        var row = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        row.State.Should().Be("disponible");
        row.ProcedureInstanceId.Should().BeNull();
        row.ReservedAt.Should().BeNull();
    }

    [Theory] // Placa registrada por OTRA compañía del mismo OT: se traspasa si su trámite liberó la placa.
    [InlineData(TramiteEstado.Anulado, "preasignada")]
    [InlineData(TramiteEstado.Revocado, "utilizada")]
    public async Task Bug14795_PlacaDeOtraCompaniaConTramiteLiberado_SeTraspasa(string estadoDueno, string estadoFila)
    {
        var db = NewDbName();
        var otraCompania = Guid.NewGuid();
        var dueno = Guid.NewGuid();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, dueno, otraCompania, TransitOffice, ProcedureTypeA, estadoDueno, reference: "REF-OLD", plate: "ABC100");
            SeedProcedure(seed, nuevo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, reference: "REF-NEW");
        }
        await SeedPlateRowAsync(db, otraCompania, dueno, estadoFila);

        var result = await AssignAbc100Async(db, nuevo);

        result.Succeeded.Should().BeTrue(result.Detail);
        await using var verify = NewContext(db);
        var row = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        row.TenantId.Should().Be(ClientTenant);
        row.State.Should().Be("preasignada");
        row.ProcedureInstanceId.Should().Be(nuevo);
        (await verify.PlateRanges.SingleAsync(r => r.Id == row.PlateRangeId, TestContext.Current.CancellationToken))
            .TenantId.Should().Be(ClientTenant);
    }

    [Fact] // Validación en el front: al anular/revocar, la fila de la otra compañía queda 'disponible' sin trámite
    // (ya no 'preasignada'); ese es el caso real y también debe traspasarse a la compañía que asigna.
    public async Task Bug14795_PlacaDisponibleDeOtraCompania_SeTraspasa()
    {
        var db = NewDbName();
        var otraCompania = Guid.NewGuid();
        var dueno = Guid.NewGuid();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, dueno, otraCompania, TransitOffice, ProcedureTypeA, TramiteEstado.Anulado, reference: "REF-OLD", plate: "ABC100");
            SeedProcedure(seed, nuevo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, reference: "REF-NEW");
        }
        await SeedPlateRowAsync(db, otraCompania, dueno, "disponible");
        await using (var free = NewContext(db))
        {
            var r = await free.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
            r.ProcedureInstanceId = null;
            r.ReservedAt = null;
            await free.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var result = await AssignAbc100Async(db, nuevo);

        result.Succeeded.Should().BeTrue(result.Detail);
        await using var verify = NewContext(db);
        var row = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        row.TenantId.Should().Be(ClientTenant);
        row.State.Should().Be("preasignada");
        row.ProcedureInstanceId.Should().Be(nuevo);
    }

    [Fact] // Placa de otra compañía con trámite VIVO (sin la placa en la columna) → sigue fallando.
    public async Task Bug14795_PlacaDeOtraCompaniaConTramiteVivo_SigueFallando()
    {
        var db = NewDbName();
        var otraCompania = Guid.NewGuid();
        var dueno = Guid.NewGuid();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, dueno, otraCompania, TransitOffice, ProcedureTypeA, TramiteEstado.Asignado, reference: "REF-OLD");
            SeedProcedure(seed, nuevo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, reference: "REF-NEW");
        }
        await SeedPlateRowAsync(db, otraCompania, dueno, "preasignada");

        var result = await AssignAbc100Async(db, nuevo);

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.PlateAlreadyAssigned);
        await using var verify = NewContext(db);
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken))
            .TenantId.Should().Be(otraCompania);
    }

    [Theory] // Candado ad-hoc: un rango REAL (ventana de edicion futura) o inexistente de la otra compania no se traspasa.
    [InlineData(true)]
    [InlineData(false)]
    public async Task Bug14795_RangoDeOtraCompaniaNoAdHocOInexistente_NoSeTraspasa(bool rangoInexistente)
    {
        var db = NewDbName();
        var otraCompania = Guid.NewGuid();
        var dueno = Guid.NewGuid();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, dueno, otraCompania, TransitOffice, ProcedureTypeA, TramiteEstado.Anulado, reference: "REF-OLD", plate: "ABC100");
            SeedProcedure(seed, nuevo, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, reference: "REF-NEW");
        }
        await SeedPlateRowAsync(db, otraCompania, dueno, "preasignada");
        await using (var edit = NewContext(db))
        {
            var range = await edit.PlateRanges.SingleAsync(TestContext.Current.CancellationToken);
            if (rangoInexistente)
            {
                edit.PlateRanges.Remove(range);
            }
            else
            {
                range.EditableUntil = range.CreatedAt.AddMinutes(60); // rango de la consola, no ad-hoc
            }

            await edit.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var result = await AssignAbc100Async(db, nuevo);

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(PlateAssignmentFailure.PlateAlreadyAssigned);
        await using var verify = NewContext(db);
        var row = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        row.TenantId.Should().Be(otraCompania);
        row.ProcedureInstanceId.Should().Be(dueno);
    }

    [Theory] // HU #12598 AC4 (−) — liberar solo aplica en asignado.
    [InlineData(TramiteEstado.Preasignacion)]
    [InlineData(TramiteEstado.Entregado)]
    public async Task ReleasePlate_FueraDeAsignado_NoHaceNada(string estado)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, estado);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx));
        var updated = await repo.ReleasePlateAsync(OtTenant, procedureId, "x", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().BeNull();
        await using var verify = NewContext(db);
        (await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken))
            .Status.Should().Be(estado);
    }

    // ---------- HU #12598 AC5 (ADR-0059): decidir solo en entregado; rechazar también en preasignacion ----------

    [Theory] // Aprobar desde la cola de placa no existe; rechazar desde asignado tampoco (primero se libera).
    [InlineData(TramiteEstado.Preasignacion, TramiteEstado.Aprobado)]
    [InlineData(TramiteEstado.Asignado, TramiteEstado.Aprobado)]
    [InlineData(TramiteEstado.Asignado, TramiteEstado.Rechazado)]
    public async Task Decision_FueraDeEntregado_NoTransiciona(string estado, string destino)
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, estado, plate: "ABC100");
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var updated = destino == TramiteEstado.Aprobado
            ? await repo.ApproveAsync(OtTenant, procedureId, Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken)
            : await repo.RejectAsync(OtTenant, procedureId, "motivo", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().BeNull();
        await using var verify = NewContext(db);
        (await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken))
            .Status.Should().Be(estado);
    }

    [Fact] // Rechazar desde preasignacion: OK, con rejected_from = preasignacion (distintivo del gestor).
    public async Task Reject_DesdePreasignacion_GuardaElOrigen()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher());
        var updated = await repo.RejectAsync(OtTenant, procedureId, "Documentos ilegibles", Approver, OtTransitionSource.OtAdmin, cancellationToken: TestContext.Current.CancellationToken);

        updated.Should().NotBeNull();
        await using var verify = NewContext(db);
        var instance = await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken);
        instance.Status.Should().Be(TramiteEstado.Rechazado);
        instance.RejectedFrom.Should().Be(TramiteEstado.Preasignacion);
        (await verify.ProcedureInstanceStatusHistories
            .Where(h => h.ProcedureInstanceId == procedureId)
            .ToListAsync(TestContext.Current.CancellationToken))
            .Should().ContainSingle(h => h.FromStatus == TramiteEstado.Preasignacion && h.ToStatus == TramiteEstado.Rechazado);
    }

    // ---------- HU #10804 (Feature #10587): la bandeja del OT proyecta soat_estado por trámite ----------

    /// <summary>
    /// Uso de ejemplo: la bandeja del OT expone <c>SoatEstado</c> por fila para que el frontend oculte
    /// Aprobar/Rechazar hasta que la placa esté <c>asignado</c> con SOAT <c>vigente</c>.
    /// </summary>
    [Fact] // HU #10804 — happy path + contrato: soat_estado se proyecta (vigente) y es null sin field.
    public async Task List_ProyectaSoatEstadoPorTramite()
    {
        var db = NewDbName();
        var asignadoConSoat = Guid.NewGuid();
        var preasignadoSinSoat = Guid.NewGuid();
        var estandar = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedProcedure(seed, asignadoConSoat, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Asignado, "REF-ASG");
            seed.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(),
                ProcedureInstanceId = asignadoConSoat,
                TenantId = ClientTenant,
                FieldKey = "soat_estado",
                ValueText = "vigente",
            });
            SeedProcedure(seed, preasignadoSinSoat, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, "REF-PRE");
            SeedProcedure(seed, estandar, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado, "REF-STD");
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtClientProceduresHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));
        var result = await handler.HandleAsync(new ListOtClientProceduresQuery
        {
            OtTenantId = OtTenant,
            // ADR-0059 — la cola completa del organismo: varios estados separados por coma.
            Status = "preasignacion,asignado,entregado",
        }, TestContext.Current.CancellationToken);

        // AC1 — asignado con SOAT vigente: el frontend mostrará Aprobar/Rechazar.
        result.Data.Single(p => p.Id == asignadoConSoat).SoatEstado.Should().Be("vigente");
        // AC2/AC3 — sin SOAT registrado: soat_estado null → el frontend oculta las acciones.
        result.Data.Single(p => p.Id == preasignadoSinSoat).SoatEstado.Should().BeNull();
        // AC4 — ruta estándar: soat_estado null (no aplica) y no gatea la decisión.
        result.Data.Single(p => p.Id == estandar).SoatEstado.Should().BeNull();
    }

    // ---------- HU #10805 (Feature #10587): la bandeja del OT proyecta el dígito de preferencia ----------

    /// <summary>
    /// Uso de ejemplo: la bandeja del OT expone <c>PlatePreferredLastDigit</c> como guía para asignar
    /// placa; es informativo (no obliga) y null cuando el gestor no indicó preferencia.
    /// </summary>
    [Fact] // HU #10805 — happy path + contrato: plate_preferred_last_digit se proyecta y es null sin field.
    public async Task List_ProyectaDigitoDePreferencia()
    {
        var db = NewDbName();
        var conDigito = Guid.NewGuid();
        var sinDigito = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedProcedure(seed, conDigito, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, "REF-DIG");
            seed.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(),
                ProcedureInstanceId = conDigito,
                TenantId = ClientTenant,
                FieldKey = "plate_preferred_last_digit",
                ValueText = "5",
            });
            SeedProcedure(seed, sinDigito, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, "REF-NODIG");
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtClientProceduresHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));
        var result = await handler.HandleAsync(new ListOtClientProceduresQuery
        {
            OtTenantId = OtTenant,
            Status = "preasignacion,asignado,entregado", // ADR-0059 — cola completa del organismo
        }, TestContext.Current.CancellationToken);

        // AC2 — el OT recibe el dígito como guía.
        result.Data.Single(p => p.Id == conDigito).PlatePreferredLastDigit.Should().Be("5");
        // AC4 — sin preferencia: null (no gatea ni obliga nada).
        result.Data.Single(p => p.Id == sinDigito).PlatePreferredLastDigit.Should().BeNull();
    }

    /// <summary>HU #14743 (AC6) — la bandeja del OT trae la marca de Ruta Corta y la de dígito declarado.</summary>
    [Fact]
    public async Task List_ProyectaRutaCortaYDigitoDeclarado()
    {
        var db = NewDbName();
        var rutaCorta = Guid.NewGuid();
        var rutaLarga = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedProcedure(seed, rutaCorta, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, "REF-RC");
            SeedProcedure(seed, rutaLarga, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Preasignacion, "REF-RL");
            void Campo(Guid id, string key, string value, string source = "user") =>
                seed.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
                {
                    Id = Guid.NewGuid(), ProcedureInstanceId = id, TenantId = ClientTenant,
                    FieldKey = key, ValueText = value, Source = source,
                });
            Campo(rutaCorta, "plate", "ABC123", "consultation");
            Campo(rutaLarga, "plate_preferred_last_digit", "", "user");
            Campo(rutaLarga, "plate_preferred_last_digit_declared", "true", "user");
            seed.SaveChanges();
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtClientProceduresHandler(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()));
        var result = await handler.HandleAsync(new ListOtClientProceduresQuery
        {
            OtTenantId = OtTenant,
            Status = "preasignacion,asignado,entregado",
        }, TestContext.Current.CancellationToken);

        var corta = result.Data.Single(p => p.Id == rutaCorta);
        corta.PlacaRutaCorta.Should().BeTrue();
        corta.PlatePreferredLastDigitDeclared.Should().BeFalse();

        var larga = result.Data.Single(p => p.Id == rutaLarga);
        larga.PlacaRutaCorta.Should().BeFalse();
        larga.PlatePreferredLastDigitDeclared.Should().BeTrue();
    }

    [Fact] // OT aprueba vía handler un trámite entregado con placa de rango (ruta de placa).
    public async Task Approve_RutaPlaca_ViaHandler_DesdeEntregadoSinHitoSintetico()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            var plateRepo = new PlateRangeRepository(seed);
            await plateRepo.CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
            await plateRepo.TryReservePlateAsync(ClientTenant, TransitOffice, "ABC100", procedureId, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var result = await NewApproveHandler(ctx).HandleAsync(new ApproveOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            ApprovedBy = Approver,
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(ApproveOtClientProcedureStatus.Approved);

        await using var verify = NewContext(db);
        (await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken))
            .Status.Should().Be(TramiteEstado.Aprobado);
        (await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken))
            .State.Should().Be("utilizada");
        var history = await verify.ProcedureInstanceStatusHistories
            .Where(h => h.ProcedureInstanceId == procedureId)
            .ToListAsync(TestContext.Current.CancellationToken);
        history.Should().Contain(h => h.FromStatus == TramiteEstado.Entregado && h.ToStatus == TramiteEstado.Aprobado);
        history.Should().NotContain(h => h.ToStatus == TramiteEstado.Entregado); // sin hito sintético asignado→entregado
    }

    [Fact] // OT rechaza vía handler un trámite entregado con placa de rango; libera la placa y guarda el origen.
    public async Task Reject_RutaPlaca_ViaHandler_DesdeEntregadoYLiberaPlaca()
    {
        var db = NewDbName();
        var procedureId = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            SeedOt(seed, OtTenant, TransitOffice);
            SeedGrant(seed, ClientTenant, TransitOffice);
            SeedActorUser(seed, Approver);
            SeedProcedure(seed, procedureId, ClientTenant, TransitOffice, ProcedureTypeA, TramiteEstado.Entregado);
            var plateRepo = new PlateRangeRepository(seed);
            await plateRepo.CreateRangeAsync(ClientTenant, TransitOffice, "ABC", 100, 105, null, TestContext.Current.CancellationToken);
            await plateRepo.TryReservePlateAsync(ClientTenant, TransitOffice, "ABC100", procedureId, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var result = await NewRejectHandler(ctx).HandleAsync(new RejectOtClientProcedureCommand
        {
            OtTenantId = OtTenant,
            ProcedureInstanceId = procedureId,
            RejectedBy = Approver,
            Request = new() { Reason = "Placa incorrecta" },
        }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(RejectOtClientProcedureStatus.Rejected);

        await using var verify = NewContext(db);
        var rechazado = await verify.ProcedureInstances.SingleAsync(p => p.Id == procedureId, TestContext.Current.CancellationToken);
        rechazado.Status.Should().Be(TramiteEstado.Rechazado);
        rechazado.RejectedFrom.Should().Be(TramiteEstado.Entregado);
        var plate = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        plate.State.Should().Be("disponible");
        plate.ProcedureInstanceId.Should().BeNull();
        var history = await verify.ProcedureInstanceStatusHistories
            .Where(h => h.ProcedureInstanceId == procedureId)
            .ToListAsync(TestContext.Current.CancellationToken);
        history.Should().Contain(h => h.FromStatus == TramiteEstado.Entregado && h.ToStatus == TramiteEstado.Rechazado);
        history.Should().NotContain(h => h.ToStatus == TramiteEstado.Entregado); // sin hito sintético
    }

    private static void SeedOt(FlitDbContext ctx, Guid otTenantId, Guid transitOfficeId)
    {
        ctx.TransitOfficeProfiles.Add(new TransitOfficeProfile
        {
            Id = Guid.NewGuid(),
            TenantId = otTenantId,
            TransitOfficeId = transitOfficeId,
            OperationMode = "dashboard",
            QuipuxReadOnly = false,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.SaveChanges();
    }

    private static void SeedGrant(
        FlitDbContext ctx,
        Guid clientTenantId,
        Guid transitOfficeId,
        bool isEnabled = true)
    {
        ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
        {
            Id = Guid.NewGuid(),
            TenantId = clientTenantId,
            TransitOfficeId = transitOfficeId,
            IsEnabled = isEnabled,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.SaveChanges();
    }

    private static void SeedCatalog(
        FlitDbContext ctx,
        Guid clientTenantId,
        Guid procedureTypeId,
        string tenantLegalName,
        string procedureTypeName)
    {
        if (!ctx.Tenants.Any(t => t.Id == clientTenantId))
        {
            ctx.Tenants.Add(new Tenant
            {
                Id = clientTenantId,
                Code = "client",
                LegalName = tenantLegalName,
                TaxId = "900000000",
                TenantType = "client",
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        if (!ctx.ProcedureTypes.Local.Any(pt => pt.Id == procedureTypeId) && !ctx.ProcedureTypes.Any(pt => pt.Id == procedureTypeId))
        {
            ctx.ProcedureTypes.Add(new ProcedureType
            {
                Id = procedureTypeId,
                Code = "matricula_inicial",
                Name = procedureTypeName,
                Family = "MATRICULAS",
                IsActive = true,
                PublicationStatus = PublicationStatus.Published,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        ctx.SaveChanges();
    }

    private static void SeedActorUser(FlitDbContext ctx, Guid userId)
    {
        if (ctx.Users.Any(u => u.Id == userId))
        {
            return;
        }

        ctx.Users.Add(new User
        {
            Id = userId,
            Email = $"actor-{userId:N}@test.local",
            DisplayName = "Actor Test",
            Status = "active",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.SaveChanges();
    }

    private static void SeedProcedure(
        FlitDbContext ctx,
        Guid id,
        Guid clientTenantId,
        Guid transitOfficeId,
        Guid procedureTypeId,
        string status,
        string reference = "REF-001",
        string? plate = null)
    {
        // ADR-0050 — el tipo referenciado debe existir: la clasificación se resuelve navegando a él,
        // y el proveedor InMemory descarta la fila si la navegación no encuentra destino.
        if (!ctx.ProcedureTypes.Local.Any(pt => pt.Id == procedureTypeId) && !ctx.ProcedureTypes.Any(pt => pt.Id == procedureTypeId))
        {
            ctx.ProcedureTypes.Add(new ProcedureType
            {
                Id = procedureTypeId,
                Code = "MATRICULA_NUEVA",
                Name = "Matrícula inicial",
                Family = "MATRICULAS",
                // ADR-0059 — la ruta de placa (preasignacion/asignado) solo existe para tipos que piden placa.
                GateProfile = """{"entryMode":"VIN","requiresBuyer":true,"requiresPlateRequest":true}""",
                IsActive = true,
                PublicationStatus = PublicationStatus.Published,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        ctx.ProcedureInstances.Add(new ProcedureInstance
        {
            Id = id,
            TenantId = clientTenantId,
            ProcedureTypeId = procedureTypeId,
            ReferenceNumber = reference,
            Status = status,
            Plate = plate,
            TransitOfficeId = transitOfficeId,
            CreatedByUserId = ActorUser,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.SaveChanges();
    }

    private static string NewDbName() => Guid.NewGuid().ToString();

    private static ApproveOtClientProcedureHandler NewApproveHandler(FlitDbContext ctx) =>
        new(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()), new AllowAllQuipuxGuard());

    // Se inyecta el repositorio REAL de causales (funciona sobre InMemory) en vez de un doble: así
    // los tests de rechazo también cubren la validación de causales contra el catálogo.
    private static RejectOtClientProcedureHandler NewRejectHandler(FlitDbContext ctx) =>
        new(
            new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()),
            new AllowAllQuipuxGuard(),
            new RejectionReasonRepository(ctx));

    private static RevokeOtClientProcedureHandler NewRevokeHandler(FlitDbContext ctx) =>
        new(new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()), new AllowAllQuipuxGuard());

    private sealed class AllowAllQuipuxGuard : IQuipuxReadOnlyGuard
    {
        public Task<QuipuxReadOnlyResult> ValidateActionAsync(
            Guid tenantId,
            string action,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(QuipuxReadOnlyResult.Allowed());
    }

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options);
}

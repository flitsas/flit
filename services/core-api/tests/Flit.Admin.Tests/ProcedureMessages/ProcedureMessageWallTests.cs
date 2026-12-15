using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Tramites.Application.UseCases.ProcedureMessages;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using static Flit.Admin.Tests.ProcedureMessages.MuroMensajesTestKit;

namespace Flit.Admin.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 (HU 2.1; HU #15072 A1 con hilos por canal) — pruebas unitarias del muro de mensajes en el hilo
/// <c>organismo-plataforma</c>: acceso OT vs SuperAdmin, límite de caracteres dinámico, creación atómica del despacho
/// (pendiente vs omitido), ediciones con revisiones inmutables, restricción de clientes OT y compatibilidad G2
/// (las rutas OT/SA sin hilo siguen viendo solo <c>organismo-plataforma</c>). H-A: el mensaje guarda el organismo.
/// <para>Uso de ejemplo: <c>await publish.HandleAsync(procedureId, "organismo-plataforma", "texto", s.Ot())</c>.</para>
/// </summary>
public sealed class ProcedureMessageWallTests
{
    private const string Op = ProcedureMessageThread.OrganismoPlataforma;

    [Fact]
    public async Task PublicarMensaje_OtYSuperAdmin_CreaHiloCronologicoYDespachoPendienteEnHoraColombia()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);

        var repo = NewRepo(db);
        var publish = new PublishProcedureMessageHandler(repo);
        var list = new ListProcedureMessagesHandler(repo);

        var r1 = await publish.HandleAsync(s.ProcedureId, Op, "  Falta adjuntar poder autenticado  ", s.Ot());
        r1.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        r1.Value!.Body.Should().Be("Falta adjuntar poder autenticado");
        r1.Value.AuthorSide.Should().Be(ProcedureMessageAuthorSide.Ot);
        r1.Value.AuthorDisplayName.Should().Be("Laura OT");
        r1.Value.AuthorEntityName.Should().Be(NombreOrganismo);
        r1.Value.Thread.Should().Be(Op);
        r1.Value.DispatchStatus.Should().Be(ProcedureMessageDispatchStatus.Pendiente);
        r1.Value.CreatedAt.Offset.Should().Be(TimeSpan.FromHours(-5));

        var r2 = await publish.HandleAsync(s.ProcedureId, Op, "Ya lo cargamos al expediente.", s.Sa());
        r2.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        r2.Value!.AuthorSide.Should().Be(ProcedureMessageAuthorSide.SuperAdmin);
        r2.Value.AuthorEntityName.Should().BeNull("la plataforma no guarda entidad; la UI pone «Plataforma»");

        var thread = await list.HandleAsync(s.ProcedureId, Op, s.Sa());
        thread.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        thread.Value!.Thread.Should().Be(Op);
        thread.Value.CanPublish.Should().BeTrue();
        thread.Value.MaxCharacters.Should().Be(500);
        thread.Value.Messages.Should().HaveCount(2);
        thread.Value.Messages[0].IsOwnMessage.Should().BeFalse();
        thread.Value.Messages[1].IsOwnMessage.Should().BeTrue();
        thread.Value.Messages.Should().OnlyContain(m => m.DispatchStatus == null, "el estado del despacho solo viaja en el 201");

        var dispatches = await db.ProcedureMessageEmailDispatches.OrderBy(d => d.CreatedAt).ToListAsync();
        dispatches.Should().HaveCount(2);
        dispatches[0].RecipientSide.Should().Be(ProcedureMessageAuthorSide.SuperAdmin);
        dispatches[0].Status.Should().Be(ProcedureMessageDispatchStatus.Pendiente);
        dispatches[1].RecipientSide.Should().Be(ProcedureMessageAuthorSide.Ot);
        dispatches[1].Status.Should().Be(ProcedureMessageDispatchStatus.Pendiente);
    }

    [Fact]
    public async Task PublicarMensaje_SinCorreoContraparte_GuardaMensajeYRegistraDespachoOmitido()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db, otEmailsJson: "[]");

        var publish = new PublishProcedureMessageHandler(NewRepo(db));

        var result = await publish.HandleAsync(s.ProcedureId, Op, "Favor revisar liquidación.", s.Sa());
        result.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        result.Value!.DispatchStatus.Should().Be(ProcedureMessageDispatchStatus.Omitido);

        var dispatch = await db.ProcedureMessageEmailDispatches.SingleAsync();
        dispatch.Status.Should().Be(ProcedureMessageDispatchStatus.Omitido);
        dispatch.FailureReason.Should().Be(ProcedureMessageFailureReasons.SinDestinatarioConfigurado);
        dispatch.NextAttemptAt.Should().BeNull();
    }

    [Fact]
    public async Task PublicarMensaje_EnTramiteBorradorSinOt_RetornaOrganismoNoAsignado()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db, status: TramiteEstado.Borrador, assignOffice: false);

        var repo = NewRepo(db);
        var list = new ListProcedureMessagesHandler(repo);
        var publish = new PublishProcedureMessageHandler(repo);

        var thread = await list.HandleAsync(s.ProcedureId, Op, s.Sa());
        thread.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        thread.Value!.CanPublish.Should().BeFalse();
        thread.Value.CannotPublishCode.Should().Be(ProcedureMessageErrorCodes.OrganismoNoAsignado);

        var attempt = await publish.HandleAsync(s.ProcedureId, Op, "Intento en borrador", s.Sa());
        attempt.Status.Should().Be(ProcedureMessageOperationStatus.OrganismoNoAsignado);
        attempt.ErrorCode.Should().Be(ProcedureMessageErrorCodes.OrganismoNoAsignado);
        (await db.ProcedureInstanceMessages.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task PublicarMensaje_SuperaLimiteConfigurado_RetornaValidationError()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db, maxChars: 10);

        var publish = new PublishProcedureMessageHandler(NewRepo(db));

        var res = await publish.HandleAsync(s.ProcedureId, Op, "12345678901", s.Ot());
        res.Status.Should().Be(ProcedureMessageOperationStatus.ValidationError);
        res.ErrorCode.Should().Be(ProcedureMessageErrorCodes.MaxCharactersExceeded);
        res.MaxCharacters.Should().Be(10);
    }

    [Fact]
    public async Task EditarMensaje_AutorOriginalGuardaRevisionInmutable_OtroUsuarioRecibe403_SinNuevoCorreo()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);

        var repo = NewRepo(db);
        var publish = new PublishProcedureMessageHandler(repo);
        var edit = new EditProcedureMessageHandler(repo);

        var published = await publish.HandleAsync(s.ProcedureId, Op, "Texto versión 1", s.Ot());
        var msgId = published.Value!.Id;

        // Contraparte no puede editar
        var forbidden = await edit.HandleAsync(s.ProcedureId, Op, msgId, "Hack", s.Sa());
        forbidden.Status.Should().Be(ProcedureMessageOperationStatus.Forbidden);
        forbidden.ErrorCode.Should().Be(ProcedureMessageErrorCodes.NotAuthor);

        // Autor edita dos veces
        var e1 = await edit.HandleAsync(s.ProcedureId, Op, msgId, "Texto versión 2", s.Ot());
        e1.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        e1.Value!.IsEdited.Should().BeTrue();
        e1.Value.DispatchStatus.Should().BeNull();
        e1.Value.Revisions.Should().ContainSingle();
        e1.Value.Revisions[0].RevisionNumber.Should().Be(1);
        e1.Value.Revisions[0].PreviousBody.Should().Be("Texto versión 1");

        var e2 = await edit.HandleAsync(s.ProcedureId, Op, msgId, "Texto versión 3", s.Ot());
        e2.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        e2.Value!.Revisions.Should().HaveCount(2);
        e2.Value.Revisions[0].PreviousBody.Should().Be("Texto versión 1");
        e2.Value.Revisions[1].PreviousBody.Should().Be("Texto versión 2");

        // Edición NO crea nuevos despachos de correo (solo el original)
        (await db.ProcedureMessageEmailDispatches.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task AccesoOt_ClienteFueraDeAlcance_LanzaOtProcedureOutOfClientScopeException()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);

        var scopeResolver = Substitute.For<IOtUserClientScopeResolver>();
        scopeResolver.GetRestrictionAsync(s.OfficeId, Arg.Any<CancellationToken>())
            .Returns(OtClientRestriction.Specific([Guid.NewGuid()]));

        var repo = NewRepo(db, scopeResolver);

        var act = () => repo.GetThreadAsync(s.ProcedureId, Op, s.Ot());
        await act.Should().ThrowAsync<OtProcedureOutOfClientScopeException>();
    }

    // ── HU #15072 (A1) — G2: las rutas OT y SA de siempre siguen viendo solo organismo-plataforma ─────────

    [Theory]
    [InlineData(ProcedureMessageViewer.Ot)]
    [InlineData(ProcedureMessageViewer.SuperAdmin)]
    public async Task G2_ElHiloPorDefectoDeLasRutasOtYSa_DevuelveSoloOrganismoPlataforma(ProcedureMessageViewer viewer)
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);
        var op = await AddMessageAsync(db, s, Op, ProcedureMessageAuthorSide.Ot, s.OtUserId, "OP");
        await AddMessageAsync(db, s, ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Gestor, s.GestorUserId, "GO");
        await AddMessageAsync(db, s, ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.Gestor, s.GestorUserId, "GP");

        var list = new ListProcedureMessagesHandler(NewRepo(db));
        var result = await list.HandleAsync(s.ProcedureId, Op, s.Por(viewer));

        result.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        result.Value!.Messages.Select(m => m.Id).Should().Equal(op);
        result.Value.Messages.Should().OnlyContain(m => m.Thread == Op);
    }

    [Fact]
    public async Task G2_PublicarYEditarPorLasRutasOtYSa_CreaYModificaSoloOrganismoPlataforma()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);
        var repo = NewRepo(db);

        var ot = await new PublishProcedureMessageHandler(repo).HandleAsync(s.ProcedureId, Op, "Del organismo", s.Ot());
        var sa = await new PublishProcedureMessageHandler(repo).HandleAsync(s.ProcedureId, Op, "De la plataforma", s.Sa());
        var edit = await new EditProcedureMessageHandler(repo).HandleAsync(s.ProcedureId, Op, ot.Value!.Id, "Del organismo (editado)", s.Ot());

        edit.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        var rows = await db.ProcedureInstanceMessages.AsNoTracking().ToListAsync();
        rows.Select(r => r.Id).Should().BeEquivalentTo([ot.Value.Id, sa.Value!.Id]);
        rows.Should().OnlyContain(r => r.Thread == Op);
    }

    [Fact]
    public async Task HA_PublicarGuardaElOrganismoActualDelTramiteElHiloYLaEntidad()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);

        var result = await new PublishProcedureMessageHandler(NewRepo(db))
            .HandleAsync(s.ProcedureId, Op, "Con organismo", s.Ot());

        result.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        var row = await db.ProcedureInstanceMessages.AsNoTracking().SingleAsync();
        row.TransitOfficeId.Should().Be(s.OfficeId, "H-A: la columna es NOT NULL con FK; antes quedaba Guid.Empty (23503)");
        row.Thread.Should().Be(Op);
        row.AuthorEntityName.Should().Be(NombreOrganismo);
    }

    [Fact]
    public async Task Editar_BuscaElMensajePorIdTramiteEHilo_UnMensajeDeOtroHiloEs404SinCambios()
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);
        var go = await AddMessageAsync(db, s, ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, s.OtUserId, "En gestor-organismo");

        var result = await new EditProcedureMessageHandler(NewRepo(db))
            .HandleAsync(s.ProcedureId, Op, go, "Intento por el hilo equivocado", s.Ot());

        result.Status.Should().Be(ProcedureMessageOperationStatus.NotFound);
        (await db.ProcedureInstanceMessages.AsNoTracking().SingleAsync(m => m.Id == go)).Body.Should().Be("En gestor-organismo");
        (await db.ProcedureInstanceMessageRevisions.CountAsync()).Should().Be(0);
    }
}

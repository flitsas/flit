using Flit.Tramites.Application.UseCases.ProcedureMessages;
using TransitOfficeProfileRow = Flit.Infrastructure.Persistence.Entities.Admin.TransitOfficeProfile;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Admin.Tests.ProcedureMessages.MuroMensajesTestKit;

namespace Flit.Admin.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 — HU #15072 (A1: G1 fail-closed por actor), #15073 (A2 gestor), #15074 (A3 organismo), #15078 (B1 gestor ↔
/// plataforma y lectura SA) y #15079 (B2 cabeza de red), a nivel de repositorio (EF InMemory, repositorio y resolvedor reales):
/// <list type="bullet">
///   <item>G1/SP-2: con un mensaje (y su revisión) por hilo, cada viewer recibe EXACTAMENTE su hilo o 404.</item>
///   <item>S-3/N7: en <c>gestor-organismo</c> solo se ven los mensajes del organismo actual del trámite.</item>
///   <item>SP-9: PATCH de un mensaje de otro hilo u otro trámite ⇒ 404; dentro del hilo, ajeno ⇒ 403.</item>
///   <item>SP-6/SP-7: resolvedor de alcance OT ausente ⇒ fail-closed; caller de otro tenant o fuera de la red ⇒ 404.</item>
///   <item>G6: un mensaje = un despacho hacia el lado contraparte del hilo; la edición no crea despacho.</item>
///   <item>SP-11: DTO por audiencia (sin <c>transitOfficeId</c> para gestor y red; conteo solo SA).</item>
/// </list>
/// <para>Uso de ejemplo: <c>await repo.GetThreadAsync(s.ProcedureId, "gestor-plataforma", s.Ot())</c> ⇒ <c>NotFound</c> (G5).</para>
/// </summary>
public sealed class ProcedureMessageThreadIsolationTests
{
    private const string Op = ProcedureMessageThread.OrganismoPlataforma;
    private const string Go = ProcedureMessageThread.GestorOrganismo;
    private const string Gp = ProcedureMessageThread.GestorPlataforma;

    private sealed record Fixture(MuroMensajesTestKit.Escenario S, Guid OpId, Guid GoId, Guid GpId);

    private static async Task<Fixture> SeedThreeThreadsAsync(Flit.Infrastructure.Persistence.FlitDbContext db)
    {
        var s = await SeedAsync(db);
        var op = await AddMessageAsync(db, s, Op, ProcedureMessageAuthorSide.Ot, s.OtUserId, "Mensaje OP", withRevision: true);
        var go = await AddMessageAsync(db, s, Go, ProcedureMessageAuthorSide.Gestor, s.GestorUserId, "Mensaje GO", withRevision: true);
        var gp = await AddMessageAsync(db, s, Gp, ProcedureMessageAuthorSide.Gestor, s.GestorUserId, "Mensaje GP", withRevision: true);
        return new Fixture(s, op, go, gp);
    }

    // ── G1 / SP-2: cada viewer recibe exactamente su hilo (A1 AC4, A2 AC5, A3 AC2/AC5, B1 AC6/AC7, B2 AC1/AC3) ──

    public static TheoryData<ProcedureMessageViewer, string, bool> Matriz() => new()
    {
        { ProcedureMessageViewer.Gestor, Op, false },
        { ProcedureMessageViewer.Gestor, Go, true },
        { ProcedureMessageViewer.Gestor, Gp, true },
        { ProcedureMessageViewer.Ot, Op, true },
        { ProcedureMessageViewer.Ot, Go, true },
        { ProcedureMessageViewer.Ot, Gp, false },
        { ProcedureMessageViewer.SuperAdmin, Op, true },
        { ProcedureMessageViewer.SuperAdmin, Go, true },
        { ProcedureMessageViewer.SuperAdmin, Gp, true },
        { ProcedureMessageViewer.Red, Op, false },
        { ProcedureMessageViewer.Red, Go, true },
        { ProcedureMessageViewer.Red, Gp, true },
    };

    [Theory]
    [MemberData(nameof(Matriz))]
    public async Task G1_CadaViewerRecibeExactamenteSuHiloConSusRevisiones_O404(ProcedureMessageViewer viewer, string thread, bool visible)
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var esperado = thread switch { Op => f.OpId, Go => f.GoId, _ => f.GpId };

        var result = await NewRepo(db).GetThreadAsync(f.S.ProcedureId, thread, f.S.Por(viewer));

        if (!visible)
        {
            result.Status.Should().Be(ProcedureMessageOperationStatus.NotFound);
            result.ErrorCode.Should().Be(ProcedureMessageErrorCodes.NotFound);
            result.Value.Should().BeNull();
            return;
        }

        result.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        result.Value!.Thread.Should().Be(thread);
        result.Value.Messages.Select(m => m.Id).Should().Equal(esperado);
        result.Value.Messages[0].Revisions.Should().ContainSingle()
            .Which.PreviousBody.Should().Be(thread switch { Op => "Mensaje OP", Go => "Mensaje GO", _ => "Mensaje GP" } + " (versión anterior)");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("OT_SA")]
    [InlineData("Gestor-Organismo")]
    [InlineData(" gestor-organismo")]
    public async Task A1_ConsultaSinHiloOConUnHiloFueraDelEnum_NoDevuelveNingunMensaje(string? thread)
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var repo = NewRepo(db);

        foreach (var viewer in Enum.GetValues<ProcedureMessageViewer>())
        {
            var result = await repo.GetThreadAsync(f.S.ProcedureId, thread, f.S.Por(viewer));
            result.Status.Should().Be(ProcedureMessageOperationStatus.NotFound, $"{viewer} con hilo «{thread}»");
            result.Value.Should().BeNull();
        }
    }

    // ── S-3 / N7: gestor-organismo solo con el organismo actual ─────────────────────────────────────────────

    [Theory]
    [InlineData(ProcedureMessageViewer.Gestor)]
    [InlineData(ProcedureMessageViewer.Ot)]
    [InlineData(ProcedureMessageViewer.SuperAdmin)]
    [InlineData(ProcedureMessageViewer.Red)]
    public async Task S3_GestorOrganismo_SoloMuestraLosMensajesDelOrganismoActual(ProcedureMessageViewer viewer)
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);
        var actual = await AddMessageAsync(db, s, Go, ProcedureMessageAuthorSide.Gestor, s.GestorUserId, "Con el organismo actual");
        await AddMessageAsync(db, s, Go, ProcedureMessageAuthorSide.Gestor, s.GestorUserId, "Con el organismo anterior", officeId: s.OtherOfficeId);

        var result = await NewRepo(db).GetThreadAsync(s.ProcedureId, Go, s.Por(viewer));

        result.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        result.Value!.Messages.Select(m => m.Id).Should().Equal(actual);
    }

    // ── SP-9: PATCH por (id, trámite, hilo) ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SP9_PatchDeUnMensajeDeOtroHiloOTramite_Es404_YAjenoDentroDelHilo_Es403()
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var otroTramite = Guid.NewGuid();
        db.ProcedureInstances.Add(new Flit.Tramites.Domain.Entities.ProcedureInstance
        {
            Id = otroTramite,
            TenantId = f.S.CompanyTenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "FT1-00099999",
            Status = TramiteEstado.Entregado,
            TransitOfficeId = f.S.OfficeId,
            Vin = "SINTVIN",
        });
        await db.SaveChangesAsync();
        var deOtroTramite = await AddMessageAsync(db, f.S, Go, ProcedureMessageAuthorSide.Gestor, f.S.GestorUserId, "Otro trámite", procedureId: otroTramite);
        var otAutorEnGo = await AddMessageAsync(db, f.S, Go, ProcedureMessageAuthorSide.Ot, f.S.GestorUserId, "Mismo usuario, otro lado");
        var repo = NewRepo(db);

        // (a) gestor sobre un mensaje de organismo-plataforma por su hilo ⇒ 404 (no 403: sin oráculo de existencia).
        (await repo.EditAsync(f.S.ProcedureId, Go, f.OpId, "x", f.S.Gestor())).Status.Should().Be(ProcedureMessageOperationStatus.NotFound);
        // (b) mensaje de otro trámite con el {id} propio ⇒ 404.
        (await repo.EditAsync(f.S.ProcedureId, Go, deOtroTramite, "x", f.S.Gestor())).Status.Should().Be(ProcedureMessageOperationStatus.NotFound);
        // (c) otro usuario de la misma empresa ⇒ 403 no_es_autor_del_mensaje.
        var ajeno = await repo.EditAsync(f.S.ProcedureId, Go, f.GoId, "x", f.S.OtroGestor());
        ajeno.Status.Should().Be(ProcedureMessageOperationStatus.Forbidden);
        ajeno.ErrorCode.Should().Be(ProcedureMessageErrorCodes.NotAuthor);
        // (d) el mismo user_id con otro lado ⇒ 403.
        var otroLado = await repo.EditAsync(f.S.ProcedureId, Go, otAutorEnGo, "x", f.S.Gestor());
        otroLado.Status.Should().Be(ProcedureMessageOperationStatus.Forbidden);
        otroLado.ErrorCode.Should().Be(ProcedureMessageErrorCodes.NotAuthor);
        // OT sobre un mensaje de gestor-plataforma (hilo que no ve, G5) ⇒ 404.
        (await repo.EditAsync(f.S.ProcedureId, Gp, f.GpId, "x", f.S.Ot())).Status.Should().Be(ProcedureMessageOperationStatus.NotFound);

        (await db.ProcedureInstanceMessageRevisions.CountAsync()).Should().Be(3, "ninguna edición rechazada deja revisión");
    }

    [Fact]
    public async Task A3_ElOrganismoNoEditaElMensajeDelGestor_403SinCambios()
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);

        var result = await NewRepo(db).EditAsync(f.S.ProcedureId, Go, f.GoId, "Cambio del organismo", f.S.Ot());

        result.Status.Should().Be(ProcedureMessageOperationStatus.Forbidden);
        result.ErrorCode.Should().Be(ProcedureMessageErrorCodes.NotAuthor);
        (await db.ProcedureInstanceMessages.AsNoTracking().SingleAsync(m => m.Id == f.GoId)).Body.Should().Be("Mensaje GO");
    }

    // ── SP-7 / SP-6: defensa en profundidad y fail-closed ──────────────────────────────────────────────────

    [Fact]
    public async Task SP7_GestorDeOtraEmpresaYCabezaFueraDeLaRed_NoEncuentranElTramite()
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var repo = NewRepo(db);
        var gestorAjeno = Flit.Tramites.Domain.ProcedureMessages.ProcedureMessageCaller.ForGestor(Guid.NewGuid(), "X", f.S.OtherCompanyTenantId);
        var redAjena = Flit.Tramites.Domain.ProcedureMessages.ProcedureMessageCaller.ForRed(
            Guid.NewGuid(),
            Flit.Queries.Domain.Tenancy.TenantScope.Group(Guid.NewGuid(), [f.S.OtherCompanyTenantId], Flit.Queries.Domain.Tenancy.GroupKind.Concesion));

        foreach (var caller in new[] { gestorAjeno, redAjena })
        {
            (await repo.GetThreadAsync(f.S.ProcedureId, Go, caller)).Status.Should().Be(ProcedureMessageOperationStatus.NotFound);
        }

        (await repo.PublishAsync(f.S.ProcedureId, Go, "Intento", gestorAjeno)).Status.Should().Be(ProcedureMessageOperationStatus.NotFound);
        (await db.ProcedureInstanceMessages.CountAsync()).Should().Be(3);
    }

    [Fact]
    public async Task SP6_CaminoOtSinResolverDeAlcanceDeClientes_FallaCerrado()
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var repo = new Flit.Infrastructure.Persistence.Repositories.ProcedureMessageRepository(
            db,
            TimeProvider.System,
            new Flit.Infrastructure.ProcedureMessages.ProcedureMessageRecipientResolver(
                db,
                new Flit.Infrastructure.Persistence.Repositories.ProcedureInstanceRepository(db),
                new Flit.Infrastructure.ProcedureMessages.TenantProfileContactEmailReader(db),
                TimeProvider.System),
            clientScope: null);

        var act = () => repo.GetThreadAsync(f.S.ProcedureId, Op, f.S.Ot());

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // ── Solo lectura (B1 AC3/AC5, B2 AC2, N8) ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task N8_SuperAdminEnGestorOrganismo_LeeSinDespachoYNoPublicaNiEdita()
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var repo = NewRepo(db);

        var lectura = await repo.GetThreadAsync(f.S.ProcedureId, Go, f.S.Sa());
        lectura.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        lectura.Value!.ReadOnly.Should().BeTrue();
        lectura.Value.CanPublish.Should().BeFalse();
        lectura.Value.CannotPublishCode.Should().Be(ProcedureMessageErrorCodes.HiloSoloLectura);
        lectura.Value.Messages.Should().ContainSingle().Which.Id.Should().Be(f.GoId);

        var publicar = await repo.PublishAsync(f.S.ProcedureId, Go, "Desde la plataforma", f.S.Sa());
        publicar.Status.Should().Be(ProcedureMessageOperationStatus.ReadOnly);
        publicar.ErrorCode.Should().Be(ProcedureMessageErrorCodes.HiloSoloLectura);
        var editar = await repo.EditAsync(f.S.ProcedureId, Go, f.GoId, "Cambio", f.S.Sa());
        editar.Status.Should().Be(ProcedureMessageOperationStatus.ReadOnly);

        (await db.ProcedureInstanceMessages.CountAsync()).Should().Be(3);
        (await db.ProcedureMessageEmailDispatches.CountAsync()).Should().Be(0, "leer no crea despacho");
    }

    [Theory]
    [InlineData(Go)]
    [InlineData(Gp)]
    public async Task B2_LaCabezaDeRedNoPublicaNiEditaEnLosHilosDelGestor(string thread)
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var repo = NewRepo(db);

        (await repo.PublishAsync(f.S.ProcedureId, thread, "Desde la cabeza", f.S.Red())).Status.Should().Be(ProcedureMessageOperationStatus.ReadOnly);
        (await repo.EditAsync(f.S.ProcedureId, thread, thread == Go ? f.GoId : f.GpId, "Cambio", f.S.Red()))
            .Status.Should().Be(ProcedureMessageOperationStatus.ReadOnly);

        (await db.ProcedureInstanceMessages.CountAsync()).Should().Be(3);
        (await db.ProcedureMessageEmailDispatches.CountAsync()).Should().Be(0);
    }

    // ── G6: publicar en los hilos del gestor (A2 AC1, A3 AC1, B1 AC1/AC2) ─────────────────────────────────

    [Theory]
    [InlineData(ProcedureMessageViewer.Gestor, Go, ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.Ot, NombreEmpresa)]
    [InlineData(ProcedureMessageViewer.Ot, Go, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, NombreOrganismo)]
    [InlineData(ProcedureMessageViewer.Gestor, Gp, ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.SuperAdmin, NombreEmpresa)]
    [InlineData(ProcedureMessageViewer.SuperAdmin, Gp, ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Gestor, null)]
    public async Task G6_PublicarEnUnHiloDelGestor_GuardaHiloLadoYEntidad_YUnSoloDespachoHaciaLaContraparte(
        ProcedureMessageViewer viewer, string thread, string side, string recipientSide, string? entity)
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);

        var result = await new PublishProcedureMessageHandler(NewRepo(db)).HandleAsync(s.ProcedureId, thread, "Hola", s.Por(viewer));

        result.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        result.Value!.Thread.Should().Be(thread);
        result.Value.AuthorSide.Should().Be(side);
        result.Value.AuthorEntityName.Should().Be(entity);
        result.Value.IsOwnMessage.Should().BeTrue();
        var row = await db.ProcedureInstanceMessages.AsNoTracking().SingleAsync();
        row.Thread.Should().Be(thread);
        row.AuthorSide.Should().Be(side);
        row.TransitOfficeId.Should().Be(s.OfficeId);
        var dispatch = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync();
        dispatch.MessageId.Should().Be(row.Id);
        dispatch.RecipientSide.Should().Be(recipientSide);
    }

    [Theory]
    [InlineData(ProcedureMessageViewer.Gestor, Go)]
    [InlineData(ProcedureMessageViewer.Gestor, Gp)]
    [InlineData(ProcedureMessageViewer.Ot, Go)]
    [InlineData(ProcedureMessageViewer.SuperAdmin, Gp)]
    public async Task CF4_ElAutorEditaDosVecesSuMensaje_ConservaLasVersionesSinNuevoDespacho(ProcedureMessageViewer viewer, string thread)
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db);
        var repo = NewRepo(db);
        var autor = s.Por(viewer);
        var publicado = await new PublishProcedureMessageHandler(repo).HandleAsync(s.ProcedureId, thread, "v1", autor);

        await new EditProcedureMessageHandler(repo).HandleAsync(s.ProcedureId, thread, publicado.Value!.Id, "v2", autor);
        var e2 = await new EditProcedureMessageHandler(repo).HandleAsync(s.ProcedureId, thread, publicado.Value.Id, "v3", autor);

        e2.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        e2.Value!.IsEdited.Should().BeTrue();
        e2.Value.Revisions.Select(r => r.PreviousBody).Should().Equal("v1", "v2");
        e2.Value.Revisions.Should().OnlyContain(r => r.EditedAt.Offset == TimeSpan.FromHours(-5));
        (await db.ProcedureMessageEmailDispatches.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task G4_OtDeOtroOrganismo404_YClienteFueraDeAlcanceRechazado_EnGestorOrganismo()
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var otroOt = Guid.NewGuid();
        db.TransitOfficeProfiles.Add(new TransitOfficeProfileRow
        {
            TenantId = otroOt,
            TransitOfficeId = f.S.OtherOfficeId,
        });
        await db.SaveChangesAsync();
        var callerOtroOrganismo = ProcedureMessageCaller.ForOt(Guid.NewGuid(), "Otro OT", otroOt);

        (await NewRepo(db).GetThreadAsync(f.S.ProcedureId, Go, callerOtroOrganismo)).Status.Should().Be(ProcedureMessageOperationStatus.NotFound);
        (await NewRepo(db).PublishAsync(f.S.ProcedureId, Go, "Intento", callerOtroOrganismo)).Status.Should().Be(ProcedureMessageOperationStatus.NotFound);

        var scope = NSubstitute.Substitute.For<Flit.Admin.Domain.Companies.TransitOffices.IOtUserClientScopeResolver>();
        NSubstitute.SubstituteExtensions.Returns(
            scope.GetRestrictionAsync(f.S.OfficeId, NSubstitute.Arg.Any<CancellationToken>()),
            Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction.Specific([Guid.NewGuid()]));
        var fueraDeAlcance = () => NewRepo(db, scope).PublishAsync(f.S.ProcedureId, Go, "Intento", f.S.Ot());

        await fueraDeAlcance.Should().ThrowAsync<Flit.Admin.Domain.OtClientProcedures.OtProcedureOutOfClientScopeException>();
        (await db.ProcedureInstanceMessages.CountAsync()).Should().Be(3);
        (await db.ProcedureMessageEmailDispatches.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(Go)]
    [InlineData(Gp)]
    public async Task N12_TramiteSinHabilitar_CanPublishFalseYPublicar409SinRegistro(string thread)
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db, status: TramiteEstado.Borrador, assignOffice: false);
        var repo = NewRepo(db);

        var lectura = await repo.GetThreadAsync(s.ProcedureId, thread, s.Gestor());
        lectura.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        lectura.Value!.CanPublish.Should().BeFalse();
        lectura.Value.ReadOnly.Should().BeFalse();
        lectura.Value.CannotPublishCode.Should().Be(ProcedureMessageErrorCodes.OrganismoNoAsignado);
        lectura.Value.CannotPublishReason.Should().NotBeNullOrWhiteSpace();
        lectura.Value.Messages.Should().BeEmpty();

        var publicar = await repo.PublishAsync(s.ProcedureId, thread, "Antes de tiempo", s.Gestor());
        publicar.Status.Should().Be(ProcedureMessageOperationStatus.OrganismoNoAsignado);
        (await db.ProcedureInstanceMessages.CountAsync()).Should().Be(0);
        (await db.ProcedureMessageEmailDispatches.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(Go)]
    [InlineData(Gp)]
    public async Task LimiteDeCaracteres_ElGestorRecibe422SinMensajeNiDespacho(string thread)
    {
        await using var db = CreateDb();
        var s = await SeedAsync(db, maxChars: 10);

        var result = await new PublishProcedureMessageHandler(NewRepo(db)).HandleAsync(s.ProcedureId, thread, "12345678901", s.Gestor());

        result.Status.Should().Be(ProcedureMessageOperationStatus.ValidationError);
        result.ErrorCode.Should().Be(ProcedureMessageErrorCodes.MaxCharactersExceeded);
        result.MaxCharacters.Should().Be(10);
        (await db.ProcedureInstanceMessages.CountAsync()).Should().Be(0);
        (await db.ProcedureMessageEmailDispatches.CountAsync()).Should().Be(0);
    }

    // ── SP-11 y contrato §3.1: DTO por audiencia y pestañas ─────────────────────────────────────────────────

    [Fact]
    public async Task SP11_DtoPorAudiencia_TransitOfficeIdYConteoSoloDondeCorresponde()
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var repo = NewRepo(db);

        var gestor = (await repo.GetThreadAsync(f.S.ProcedureId, Go, f.S.Gestor())).Value!;
        gestor.TransitOfficeId.Should().BeNull();
        gestor.TransitOfficeName.Should().Be(NombreOrganismo);
        gestor.CompanyName.Should().Be(NombreEmpresa);
        gestor.CounterpartRecipientsCount.Should().BeNull();
        gestor.CounterpartHasRecipients.Should().BeTrue("el organismo tiene correo configurado y el gestor puede publicar");

        var red = (await repo.GetThreadAsync(f.S.ProcedureId, Gp, f.S.Red())).Value!;
        red.TransitOfficeId.Should().BeNull();
        red.ReadOnly.Should().BeTrue();
        red.CounterpartHasRecipients.Should().BeFalse("en solo lectura va false");
        red.CounterpartRecipientsCount.Should().BeNull();
        red.Messages.Should().OnlyContain(m => !m.IsOwnMessage);

        var ot = (await repo.GetThreadAsync(f.S.ProcedureId, Op, f.S.Ot())).Value!;
        ot.TransitOfficeId.Should().Be(f.S.OfficeId);
        ot.CounterpartRecipientsCount.Should().BeNull();
        ot.CounterpartHasRecipients.Should().BeTrue();

        var sa = (await repo.GetThreadAsync(f.S.ProcedureId, Op, f.S.Sa())).Value!;
        sa.TransitOfficeId.Should().Be(f.S.OfficeId);
        sa.CounterpartRecipientsCount.Should().Be(1);
        sa.CounterpartHasRecipients.Should().BeTrue();
    }

    [Fact]
    public async Task Contrato_AvailableThreads_OrdenYCapacidadesPorViewer()
    {
        await using var db = CreateDb();
        var f = await SeedThreeThreadsAsync(db);
        var repo = NewRepo(db);

        static string Describe(ProcedureMessageThreadCapability c) => $"{c.Thread}|{(c.ReadOnly ? "R" : "RW")}|{c.CanPublish}|{c.CannotPublishCode}";

        (await repo.GetThreadAsync(f.S.ProcedureId, Go, f.S.Gestor())).Value!.AvailableThreads.Select(Describe)
            .Should().Equal($"{Go}|RW|True|", $"{Gp}|RW|True|");
        (await repo.GetThreadAsync(f.S.ProcedureId, Go, f.S.Red())).Value!.AvailableThreads.Select(Describe)
            .Should().Equal($"{Go}|R|False|hilo_solo_lectura", $"{Gp}|R|False|hilo_solo_lectura");
        (await repo.GetThreadAsync(f.S.ProcedureId, Op, f.S.Ot())).Value!.AvailableThreads.Select(Describe)
            .Should().Equal($"{Op}|RW|True|", $"{Go}|RW|True|");
        (await repo.GetThreadAsync(f.S.ProcedureId, Op, f.S.Sa())).Value!.AvailableThreads.Select(Describe)
            .Should().Equal($"{Op}|RW|True|", $"{Gp}|RW|True|", $"{Go}|R|False|hilo_solo_lectura");
    }
}

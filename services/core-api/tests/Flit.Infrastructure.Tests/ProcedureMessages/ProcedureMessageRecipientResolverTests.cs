using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.ProcedureMessages;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.ReadModels;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Flit.Infrastructure.Tests.ProcedureMessages;

/// <summary>
/// HU #15075 (A4) y #15080 (B3) — tabla (hilo × lado del autor) del despacho del muro (diseño §3.1, SP-12, SP-16, G6)
/// y destinatarios del lado gestor (diseño §3.2 con la decisión D-1: <c>admin.tenant_profiles.contact_email</c> tal cual).
/// <para>Uso de ejemplo:</para>
/// <code>
/// var resolver = new ProcedureMessageRecipientResolver(db, procedures, contactEmails, TimeProvider.System);
/// var side = resolver.RecipientSide(ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot); // GESTOR
/// var emails = await resolver.ResolveAsync(procedure, ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, ct);
/// </code>
/// </summary>
public sealed class ProcedureMessageRecipientResolverTests
{
    private const string SaEmail = "ops@flit.co";
    private const string OtEmail = "ot@transito.gov.co";
    private const string GestorEmail = "gestor@empresa.co";
    private const string ContactEmail = "contacto@empresa.co";

    private static readonly Guid TenantId = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid OfficeId = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000002");
    private static readonly Guid CreatorId = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000003");
    private static readonly Guid AssigneeId = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000004");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------- Tabla del lado destinatario (SP-12) ----------

    [Theory]
    [InlineData(ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.SuperAdmin)]
    [InlineData(ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Ot)]
    [InlineData(ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.Ot)]
    [InlineData(ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor)]
    [InlineData(ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.SuperAdmin)]
    [InlineData(ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Gestor)]
    public void RecipientSide_TablaHiloPorLado_DevuelveLaContraparte(string thread, string authorSide, string expected)
    {
        using var db = CreateDb();
        NewSut(db).RecipientSide(thread, authorSide).Should().Be(expected);
    }

    [Theory]
    [InlineData(ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.Gestor)]
    [InlineData(ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.SuperAdmin)]
    [InlineData(ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.Ot)]
    [InlineData("hilo-inventado", ProcedureMessageAuthorSide.Gestor)]
    [InlineData(ProcedureMessageThread.GestorOrganismo, "OTRO")]
    public void RecipientSide_CombinacionFueraDeLaTabla_Lanza(string thread, string authorSide)
    {
        using var db = CreateDb();
        var act = () => NewSut(db).RecipientSide(thread, authorSide);
        act.Should().Throw<InvalidOperationException>();
    }

    // ---------- Listas exactas por (hilo, autor): un despacho = un lado (SP-12, SP-16, G6) ----------

    [Fact]
    public async Task Resolve_GestorEnGestorOrganismo_SoloCorreosDelOrganismo_NuncaSaNiGestor()
    {
        await using var db = CreateDb();
        await SeedAllSidesAsync(db);

        var emails = await NewSut(db, available: true).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Gestor, Ct);

        emails.Should().Equal(OtEmail);
    }

    [Fact]
    public async Task Resolve_GestorEnGestorPlataforma_SoloCorreosDeSuperAdmin_NuncaOrganismo()
    {
        await using var db = CreateDb();
        await SeedAllSidesAsync(db);

        var emails = await NewSut(db, available: true).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.Gestor, Ct);

        emails.Should().Equal(SaEmail);
    }

    [Fact]
    public async Task Resolve_OtEnGestorOrganismo_GestorEfectivoMasContactEmail_SinSaNiOrganismo()
    {
        await using var db = CreateDb();
        await SeedAllSidesAsync(db);

        var emails = await NewSut(db, available: true, contactEmail: ContactEmail).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(GestorEmail, ContactEmail);
    }

    [Fact]
    public async Task Resolve_SaEnGestorPlataforma_GestorEfectivoMasContactEmail_SinOrganismo()
    {
        await using var db = CreateDb();
        await SeedAllSidesAsync(db);

        var emails = await NewSut(db, available: true, contactEmail: ContactEmail).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.SuperAdmin, Ct);

        emails.Should().Equal(GestorEmail, ContactEmail);
    }

    [Fact]
    public async Task Resolve_HiloOrganismoPlataforma_ReglasDeSiempre_NuncaAlGestor()
    {
        await using var db = CreateDb();
        await SeedAllSidesAsync(db);
        var sut = NewSut(db, available: true, contactEmail: ContactEmail);

        var deOt = await sut.ResolveAsync(NewProcedure(), ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.Ot, Ct);
        var deSa = await sut.ResolveAsync(NewProcedure(), ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.SuperAdmin, Ct);

        deOt.Should().Equal(SaEmail);
        deSa.Should().Equal(OtEmail);
    }

    // ---------- Gestor efectivo (D-gestor-ef) ----------

    [Fact]
    public async Task Resolve_GestorEfectivo_UsaAssignedToAntesQueCreatedBy()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, CreatorId, "creador@empresa.co");
        await SeedUserAsync(db, AssigneeId, GestorEmail);
        var procedures = AvailableFor(AssigneeId);

        var emails = await NewSut(db, procedures).ResolveAsync(
            NewProcedure(assignedTo: AssigneeId), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(GestorEmail);
        await procedures.Received(1).FindGestorCandidateAsync(AssigneeId, TenantId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await procedures.DidNotReceive().FindGestorCandidateAsync(CreatorId, Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Resolve_SinAsignado_UsaCreatedBy()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, CreatorId, GestorEmail);

        var emails = await NewSut(db, AvailableFor(CreatorId)).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.SuperAdmin, Ct);

        emails.Should().Equal(GestorEmail);
    }

    [Theory]
    [InlineData(false, true, false)] // de otro tenant (p. ej. usuario de la cabeza)
    [InlineData(true, false, false)] // inactivo
    [InlineData(true, true, true)]   // suspendido
    public async Task Resolve_GestorNoDisponible_SoloContactEmail(bool belongs, bool active, bool suspended)
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, CreatorId, GestorEmail);
        var procedures = Substitute.For<IProcedureInstanceRepository>();
        procedures.FindGestorCandidateAsync(CreatorId, TenantId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(new GestorCandidate(CreatorId, "Gestor", belongs, active, suspended));

        var emails = await NewSut(db, procedures, ContactEmail).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(ContactEmail);
    }

    [Fact]
    public async Task Resolve_GestorInexistente_SoloContactEmail()
    {
        await using var db = CreateDb();
        var procedures = Substitute.For<IProcedureInstanceRepository>();
        procedures.FindGestorCandidateAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((GestorCandidate?)null);

        var emails = await NewSut(db, procedures, ContactEmail).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(ContactEmail);
    }

    // ---------- Política de la empresa (D-apagado, H-C) ----------

    [Fact]
    public async Task Resolve_RadicadorFalse_ElGestorNoRecibe_SoloContactEmail()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, CreatorId, GestorEmail);
        await SeedPolicyAsync(db, """{"comprador":true,"vendedorOPropietario":true,"radicador":false,"extraEmail":null}""");

        var emails = await NewSut(db, AvailableFor(CreatorId), ContactEmail).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(ContactEmail);
    }

    [Fact]
    public async Task Resolve_RadicadorFalseYSinContactEmail_ListaVacia()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, CreatorId, GestorEmail);
        await SeedPolicyAsync(db, """{"radicador":false}""");

        var emails = await NewSut(db, AvailableFor(CreatorId)).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.SuperAdmin, Ct);

        emails.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]          // sin fila de política
    [InlineData("no-es-json")]  // JSON inválido
    public async Task Resolve_PoliticaAusenteOInvalida_AllOn_GestorRecibe(string? policyJson)
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, CreatorId, GestorEmail);
        if (policyJson is not null)
            await SeedPolicyAsync(db, policyJson);

        var emails = await NewSut(db, AvailableFor(CreatorId)).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(GestorEmail);
    }

    // ---------- D-1: contact_email TAL CUAL, nunca ExtraEmail ----------

    [Fact]
    public async Task Resolve_D1_UsaContactEmail_NoExtraEmailDeLaPolitica()
    {
        await using var db = CreateDb();
        await SeedPolicyAsync(db, """{"radicador":false,"extraEmail":"extra@empresa.co"}""");

        var emails = await NewSut(db, AvailableFor(CreatorId), ContactEmail).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(ContactEmail);
        emails.Should().NotContain("extra@empresa.co");
    }

    [Fact]
    public async Task Resolve_D1_SinGestorNiContactEmail_ListaVacia()
    {
        await using var db = CreateDb();
        await SeedPolicyAsync(db, """{"extraEmail":"extra@empresa.co"}""");
        var procedures = Substitute.For<IProcedureInstanceRepository>();

        var emails = await NewSut(db, procedures).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().BeEmpty();
    }

    // ---------- Normalización y dedupe (SP-15) ----------

    [Fact]
    public async Task Resolve_DedupeSinDistinguirMayusculas_GestorPrimero()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, CreatorId, "  Gestor@Empresa.CO ");

        var emails = await NewSut(db, AvailableFor(CreatorId), "GESTOR@empresa.co").ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(GestorEmail);
    }

    [Theory]
    [InlineData("Empresa <contacto@empresa.co>")]
    [InlineData("a@empresa.co, b@empresa.co")]
    [InlineData("no-es-correo")]
    [InlineData("contacto@empresa.co\r\nBcc: x@evil.co")]
    public async Task Resolve_ContactEmailNoValido_SeDescarta(string contact)
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, CreatorId, GestorEmail);

        var emails = await NewSut(db, AvailableFor(CreatorId), contact).ResolveAsync(
            NewProcedure(), ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot, Ct);

        emails.Should().Equal(GestorEmail);
    }

    // ---------- helpers ----------

    private static FlitDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"proc-msg-recipients-{Guid.NewGuid():N}")
            .Options);

    private static ProcedureMessageRecipientResolver NewSut(
        FlitDbContext db,
        bool available = false,
        string? contactEmail = null) =>
        NewSut(db, available ? AvailableFor(CreatorId) : Substitute.For<IProcedureInstanceRepository>(), contactEmail);

    private static ProcedureMessageRecipientResolver NewSut(
        FlitDbContext db,
        IProcedureInstanceRepository procedures,
        string? contactEmail = null)
    {
        var contacts = Substitute.For<ITenantContactEmailReader>();
        contacts.GetAsync(TenantId, Arg.Any<CancellationToken>()).Returns(contactEmail);
        return new ProcedureMessageRecipientResolver(db, procedures, contacts, TimeProvider.System);
    }

    private static IProcedureInstanceRepository AvailableFor(Guid userId)
    {
        var procedures = Substitute.For<IProcedureInstanceRepository>();
        procedures.FindGestorCandidateAsync(userId, TenantId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(new GestorCandidate(userId, "Gestor", true, true, false));
        return procedures;
    }

    private static ProcedureInstance NewProcedure(Guid? assignedTo = null) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = TenantId,
        ProcedureTypeId = Guid.NewGuid(),
        ReferenceNumber = "FT1-00015075",
        TransitOfficeId = OfficeId,
        CreatedByUserId = CreatorId,
        AssignedToUserId = assignedTo,
    };

    private static async Task SeedAllSidesAsync(FlitDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        db.ProcedureMessageSettings.Add(new ProcedureMessageSettingsRow
        {
            Id = Guid.NewGuid(), SuperAdminEmailsJson = $"[\"{SaEmail}\"]", MaxCharacters = 1000, CreatedAt = now,
        });
        db.TransitOfficeMessageRecipients.Add(new TransitOfficeMessageRecipientRow
        {
            Id = Guid.NewGuid(), TransitOfficeId = OfficeId, EmailsJson = $"[\"{OtEmail}\"]", CreatedAt = now,
        });
        await db.SaveChangesAsync(Ct);
        await SeedUserAsync(db, CreatorId, GestorEmail);
    }

    private static async Task SeedUserAsync(FlitDbContext db, Guid id, string email)
    {
        db.Users.Add(new User { Id = id, Email = email, DisplayName = "Gestor", Status = "active", HomeTenantId = TenantId });
        await db.SaveChangesAsync(Ct);
    }

    private static async Task SeedPolicyAsync(FlitDbContext db, string json)
    {
        db.TenantOperationalPolicies.Add(new TenantOperationalPolicy
        {
            Id = Guid.NewGuid(), TenantId = TenantId, TramiteStateEmailRecipients = json,
        });
        await db.SaveChangesAsync(Ct);
    }
}

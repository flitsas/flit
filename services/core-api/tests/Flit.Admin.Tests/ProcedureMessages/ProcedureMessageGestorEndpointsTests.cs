using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.Endpoints.Tramites;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using ProcedureInstanceMessageRow = Flit.Infrastructure.Persistence.Entities.Tramites.ProcedureInstanceMessageRow;
using ProcedureInstanceMessageRevisionRow = Flit.Infrastructure.Persistence.Entities.Tramites.ProcedureInstanceMessageRevisionRow;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Auditing;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 — HU #15073 (A2), #15074 (A3), #15078 (B1) y #15079 (B2) por HTTP, en un host real con EF InMemory (sin
/// PostgreSQL), el repositorio y el resolvedor de destinatarios reales y dobles para el alcance de red, el dueño del trámite,
/// la exigencia por familia y el auditor de red:
/// <list type="bullet">
///   <item>R1–R3 <c>/api/v1/tramites/instances/{id}/messages</c> (gestor), R4 <c>/api/v1/tramites/network/instances/{id}/messages</c>
///   (cabeza, solo lectura y auditada) y <c>thread</c> en las rutas OT (R5–R7) y SA (R8–R10).</item>
///   <item>Pruebas negativas N1–N12 de security-previa (códigos del contrato §4), 429 del rate limit (D-sec-1) y lista blanca
///   de propiedades por actor (SP-11): ni <c>authorUserId</c> ni <c>editedBy</c> ni correos.</item>
/// </list>
/// Uso de ejemplo: <c>POST /api/v1/tramites/instances/{id}/messages?thread=gestor-organismo { "body": "Hola" }</c> con token
/// del gestor ⇒ <c>201</c>, <c>Location: /api/v1/tramites/instances/{id}/messages/{messageId}</c>, <c>dispatchStatus: "pendiente"</c>.
/// </summary>
public sealed class ProcedureMessageGestorEndpointsTests : IClassFixture<ProcedureMessageGestorEndpointsTests.MuroFactory>
{
    private const string Gestor = "/api/v1/tramites/instances";
    private const string Red = "/api/v1/tramites/network/instances";
    private const string Ot = "/api/v1/admin/ot/client-procedures";
    private const string Sa = "/api/v1/superadmin/tramites/instances";

    private static readonly Guid P = Guid.Parse("b0000000-0000-4000-8000-000000000100");   // cabeza de red
    private static readonly Guid C1 = Guid.Parse("b0000000-0000-4000-8000-000000001100");  // empresa gestora (hija de P)
    private static readonly Guid C2 = Guid.Parse("b0000000-0000-4000-8000-000000002100");  // otra empresa
    private static readonly Guid OtTenant = Guid.Parse("b0000000-0000-4000-8000-000000003100");
    private static readonly Guid Office = Guid.Parse("b0000000-0001-4000-8000-000000000001");

    private static readonly Guid G1 = Guid.Parse("b0000000-0002-4000-8000-000000000001");
    private static readonly Guid G2 = Guid.Parse("b0000000-0002-4000-8000-000000000002");
    private static readonly Guid GRate = Guid.Parse("b0000000-0002-4000-8000-000000000003");
    private static readonly Guid GHead = Guid.Parse("b0000000-0002-4000-8000-000000000004");
    private static readonly Guid UOt = Guid.Parse("b0000000-0002-4000-8000-000000000005");
    private static readonly Guid USa = Guid.Parse("b0000000-0002-4000-8000-000000000006");
    private static readonly Guid GOtra = Guid.Parse("b0000000-0002-4000-8000-000000000007");
    private static readonly Guid UOtCaja = Guid.Parse("b0000000-0002-4000-8000-000000000008");

    private static readonly Guid Tramite = Guid.Parse("b0000000-0003-4000-8000-000000000001");        // C1, traspaso, habilitado
    private static readonly Guid TramiteMatric = Guid.Parse("b0000000-0003-4000-8000-000000000002");  // C1, matrícula
    private static readonly Guid TramiteAjeno = Guid.Parse("b0000000-0003-4000-8000-000000000003");   // C2
    private static readonly Guid TramiteBorrador = Guid.Parse("b0000000-0003-4000-8000-000000000004"); // C1, sin organismo
    private static readonly Guid TramiteRate = Guid.Parse("b0000000-0003-4000-8000-000000000005");    // C1, rate limit
    private static readonly Guid TramiteEscritura = Guid.Parse("b0000000-0003-4000-8000-000000000006"); // C1, escrituras
    private static readonly Guid TramiteLimite = Guid.Parse("b0000000-0003-4000-8000-000000000007");   // C1, tope de ediciones
    private static readonly Guid Inexistente = Guid.Parse("b0000000-0003-4000-8000-00000000ffff");

    private static readonly Guid MsgOp = Guid.Parse("b0000000-0004-4000-8000-000000000001");
    private static readonly Guid MsgGo = Guid.Parse("b0000000-0004-4000-8000-000000000002");
    private static readonly Guid MsgGp = Guid.Parse("b0000000-0004-4000-8000-000000000003");
    private static readonly Guid MsgLimGestor = Guid.Parse("b0000000-0004-4000-8000-000000000011");   // 20 revisiones
    private static readonly Guid MsgLimGestor19 = Guid.Parse("b0000000-0004-4000-8000-000000000012"); // 19 revisiones
    private static readonly Guid MsgLimOt = Guid.Parse("b0000000-0004-4000-8000-000000000013");       // 20 revisiones
    private static readonly Guid MsgLimSa = Guid.Parse("b0000000-0004-4000-8000-000000000014");       // 20 revisiones

    private const string LimiteRevisionesLiteral = "Este mensaje alcanzó el límite de ediciones; publica uno nuevo.";

    private static readonly string[] ResultProps =
    [
        "procedureInstanceId", "referenceNumber", "thread", "transitOfficeId", "transitOfficeName", "companyName",
        "maxCharacters", "canPublish", "readOnly", "cannotPublishCode", "cannotPublishReason", "counterpartHasRecipients",
        "counterpartRecipientsCount", "availableThreads", "messages",
    ];

    private static readonly string[] ItemProps =
    [
        "id", "procedureInstanceId", "thread", "authorSide", "authorDisplayName", "authorEntityName", "body", "isEdited",
        "createdAt", "editedAt", "isOwnMessage", "revisions", "dispatchStatus",
    ];

    private static readonly string[] RevisionProps = ["id", "revisionNumber", "previousBody", "previousRecordedAt", "editedAt"];
    private static readonly string[] CapabilityProps = ["thread", "readOnly", "canPublish", "cannotPublishCode"];

    private readonly MuroFactory _factory;

    public ProcedureMessageGestorEndpointsTests(MuroFactory factory)
    {
        _factory = factory;
        _factory.ForbiddenFamilies.Clear();
        _factory.Gate.IsActive.Returns(false);
        _factory.AuditWriter.ClearReceivedCalls();
        _factory.AuditWriter.WriteAsync(Arg.Any<NetworkAccessAuditEntry>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── R1–R3: autenticación y Super Admin (N11) ────────────────────────────────────────────────────────────

    [Fact]
    public async Task R1_SinToken_401()
    {
        var response = await _factory.CreateClient().GetAsync($"{Gestor}/{Tramite}/messages", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task N11_SuperAdminEnLasRutasDelGestor_403AccesoDenegado_SinFilas()
    {
        var client = Client(USa, "SuperAdmin", tenantId: null);
        var antes = await CountMessagesAsync();

        var get = await client.GetAsync($"{Gestor}/{Tramite}/messages", Ct);
        var post = await client.PostAsJsonAsync($"{Gestor}/{Tramite}/messages", new { body = "Como gestor" }, Ct);
        var patch = await client.PatchAsJsonAsync($"{Gestor}/{Tramite}/messages/{MsgGo}", new { body = "Como gestor" }, Ct);

        foreach (var r in new[] { get, post, patch })
        {
            r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await CodeAsync(r)).Should().Be(ProcedureMessageErrorCodes.Forbidden);
        }

        (await CountMessagesAsync()).Should().Be(antes);
    }

    [Theory]
    [InlineData("ot_admin")]
    [InlineData("ot_caja")]
    public async Task N11_UsuarioOtYOtCajaEnLasRutasDelGestor_SinAcceso_SinFilasNiMensajes(string role)
    {
        var client = Client(role == "ot_caja" ? UOtCaja : UOt, role, tenantId: OtTenant);
        var antes = await CountMessagesAsync();

        var get = await client.GetAsync($"{Gestor}/{Tramite}/messages", Ct);
        var post = await client.PostAsJsonAsync($"{Gestor}/{Tramite}/messages", new { body = "Desde el organismo" }, Ct);

        // ot_admin llega al endpoint y ForGestorAsync no encuentra el trámite en su tenant (404 sin revelar). ot_caja ni
        // siquiera llega: SoloCajaGuard corta antes de la autorización con 403 caja_sin_acceso (falla cerrado, ADR-0082).
        var (status, code) = role == "ot_caja"
            ? (HttpStatusCode.Forbidden, "caja_sin_acceso")
            : (HttpStatusCode.NotFound, ProcedureMessageErrorCodes.NotFound);
        foreach (var r in new[] { get, post })
        {
            r.StatusCode.Should().Be(status, role);
            (await CodeAsync(r)).Should().Be(code, role);
            (await r.Content.ReadAsStringAsync(Ct)).Should().NotContain("Mensaje GO").And.NotContain("Mensaje GP");
        }

        (await CountMessagesAsync()).Should().Be(antes);
    }

    // ── R1: lectura del gestor y lista blanca (SP-11, A1 AC3) ───────────────────────────────────────────────

    [Fact]
    public async Task R1_GestorSinThread_LeeGestorOrganismo_ConListaBlancaDePropiedadesYSinDatosDeOtros()
    {
        var response = await Client(G1).GetAsync($"{Gestor}/{Tramite}/messages", Ct);

        var json = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        AssertExactProps(root, ResultProps);
        root.GetProperty("thread").GetString().Should().Be(ProcedureMessageThread.GestorOrganismo);
        root.GetProperty("transitOfficeId").ValueKind.Should().Be(JsonValueKind.Null, "al gestor nunca se le expone el organismo (SP-11)");
        root.GetProperty("counterpartRecipientsCount").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("companyName").GetString().Should().Be("Empresa Gestora Uno SAS");
        root.GetProperty("transitOfficeName").GetString().Should().Be("Organismo Uno");
        foreach (var cap in root.GetProperty("availableThreads").EnumerateArray())
            AssertExactProps(cap, CapabilityProps);
        root.GetProperty("availableThreads").EnumerateArray().Select(c => c.GetProperty("thread").GetString())
            .Should().Equal(ProcedureMessageThread.GestorOrganismo, ProcedureMessageThread.GestorPlataforma);

        var messages = root.GetProperty("messages").EnumerateArray().ToList();
        messages.Select(m => m.GetProperty("id").GetGuid()).Should().Equal(MsgGo);
        foreach (var m in messages)
        {
            AssertExactProps(m, ItemProps);
            foreach (var rev in m.GetProperty("revisions").EnumerateArray())
                AssertExactProps(rev, RevisionProps);
        }

        var autor = messages[0];
        autor.GetProperty("authorDisplayName").GetString().Should().Be("Gestor Uno");
        autor.GetProperty("authorEntityName").GetString().Should().Be("Empresa Gestora Uno SAS");
        autor.GetProperty("createdAt").GetString().Should().EndWith("-05:00");
        json.Should().NotContain("@", "sin correos de autor ni de destinatarios (G8)")
            .And.NotContain(G1.ToString()).And.NotContain(UOt.ToString()).And.NotContain(Office.ToString())
            .And.NotContain("Mensaje OP");
    }

    [Theory]
    [InlineData("organismo-plataforma")]
    [InlineData("OT_SA")]
    [InlineData("Gestor-Organismo")]
    public async Task N1_GestorPideUnHiloNoVisibleOInvalido_404SinMensajes(string thread)
    {
        var response = await Client(G1).GetAsync($"{Gestor}/{Tramite}/messages?thread={thread}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeAsync(response)).Should().Be(ProcedureMessageErrorCodes.NotFound);
        (await response.Content.ReadAsStringAsync(Ct)).Should().NotContain("Mensaje OP");
    }

    // ── R2/R3: publicación y edición del gestor (A2 AC1, A2 AC7, SP-8) ──────────────────────────────────────

    [Fact]
    public async Task R2_GestorPublica201ConLocationYDispatchStatus_IgnorandoLadoAutorEHiloDelCuerpo()
    {
        var response = await Client(G1).PostAsJsonAsync(
            $"{Gestor}/{TramiteEscritura}/messages?thread=gestor-plataforma",
            new { body = "Consulta a la plataforma", authorSide = "SUPER_ADMIN", authorUserId = USa, authorDisplayName = "Falso", thread = "organismo-plataforma" },
            Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var item = doc.RootElement;
        AssertExactProps(item, ItemProps);
        var id = item.GetProperty("id").GetGuid();
        response.Headers.Location!.OriginalString.Should().Be($"/api/v1/tramites/instances/{TramiteEscritura}/messages/{id}");
        item.GetProperty("thread").GetString().Should().Be(ProcedureMessageThread.GestorPlataforma);
        item.GetProperty("authorSide").GetString().Should().Be(ProcedureMessageAuthorSide.Gestor);
        item.GetProperty("authorDisplayName").GetString().Should().Be("Gestor Uno");
        item.GetProperty("dispatchStatus").GetString().Should().Be(ProcedureMessageDispatchStatus.Pendiente);

        await using var db = _factory.NewDb();
        var row = await db.ProcedureInstanceMessages.AsNoTracking().SingleAsync(m => m.Id == id, Ct);
        row.AuthorUserId.Should().Be(G1);
        row.Thread.Should().Be(ProcedureMessageThread.GestorPlataforma);
        (await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(d => d.MessageId == id, Ct))
            .RecipientSide.Should().Be(ProcedureMessageAuthorSide.SuperAdmin);
    }

    [Fact]
    public async Task R3_GestorEditaSuMensaje200_YOtroUsuarioDeLaEmpresaRecibe403()
    {
        var publicado = await Client(G1).PostAsJsonAsync($"{Gestor}/{TramiteEscritura}/messages", new { body = "v1" }, Ct);
        var id = (await publicado.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var ajeno = await Client(G2).PatchAsJsonAsync($"{Gestor}/{TramiteEscritura}/messages/{id}", new { body = "de otro" }, Ct);
        var propio = await Client(G1).PatchAsJsonAsync($"{Gestor}/{TramiteEscritura}/messages/{id}", new { body = "v2" }, Ct);

        ajeno.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeAsync(ajeno)).Should().Be(ProcedureMessageErrorCodes.NotAuthor);
        propio.StatusCode.Should().Be(HttpStatusCode.OK);
        var item = await propio.Content.ReadFromJsonAsync<JsonElement>(Ct);
        item.GetProperty("body").GetString().Should().Be("v2");
        item.GetProperty("dispatchStatus").ValueKind.Should().Be(JsonValueKind.Null);
        item.GetProperty("revisions").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task N12_TramiteSinHabilitar_GetCanPublishFalseYPost409()
    {
        var get = await Client(G1).GetAsync($"{Gestor}/{TramiteBorrador}/messages", Ct);
        var post = await Client(G1).PostAsJsonAsync($"{Gestor}/{TramiteBorrador}/messages?thread=gestor-plataforma", new { body = "Antes" }, Ct);

        get.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await get.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("canPublish").GetBoolean().Should().BeFalse();
        body.GetProperty("cannotPublishCode").GetString().Should().Be(ProcedureMessageErrorCodes.OrganismoNoAsignado);
        post.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodeAsync(post)).Should().Be(ProcedureMessageErrorCodes.OrganismoNoAsignado);
    }

    // ── N2 / N3: paridad de acceso con el detalle (A2 AC6) ─────────────────────────────────────────────────

    [Fact]
    public async Task N2_TramiteDeOtraEmpresaOInexistente_404SinFilas()
    {
        var antes = await CountMessagesAsync();

        foreach (var id in new[] { TramiteAjeno, Inexistente })
        {
            var get = await Client(G1).GetAsync($"{Gestor}/{id}/messages", Ct);
            var post = await Client(G1).PostAsJsonAsync($"{Gestor}/{id}/messages", new { body = "x" }, Ct);
            get.StatusCode.Should().Be(HttpStatusCode.NotFound);
            post.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await CodeAsync(get)).Should().Be(ProcedureMessageErrorCodes.NotFound);
        }

        (await CountMessagesAsync()).Should().Be(antes);
    }

    [Fact]
    public async Task N3_FamiliaSinPermisoDeLectura_403FamilyForbiddenDelHandler_SinFilas()
    {
        _factory.ForbiddenFamilies.Add(ProcedureFamily.Matriculas);
        var antes = await CountMessagesAsync();

        var get = await Client(G1).GetAsync($"{Gestor}/{TramiteMatric}/messages", Ct);
        var post = await Client(G1).PostAsJsonAsync($"{Gestor}/{TramiteMatric}/messages", new { body = "x" }, Ct);

        get.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        post.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeAsync(get)).Should().Be("family_forbidden");
        (await CountMessagesAsync()).Should().Be(antes);
    }

    [Fact]
    public async Task N3_ConLaExigenciaActiva_ElMiddlewareResponde403FamilyPermissionDeniedAntesDelEndpoint()
    {
        _factory.Gate.IsActive.Returns(true);
        _factory.ForbiddenFamilies.Add(ProcedureFamily.Matriculas);

        var gestor = await Client(G1).GetAsync($"{Gestor}/{TramiteMatric}/messages", Ct);
        var red = await Client(GHead, tenantId: P, withReadPermission: true).GetAsync($"{Red}/{TramiteMatric}/messages", Ct);

        foreach (var r in new[] { gestor, red })
        {
            r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await r.Content.ReadAsStringAsync(Ct)).Should().Contain("family_permission_denied");
        }
    }

    // ── A2 AC5 / AC8: el gestor no entra a las rutas ni a la configuración de OT y SA ──────────────────────

    [Fact]
    public async Task A2_ElGestorEnLasRutasDelMuroOtYSaYEnLaConfiguracionDeDestinatarios_Recibe403()
    {
        var client = Client(G1);

        var ot = await client.GetAsync($"{Ot}/{Tramite}/messages", Ct);
        var sa = await client.GetAsync($"{Sa}/{Tramite}/messages", Ct);
        var saPost = await client.PostAsJsonAsync($"{Sa}/{Tramite}/messages", new { body = "x" }, Ct);
        var config = await client.GetAsync("/api/v1/superadmin/procedure-message-settings", Ct);
        var configPut = await client.PutAsJsonAsync("/api/v1/superadmin/procedure-message-settings", new { maxCharacters = 10 }, Ct);

        foreach (var r in new[] { ot, sa, saPost, config, configPut })
        {
            r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await r.Content.ReadAsStringAsync(Ct)).Should().NotContain("Mensaje OP");
        }
    }

    // ── N9 / N10 / B2: la cabeza de red ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task N9_CabezaPublicaOEditaSobreLaHijaPorLaRutaDelGestor_403NetworkWriteForbidden_YLaRedNoTieneEscritura()
    {
        var head = Client(GHead, tenantId: P, withReadPermission: true);
        var antes = await CountMessagesAsync();

        var post = await head.PostAsJsonAsync($"{Gestor}/{Tramite}/messages", new { body = "Desde la cabeza" }, Ct);
        var patch = await head.PatchAsJsonAsync($"{Gestor}/{Tramite}/messages/{MsgGo}", new { body = "Desde la cabeza" }, Ct);
        var postRed = await head.PostAsJsonAsync($"{Red}/{Tramite}/messages", new { body = "Desde la cabeza" }, Ct);
        var patchRed = await head.PatchAsJsonAsync($"{Red}/{Tramite}/messages/{MsgGo}", new { body = "Desde la cabeza" }, Ct);

        post.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        patch.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await post.Content.ReadAsStringAsync(Ct)).Should().Contain("network_write_forbidden");
        (await patch.Content.ReadAsStringAsync(Ct)).Should().Contain("network_write_forbidden");
        postRed.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed, "no existe POST bajo /network (contrato §1)");
        patchRed.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await CountMessagesAsync()).Should().Be(antes);
    }

    [Fact]
    public async Task N10_CabezaLeyendoLaHijaPorLaRutaPropiaDelGestor_404SinMensajes()
    {
        var response = await Client(GHead, tenantId: P).GetAsync($"{Gestor}/{Tramite}/messages", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(Ct)).Should().NotContain("Mensaje GO");
    }

    [Theory]
    [InlineData("gestor-organismo")]
    [InlineData("gestor-plataforma")]
    public async Task R4_LaCabezaLeeLosHilosDelGestorDeLaHija_SoloLectura_ListaBlanca_Auditado(string thread)
    {
        var response = await Client(GHead, tenantId: P, withReadPermission: true).GetAsync($"{Red}/{Tramite}/messages?thread={thread}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        AssertExactProps(root, ResultProps);
        root.GetProperty("readOnly").GetBoolean().Should().BeTrue();
        root.GetProperty("canPublish").GetBoolean().Should().BeFalse();
        root.GetProperty("cannotPublishCode").GetString().Should().Be(ProcedureMessageErrorCodes.HiloSoloLectura);
        root.GetProperty("transitOfficeId").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("counterpartHasRecipients").GetBoolean().Should().BeFalse();
        root.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("id").GetGuid())
            .Should().Equal(thread == "gestor-organismo" ? MsgGo : MsgGp);
        root.GetProperty("messages").EnumerateArray().Should().OnlyContain(m => !m.GetProperty("isOwnMessage").GetBoolean());
        json.Should().NotContain("@").And.NotContain("Mensaje OP");
        await _factory.AuditWriter.Received(1).WriteAsync(
            Arg.Is<NetworkAccessAuditEntry>(e => e.Resource == "network.messages.list" && e.Result == NetworkAccessVocabulary.Results.Ok
                && e.ProcedureId == Tramite && e.ProcedureTenantId == C1 && e.ActorTenantId == P && e.ActorUserId == GHead),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task R4_SinThread_GestorOrganismo_YOrganismoPlataformaEs404()
    {
        var head = Client(GHead, tenantId: P, withReadPermission: true);

        var porDefecto = await head.GetAsync($"{Red}/{Tramite}/messages", Ct);
        var privado = await head.GetAsync($"{Red}/{Tramite}/messages?thread=organismo-plataforma", Ct);

        porDefecto.StatusCode.Should().Be(HttpStatusCode.OK);
        (await porDefecto.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("thread").GetString().Should().Be("gestor-organismo");
        privado.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await privado.Content.ReadAsStringAsync(Ct)).Should().NotContain("Mensaje OP");
    }

    [Fact]
    public async Task R4_TramiteFueraDeLaRedOInexistente_404_ComoElDetalleDeRed()
    {
        var head = Client(GHead, tenantId: P, withReadPermission: true);

        foreach (var id in new[] { TramiteAjeno, Inexistente })
        {
            var response = await head.GetAsync($"{Red}/{id}/messages", Ct);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await CodeAsync(response)).Should().Be(ProcedureMessageErrorCodes.NotFound);
        }
    }

    [Fact]
    public async Task R4_UsuarioSinRedOSinPermiso_403_SinAuditar()
    {
        var hija = await Client(G1, withReadPermission: true).GetAsync($"{Red}/{Tramite}/messages", Ct);
        var sinPermiso = await Client(GHead, tenantId: P, withReadPermission: false).GetAsync($"{Red}/{Tramite}/messages", Ct);

        hija.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await hija.Content.ReadAsStringAsync(Ct)).Should().Contain(NetworkScopePolicy.ScopeRequired);
        sinPermiso.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _factory.AuditWriter.DidNotReceive().WriteAsync(Arg.Any<NetworkAccessAuditEntry>(), Arg.Any<CancellationToken>());
    }

    // ── D-sec-1 / SP-18: rate limit del POST del gestor ───────────────────────────────────────────────────

    [Fact]
    public async Task SP18_ElOnceavoPostDelMismoUsuarioEnUnMinuto_429SinCuerpoYSinFila()
    {
        var client = Client(GRate);

        for (var i = 1; i <= 10; i++)
        {
            var ok = await client.PostAsJsonAsync($"{Gestor}/{TramiteRate}/messages", new { body = $"Mensaje {i}" }, Ct);
            ok.StatusCode.Should().Be(HttpStatusCode.Created, $"POST {i}");
        }

        var rechazado = await client.PostAsJsonAsync($"{Gestor}/{TramiteRate}/messages", new { body = "Mensaje 11" }, Ct);
        var otroUsuario = await Client(G2).PostAsJsonAsync($"{Gestor}/{TramiteRate}/messages", new { body = "De otro usuario" }, Ct);

        rechazado.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await rechazado.Content.ReadAsStringAsync(Ct)).Should().BeEmpty();
        otroUsuario.StatusCode.Should().Be(HttpStatusCode.Created, "el tope es por usuario");
        await using var db = _factory.NewDb();
        (await db.ProcedureInstanceMessages.CountAsync(m => m.ProcedureInstanceId == TramiteRate && m.AuthorUserId == GRate, Ct)).Should().Be(10);
        (await db.ProcedureInstanceMessages.CountAsync(m => m.Body == "Mensaje 11", Ct)).Should().Be(0);
    }

    // ── R5–R10: thread en las rutas OT y SA (G2, A3, B1) ───────────────────────────────────────────────────

    [Fact]
    public async Task R5_OtSinThread_OrganismoPlataforma_ConThreadGestorOrganismo_YGestorPlataformaEs404()
    {
        var ot = Client(UOt, "ot_admin", tenantId: OtTenant);

        var porDefecto = await ot.GetAsync($"{Ot}/{Tramite}/messages", Ct);
        var empresa = await ot.GetAsync($"{Ot}/{Tramite}/messages?thread=gestor-organismo", Ct);
        var plataformaGestor = await ot.GetAsync($"{Ot}/{Tramite}/messages?thread=gestor-plataforma", Ct);

        porDefecto.StatusCode.Should().Be(HttpStatusCode.OK);
        var op = await porDefecto.Content.ReadFromJsonAsync<JsonElement>(Ct);
        AssertExactProps(op, ResultProps);
        op.GetProperty("thread").GetString().Should().Be("organismo-plataforma");
        op.GetProperty("transitOfficeId").GetGuid().Should().Be(Office);
        op.GetProperty("counterpartRecipientsCount").ValueKind.Should().Be(JsonValueKind.Null, "el conteo es solo del SA (SP-11)");
        op.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).Should().Equal(MsgOp);
        AssertMessagesWhitelist(op);
        (await porDefecto.Content.ReadAsStringAsync(Ct)).Should().NotContain("@", "sin correos (G8)")
            .And.NotContain(UOt.ToString()).And.NotContain(USa.ToString());
        empresa.StatusCode.Should().Be(HttpStatusCode.OK);
        var empresaJson = await empresa.Content.ReadAsStringAsync(Ct);
        using var empresaDoc = JsonDocument.Parse(empresaJson);
        empresaDoc.RootElement.GetProperty("messages").EnumerateArray()
            .Select(m => m.GetProperty("id").GetGuid()).Should().Equal(MsgGo);
        AssertMessagesWhitelist(empresaDoc.RootElement);
        empresaJson.Should().NotContain("@", "sin correos (G8)")
            .And.NotContain(G1.ToString(), "el UUID del gestor autor no llega al organismo (SP-11)").And.NotContain(UOt.ToString());
        plataformaGestor.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await plataformaGestor.Content.ReadAsStringAsync(Ct)).Should().NotContain("Mensaje GP");
    }

    [Fact]
    public async Task R6_OtPublicaEnGestorOrganismo201_DespachoHaciaElGestor()
    {
        var response = await Client(UOt, "ot_admin", tenantId: OtTenant)
            .PostAsJsonAsync($"{Ot}/{TramiteEscritura}/messages?thread=gestor-organismo", new { body = "Respuesta del organismo" }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var item = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        AssertExactProps(item, ItemProps);
        item.GetProperty("authorEntityName").GetString().Should().Be("Organismo Uno");
        var id = item.GetProperty("id").GetGuid();
        response.Headers.Location!.OriginalString.Should().Be($"/api/v1/admin/ot/client-procedures/{TramiteEscritura}/messages/{id}");
        await using var db = _factory.NewDb();
        (await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(d => d.MessageId == id, Ct))
            .RecipientSide.Should().Be(ProcedureMessageAuthorSide.Gestor);
    }

    [Fact]
    public async Task R8_R9_SuperAdminLeeGestorOrganismoEnSoloLectura_YPublicarEs403HiloSoloLectura()
    {
        var sa = Client(USa, "SuperAdmin", tenantId: null);
        var antes = await CountMessagesAsync();

        var lectura = await sa.GetAsync($"{Sa}/{Tramite}/messages?thread=gestor-organismo", Ct);
        var publicar = await sa.PostAsJsonAsync($"{Sa}/{Tramite}/messages?thread=gestor-organismo", new { body = "x" }, Ct);
        var editar = await sa.PatchAsJsonAsync($"{Sa}/{Tramite}/messages/{MsgGo}?thread=gestor-organismo", new { body = "x" }, Ct);
        var porDefecto = await sa.GetAsync($"{Sa}/{Tramite}/messages", Ct);

        lectura.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await lectura.Content.ReadFromJsonAsync<JsonElement>(Ct);
        AssertExactProps(body, ResultProps);
        body.GetProperty("readOnly").GetBoolean().Should().BeTrue();
        body.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).Should().Equal(MsgGo);
        AssertMessagesWhitelist(body);
        (await lectura.Content.ReadAsStringAsync(Ct)).Should().NotContain("@", "sin correos (G8)")
            .And.NotContain(G1.ToString(), "el UUID del gestor autor no llega al SA (SP-11)").And.NotContain(USa.ToString());
        publicar.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        editar.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeAsync(publicar)).Should().Be(ProcedureMessageErrorCodes.HiloSoloLectura);
        (await CodeAsync(editar)).Should().Be(ProcedureMessageErrorCodes.HiloSoloLectura);
        porDefecto.StatusCode.Should().Be(HttpStatusCode.OK);
        var op = await porDefecto.Content.ReadFromJsonAsync<JsonElement>(Ct);
        op.GetProperty("thread").GetString().Should().Be("organismo-plataforma");
        op.GetProperty("counterpartRecipientsCount").GetInt32().Should().Be(1);
        op.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).Should().Equal(MsgOp);
        AssertMessagesWhitelist(op);
        (await porDefecto.Content.ReadAsStringAsync(Ct)).Should().NotContain("@", "sin correos (G8)")
            .And.NotContain(UOt.ToString(), "el UUID del analista OT autor no llega al SA (SP-11)").And.NotContain(USa.ToString());
        (await CountMessagesAsync()).Should().Be(antes);
    }

    [Fact]
    public async Task R5_SuperAdminEnElHubOt_NoTieneGestorPlataforma_404()
    {
        var response = await Client(USa, "SuperAdmin", tenantId: null)
            .GetAsync($"{Ot}/{Tramite}/messages?transitOfficeId={Office}&thread=gestor-plataforma", Ct);
        var empresa = await Client(USa, "SuperAdmin", tenantId: null)
            .GetAsync($"{Ot}/{Tramite}/messages?transitOfficeId={Office}&thread=gestor-organismo", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        empresa.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await empresa.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("readOnly").GetBoolean().Should().BeTrue();
        body.GetProperty("availableThreads").EnumerateArray().Select(c => c.GetProperty("thread").GetString())
            .Should().Equal("organismo-plataforma", "gestor-organismo");
    }

    // ── SP-19: tope de 20 ediciones por mensaje (todas las rutas PATCH) ───────────────────────────────────

    [Fact]
    public async Task SP19_LaVigesimaEdicionPasa_YLaVigesimoprimeraEs422LimiteRevisionesExcedido_SinCrearRevision()
    {
        var gestor = Client(G1);

        var vigesima = await gestor.PatchAsJsonAsync($"{Gestor}/{TramiteLimite}/messages/{MsgLimGestor19}?thread=gestor-plataforma", new { body = "Edición 20" }, Ct);
        var vigesimoprimera = await gestor.PatchAsJsonAsync($"{Gestor}/{TramiteLimite}/messages/{MsgLimGestor19}?thread=gestor-plataforma", new { body = "Edición 21" }, Ct);

        vigesima.StatusCode.Should().Be(HttpStatusCode.OK, await vigesima.Content.ReadAsStringAsync(Ct));
        (await vigesima.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("revisions").GetArrayLength().Should().Be(20);
        await AssertLimiteRevisionesAsync(vigesimoprimera);
        await AssertSinCambiosAsync(MsgLimGestor19, revisiones: 20, body: "Edición 20");
    }

    [Theory]
    [InlineData("gestor")]
    [InlineData("ot")]
    [InlineData("sa")]
    public async Task SP19_ConVeinteRevisiones_ElPatchDeCadaRuta_422LimiteRevisionesExcedido_SinCrearRevision(string ruta)
    {
        var (response, messageId) = ruta switch
        {
            "gestor" => (await Client(G1).PatchAsJsonAsync(
                $"{Gestor}/{TramiteLimite}/messages/{MsgLimGestor}?thread=gestor-plataforma", new { body = "Otra edición" }, Ct), MsgLimGestor),
            "ot" => (await Client(UOt, "ot_admin", tenantId: OtTenant).PatchAsJsonAsync(
                $"{Ot}/{TramiteLimite}/messages/{MsgLimOt}", new { body = "Otra edición" }, Ct), MsgLimOt),
            _ => (await Client(USa, "SuperAdmin", tenantId: null).PatchAsJsonAsync(
                $"{Sa}/{TramiteLimite}/messages/{MsgLimSa}", new { body = "Otra edición" }, Ct), MsgLimSa),
        };

        await AssertLimiteRevisionesAsync(response);
        await AssertSinCambiosAsync(messageId, revisiones: 20, body: "Cuerpo actual");
    }

    private static async Task AssertLimiteRevisionesAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, json);
        using var doc = JsonDocument.Parse(json);
        AssertExactProps(doc.RootElement, ["code", "error"]);
        doc.RootElement.GetProperty("code").GetString().Should().Be("limite_revisiones_excedido");
        doc.RootElement.GetProperty("error").GetString().Should().Be(LimiteRevisionesLiteral);
    }

    private async Task AssertSinCambiosAsync(Guid messageId, int revisiones, string body)
    {
        await using var db = _factory.NewDb();
        (await db.ProcedureInstanceMessageRevisions.CountAsync(r => r.MessageId == messageId, Ct)).Should().Be(revisiones);
        (await db.ProcedureInstanceMessages.AsNoTracking().SingleAsync(m => m.Id == messageId, Ct)).Body.Should().Be(body);
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────────────────────────

    private static void AssertMessagesWhitelist(JsonElement threadResult)
    {
        foreach (var m in threadResult.GetProperty("messages").EnumerateArray())
        {
            AssertExactProps(m, ItemProps);
            foreach (var rev in m.GetProperty("revisions").EnumerateArray())
                AssertExactProps(rev, RevisionProps);
        }
    }

    private static void AssertExactProps(JsonElement element, IEnumerable<string> expected) =>
        element.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(expected, "lista blanca de propiedades (SP-11)");

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private async Task<int> CountMessagesAsync()
    {
        await using var db = _factory.NewDb();
        return await db.ProcedureInstanceMessages.CountAsync(Ct);
    }

    private HttpClient Client(Guid userId, string role = "AdminCompany", Guid? tenantId = null, bool withReadPermission = false)
    {
        var client = _factory.CreateClient();
        var tenant = tenantId ?? (role == "AdminCompany" ? C1 : null);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(userId, role, tenant, withReadPermission));
        return client;
    }

    private static string Token(Guid userId, string role, Guid? tenantId, bool withReadPermission)
    {
        var claims = new List<Claim>
        {
            new("sub", userId.ToString()),
            new("role", role),
            new("role_code", role),
            new("name", "Nombre del token"),
        };
        if (tenantId is { } t)
            claims.Add(new Claim("tenant_id", t.ToString()));
        if (withReadPermission)
            claims.Add(new Claim("permissions", NetworkAttachmentEndpoints.ReadPermission));

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>Host con EF InMemory sembrado una vez; alcance, dueño, familia, alcance OT y auditor sustituidos.</summary>
    public sealed class MuroFactory : WebApplicationFactory<Program>
    {
        private readonly DbContextOptions<FlitDbContext> _options =
            new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase($"muro-gestor-http-{Guid.NewGuid():N}").Options;

        private static readonly Dictionary<Guid, Guid> Owners = new()
        {
            [Tramite] = C1,
            [TramiteMatric] = C1,
            [TramiteAjeno] = C2,
            [TramiteBorrador] = C1,
            [TramiteRate] = C1,
            [TramiteEscritura] = C1,
            [TramiteLimite] = C1,
        };

        public HashSet<ProcedureFamily> ForbiddenFamilies { get; } = [];

        public IProcedureFamilyPermissionGate Gate { get; } = Substitute.For<IProcedureFamilyPermissionGate>();

        public INetworkAccessAuditWriter AuditWriter { get; } = Substitute.For<INetworkAccessAuditWriter>();

        public MuroFactory()
        {
            Gate.CanRead(Arg.Any<ProcedureFamily>()).Returns(call => !ForbiddenFamilies.Contains(call.Arg<ProcedureFamily>()));
            Gate.CanCreate(Arg.Any<ProcedureFamily>()).Returns(true);
            Gate.ReadableFamilyCodes().Returns((IReadOnlyList<string>?)null);
            Seed();
        }

        public FlitDbContext NewDb() => new(_options);

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            // Igual que en CI aunque el carril tenga un appsettings.Development.json con la suite encendida: sin servidor OIDC ni
            // llave de firma persistida (esa ruta lee security.jwt_signing_keys con SQL y la base aquí es InMemory).
            builder.UseSetting("Suite:Oidc:Enabled", "false");
            builder.UseSetting("Jwt:PersistSigningKey", "false");
            builder.UseSetting("Jwt:ValidateIssuedTokens", "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<FlitDbContext>();
                services.AddScoped(_ => new FlitDbContext(_options));
                services.AddScoped<ITenantScopeResolver>(_ => new FakeScopeResolver());
                services.RemoveAll<IProcedureInstanceOwnerLookup>();
                services.AddScoped<IProcedureInstanceOwnerLookup>(_ => new FakeOwnerLookup());
                services.RemoveAll<IProcedureFamilyPermissionGate>();
                services.AddScoped(_ => Gate);
                services.RemoveAll<IProcedureInstanceFamilyLookup>();
                services.AddScoped<IProcedureInstanceFamilyLookup>(_ => new FakeFamilyLookup());
                services.RemoveAll<INetworkAccessAuditWriter>();
                services.AddScoped(_ => AuditWriter);
                services.RemoveAll<IOtUserClientScopeResolver>();
                var otScope = Substitute.For<IOtUserClientScopeResolver>();
                otScope.GetRestrictionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((OtClientRestriction?)null);
                services.AddScoped(_ => otScope);
            });
        }

        private void Seed()
        {
            using var db = NewDb();
            var traspaso = new ProcedureType { Id = Guid.NewGuid(), Code = "TRASPASO", Name = "Traspaso", Family = "TRASPASO" };
            var matricula = new ProcedureType { Id = Guid.NewGuid(), Code = "MATRICULA", Name = "Matrícula", Family = "MATRICULAS" };
            db.ProcedureTypes.AddRange(traspaso, matricula);
            db.Tenants.AddRange(
                new Tenant { Id = C1, Code = "C1", LegalName = "Empresa Gestora Uno SAS", TaxId = "900100100", TenantType = "CONCESIONARIO", ParentTenantId = P },
                new Tenant { Id = C2, Code = "C2", LegalName = "Empresa Dos SAS", TaxId = "900200200", TenantType = "CONCESIONARIO" },
                new Tenant { Id = P, Code = "P", LegalName = "Cabeza de Red SAS", TaxId = "900300300", TenantType = "MARCA_BLANCA", IsGroupParent = true });
            db.TransitOffices.Add(new TransitOffice { Id = Office, Code = "99001", Name = "Organismo Uno", CityName = "Ciudad", DepartmentName = "Depto", IsActive = true });
            db.TransitOfficeProfiles.Add(new TransitOfficeProfile { TenantId = OtTenant, TransitOfficeId = Office });
            db.Users.AddRange(
                new User { Id = G1, Email = "g1@empresa.test", DisplayName = "Gestor Uno", Status = "active", HomeTenantId = C1 },
                new User { Id = G2, Email = "g2@empresa.test", DisplayName = "Gestor Dos", Status = "active", HomeTenantId = C1 },
                new User { Id = GRate, Email = "g3@empresa.test", DisplayName = "Gestor Tres", Status = "active", HomeTenantId = C1 },
                new User { Id = GOtra, Email = "g4@otra.test", DisplayName = "Gestor Otra", Status = "active", HomeTenantId = C2 },
                new User { Id = GHead, Email = "cabeza@red.test", DisplayName = "Cabeza", Status = "active", HomeTenantId = P },
                new User { Id = UOt, Email = "ot@organismo.test", DisplayName = "Analista OT", Status = "active" },
                new User { Id = UOtCaja, Email = "caja@organismo.test", DisplayName = "Cajero OT", Status = "active" },
                new User { Id = USa, Email = "sa@flit.test", DisplayName = "Super Admin", Status = "active" });
            db.ProcedureMessageSettings.Add(new ProcedureMessageSettingsRow
            {
                Id = Guid.NewGuid(), MaxCharacters = 500, SuperAdminEmailsJson = "[\"ops@flit.test\"]",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, RowVersion = 1,
            });
            db.TransitOfficeMessageRecipients.Add(new TransitOfficeMessageRecipientRow
            {
                Id = Guid.NewGuid(), TransitOfficeId = Office, EmailsJson = "[\"buzon@organismo.test\"]",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, RowVersion = 1,
            });

            ProcedureInstance Instance(Guid id, Guid tenant, ProcedureType type, string status, bool office) => new()
            {
                Id = id,
                TenantId = tenant,
                ProcedureTypeId = type.Id,
                ReferenceNumber = $"FT1-{id.ToString()[^4..]}",
                Status = status,
                TransitOfficeId = office ? Office : null,
                CreatedByUserId = G1,
                Vin = "SINTVIN",
            };

            db.ProcedureInstances.AddRange(
                Instance(Tramite, C1, traspaso, TramiteEstado.Entregado, true),
                Instance(TramiteMatric, C1, matricula, TramiteEstado.Entregado, true),
                Instance(TramiteAjeno, C2, traspaso, TramiteEstado.Entregado, true),
                Instance(TramiteBorrador, C1, traspaso, TramiteEstado.Borrador, false),
                Instance(TramiteRate, C1, traspaso, TramiteEstado.Entregado, true),
                Instance(TramiteEscritura, C1, traspaso, TramiteEstado.Entregado, true),
                Instance(TramiteLimite, C1, traspaso, TramiteEstado.Entregado, true));

            ProcedureInstanceMessageRow Msg(Guid id, string thread, string side, Guid author, string body, string? entity, Guid? procedure = null) => new()
            {
                Id = id,
                TenantId = C1,
                ProcedureInstanceId = procedure ?? Tramite,
                TransitOfficeId = Office,
                Thread = thread,
                AuthorSide = side,
                AuthorUserId = author,
                AuthorDisplayName = side == ProcedureMessageAuthorSide.Gestor ? "Gestor Uno" : "Analista OT",
                AuthorEntityName = entity,
                Body = body,
                CreatedAt = new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero),
                RowVersion = 1,
            };

            db.ProcedureInstanceMessages.AddRange(
                Msg(MsgOp, ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.Ot, UOt, "Mensaje OP", "Organismo Uno"),
                Msg(MsgGo, ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Gestor, G1, "Mensaje GO", "Empresa Gestora Uno SAS"),
                Msg(MsgGp, ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.Gestor, G1, "Mensaje GP", "Empresa Gestora Uno SAS"));
            db.ProcedureInstanceMessageRevisions.Add(new ProcedureInstanceMessageRevisionRow
            {
                Id = Guid.NewGuid(), TenantId = C1, MessageId = MsgGo, RevisionNumber = 1, PreviousBody = "Mensaje GO (anterior)",
                PreviousRecordedAt = DateTimeOffset.UtcNow.AddHours(-1), EditedAt = DateTimeOffset.UtcNow, EditedBy = G1,
                CreatedAt = DateTimeOffset.UtcNow,
            });

            // SP-19: mensajes de TramiteLimite con 19 o 20 revisiones ya registradas.
            db.ProcedureInstanceMessages.AddRange(
                Msg(MsgLimGestor, ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.Gestor, G1, "Cuerpo actual", "Empresa Gestora Uno SAS", TramiteLimite),
                Msg(MsgLimGestor19, ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.Gestor, G1, "Cuerpo actual", "Empresa Gestora Uno SAS", TramiteLimite),
                Msg(MsgLimOt, ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.Ot, UOt, "Cuerpo actual", "Organismo Uno", TramiteLimite),
                Msg(MsgLimSa, ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.SuperAdmin, USa, "Cuerpo actual", null, TramiteLimite));
            foreach (var (messageId, author, total) in new[] { (MsgLimGestor, G1, 20), (MsgLimGestor19, G1, 19), (MsgLimOt, UOt, 20), (MsgLimSa, USa, 20) })
            {
                for (var n = 1; n <= total; n++)
                {
                    db.ProcedureInstanceMessageRevisions.Add(new ProcedureInstanceMessageRevisionRow
                    {
                        Id = Guid.NewGuid(), TenantId = C1, MessageId = messageId, RevisionNumber = n, PreviousBody = $"Versión {n}",
                        PreviousRecordedAt = DateTimeOffset.UtcNow.AddHours(-2), EditedAt = DateTimeOffset.UtcNow.AddHours(-1), EditedBy = author,
                        CreatedAt = DateTimeOffset.UtcNow,
                    });
                }
            }

            db.SaveChanges();
        }

        private sealed class FakeScopeResolver : ITenantScopeResolver
        {
            public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
                Task.FromResult(tenantId == P ? TenantScope.Group(P, [C1], GroupKind.MarcaBlanca) : TenantScope.Single(tenantId));
        }

        private sealed class FakeOwnerLookup : IProcedureInstanceOwnerLookup
        {
            public Task<Guid?> GetOwnerTenantIdAsync(Guid procedureInstanceId, CancellationToken ct = default) =>
                Task.FromResult(Owners.TryGetValue(procedureInstanceId, out var owner) ? owner : (Guid?)null);

            public Task<IReadOnlyDictionary<Guid, Guid>> GetOwnerTenantIdsAsync(IReadOnlyCollection<Guid> procedureInstanceIds, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyDictionary<Guid, Guid>>(
                    procedureInstanceIds.Where(Owners.ContainsKey).Distinct().ToDictionary(id => id, id => Owners[id]));
        }

        private sealed class FakeFamilyLookup : IProcedureInstanceFamilyLookup
        {
            public Task<ProcedureFamily?> GetFamilyAsync(Guid procedureInstanceId, IReadOnlyCollection<Guid>? tenantIds, CancellationToken ct = default) =>
                Task.FromResult<ProcedureFamily?>(procedureInstanceId == TramiteMatric ? ProcedureFamily.Matriculas : ProcedureFamily.Traspaso);

            public Task<IReadOnlyDictionary<Guid, ProcedureFamily>> GetFamiliesAsync(
                IReadOnlyCollection<Guid> procedureInstanceIds, IReadOnlyCollection<Guid>? tenantIds, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyDictionary<Guid, ProcedureFamily>>(
                    procedureInstanceIds.ToDictionary(id => id, id => id == TramiteMatric ? ProcedureFamily.Matriculas : ProcedureFamily.Traspaso));
        }
    }
}

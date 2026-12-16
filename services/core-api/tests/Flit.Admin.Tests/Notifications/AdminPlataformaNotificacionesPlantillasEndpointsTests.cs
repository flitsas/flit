using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Flit.Admin.Application.Auditing;
using Flit.Admin.Domain.DocumentRequirements;
using Flit.Admin.Tests.Companies;
using Flit.Modules.Security.Domain.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Notifications;

/// <summary>
/// HU #11356 (Feature #11347, última HU) — grupo de rutas SuperAdmin de catálogo + render de
/// muestra por id. Cubre los 6 AC contra <c>WebApplicationFactory&lt;Program&gt;</c>, mismo
/// patrón que <see cref="Flit.Admin.Tests.Companies.Whitelist.TransferStartEndpointTests"/>
/// (dobles inyectados vía <c>ConfigureTestServices</c>).
/// </summary>
/// <remarks>
/// AC5/AC6 no se prueban confiando en que "hoy no se llama a nada": se sustituyen
/// <see cref="IEmailSender"/>, <see cref="ITemporaryPasswordGenerator"/>,
/// <see cref="IPasswordHasher"/> e <see cref="IAdminAuditWriter"/> por dobles de NSubstitute que
/// SIGUEN cableados en el contenedor de DI de la app (los usa <c>AdminResetPasswordHandler</c> y
/// otros handlers reales) y se afirma <c>DidNotReceiveWithAnyArgs()</c> tras invocar el render de
/// muestra. Si alguien en el futuro cablea por error el endpoint de muestra para llamar a
/// cualquiera de estos puertos, la prueba falla.
/// </remarks>
public sealed class AdminPlataformaNotificacionesPlantillasEndpointsTests
    : IClassFixture<AdminPlataformaNotificacionesPlantillasEndpointsTests.SideEffectFreeFactory>
{
    private const string GroupUrl = "/api/v1/admin/plataforma/notificaciones/plantillas";

    private readonly SideEffectFreeFactory _factory;

    public AdminPlataformaNotificacionesPlantillasEndpointsTests(SideEffectFreeFactory factory)
    {
        _factory = factory;
        _factory.EmailSender.ClearReceivedCalls();
        _factory.PasswordGenerator.ClearReceivedCalls();
        _factory.PasswordHasher.ClearReceivedCalls();
        _factory.AuditWriter.ClearReceivedCalls();
        _factory.ThemeResolver.ClearReceivedCalls();
    }

    // ── Autorización — mismo patrón que el resto de Plataforma ─────────────

    [Fact]
    public async Task List_WithoutToken_Returns401()
    {
        var response = await _factory.CreateClient()
            .GetAsync(GroupUrl, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task List_WithNonSuperAdminRole_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateToken("Operador"));

        var response = await client.GetAsync(GroupUrl, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ── AC1 — listado del catálogo ──────────────────────────────────────────

    [Fact]
    public async Task AC1_List_Returns200With14TemplatesIdModuleAndTriggers()
    {
        var client = SuperAdminClient();

        var response = await client.GetAsync(GroupUrl, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ListDto>(TestContext.Current.CancellationToken);
        body.Should().NotBeNull();
        // HU #14790 — se suma «identidad.aviso-vencimiento-mandatario» (aviso diario al mandatario).
        // Épica #14775 (HU 2.2) — se suma «tramites.muro-mensaje» (nuevo mensaje en el muro OT ↔ SuperAdmin).
        body!.Items.Should().HaveCount(18);
        body.Items.Select(i => i.Id).Should().OnlyHaveUniqueItems();
        body.Items.Should().Contain(i =>
            i.Id == "tramites.muro-mensaje" && i.Module == "Tramites" && i.Triggers.Contains("ProcedureMessagePublished"));
        body.Items.Should().Contain(i =>
            i.Id == "identidad.aviso-vencimiento-mandatario" && i.Triggers.Contains("MandatarioIdentityExpiryNotice"));
        body.Items.Should().Contain(i =>
            i.Id == "security.invitation"
            && i.Module == "Security"
            && i.Triggers.Contains("CreateInvitation")
            && i.Triggers.Contains("ResendInvitation"));
        body.Items.Should().Contain(i =>
            i.Id == "security.welcome-registration"
            && i.Module == "Security"
            && i.Triggers.Contains("WelcomeRegistration"));
        body.Items.Should().Contain(i =>
            i.Id == "analytics.alert" && i.Module == "Analytics" && i.Triggers.Contains("Alert"));
        body.Items.Should().Contain(i =>
            i.Id == "tramites.aprobado"
            && i.Module == "Tramites"
            && i.Triggers.Contains("ProcedureStatusChanged"));
        body.Items.Should().Contain(i =>
            i.Id == "tramites.rechazado"
            && i.Module == "Tramites"
            && i.Triggers.Contains("ProcedureStatusChanged"));
        body.Items.Should().Contain(i =>
            i.Id == "tramites.asignacion-placa"
            && i.Module == "Tramites"
            && i.Triggers.Contains("PlateAssigned"));
        // HU12579 (Feature #12565) — plantillas de notificación del sub-flujo de revocatoria.
        body.Items.Should().Contain(i =>
            i.Id == "tramites.devolucion-solicitada"
            && i.Name == "Devolución de estado solicitada"
            && i.Module == "Tramites"
            && i.Triggers.Contains("ReturnRequestSolicitada"));
        body.Items.Should().Contain(i =>
            i.Id == "tramites.revocatoria-solicitada"
            && i.Module == "Tramites"
            && i.Triggers.Contains("RevocationRequestSolicitada"));
        body.Items.Should().Contain(i =>
            i.Id == "tramites.revocatoria-aprobada"
            && i.Module == "Tramites"
            && i.Triggers.Contains("RevocationRequestAprobada"));
        body.Items.Should().Contain(i =>
            i.Id == "tramites.revocatoria-rechazada"
            && i.Module == "Tramites"
            && i.Triggers.Contains("RevocationRequestRechazada"));
        // HU13287 (Feature #13280) — correo del enlace de captura de la identidad manual.
        body.Items.Should().Contain(i =>
            i.Id == "identidad.captura-manual"
            && i.Name == "Identidad: enlace de captura manual"
            && i.Module == "Identidad"
            && i.Triggers.Contains("ManualCaptureLinkIssued"));
        // HU13299 (Feature #13282) — correo de rechazo de la captura manual.
        body.Items.Should().Contain(i =>
            i.Id == "identidad.captura-manual-rechazo"
            && i.Name == "Identidad: correo de rechazo de captura manual"
            && i.Module == "Identidad"
            && i.Triggers.Contains("ManualCaptureRejected"));
    }

    [Theory]
    [InlineData("tramites.aprobado", "FLIT_SMTP", "Aprobado")]
    [InlineData("tramites.aprobado", "TENANT_API", "¡Buenas Noticias!")]
    [InlineData("tramites.rechazado", "FLIT_SMTP", "Rechazado")]
    [InlineData("tramites.rechazado", "TENANT_API", "¡Es un gusto saludarte!")]
    [InlineData("tramites.asignacion-placa", "FLIT_SMTP", "soporte@flitsas.com")]
    [InlineData("tramites.asignacion-placa", "TENANT_API", "servicio@rentingcolombia.com")]
    public async Task GetSample_TramitesAprobadoYRechazado_RespectsChannelVariant(
        string templateId, string channel, string expectedMarker)
    {
        var client = SuperAdminClient();

        var qs = templateId is "tramites.aprobado" or "tramites.rechazado"
            ? $"?channel={channel}&procedureTypeId={_factory.ActiveProcedureTypeId}"
            : $"?channel={channel}";
        var response = await client.GetAsync(
            $"{GroupUrl}/{templateId}/muestra{qs}",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<SampleDto>(TestContext.Current.CancellationToken);
        body.Should().NotBeNull();
        System.Net.WebUtility.HtmlDecode(body!.Html).Should().Contain(expectedMarker);
        body.Html.Should().Contain("<img");
        if (channel == "FLIT_SMTP")
            body.Html.Should().Contain("flit-banner-correo.png"); // Correos 2.0: banner FLIT nuevo
        else
            body.Html.Should().Contain("tramite-cambio-estado-renting-header.png");
    }

    [Fact]
    public async Task GetSample_TramitesAprobado_WithoutProcedureTypeId_Returns400()
    {
        var response = await SuperAdminClient().GetAsync(
            $"{GroupUrl}/tramites.aprobado/muestra?channel=FLIT_SMTP",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        json.Should().Contain("procedure_type_id_invalido");
    }

    [Fact]
    public async Task GetSample_TramitesAprobado_UnknownProcedureType_Returns400TipoNoEncontrado()
    {
        var unknown = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var response = await SuperAdminClient().GetAsync(
            $"{GroupUrl}/tramites.aprobado/muestra?channel=FLIT_SMTP&procedureTypeId={unknown}",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        json.Should().Contain("tipo_tramite_no_encontrado");
    }

    [Fact]
    public async Task GetSample_TramitesAprobado_InactiveProcedureType_Returns400()
    {
        var inactiveId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        _factory.ProcedureTypes
            .GetByIdForNotificationPreviewAsync(inactiveId, Arg.Any<CancellationToken>())
            .Returns(new ProcedureTypeNotificationPreviewItem(inactiveId, "Archivado", "OTROS", false));

        var response = await SuperAdminClient().GetAsync(
            $"{GroupUrl}/tramites.aprobado/muestra?channel=FLIT_SMTP&procedureTypeId={inactiveId}",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        json.Should().Contain("tipo_tramite_inactivo");
    }

    [Fact]
    public async Task GetSample_TramitesAprobado_OverlaysCatalogNameAsIs()
    {
        var response = await SuperAdminClient().GetAsync(
            $"{GroupUrl}/tramites.aprobado/muestra?channel=FLIT_SMTP&procedureTypeId={_factory.ActiveProcedureTypeId}",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<SampleDto>(TestContext.Current.CancellationToken);
        System.Net.WebUtility.HtmlDecode(body!.Html).Should().Contain("Traspaso estándar");
        body.Html.Should().NotContain("el traspaso de propiedad");
    }

    // ── AC2 — render de muestra por id ──────────────────────────────────────

    [Theory]
    [InlineData("security.invitation", "[ACÁ VA EL NOMBRE DEL DESTINATARIO]")]
    [InlineData("security.forgot-password", "[ACÁ VA EL NOMBRE DEL DESTINATARIO]")]
    [InlineData("security.admin-reset-password", "[ACÁ VA LA CONTRASEÑA TEMPORAL]")]
    [InlineData("analytics.scheduled-report", "[ACÁ VA EL NOMBRE DEL INFORME PROGRAMADO]")]
    [InlineData("analytics.alert", "[ACÁ VA EL NOMBRE DE LA REGLA DE ALERTA]")]
    [InlineData("identidad.captura-manual", "Verifica tu identidad")]
    [InlineData("identidad.captura-manual-rechazo", "Repite tu verificación")]
    public async Task AC2_GetSample_WithValidId_Returns200WithSubjectAndVisibleMarker(
        string templateId, string expectedMarker)
    {
        var client = SuperAdminClient();

        var response = await client.GetAsync($"{GroupUrl}/{templateId}/muestra", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<SampleDto>(TestContext.Current.CancellationToken);
        body.Should().NotBeNull();
        body!.TemplateId.Should().Be(templateId);
        body.Subject.Should().NotBeNullOrWhiteSpace();
        // El composer HTML-encodea tildes/eñes (p. ej. "Á" → "&#193;"); se decodifica antes de
        // buscar el marcador visible, igual que lo vería un humano renderizando el correo.
        System.Net.WebUtility.HtmlDecode(body.Html).Should().Contain(expectedMarker);
    }

    // ── HU #12428 AC1/AC8 — ?tenantId= opcional en la muestra de plantillas ─

    [Fact]
    public async Task GetSample_SinTenantId_RespuestaIdenticaAHoy_TemaNuloYSinResolverInvocado()
    {
        var response = await SuperAdminClient().GetAsync(
            $"{GroupUrl}/tramites.aprobado/muestra?channel=FLIT_SMTP&procedureTypeId={_factory.ActiveProcedureTypeId}",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<SampleDto>(TestContext.Current.CancellationToken);
        body!.Theme.Should().BeNull("sin tenantId la respuesta debe ser idéntica a antes de HU #12428");
        await _factory.ThemeResolver.DidNotReceiveWithAnyArgs().ResolveAsync(default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task GetSample_ConTenantIdDeCabezaConMarca_DevuelveThemeBrand()
    {
        var tenantId = Guid.NewGuid();
        _factory.ThemeResolver.ResolveAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(new EmailTheme(EmailThemeKind.Brand, "Movilidad Andina", "https://dev.flitsas.online/api/v1/public/branding/logos/abc", "#0B3D91", "#1FA2FF", "#FFFFFF", 5));

        var response = await SuperAdminClient().GetAsync(
            $"{GroupUrl}/tramites.aprobado/muestra?channel=FLIT_SMTP&procedureTypeId={_factory.ActiveProcedureTypeId}&tenantId={tenantId}",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<SampleDto>(TestContext.Current.CancellationToken);
        body!.Theme!.Kind.Should().Be("brand");
        body.Theme.PlatformName.Should().Be("Movilidad Andina");
        body.Theme.Version.Should().Be(5);
    }

    [Fact]
    public async Task GetSample_ConTenantIdDeCabezaSinMarca_DevuelveThemeFlit()
    {
        var tenantId = Guid.NewGuid();
        _factory.ThemeResolver.ResolveAsync(tenantId, Arg.Any<CancellationToken>()).Returns(EmailTheme.Flit);

        var response = await SuperAdminClient().GetAsync(
            $"{GroupUrl}/tramites.aprobado/muestra?channel=FLIT_SMTP&procedureTypeId={_factory.ActiveProcedureTypeId}&tenantId={tenantId}",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<SampleDto>(TestContext.Current.CancellationToken);
        body!.Theme!.Kind.Should().Be("flit");
    }

    // ── AC3 — la ruta rechaza datos reales, sin revelar existencia ─────────

    [Theory]
    [InlineData("tramiteId")]
    [InlineData("usuarioId")]
    public async Task AC3_GetSample_WithRealIdentifier_Returns400_SameBodyRegardlessOfExistence(string queryParam)
    {
        var client = SuperAdminClient();

        var withExistingLookingId = await client.GetAsync(
            $"{GroupUrl}/security.invitation/muestra?{queryParam}=11111111-1111-1111-1111-111111111111",
            TestContext.Current.CancellationToken);
        var withNonExistingLookingId = await client.GetAsync(
            $"{GroupUrl}/security.invitation/muestra?{queryParam}=99999999-9999-9999-9999-999999999999",
            TestContext.Current.CancellationToken);

        withExistingLookingId.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        withNonExistingLookingId.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var bodyExisting = await withExistingLookingId.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken);
        var bodyNonExisting = await withNonExistingLookingId.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken);

        bodyExisting.Should().Be(bodyNonExisting,
            "el 400 no debe variar según si el identificador colado existiría o no (AC3)");

        _factory.PasswordGenerator.DidNotReceiveWithAnyArgs().Generate();
        _ = _factory.EmailSender.DidNotReceiveWithAnyArgs().SendAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC3_GetSample_WithRealIdentifier_Returns400_SameBodyRegardlessOfTemplateIdValidity()
    {
        var client = SuperAdminClient();

        // Mismo parámetro colado (tramiteId) con un templateId VÁLIDO y otro INVENTADO: si la
        // validación del id real ocurriera después de resolver el catálogo, estas dos respuestas
        // divergirían (400 vs 404) y eso ya sería un canal lateral. Deben ser IDÉNTICAS.
        var withValidTemplate = await client.GetAsync(
            $"{GroupUrl}/security.invitation/muestra?tramiteId=abc", TestContext.Current.CancellationToken);
        var withInvalidTemplate = await client.GetAsync(
            $"{GroupUrl}/plantilla-que-no-existe/muestra?tramiteId=abc", TestContext.Current.CancellationToken);

        withValidTemplate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        withInvalidTemplate.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var bodyValid = await withValidTemplate.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var bodyInvalid = await withInvalidTemplate.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        bodyValid.Should().Be(bodyInvalid);
    }

    // ── AC4 — id inexistente ─────────────────────────────────────────────────

    [Fact]
    public async Task AC4_GetSample_WithUnknownId_Returns404()
    {
        var client = SuperAdminClient();

        var response = await client.GetAsync(
            $"{GroupUrl}/plantilla-que-no-existe/muestra", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── AC5 — reset administrativo no deja rastro ───────────────────────────

    [Fact]
    public async Task AC5_GetSample_AdminResetPassword_Returns200_NeverGeneratesPersistsOrLogsPassword()
    {
        var client = SuperAdminClient();

        var response = await client.GetAsync(
            $"{GroupUrl}/security.admin-reset-password/muestra", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        // Ni se generó, ni se hasheó, ni se escribió auditoría ni se envió correo.
        _factory.PasswordGenerator.DidNotReceiveWithAnyArgs().Generate();
        _factory.PasswordHasher.DidNotReceiveWithAnyArgs().Hash(default!);
        _ = _factory.AuditWriter.DidNotReceiveWithAnyArgs().WriteAsync(default!, TestContext.Current.CancellationToken);
        _ = _factory.EmailSender.DidNotReceiveWithAnyArgs().SendAsync(default!, TestContext.Current.CancellationToken);
    }

    // ── AC6 — sin efectos observables en ninguna plantilla ──────────────────

    [Theory]
    [InlineData("security.invitation")]
    [InlineData("security.forgot-password")]
    [InlineData("security.admin-reset-password")]
    [InlineData("analytics.scheduled-report")]
    [InlineData("analytics.alert")]
    [InlineData("identidad.captura-manual")]
    [InlineData("identidad.captura-manual-rechazo")]
    public async Task AC6_GetSample_AnyTemplate_Returns200_NeverSendsEmailNorWritesAudit(string templateId)
    {
        var client = SuperAdminClient();

        var response = await client.GetAsync($"{GroupUrl}/{templateId}/muestra", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = _factory.EmailSender.DidNotReceiveWithAnyArgs().SendAsync(default!, TestContext.Current.CancellationToken);
        _ = _factory.AuditWriter.DidNotReceiveWithAnyArgs().WriteAsync(default!, TestContext.Current.CancellationToken);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private HttpClient SuperAdminClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateToken("SuperAdmin"));
        return client;
    }

    private sealed record ListItemDto(string Id, string Name, string Module, List<string> Triggers);

    private sealed record ListDto(List<ListItemDto> Items);

    private sealed record EmailThemeInfoDto(string Kind, string PlatformName, int? Version, string? SenderName);

    private sealed record SampleDto(string TemplateId, string Subject, string Html, EmailThemeInfoDto? Theme);

    /// <summary>
    /// Factory que sustituye los cuatro puertos con efectos observables (envío de correo,
    /// generación/hash de contraseña, auditoría) por dobles de NSubstitute, sin tocar
    /// PostgreSQL — esta HU no toca <c>Persistence/</c>.
    /// </summary>
    public sealed class SideEffectFreeFactory : WebApplicationFactory<Program>
    {
        public IEmailSender EmailSender { get; } = Substitute.For<IEmailSender>();
        public ITemporaryPasswordGenerator PasswordGenerator { get; } = Substitute.For<ITemporaryPasswordGenerator>();
        public IPasswordHasher PasswordHasher { get; } = Substitute.For<IPasswordHasher>();
        public IAdminAuditWriter AuditWriter { get; } = Substitute.For<IAdminAuditWriter>();
        public IProcedureTypeCatalog ProcedureTypes { get; } = Substitute.For<IProcedureTypeCatalog>();
        public IEmailThemeResolver ThemeResolver { get; } = Substitute.For<IEmailThemeResolver>();
        public Guid ActiveProcedureTypeId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");

        public SideEffectFreeFactory()
        {
            ProcedureTypes
                .GetByIdForNotificationPreviewAsync(ActiveProcedureTypeId, Arg.Any<CancellationToken>())
                .Returns(new ProcedureTypeNotificationPreviewItem(
                    ActiveProcedureTypeId, "Traspaso estándar", "TRASPASO", true));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);

            builder.ConfigureTestServices(services =>
            {
                services.AddScoped(_ => EmailSender);
                services.AddScoped(_ => PasswordGenerator);
                services.AddScoped(_ => PasswordHasher);
                services.AddScoped(_ => AuditWriter);
                services.AddScoped(_ => ProcedureTypes);
                services.AddScoped(_ => ThemeResolver);
            });
        }
    }
}

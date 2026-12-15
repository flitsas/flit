using Flit.Infrastructure.ProcedureMessages;
using Flit.Modules.Security.Domain.Auth;
using Flit.Tramites.Domain.ProcedureMessages;
using FluentAssertions;
using Xunit;

namespace Flit.Infrastructure.Tests.ProcedureMessages;

/// <summary>
/// HU #15075 (A4) y #15080 (B3) — compositor del aviso del muro: enlaces profundos por lado e hilo
/// (contrato-api §5), etiqueta del autor con switch exhaustivo (SP-13), cabeceras sin CR/LF y HTML
/// codificado (SP-15), base vacía sin <c>localhost</c> (SP-14) y variante de marca para el gestor (D-marca).
/// <para>Uso de ejemplo:</para>
/// <code>
/// var (subject, html) = ProcedureMessageEmailComposer.Compose(context, "https://dev.flitsas.online", EmailTheme.Flit);
/// var link = ProcedureMessageEmailComposer.BuildDeepLink(base, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo, id, tenantId, officeId);
/// </code>
/// </summary>
public sealed class ProcedureMessageEmailComposerTests
{
    private const string Base = "https://dev.flitsas.online";
    private static readonly Guid ProcId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OfficeId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static readonly EmailTheme Brand = new(
        EmailThemeKind.Brand, "Movilidad Andina", "https://marca.example.co/logo.png",
        "#123ABC", "#456DEF", "#FFFFFF", 7);

    // ---------- Enlaces profundos (contrato-api §5) ----------

    [Theory]
    [InlineData(ProcedureMessageAuthorSide.Ot, ProcedureMessageThread.OrganismoPlataforma,
        "https://dev.flitsas.online/admin/transit-offices/33333333-3333-3333-3333-333333333333/client-procedures?procedureId=11111111-1111-1111-1111-111111111111&hilo=organismo-plataforma")]
    [InlineData(ProcedureMessageAuthorSide.Ot, ProcedureMessageThread.GestorOrganismo,
        "https://dev.flitsas.online/admin/transit-offices/33333333-3333-3333-3333-333333333333/client-procedures?procedureId=11111111-1111-1111-1111-111111111111&hilo=gestor-organismo")]
    [InlineData(ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageThread.OrganismoPlataforma,
        "https://dev.flitsas.online/tramites?instanceId=11111111-1111-1111-1111-111111111111&t=22222222-2222-2222-2222-222222222222&hilo=organismo-plataforma")]
    [InlineData(ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageThread.GestorPlataforma,
        "https://dev.flitsas.online/tramites?instanceId=11111111-1111-1111-1111-111111111111&t=22222222-2222-2222-2222-222222222222&hilo=gestor-plataforma")]
    [InlineData(ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo,
        "https://dev.flitsas.online/tramites/11111111-1111-1111-1111-111111111111?hilo=gestor-organismo")]
    [InlineData(ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorPlataforma,
        "https://dev.flitsas.online/tramites/11111111-1111-1111-1111-111111111111?hilo=gestor-plataforma")]
    public void BuildDeepLink_PorLadoEHilo_SigueElContrato(string recipientSide, string thread, string expected)
    {
        ProcedureMessageEmailComposer.BuildDeepLink(Base + "/", recipientSide, thread, ProcId, TenantId, OfficeId)
            .Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://dev.flitsas.online")]
    [InlineData("/relativo")]
    public void BuildDeepLink_BaseVaciaONoHttp_SinEnlace_NuncaLocalhost(string linkBase)
    {
        ProcedureMessageEmailComposer.BuildDeepLink(
                linkBase, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo, ProcId, TenantId, OfficeId)
            .Should().BeNull();
    }

    // CR-2 (SP-14): el lado GESTOR exige https también cuando la base es el respaldo PublicBaseUrl.
    [Theory]
    [InlineData("http://dev.flitsas.online")]
    [InlineData("http://tramites.marca.example.co/")]
    public void BuildDeepLink_LadoGestor_BaseHttp_SinEnlace(string linkBase)
    {
        ProcedureMessageEmailComposer.BuildDeepLink(
                linkBase, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo, ProcId, TenantId, OfficeId)
            .Should().BeNull();
    }

    // CR-2: OT y Super Admin sin cambio (siguen aceptando http).
    [Theory]
    [InlineData(ProcedureMessageAuthorSide.Ot,
        "http://dev.flitsas.online/admin/transit-offices/33333333-3333-3333-3333-333333333333/client-procedures?procedureId=11111111-1111-1111-1111-111111111111&hilo=gestor-organismo")]
    [InlineData(ProcedureMessageAuthorSide.SuperAdmin,
        "http://dev.flitsas.online/tramites?instanceId=11111111-1111-1111-1111-111111111111&t=22222222-2222-2222-2222-222222222222&hilo=gestor-organismo")]
    public void BuildDeepLink_LadoOtYSa_BaseHttp_ConservaEnlace(string recipientSide, string expected)
    {
        ProcedureMessageEmailComposer.BuildDeepLink(
                "http://dev.flitsas.online", recipientSide, ProcedureMessageThread.GestorOrganismo, ProcId, TenantId, OfficeId)
            .Should().Be(expected);
    }

    [Fact]
    public void Compose_LadoGestor_BaseHttp_SinBoton()
    {
        var (_, html) = ProcedureMessageEmailComposer.Compose(
            Context(ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo),
            "http://dev.flitsas.online", EmailTheme.Flit);

        html.Should().NotContain("href=");
    }

    [Fact]
    public void BuildDeepLink_HiloFueraDeLaListaBlanca_NoSeInterpola()
    {
        var link = ProcedureMessageEmailComposer.BuildDeepLink(
            Base, ProcedureMessageAuthorSide.Gestor, "x&evil=1", ProcId, TenantId, OfficeId);

        link.Should().Be("https://dev.flitsas.online/tramites/11111111-1111-1111-1111-111111111111");
    }

    [Fact]
    public void Compose_BaseVacia_SinHrefNiLocalhost()
    {
        var (_, html) = ProcedureMessageEmailComposer.Compose(
            Context(ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo),
            string.Empty, EmailTheme.Flit);

        html.Should().NotContain("href=");
        html.Should().NotContain("localhost");
    }

    // ---------- Etiqueta del autor (SP-13) ----------

    [Fact]
    public void Compose_AutorGestor_EtiquetaEsLaEmpresa_NuncaOrganismoDeTransito()
    {
        var ctx = Context(ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.Ot, ProcedureMessageThread.GestorOrganismo)
            with { AuthorEntityName = "Gestiones Rápidas SAS", TransitOfficeName = null };

        var (_, html) = ProcedureMessageEmailComposer.Compose(ctx, Base, EmailTheme.Flit);

        html.Should().Contain("Laura · Gestiones Rápidas SAS".Replace("á", "&#225;", StringComparison.Ordinal));
        html.Should().NotContain("(Organismo de Tr");
        html.Should().NotContain("Super Administrador");
    }

    [Fact]
    public void Compose_AutorSuperAdmin_EtiquetaEsPlataforma()
    {
        var ctx = Context(ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorPlataforma);

        var (_, html) = ProcedureMessageEmailComposer.Compose(ctx, Base, EmailTheme.Flit);

        html.Should().Contain("Laura · Plataforma");
        html.Should().NotContain("Laura (");
    }

    [Fact]
    public void Compose_AutorOt_EtiquetaEsElOrganismo()
    {
        var ctx = Context(ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo)
            with { AuthorEntityName = null, TransitOfficeName = "Transito Envigado" };

        var (_, html) = ProcedureMessageEmailComposer.Compose(ctx, Base, EmailTheme.Flit);

        html.Should().Contain("Laura · Transito Envigado");
    }

    [Fact]
    public void Compose_AutorDesconocido_Lanza()
    {
        var ctx = Context("OTRO", ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo);

        var act = () => ProcedureMessageEmailComposer.Compose(ctx, Base, EmailTheme.Flit);

        act.Should().Throw<InvalidOperationException>();
    }

    // ---------- Inyección en cabeceras y HTML (SP-15) ----------

    [Fact]
    public void Compose_RadicadoYNombresConCrLfYHtml_AsuntoSinSaltosYHtmlCodificado()
    {
        var ctx = Context(ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.Ot, ProcedureMessageThread.GestorOrganismo) with
        {
            ReferenceNumber = "FT1-1\r\nBcc: x@evil.co",
            AuthorDisplayName = "Eva\r\nBcc: x@evil.co<script>",
            AuthorEntityName = "\"><a href=javascript:alert(1)>",
            MessageBody = "<script>alert(1)</script>\"><a href=javascript:alert(1)>x</a>",
        };

        var (subject, html) = ProcedureMessageEmailComposer.Compose(ctx, Base, EmailTheme.Flit);

        subject.Should().NotContainAny("\r", "\n");
        subject.Should().StartWith("[FLIT] Nuevo mensaje en el trámite FT1-1");
        html.Should().NotContain("<script>");
        html.Should().NotContain("<a href=javascript", "el valor va como texto codificado, no como enlace vivo");
        html.Should().NotContain("href=\"javascript");
        html.Should().Contain("&lt;a href=javascript:alert(1)&gt;");
        html.Should().Contain("&lt;script&gt;");
    }

    [Fact]
    public void Compose_MarcaConNombreConCrLf_AsuntoSinSaltos()
    {
        var brand = Brand with { PlatformName = "Marca\r\nBcc: x@evil.co" };
        var ctx = Context(ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo);

        var (subject, _) = ProcedureMessageEmailComposer.Compose(ctx, Base, brand);

        subject.Should().NotContainAny("\r", "\n");
    }

    // ---------- Tema (D-marca) y paridad FLIT ----------

    [Fact]
    public void Compose_TemaMarca_UsaNombreLogoYColorDeLaEmpresa_YAsuntoConLaMarca()
    {
        var ctx = Context(ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, ProcedureMessageThread.GestorOrganismo);

        var (subject, html) = ProcedureMessageEmailComposer.Compose(ctx, "https://marca.example.co", Brand);

        subject.Should().Be("[Movilidad Andina] Nuevo mensaje en el trámite FT1-00015075");
        html.Should().Contain("Movilidad Andina");
        html.Should().Contain("https://marca.example.co/logo.png");
        html.Should().Contain("#123ABC");
        html.Should().Contain("https://marca.example.co/tramites/11111111-1111-1111-1111-111111111111?hilo=gestor-organismo");
        html.Should().NotContain("FLIT · Muro de mensajes");
    }

    [Fact]
    public void Compose_TemaFlit_ConservaPlantillaFlitYAsunto()
    {
        var ctx = Context(ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Ot, ProcedureMessageThread.OrganismoPlataforma);

        var (subject, html) = ProcedureMessageEmailComposer.Compose(ctx, Base, EmailTheme.Flit);

        subject.Should().Be("[FLIT] Nuevo mensaje en el trámite FT1-00015075");
        html.Should().Contain("FLIT · Muro de mensajes por trámite");
        html.Should().Contain("14/12/2026 10:30 (hora Colombia)");
        html.Should().Contain("href=\"https://dev.flitsas.online/admin/transit-offices/33333333-3333-3333-3333-333333333333/client-procedures?procedureId=11111111-1111-1111-1111-111111111111&amp;hilo=organismo-plataforma\"");
    }

    private static ProcedureMessageEmailContext Context(string authorSide, string recipientSide, string thread) =>
        new(
            ProcedureInstanceId: ProcId,
            TenantId: TenantId,
            ReferenceNumber: "FT1-00015075",
            Plate: "ABC123",
            Vin: null,
            TransitOfficeId: OfficeId,
            TransitOfficeName: "Tránsito Medellín",
            AuthorSide: authorSide,
            AuthorDisplayName: "Laura",
            RecipientSide: recipientSide,
            MessageBody: "Revisar poder",
            PublishedAtUtc: new DateTimeOffset(2026, 12, 14, 15, 30, 0, TimeSpan.Zero),
            Thread: thread,
            AuthorEntityName: null);
}

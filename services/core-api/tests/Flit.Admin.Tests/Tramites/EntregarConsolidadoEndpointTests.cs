using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Api.Authorization;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Tramites;

/// <summary>
/// HU #12785 — contrato HTTP de la ruta de entrega del gestor
/// <c>GET /api/v1/tramites/instances/{id}/consolidado/entrega</c>: el tenant sale del JWT (nunca del
/// header crudo), los flags de query son opcionales, <c>tipo</c> inválido responde 400 y el JSON expone
/// el marcador nuevo <c>definitivoPorEstadoFinal</c> + <c>modo</c> sin romper <c>document</c>/<c>regenerado</c>.
/// Host real sin PostgreSQL: el repositorio es un sustituto (mismo patrón que
/// <see cref="AdminTramitesTenantScopeTests"/>).
/// <para>Uso de ejemplo: <c>GET /api/v1/tramites/instances/{id}/consolidado/entrega?tipo=consolidado_maestro</c>
/// ⇒ <c>200 { document: { attachmentId, … }, regenerado, definitivoPorEstadoFinal, modo }</c>.</para>
/// </summary>
public sealed class EntregarConsolidadoEndpointTests : IClassFixture<AdminTramitesTenantScopeTests.RepoSubstituteFactory>
{
    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("c0000000-0000-4000-8000-0000000000b2");

    private readonly AdminTramitesTenantScopeTests.RepoSubstituteFactory _factory;

    public EntregarConsolidadoEndpointTests(AdminTramitesTenantScopeTests.RepoSubstituteFactory factory)
    {
        _factory = factory;
        _factory.Repo.ClearReceivedCalls();
    }

    [Fact]
    public async Task SinFlags_ConHeaderAjeno_ConsultaConElTenantDelJwt_Y404SiNoExiste()
    {
        var id = Guid.NewGuid();
        var client = ClientFor(TenantA);

        var response = await client.GetAsync(
            $"/api/v1/tramites/instances/{id}/consolidado/entrega", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound, "omitir force/soloLectura/tipo no puede dar 400 (Bug #11139)");
        await _factory.Repo.Received(1).GetByIdWithAttachmentsAsync(id, TenantA, Arg.Any<CancellationToken>());
        await _factory.Repo.DidNotReceive().GetByIdWithAttachmentsAsync(id, TenantB, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TipoInvalido_400()
    {
        var client = ClientFor(TenantA);

        var response = await client.GetAsync(
            $"/api/v1/tramites/instances/{Guid.NewGuid()}/consolidado/entrega?tipo=fur", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // HU #14494 — estado final sirve el PDF sin regenerar solo si la coherencia temporal es fresca
    // (bandera vigente + sello GeneradoEn ≥ último cambio de estado); espeja handler AC2.
    [Theory]
    [InlineData("consolidado", "consolidado")]
    public async Task AC3_EstadoFinal_200_ConMarcadorDefinitivo_Y_SinRegenerar(string tipoQuery, string tipoAdjunto)
    {
        var ct = TestContext.Current.CancellationToken;
        var tCambio = DateTimeOffset.UtcNow.AddHours(-1);
        var tPdf = DateTimeOffset.UtcNow;
        var instance = new ProcedureInstance
        {
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-012785",
            Status = TramiteEstado.Aprobado,
            CreatedAt = DateTimeOffset.UtcNow,
            ConsolidadoWizardVigente = tipoAdjunto == "consolidado",
            ConsolidadoMaestroVigente = tipoAdjunto == "consolidado_maestro",
            ConsolidadoWizardGeneradoEn = tipoAdjunto == "consolidado" ? tPdf : null,
            ConsolidadoMaestroGeneradoEn = tipoAdjunto == "consolidado_maestro" ? tPdf : null,
        };
        var adjunto = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureInstanceId = instance.Id,
            Tipo = tipoAdjunto,
            Filename = "definitivo.pdf",
            Mimetype = "application/pdf",
            Sha256 = "sha-definitivo",
            StoragePath = "x/definitivo.pdf",
            Source = "system",
            UploadedAt = tPdf,
        };
        instance.Attachments.Add(adjunto);
        _factory.Repo.GetByIdWithAttachmentsAsync(instance.Id, TenantA, Arg.Any<CancellationToken>()).Returns(instance);
        _factory.Repo
            .GetUltimoCambioEstadoCreatedAtAsync(instance.Id, TenantA, Arg.Any<CancellationToken>())
            .Returns(tCambio);

        var response = await ClientFor(TenantA).GetAsync(
            $"/api/v1/tramites/instances/{instance.Id}/consolidado/entrega?tipo={tipoQuery}", ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        root.GetProperty("document").GetProperty("attachmentId").GetGuid().Should().Be(adjunto.Id);
        root.GetProperty("document").GetProperty("tipo").GetString().Should().Be(tipoAdjunto);
        root.GetProperty("regenerado").GetBoolean().Should().BeFalse();
        root.GetProperty("definitivoPorEstadoFinal").GetBoolean().Should().BeTrue();
        root.GetProperty("modo").GetString().Should().Be("definitivo_estado_final");
        await _factory.Repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Épica #12760 (security M1, F3) — un GET no fuerza escrituras: <c>force=true</c> responde 400
    /// <c>force_no_permitido_en_get</c> ANTES de tocar el repositorio (ningún cliente del frontend lo manda).
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("&tipo=consolidado")]
    [InlineData("&tipo=consolidado_maestro")]
    public async Task F3_ForceTrueEnGet_400_ForceNoPermitido_SinTocarElRepositorio(string tipo)
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await ClientFor(TenantA).GetAsync(
            $"/api/v1/tramites/instances/{Guid.NewGuid()}/consolidado/entrega?force=true{tipo}", ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(ct)).Should().Contain("force_no_permitido_en_get");
        await _factory.Repo.DidNotReceiveWithAnyArgs().GetByIdWithAttachmentsAsync(default, default, default);
    }

    [Fact]
    public async Task F3_ForceFalseExplicito_NoEsRechazado()
    {
        var response = await ClientFor(TenantA).GetAsync(
            $"/api/v1/tramites/instances/{Guid.NewGuid()}/consolidado/entrega?force=false", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound, "force=false es el comportamiento normal");
    }

    /// <summary>
    /// Bug #14912 (antes HU #12787 F1: 403) — Admin Company/Radicador SÍ obtienen el maestro, pero en solo
    /// lectura: el adjunto tal cual (aunque la bandera esté abajo) y sin ninguna escritura/regeneración.
    /// </summary>
    [Fact]
    public async Task Bug14912_NoSuperAdmin_ObtieneMaestroEnSoloLectura_SinRegenerar()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = new ProcedureInstance
        {
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-014912",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
            ConsolidadoMaestroVigente = false, // sin soloLectura forzada esto dispararía regeneración
        };
        var adjunto = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureInstanceId = instance.Id,
            Tipo = "consolidado_maestro",
            Filename = "hash.pdf",
            Mimetype = "application/pdf",
            Sha256 = "sha-maestro",
            StoragePath = "x/maestro.pdf",
            Source = "system",
            UploadedAt = DateTimeOffset.UtcNow,
        };
        instance.Attachments.Add(adjunto);
        _factory.Repo.GetByIdWithAttachmentsAsync(instance.Id, TenantA, Arg.Any<CancellationToken>()).Returns(instance);

        var response = await ClientFor(TenantA).GetAsync(
            $"/api/v1/tramites/instances/{instance.Id}/consolidado/entrega?tipo=consolidado_maestro", ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("document").GetProperty("attachmentId").GetGuid().Should().Be(adjunto.Id);
        json.RootElement.GetProperty("regenerado").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("modo").GetString().Should().Be("solo_lectura");
        await _factory.Repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Bug #14912 — estado final + maestro obsoleto (PDF anterior al último cambio) + no SuperAdmin ⇒ se sirve tal
    /// cual, sin regeneración JIT ni escrituras.
    /// </summary>
    [Fact]
    public async Task Bug14912_NoSuperAdmin_EstadoFinalMaestroObsoleto_SirveTalCual_SinGenerarNiGuardar()
    {
        var ct = TestContext.Current.CancellationToken;
        var tPdf = DateTimeOffset.UtcNow.AddHours(-3);
        var instance = new ProcedureInstance
        {
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-014914",
            Status = TramiteEstado.Aprobado,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
            ConsolidadoMaestroVigente = true,
            ConsolidadoMaestroGeneradoEn = tPdf,
        };
        var adjunto = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureInstanceId = instance.Id,
            Tipo = "consolidado_maestro",
            Filename = "viejo.pdf",
            Mimetype = "application/pdf",
            Sha256 = "sha-viejo",
            StoragePath = "x/viejo.pdf",
            Source = "system",
            UploadedAt = tPdf,
        };
        instance.Attachments.Add(adjunto);
        _factory.Repo.GetByIdWithAttachmentsAsync(instance.Id, TenantA, Arg.Any<CancellationToken>()).Returns(instance);
        _factory.Repo
            .GetUltimoCambioEstadoCreatedAtAsync(instance.Id, TenantA, Arg.Any<CancellationToken>())
            .Returns(DateTimeOffset.UtcNow); // cambio posterior al PDF ⇒ obsoleto

        var response = await ClientFor(TenantA).GetAsync(
            $"/api/v1/tramites/instances/{instance.Id}/consolidado/entrega?tipo=consolidado_maestro", ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("document").GetProperty("attachmentId").GetGuid().Should().Be(adjunto.Id);
        json.RootElement.GetProperty("regenerado").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("modo").GetString().Should().Be("solo_lectura");
        instance.Attachments.Should().ContainSingle().Which.Id.Should().Be(adjunto.Id);
        await _factory.Repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>Bug #14912 — sin maestro generado, quien no es SuperAdmin recibe 404 y no se dispara generación.</summary>
    [Fact]
    public async Task Bug14912_NoSuperAdmin_SinMaestro_404_SinGenerar()
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = new ProcedureInstance
        {
            Id = Guid.NewGuid(),
            TenantId = TenantA,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-014913",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _factory.Repo.GetByIdWithAttachmentsAsync(instance.Id, TenantA, Arg.Any<CancellationToken>()).Returns(instance);

        var response = await ClientFor(TenantA).GetAsync(
            $"/api/v1/tramites/instances/{instance.Id}/consolidado/entrega?tipo=consolidado_maestro", ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _factory.Repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private HttpClient ClientFor(Guid tenantId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(tenantId));
        client.DefaultRequestHeaders.Add("X-Tenant-Id", TenantB.ToString());
        return client;
    }

    private static string Token(Guid tenantId)
    {
        var claims = new List<Claim>
        {
            new("sub", "22222222-2222-2222-2222-222222222222"),
            new("role", "AdminCompany"),
            new("role_code", "AdminCompany"),
            new("tenant_id", tenantId.ToString()),
        };
        claims.AddRange(AdminTramiteAuthorization.AllSlugs.Select(slug => new Claim("permissions", slug)));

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
}

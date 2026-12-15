using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.Authorization;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>
/// HU #14966 (A5, Épica #14724, ADR-0099) — el trámite que existe en el organismo pero es de un cliente fuera del alcance del
/// usuario OT responde 403 <c>OT_PROCEDURE_OUT_OF_SCOPE</c> (no 404); el inexistente / de otro organismo / no recibido sigue
/// siendo 404. Repositorio (InMemory), filtro y host HTTP real (sin PostgreSQL) en una sola clase.
/// </summary>
public sealed class OtProcedureFueraDeAlcanceA5Tests : IClassFixture<OtProcedureFueraDeAlcanceA5Tests.A5Factory>
{
    private static readonly Guid OtTenant = Guid.Parse("a5a5a5a5-0000-4000-8000-000000000001");
    private static readonly Guid ClientA = Guid.Parse("a5a5a5a5-0000-4000-8000-0000000000a1");
    private static readonly Guid ClientB = Guid.Parse("a5a5a5a5-0000-4000-8000-0000000000b2");
    private static readonly Guid Office = Guid.Parse("a5a5a5a5-0000-4000-8000-0000000000e1");
    private static readonly Guid OtherOffice = Guid.Parse("a5a5a5a5-0000-4000-8000-0000000000e2");
    private static readonly Guid ProcType = Guid.Parse("a5a5a5a5-0000-4000-8000-0000000000f1");
    private static readonly Guid ProcA = Guid.Parse("a5a5a5a5-0000-4000-8000-00000000aa01");
    private static readonly Guid ProcB = Guid.Parse("a5a5a5a5-0000-4000-8000-00000000bb02");
    private static readonly Guid ProcOtherOffice = Guid.Parse("a5a5a5a5-0000-4000-8000-00000000dd04");
    private static readonly Guid ProcDraft = Guid.Parse("a5a5a5a5-0000-4000-8000-00000000ee05");
    private static readonly Guid Actor = Guid.Parse("a5a5a5a5-0000-4000-8000-0000000000d1");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly A5Factory _factory;

    public OtProcedureFueraDeAlcanceA5Tests(A5Factory factory)
    {
        _factory = factory;
        _factory.Reset();
    }

    private static OtClientProcedureRepository Repo(FlitDbContext ctx, IOtUserClientScopeResolver? scope) =>
        new(ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx), clientScope: scope);

    private static FixedRestrictionResolver Specific(params Guid[] allowed) =>
        new(OtClientRestriction.Specific(allowed));

    private static FixedRestrictionResolver Excepto(params Guid[] reserved) =>
        new(OtClientRestriction.ExceptReserved(reserved));

    private static async Task<OtProcedureOutOfClientScopeException> Fuera(Func<Task> act)
    {
        var ex = await act.Should().ThrowAsync<OtProcedureOutOfClientScopeException>();
        return ex.Which;
    }

    // ── AC1 — detalle: Specific y ExceptReserved ────────────────────────────────────────────────

    [Fact]
    public async Task AC1_Detalle_Specific_ClienteFueraDeLaLista_LanzaFueraDeAlcance()
    {
        var db = Seed();
        await using var ctx = NewContext(db);

        var ex = await Fuera(() => Repo(ctx, Specific(ClientB)).GetByIdAsync(OtTenant, ProcA, Ct));

        ex.Message.Should().Be("No tienes alcance sobre este trámite: el cliente no está en tu asignación.");
        ex.Message.Should().NotContain("R-A").And.NotContain("Compañía");
    }

    [Fact]
    public async Task AC1_Detalle_ExceptReserved_ClienteReservado_LanzaFueraDeAlcance()
    {
        var db = Seed();
        await using var ctx = NewContext(db);

        await Fuera(() => Repo(ctx, Excepto(ClientA)).GetByIdAsync(OtTenant, ProcA, Ct));
    }

    [Fact]
    public async Task AC1_Detalle_Specific_ListaVacia_FallaCerrado_LanzaFueraDeAlcance()
    {
        var db = Seed();
        await using var ctx = NewContext(db);

        await Fuera(() => Repo(ctx, Specific()).GetByIdAsync(OtTenant, ProcA, Ct));
    }

    // ── AC2 — acciones: ninguna se ejecuta ───────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_Aprobar_Rechazar_Observar_Revocar_FueraDeAlcance_LanzanYNoCambianElEstado()
    {
        var db = Seed();
        await using (var ctx = NewContext(db))
        {
            var repo = Repo(ctx, Excepto(ClientA));

            await Fuera(() => repo.ApproveAsync(OtTenant, ProcA, Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct));
            await Fuera(() => repo.RejectAsync(OtTenant, ProcA, "motivo", Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct));
            await Fuera(() => repo.ObserveAsync(OtTenant, ProcA, "motivo", [], Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct));
            await Fuera(() => repo.RevokeAsync(OtTenant, ProcA, "motivo", Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct));
        }

        await using var verify = NewContext(db);
        (await verify.ProcedureInstances.AsNoTracking().SingleAsync(p => p.Id == ProcA, Ct))
            .Status.Should().Be(TramiteEstado.Entregado, "ninguna acción se ejecutó");
    }

    [Fact]
    public async Task AC2_Placa_Asignar_Liberar_Actualizar_FueraDeAlcance_Lanzan()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, Excepto(ClientA));

        await Fuera(() => repo.AssignPlateAsync(OtTenant, ProcA, "ABC123", Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct));
        await Fuera(() => repo.ReleasePlateAsync(OtTenant, ProcA, "motivo", Actor, OtTransitionSource.OtAdmin, Ct));
        await Fuera(() => repo.UpdatePlateAsync(OtTenant, ProcA, "ABC123", Actor, OtTransitionSource.OtAdmin, Ct));
    }

    // ── AC3 — inexistente / otro organismo / no recibido: sigue siendo 404 (null) ──────────────────

    [Fact]
    public async Task AC3_Inexistente_OtroOrganismoOBorrador_SigueSiendoNull_AunConRestriccion()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, Specific(ClientB));

        (await repo.GetByIdAsync(OtTenant, Guid.NewGuid(), Ct)).Should().BeNull("no existe");
        (await repo.GetByIdAsync(OtTenant, ProcOtherOffice, Ct)).Should().BeNull("es de otro organismo: no se filtra existencia");
        (await repo.GetByIdAsync(OtTenant, ProcDraft, Ct)).Should().BeNull("un borrador no es 'recibido' por el organismo");
        (await repo.ApproveAsync(OtTenant, Guid.NewGuid(), Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct)).Should().BeNull();
    }

    // ── AC4 — en alcance: como hoy ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC4_EnAlcance_RespondeComoHoy_ConYSinRestriccion()
    {
        var db = Seed();
        await using var ctx = NewContext(db);

        (await Repo(ctx, Specific(ClientA)).GetByIdAsync(OtTenant, ProcA, Ct)).Should().NotBeNull();
        (await Repo(ctx, Excepto(ClientB)).GetByIdAsync(OtTenant, ProcA, Ct)).Should().NotBeNull();
        (await Repo(ctx, null).GetByIdAsync(OtTenant, ProcB, Ct)).Should().NotBeNull();
    }

    // ── AC5 — reserva posterior ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC5_ReservaPosterior_LaSiguientePeticionRecibe403()
    {
        var db = Seed();
        var resolver = new MutableRestrictionResolver(OtClientRestriction.ExceptReserved([]));

        await using (var ctx = NewContext(db))
        {
            (await Repo(ctx, resolver).GetByIdAsync(OtTenant, ProcA, Ct)).Should().NotBeNull();
        }

        resolver.Restriction = OtClientRestriction.ExceptReserved([ClientA]); // U2 reservó a C1

        await using var ctx2 = NewContext(db);
        await Fuera(() => Repo(ctx2, resolver).ApproveAsync(OtTenant, ProcA, Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct));
    }

    // ── AC6 — lista/buscador: no confirman existencia ────────────────────────────────────────────

    [Fact]
    public async Task AC6_ListaYSelector_NoMuestranNiConfirmanElFueraDeAlcance()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, Excepto(ClientA));

        var page = await repo.ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct);
        var refs = await repo.ListAccessibleRefsAsync(OtTenant, null, [ProcA, ProcB], cancellationToken: Ct);

        page.Items.Select(i => i.Id).Should().BeEquivalentTo([ProcB]);
        refs.Select(r => r.Id).Should().BeEquivalentTo([ProcB]);
    }

    // ── AC7 — masivas: el lote omite al fuera de alcance; cada acción individual reporta el código ───

    [Fact]
    public async Task AC7_Masiva_ProcesaLosEnAlcance_YReportaLosOtrosConElCodigo()
    {
        var db = Seed();
        var resultados = new List<string>();
        foreach (var id in new[] { ProcA, ProcB })
        {
            await using var ctx = NewContext(db);
            try
            {
                var r = await Repo(ctx, Excepto(ClientA))
                    .ApproveAsync(OtTenant, id, Actor, OtTransitionSource.OtAdmin, cancellationToken: Ct);
                resultados.Add(r is null ? "no_encontrado" : "ok");
            }
            catch (OtProcedureOutOfClientScopeException)
            {
                resultados.Add(OtProcedureOutOfClientScopeException.Code);
            }
        }

        resultados.Should().Equal(OtProcedureOutOfClientScopeException.Code, "ok");
    }

    // ── AC8 — fail-closed del contrato ───────────────────────────────────────────────────────────

    [Fact]
    public async Task AC8_FalloAlLeerElAlcance_NoConcedeAcceso()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var scope = Substitute.For<IOtUserClientScopeResolver>();
        scope.GetRestrictionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<Task<OtClientRestriction?>>(_ => throw new InvalidOperationException("lectura falló"));

        var act = () => Repo(ctx, scope).GetByIdAsync(OtTenant, ProcA, Ct);

        await act.Should().ThrowAsync<InvalidOperationException>("sin restricción resuelta no se responde 200 con datos");
    }

    [Fact]
    public async Task AC8_TipoDeRestriccionDesconocido_FallaCerrado_403()
    {
        var db = Seed();
        await using var ctx = NewContext(db);
        var raro = new FixedRestrictionResolver(new OtClientRestriction((OtClientRestrictionKind)99, [ClientA]));

        await Fuera(() => Repo(ctx, raro).GetByIdAsync(OtTenant, ProcA, Ct));
    }

    // ── Filtro ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Filtro_TraduceLaExcepcionA403ConCodigoYMensaje_SinDatos()
    {
        var filter = new OtProcedureOutOfScopeFilter();
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        http.Response.Body = new MemoryStream();

        var result = await filter.InvokeAsync(
            new DefaultEndpointFilterInvocationContext(http),
            _ => throw new OtProcedureOutOfClientScopeException());
        await result.Should().BeAssignableTo<IResult>().Subject.ExecuteAsync(http);

        http.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        http.Response.Body.Position = 0;
        using var json = JsonDocument.Parse(await new StreamReader(http.Response.Body).ReadToEndAsync(Ct));
        json.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["error", "message"]);
        json.RootElement.GetProperty("error").GetString().Should().Be("OT_PROCEDURE_OUT_OF_SCOPE");
        json.RootElement.GetProperty("message").GetString()
            .Should().Be("No tienes alcance sobre este trámite: el cliente no está en tu asignación.");
    }

    [Fact]
    public async Task Filtro_NoTocaOtrasExcepciones()
    {
        var filter = new OtProcedureOutOfScopeFilter();
        var context = new DefaultEndpointFilterInvocationContext(new DefaultHttpContext());

        (await filter.InvokeAsync(context, _ => ValueTask.FromResult<object?>("ok"))).Should().Be("ok");
        var act = async () => await filter.InvokeAsync(context, _ => throw new InvalidOperationException("otra"));
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // ── AC9 — HTTP real: los sitios representativos del contrato ──────────────────────────────────

    [Theory]
    [InlineData("GET", "/api/v1/admin/ot/client-procedures/{id}")]
    [InlineData("POST", "/api/v1/admin/ot/client-procedures/{id}/approve")]
    [InlineData("GET", "/api/v1/admin/ot/client-procedures/{id}/revocation-requests/active")]
    [InlineData("POST", "/api/v1/admin/plate-ranges/procedures/{id}/assign-plate")]
    public async Task AC9_Http_FueraDeAlcance_403ConCodigoYSinDatosDelTramite(string method, string template)
    {
        var id = Guid.NewGuid();
        _factory.OtRepo.GetByIdAsync(OtTenant, id, null, Arg.Any<CancellationToken>())
            .Returns<Task<OtClientProcedure?>>(_ => throw new OtProcedureOutOfClientScopeException());
        _factory.OtRepo.AssignPlateAsync(OtTenant, id, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns<Task<PlateAssignmentOutcome>>(_ => throw new OtProcedureOutOfClientScopeException());

        var request = new HttpRequestMessage(new HttpMethod(method), template.Replace("{id}", id.ToString()));
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { plate = "ABC123" });
        }

        var response = await ClientFor(Token("ot_admin", OtTenant)).SendAsync(request, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, await response.Content.ReadAsStringAsync(Ct));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("error").GetString().Should().Be("OT_PROCEDURE_OUT_OF_SCOPE");
        json.RootElement.GetProperty("message").GetString()
            .Should().Be("No tienes alcance sobre este trámite: el cliente no está en tu asignación.");
        json.RootElement.EnumerateObject().Should().HaveCount(2, "sin placa, cliente, estado ni otro dato");
    }

    [Fact]
    public async Task AC9_Http_TrackingPdf_ConservaSuContratoPropio_404SinDatos_NoEs500()
    {
        var id = Guid.NewGuid();
        _factory.OtRepo.GetByIdAsync(OtTenant, id, null, Arg.Any<CancellationToken>())
            .Returns<Task<OtClientProcedure?>>(_ => throw new OtProcedureOutOfClientScopeException());

        var response = await ClientFor(Token("ot_admin", OtTenant))
            .GetAsync($"/api/v1/admin/ot/client-procedures/{id}/tracking/pdf", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(Ct))
            .Should().Contain("No puedes descargar el tracking de este trámite: está fuera de tu alcance.");
    }

    [Fact]
    public async Task AC9_Http_Inexistente_404_NoEs403()
    {
        var id = Guid.NewGuid();
        _factory.OtRepo.GetByIdAsync(OtTenant, id, null, Arg.Any<CancellationToken>()).Returns((OtClientProcedure?)null);

        var response = await ClientFor(Token("ot_admin", OtTenant))
            .GetAsync($"/api/v1/admin/ot/client-procedures/{id}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Soporte ──────────────────────────────────────────────────────────────────────────────────

    private HttpClient ClientFor(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Token(string role, Guid tenantId) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", "33333333-3333-3333-3333-333333333333"),
                new Claim("role", role),
                new Claim("tenant_id", tenantId.ToString()),
            ]),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });

    private sealed class MutableRestrictionResolver(OtClientRestriction? restriction) : IOtUserClientScopeResolver
    {
        public OtClientRestriction? Restriction { get; set; } = restriction;

        public Task<OtClientRestriction?> GetRestrictionAsync(Guid transitOfficeId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Restriction);

        public Task<OtClientRestriction?> GetRestrictionForUserAsync(
            Guid userId, Guid transitOfficeId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Restriction);
    }

    private sealed class FixedSingleScopeResolver : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantScope.Single(tenantId));
    }

    public sealed class A5Factory : WebApplicationFactory<Program>
    {
        public IOtClientProcedureRepository OtRepo { get; private set; } = null!;

        public A5Factory() => Reset();

        public void Reset() => OtRepo = Substitute.For<IOtClientProcedureRepository>();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IOtClientProcedureRepository>();
                services.AddScoped(_ => OtRepo);
                services.AddScoped<ITenantScopeResolver>(_ => new FixedSingleScopeResolver());
                services.RemoveAll<IProductAccessStore>();
                services.AddScoped(_ =>
                {
                    var store = Substitute.For<IProductAccessStore>();
                    store.GetTenantChainAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                        .Returns(ci => (IReadOnlyList<Guid>)[ci.ArgAt<Guid>(0)]);
                    store.GetTenantsWithProductEnabledAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                        .Returns(ci => (IReadOnlySet<Guid>)ci.ArgAt<IReadOnlyList<Guid>>(0).ToHashSet());
                    return store;
                });
            });
        }
    }

    /// <summary>
    /// OT (organismo Office) con dos clientes con un trámite entregado cada uno (A, B), más un trámite entregado de OTRO
    /// organismo y un borrador del cliente A (no recibido).
    /// </summary>
    private static string Seed()
    {
        var db = Guid.NewGuid().ToString();
        using var ctx = NewContext(db);
        var now = DateTimeOffset.UtcNow;

        ctx.TransitOfficeProfiles.Add(new TransitOfficeProfile
        {
            Id = Guid.NewGuid(), TenantId = OtTenant, TransitOfficeId = Office, OperationMode = "dashboard", CreatedAt = now,
        });
        ctx.ProcedureTypes.Add(new ProcedureType
        {
            Id = ProcType, Code = "matricula_inicial", Name = "Matrícula inicial", Family = "MATRICULAS", IsActive = true,
            PublicationStatus = PublicationStatus.Published, CreatedAt = now,
        });

        foreach (var (id, code, nit) in new[] { (ClientA, "cli-a", "900000021"), (ClientB, "cli-b", "900000022") })
        {
            ctx.Tenants.Add(new Tenant
            {
                Id = id, Code = code, LegalName = $"Compañía {code}", TaxId = nit, TenantType = "client", CreatedAt = now,
            });
            ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = id, TransitOfficeId = Office, IsEnabled = true, CreatedAt = now,
            });
        }

        ProcedureInstance Proc(Guid id, Guid tenant, string reference, string status, Guid office) => new()
        {
            Id = id, TenantId = tenant, ProcedureTypeId = ProcType, ReferenceNumber = reference, Status = status,
            TransitOfficeId = office, CreatedByUserId = Guid.NewGuid(), CreatedAt = now,
        };

        ctx.ProcedureInstances.AddRange(
            Proc(ProcA, ClientA, "R-A", TramiteEstado.Entregado, Office),
            Proc(ProcB, ClientB, "R-B", TramiteEstado.Entregado, Office),
            Proc(ProcOtherOffice, ClientA, "R-X", TramiteEstado.Entregado, OtherOffice),
            Proc(ProcDraft, ClientA, "R-D", TramiteEstado.Borrador, Office));

        ctx.SaveChanges();
        return db;
    }

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(dbName).Options);
}

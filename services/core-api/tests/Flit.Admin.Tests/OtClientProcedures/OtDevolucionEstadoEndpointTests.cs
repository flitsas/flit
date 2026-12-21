using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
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

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>
/// HU #15121 (Épica #15118) — la devolución de estado la radica el organismo de tránsito sobre un trámite de OTRO tenant
/// (el cliente). Antes respondía 404 porque <c>TenantEnforcementMiddleware</c> pisaba <c>X-Tenant-Id</c> con el del OT, y
/// la empresa dueña sí podía radicarla. Host HTTP real con EF InMemory y repositorios reales; RUNT y aviso son dobles.
/// </summary>
public sealed class OtDevolucionEstadoEndpointTests : IClassFixture<OtDevolucionEstadoEndpointTests.Anfitrion>
{
    private static readonly Guid OtTenant = Guid.Parse("15121000-0000-4000-8000-000000000001");
    private static readonly Guid ClientTenant = Guid.Parse("15121000-0000-4000-8000-0000000000a1");
    private static readonly Guid Office = Guid.Parse("15121000-0000-4000-8000-0000000000e1");
    private static readonly Guid OtherOffice = Guid.Parse("15121000-0000-4000-8000-0000000000e2");
    private static readonly Guid ProcType = Guid.Parse("15121000-0000-4000-8000-0000000000f1");
    private static readonly Guid Proc = Guid.Parse("15121000-0000-4000-8000-00000000aa01");
    private static readonly Guid ProcOtherOffice = Guid.Parse("15121000-0000-4000-8000-00000000dd04");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Anfitrion _host;

    public OtDevolucionEstadoEndpointTests(Anfitrion host)
    {
        _host = host;
        _host.Reset();
    }

    [Theory]
    [InlineData(TramiteEstado.Aprobado)]
    [InlineData(TramiteEstado.Asignado)]
    public async Task Organismo_SobreTramiteDeOtroTenant_201_YLaSolicitudQuedaEnElTenantDelCliente(string estado)
    {
        _host.Reset(estado);

        var response = await PostAsync(Proc, "ot_admin", OtTenant);

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        response.Headers.Location!.ToString().Should().Be($"/api/v1/tramites/instances/{Proc}/devolucion-estado");

        await using var db = _host.NewContext();
        var request = await db.ProcedureReturnRequests.SingleAsync(Ct);
        request.TenantId.Should().Be(ClientTenant);
        request.ProcedureInstanceId.Should().Be(Proc);
        request.OriginState.Should().Be(estado);
        request.RequesterObservations.Should().Be("se radicó con un dato errado");
        request.RequestedByName.Should().Be("Funcionario OT");
        (await db.ProcedureInstanceEvents.SingleAsync(e => e.Tipo == SubmitReturnRequestHandler.EventoTipo, Ct))
            .TenantId.Should().Be(ClientTenant);
        await _host.Notifier.Received(1).NotifyCreatedAsync(
            Arg.Is<ReturnRequestCreatedEvent>(e => e.TenantId == ClientTenant), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SinNombreEnElToken_NoGuardaElCorreo()
    {
        var response = await PostAsync(Proc, "ot_admin", OtTenant, name: null);

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        await using var db = _host.NewContext();
        (await db.ProcedureReturnRequests.SingleAsync(Ct)).RequestedByName.Should().Be("Usuario del organismo");
    }

    [Fact]
    public async Task SegundaSolicitud_409ConElCodigoComoTitle()
    {
        (await PostAsync(Proc, "ot_admin", OtTenant)).StatusCode.Should().Be(HttpStatusCode.Created);

        var response = await PostAsync(Proc, "ot_admin", OtTenant);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, SubmitReturnRequestHandler.SolicitudYaExiste);
    }

    [Theory]
    [InlineData(RuntCheckOutcome.AlreadyRegistered, HttpStatusCode.Conflict, SubmitReturnRequestHandler.RuntYaConfirmado)]
    [InlineData(RuntCheckOutcome.Error, HttpStatusCode.ServiceUnavailable, SubmitReturnRequestHandler.ConsultaRuntFallida)]
    [InlineData(RuntCheckOutcome.IncompleteData, HttpStatusCode.UnprocessableEntity, SubmitReturnRequestHandler.RuntDatosIncompletos)]
    public async Task ResultadoRunt_ConservaElCodigoHttp_YNoGuardaNada(RuntCheckOutcome outcome, HttpStatusCode status, string code)
    {
        _host.Runt.CheckAsync(Arg.Any<ProcedureInstance>(), Arg.Any<CancellationToken>()).Returns(outcome);

        var response = await PostAsync(Proc, "ot_admin", OtTenant);

        await AssertProblemAsync(response, status, code);
        await using var db = _host.NewContext();
        (await db.ProcedureReturnRequests.AnyAsync(Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task SinObservaciones_422()
    {
        var response = await PostAsync(Proc, "ot_admin", OtTenant, observaciones: " ");

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, SubmitReturnRequestHandler.ObservacionesRequeridas);
    }

    [Fact]
    public async Task TramiteDeOtroOrganismo_404ProblemDetails()
    {
        var response = await PostAsync(ProcOtherOffice, "ot_admin", OtTenant);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Not Found");
    }

    [Fact]
    public async Task EmpresaDuena_NoPuedeRadicar_NiEnLaRutaAntiguaNiEnLaDelOrganismo()
    {
        var client = ClientFor("AdminCompany", ClientTenant);

        var old = await client.PostAsJsonAsync(
            $"/api/v1/tramites/instances/{Proc}/devolucion-estado", new { observaciones = "x" }, Ct);
        var ot = await PostAsync(Proc, "AdminCompany", ClientTenant);

        // La ruta antigua conserva solo el GET: el POST ya no está registrado.
        old.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        ot.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await using var db = _host.NewContext();
        (await db.ProcedureReturnRequests.AnyAsync(Ct)).Should().BeFalse();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string title)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(status, body);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("title").GetString().Should().Be(title);
    }

    private Task<HttpResponseMessage> PostAsync(
        Guid procedureId, string role, Guid tenantId, string observaciones = "se radicó con un dato errado",
        string? name = "Funcionario OT") =>
        ClientFor(role, tenantId, name).PostAsJsonAsync(
            $"/api/v1/admin/ot/client-procedures/{procedureId}/devolucion-estado", new { observaciones }, Ct);

    private HttpClient ClientFor(string role, Guid tenantId, string? name = "Funcionario OT")
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", "33333333-3333-3333-3333-333333333333"),
                name is null ? new Claim("email", "funcionario@organismo.test") : new Claim("name", name),
                new Claim("role", role),
                new Claim("role_code", role),
                new Claim("tenant_id", tenantId.ToString()),
            ]),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
        var client = _host.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private sealed class SingleScopeResolver : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantScope.Single(tenantId));
    }

    public sealed class Anfitrion : HostPorClase
    {
        private string _database = string.Empty;

        public IRuntReturnRequestChecker Runt { get; private set; } = null!;

        public IReturnRequestNotifier Notifier { get; private set; } = null!;

        /// <summary>Base y dobles nuevos para cada prueba; el host se comparte.</summary>
        public void Reset(string estado = TramiteEstado.Aprobado)
        {
            _database = Guid.NewGuid().ToString();
            Runt = Substitute.For<IRuntReturnRequestChecker>();
            Runt.CheckAsync(Arg.Any<ProcedureInstance>(), Arg.Any<CancellationToken>())
                .Returns(RuntCheckOutcome.NotRegistered);
            Notifier = Substitute.For<IReturnRequestNotifier>();
            Seed(estado);
        }

        public FlitDbContext NewContext() =>
            new(new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(_database).Options);

        protected override WebApplicationFactory<Program> Configurar(WebApplicationFactory<Program> factory) =>
            factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<FlitDbContext>();
                services.AddScoped(_ => NewContext());
                services.AddScoped<ITenantScopeResolver>(_ => new SingleScopeResolver());
                services.AddScoped(_ => Runt);
                services.AddScoped(_ => Notifier);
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
            }));

        private void Seed(string estado)
        {
            using var db = NewContext();
            var now = DateTimeOffset.UtcNow;

            db.TransitOfficeProfiles.Add(new TransitOfficeProfile
            {
                Id = Guid.NewGuid(),
                TenantId = OtTenant,
                TransitOfficeId = Office,
                OperationMode = "dashboard",
                CreatedAt = now,
            });
            db.ProcedureTypes.Add(new ProcedureType
            {
                Id = ProcType,
                Code = "matricula_inicial",
                Name = "Matrícula inicial",
                Family = "MATRICULAS",
                IsActive = true,
                PublicationStatus = PublicationStatus.Published,
                CreatedAt = now,
            });
            db.Tenants.Add(new Tenant
            {
                Id = ClientTenant,
                Code = "cli",
                LegalName = "Compañía cliente",
                TaxId = "900000031",
                TenantType = "client",
                CreatedAt = now,
            });
            db.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(),
                TenantId = ClientTenant,
                TransitOfficeId = Office,
                IsEnabled = true,
                CreatedAt = now,
            });

            foreach (var (id, reference, office) in new[] { (Proc, "R-1", Office), (ProcOtherOffice, "R-2", OtherOffice) })
            {
                db.ProcedureInstances.Add(new ProcedureInstance
                {
                    Id = id,
                    TenantId = ClientTenant,
                    ProcedureTypeId = ProcType,
                    ReferenceNumber = reference,
                    Status = estado,
                    TransitOfficeId = office,
                    CreatedByUserId = Guid.NewGuid(),
                    CreatedAt = now,
                });
            }

            db.SaveChanges();
        }
    }
}

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>Bug #15224 (K-10/A-09) — <c>biometric/simulate</c> por HTTP real con el proveedor configurado en Kyverum.</summary>
[Trait("Bug", "15224")]
public sealed class Bug15224SimulateKyverumHttpTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task Bug15224_K10_SimularConProveedorKyverum_SeRechazaYNoAprueba()
    {
        var (tenant, user, instance, validation) = await SeedAsync();
        Environment.SetEnvironmentVariable("ConnectionStrings__Core", Fixture.ConnectionString);
        Environment.SetEnvironmentVariable("Database__AutoMigrate", "false");
        Environment.SetEnvironmentVariable("Smtp__Host", string.Empty);
        // Nada de servicios externos: cualquier destino configurado apunta a un puerto local cerrado.
        Environment.SetEnvironmentVariable("FileManager__BaseUrl", "http://127.0.0.1:1/");
        Environment.SetEnvironmentVariable("Kyverum__BaseUrl", "http://127.0.0.1:1/");

        await using var baseFactory = new WebApplicationFactory<Program>();
        await using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<BiometricsProviderOptions>();
            s.AddSingleton(new BiometricsProviderOptions { Provider = BiometricProviders.Kyverum });
        }));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(tenant, user));
        client.DefaultRequestHeaders.Add("X-Tenant-Id", tenant.ToString());
        factory.Services.GetRequiredService<BiometricsProviderOptions>().Provider.Should().Be(BiometricProviders.Kyverum);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/tramites/instances/{instance}/biometric/simulate", new { parte = "comprador" }, Ct);

        var body = await response.Content.ReadAsStringAsync(Ct);
        await using var db = NewContext();
        var v = await db.ProcedureInstanceBiometricValidations.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == validation, Ct);
        ((int)response.StatusCode).Should().BeInRange(400, 499, "con Kyverum no se puede simular; respuesta: {0}", body);
        v.Status.Should().Be(BiometricEstados.EnProceso);
    }

    private static string Token(Guid tenant, Guid user) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
            [new Claim("sub", user.ToString()), new Claim("role", "AdminCompany"), new Claim("tenant_id", tenant.ToString())]),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });

    private async Task<(Guid Tenant, Guid User, Guid Instance, Guid Validation)> SeedAsync()
    {
        await using var ctx = NewContext();
        var tenant = TenantSeed.Lone();
        ctx.Tenants.Add(tenant);
        await ctx.SaveChangesAsync(Ct);
        var user = new User
        {
            Id = Guid.NewGuid(), Email = "it-15224@flit.test", DisplayName = "B15224", Status = "active",
            HomeTenantId = tenant.Id, CreatedAt = DateTimeOffset.UtcNow,
        };
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync(Ct);
        var typeId = await ctx.ProcedureTypes.AsNoTracking()
            .Where(t => t.Code == TramiteTipologiaCatalog.CodigoTraspasoStandard).Select(t => t.Id).SingleAsync(Ct);
        var buyer = await ctx.ProcedureEntities.AsNoTracking().Where(e => e.Code == "BUYER").Select(e => e.Id).SingleAsync(Ct);
        var instance = new ProcedureInstance
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, ProcedureTypeId = typeId, CreatedByUserId = user.Id,
            Status = TramiteEstado.Borrador, CreatedAt = DateTimeOffset.UtcNow,
        };
        ctx.ProcedureInstances.Add(instance);
        await ctx.SaveChangesAsync(Ct);
        ctx.ProcedureInstanceActors.Add(new ProcedureInstanceActor
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, ProcedureInstanceId = instance.Id, ProcedureEntityId = buyer,
            ActorType = "comprador", DocumentType = "CC", DocumentNumber = "15224", PersonType = "natural",
            FullName = "Comprador B15224", Metadata = "{}", Ordinal = 1, CreatedAt = DateTimeOffset.UtcNow,
        });
        var validation = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, ProcedureInstanceId = instance.Id, PartyRole = "comprador",
            Name = "Comprador B15224", DocumentType = "CC", DocumentNumber = "15224", Email = "c@flit.test",
            Status = BiometricEstados.EnProceso, Provider = BiometricProviders.Kyverum, KyverumVerificationId = "kyv_15224_sim",
            TokenHash = Guid.NewGuid().ToString("N"), ExpiresAt = DateTimeOffset.UtcNow.AddDays(1), CreatedAt = DateTimeOffset.UtcNow,
        };
        ctx.ProcedureInstanceBiometricValidations.Add(validation);
        await ctx.SaveChangesAsync(Ct);
        return (tenant.Id, user.Id, instance.Id, validation.Id);
    }
}

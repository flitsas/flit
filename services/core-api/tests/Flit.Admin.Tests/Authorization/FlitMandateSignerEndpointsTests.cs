using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Tramites.Domain.Entities;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.Authorization;

/// <summary>HU #15258 — Mandatario de FLIT sobre PostgreSQL real: permisos, códigos HTTP, unicidad y DDL 227.</summary>
public sealed class FlitMandateSignerEndpointsTests(WebApplicationFactory<Program> factory)
    : MandateSignerEndpointsTestBase(factory)
{
    private const string Url = "/api/v1/admin/mandate-signers/flit";

    private readonly string _document = $"9{Random.Shared.Next(10000000, 99999999)}";

    /// <summary>Las validaciones lanzadas apuntan a la ficha (FK): se borran antes que el mandatario.</summary>
    public override void Dispose()
    {
        using (var db = NewDb())
        {
            db.FlitMandataryAssignments.Where(a => _signerIds.Contains(a.MandateSignerId)).ExecuteDelete();
            db.ProcedureInstanceBiometricValidations
                .Where(v => v.MandateSignerId != null && _signerIds.Contains(v.MandateSignerId.Value))
                .ExecuteDelete();
        }

        base.Dispose();
        GC.SuppressFinalize(this);
    }

    private object Ana() => new
    {
        fullName = "Ana Alba",
        documentType = "CC",
        documentNumber = _document,
        email = "ana.alba@ejemplo.test",
    };

    /// <summary>La compañía Plataforma de la base (o una sembrada si el ambiente de pruebas no la tiene).</summary>
    private async Task EnsurePlatformAsync()
    {
        await using var db = NewDb();
        if (await db.Tenants.AnyAsync(t => t.TenantType == "FLIT" && t.IsActive, Ct))
        {
            return;
        }

        db.Tenants.Add(new Tenant
        {
            Id = Guid.NewGuid(), Code = $"H15258-{Guid.NewGuid():N}"[..20], LegalName = "Plataforma HU15258",
            TaxId = TestNit.Unique(), TenantType = "FLIT", IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);
    }

    private async Task<Guid> CreateAnaAsync()
    {
        await EnsurePlatformAsync();
        AuthenticateSuperAdmin();
        var response = await _client.PostAsJsonAsync(Url, Ana(), Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data");
        data.GetProperty("isFlit").GetBoolean().Should().BeTrue();
        data.GetProperty("identityStatus").GetString().Should().Be("none");
        data.TryGetProperty("transitOfficeId", out _).Should().BeFalse();
        var id = data.GetProperty("id").GetGuid();
        _signerIds.Add(id);
        return id;
    }

    [Fact]
    public async Task El_super_admin_crea_la_ficha_sin_organismo_con_auditoria()
    {
        var id = await CreateAnaAsync();

        await using var db = NewDb();
        var row = await db.MandateSigners.AsNoTracking().SingleAsync(s => s.Id == id, Ct);
        row.IsFlit.Should().BeTrue();
        row.TransitOfficeId.Should().BeNull();
        var audit = await db.TenantConfigAuditLogs.AsNoTracking()
            .SingleAsync(a => a.ChangedBy == _superAdminUser && a.FieldName == "created", Ct);
        audit.NewValue.Should().Contain(id.ToString());

        (await ListAsync(Url)).EnumerateArray().Should().Contain(e => e.GetProperty("id").GetGuid() == id);
        (await ListAsync($"/api/v1/admin/transit-offices/{_officeA}/mandate-signers"))
            .EnumerateArray().Should().NotContain(e => e.GetProperty("id").GetGuid() == id);
        (await _client.PostAsync(Hub(id, "/inactivate"), null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("compania")]
    [InlineData("organismo")]
    public async Task Otros_perfiles_reciben_403_y_no_cambia_nada(string perfil)
    {
        var id = await CreateAnaAsync();
        if (perfil == "compania")
        {
            AuthenticateCompanyA();
        }
        else
        {
            AuthenticateOt();
        }

        var create = await _client.PostAsJsonAsync(Url, Ana(), Ct);
        var edit = await _client.PutAsJsonAsync($"{Url}/{id}", Ana(), Ct);
        var inactivate = await _client.PostAsync($"{Url}/{id}/inactivate", null, Ct);

        new[] { create.StatusCode, edit.StatusCode, inactivate.StatusCode }
            .Should().AllBeEquivalentTo(HttpStatusCode.Forbidden);
        await using var db = NewDb();
        var row = await db.MandateSigners.AsNoTracking()
            .SingleAsync(s => s.IsFlit && s.DocumentNumber == _document, Ct);
        row.IsActive.Should().BeTrue();
        row.UpdatedAt.Should().BeNull();
    }

    [Fact]
    public async Task Persona_juridica_responde_422_y_no_crea()
    {
        await EnsurePlatformAsync();
        AuthenticateSuperAdmin();

        var response = await _client.PostAsJsonAsync(
            Url,
            new { fullName = "Ana Alba", documentNumber = _document, email = "ana.alba@ejemplo.test", signerModel = "juridica" },
            Ct);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("signerModel");
        await using var db = NewDb();
        (await db.MandateSigners.AnyAsync(s => s.DocumentNumber == _document, Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task La_misma_identificacion_responde_409()
    {
        var id = await CreateAnaAsync();

        var response = await _client.PostAsJsonAsync(Url, Ana(), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await using var db = NewDb();
        (await db.MandateSigners.AsNoTracking().Where(s => s.DocumentNumber == _document).Select(s => s.Id)
            .ToListAsync(Ct)).Should().Equal(id);
    }

    private async Task<JsonElement> FichaAsync(Guid id) =>
        (await (await _client.GetAsync($"{Url}/{id}", Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data");

    private Task<HttpResponseMessage> ResendAsync(Guid id) =>
        _client.PostAsync($"{Url}/{id}/identity-validation/resend", null, Ct);

    private async Task<List<ProcedureInstanceBiometricValidation>> ValidacionesAsync(Guid id)
    {
        await using var db = NewDb();
        return await db.ProcedureInstanceBiometricValidations.AsNoTracking()
            .Where(v => v.MandateSignerId == id).ToListAsync(Ct);
    }

    /// <summary>Asignaciones puestas a mano (HU #15263).</summary>
    private async Task LinkAsync(Guid signerId, params Guid[] companies)
    {
        await using var db = NewDb();
        foreach (var company in companies)
        {
            db.FlitMandataryAssignments.Add(new FlitMandataryAssignment
            {
                Id = Guid.NewGuid(), CompanyTenantId = company, MandateSignerId = signerId, IsActive = true,
                AssignedAt = DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Reenviar_lanza_un_solo_enlace_en_la_Plataforma_devuelve_las_companias_y_queda_en_curso()
    {
        var id = await CreateAnaAsync();
        await LinkAsync(id, _companyA, _companyB, _head);

        var response = await ResendAsync(id);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("identityStatus").GetString().Should().Be("pending");
        body.GetProperty("companies").EnumerateArray().Should().HaveCount(3);
        var validation = (await ValidacionesAsync(id)).Should().ContainSingle().Which;
        await using var db = NewDb();
        (await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == validation.TenantId, Ct)).TenantType.Should().Be("FLIT");

        // Asociar otra compañía no envía otro enlace ni cambia el estado.
        await LinkAsync(id, _child);
        (await ValidacionesAsync(id)).Should().ContainSingle();
        (await FichaAsync(id)).GetProperty("identityStatus").GetString().Should().Be("pending");
    }

    [Fact]
    public async Task Aprobada_vale_y_bloquea_el_reenvio_hasta_que_vence()
    {
        var id = await CreateAnaAsync();
        (await ResendAsync(id)).StatusCode.Should().Be(HttpStatusCode.OK);
        await using var db = NewDb();
        await db.ProcedureInstanceBiometricValidations.Where(v => v.MandateSignerId == id).ExecuteUpdateAsync(
            u => u.SetProperty(v => v.Status, BiometricEstados.Aprobado)
                .SetProperty(v => v.ValidatedAt, DateTimeOffset.UtcNow),
            Ct);
        await LinkAsync(id, _companyA);

        (await FichaAsync(id)).GetProperty("identityStatus").GetString().Should().Be("valid");
        var conflict = await ResendAsync(id);
        conflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await conflict.Content.ReadAsStringAsync(Ct)).Should().Contain("identidad_ya_aprobada");
        (await ValidacionesAsync(id)).Should().ContainSingle();

        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2);
        await db.MandateSigners.Where(s => s.Id == id).ExecuteUpdateAsync(
            u => u.SetProperty(s => s.ValidityKind, "range")
                .SetProperty(s => s.ValidFrom, (DateOnly?)yesterday.AddDays(-30))
                .SetProperty(s => s.ValidTo, (DateOnly?)yesterday),
            Ct);
        (await FichaAsync(id)).GetProperty("identityStatus").GetString().Should().Be("identity_expired");
        (await ResendAsync(id)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("compania")]
    [InlineData("organismo")]
    public async Task Otros_perfiles_no_reenvian(string perfil)
    {
        var id = await CreateAnaAsync();
        await LinkAsync(id, _companyA);
        if (perfil == "compania")
        {
            AuthenticateCompanyA();
        }
        else
        {
            AuthenticateOt();
        }

        (await ResendAsync(id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var porSuRuta = perfil == "compania"
            ? Company(_companyA, id, "/identity-validation/resend")
            : Hub(id, "/identity-validation/resend");
        (await _client.PostAsync(porSuRuta, null, Ct)).StatusCode
            .Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        // Ni el Super Admin lo reenvía por las rutas de compañía u organismo: solo por la de FLIT.
        AuthenticateSuperAdmin();
        (await _client.PostAsync(porSuRuta, null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ValidacionesAsync(id)).Should().BeEmpty();
    }

    [Fact]
    public async Task El_DDL_227_se_aplica_dos_veces_y_no_altera_los_mandatarios_existentes()
    {
        var existing = await SeedSignerAsync("Beto", [(_companyA, "organismo")]);
        var sql = EmbeddedDdl.LoadUp("227-HU15258-mandatario-flit.sql");
        await using var db = NewDb();

        await db.Database.ExecuteSqlRawAsync(sql, Ct);
        await db.Database.ExecuteSqlRawAsync(sql, Ct);

        var row = await db.MandateSigners.AsNoTracking().SingleAsync(s => s.Id == existing, Ct);
        row.IsFlit.Should().BeFalse();
        row.TransitOfficeId.Should().Be(_officeA);
        row.SignerModel.Should().Be("juridica");
        await AssertSignerUntouchedAsync(existing);

        // El nulo solo vale para el de FLIT.
        var sinOrganismo = () => db.MandateSigners.Where(s => s.Id == existing)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.TransitOfficeId, (Guid?)null), Ct);
        (await sinOrganismo.Should().ThrowAsync<Npgsql.PostgresException>())
            .Which.ConstraintName.Should().Be("ck_mandate_signers_flit_office");
    }
}

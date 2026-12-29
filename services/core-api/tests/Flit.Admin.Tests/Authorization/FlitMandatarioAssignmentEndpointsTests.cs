using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Microsoft.Extensions.DependencyInjection;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.Authorization;

/// <summary>HU #15263 — compañías del Mandatario de FLIT sobre PostgreSQL real: vista previa, 409, auditoría y DDL 228.</summary>
public sealed class FlitMandatarioAssignmentEndpointsTests(WebApplicationFactory<Program> factory)
    : MandateSignerEndpointsTestBase(factory)
{
    private const string Url = "/api/v1/admin/mandate-signers/flit";

    private readonly List<Guid> _flitIds = [];

    private readonly WebApplicationFactory<Program> _app = factory;

    private AsyncServiceScope CreateScope() => _app.Services.CreateAsyncScope();

    public override void Dispose()
    {
        using (var db = NewDb())
        {
            db.FlitMandataryAssignments.Where(a => _flitIds.Contains(a.MandateSignerId)).ExecuteDelete();
            db.ProcedureInstanceBiometricValidations
                .Where(v => v.MandateSignerId != null && _flitIds.Contains(v.MandateSignerId.Value))
                .ExecuteDelete();
        }

        base.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<Guid> CreateFlitAsync(string name, bool approved)
    {
        await using var db = NewDb();
        if (!await db.Tenants.AnyAsync(t => t.TenantType == "FLIT" && t.IsActive, Ct))
        {
            db.Tenants.Add(new Tenant
            {
                Id = Guid.NewGuid(), Code = $"H15263-{Guid.NewGuid():N}"[..20], LegalName = "Plataforma HU15263",
                TaxId = TestNit.Unique(), TenantType = "FLIT", IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }

        AuthenticateSuperAdmin();
        var response = await _client.PostAsJsonAsync(
            Url,
            new
            {
                fullName = name, documentType = "CC",
                documentNumber = $"9{Random.Shared.Next(10000000, 99999999)}", email = "flit@ejemplo.test",
            },
            Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data").GetProperty("id").GetGuid();
        _signerIds.Add(id);
        _flitIds.Add(id);

        if (approved)
        {
            (await _client.PostAsync($"{Url}/{id}/identity-validation/resend", null, Ct))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            await db.ProcedureInstanceBiometricValidations.Where(v => v.MandateSignerId == id).ExecuteUpdateAsync(
                u => u.SetProperty(v => v.Status, BiometricEstados.Aprobado)
                    .SetProperty(v => v.ValidatedAt, DateTimeOffset.UtcNow),
                Ct);
        }

        return id;
    }

    private static string Assignment(Guid signer, Guid company, string suffix = "") =>
        $"{Url}/{signer}/assignments/{company}{suffix}";

    private async Task<JsonElement> PreviewAsync(Guid signer, Guid company, string operation = "assign")
    {
        var response = await _client.GetAsync(Assignment(signer, company, $"/preview?operation={operation}"), Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data");
    }

    private Task<HttpResponseMessage> PutAsync(Guid signer, Guid company, JsonElement preview) =>
        _client.PutAsJsonAsync(
            Assignment(signer, company),
            new { previewFingerprint = preview.GetProperty("fingerprint").GetString() },
            Ct);

    private async Task<List<FlitMandataryAssignment>> RowsAsync(Guid company)
    {
        await using var db = NewDb();
        return await db.FlitMandataryAssignments.AsNoTracking().Where(a => a.CompanyTenantId == company).ToListAsync(Ct);
    }

    private static JsonElement Office(JsonElement preview) => preview.GetProperty("offices").EnumerateArray().Single();

    private static string? Name(JsonElement office, string key) => office.GetProperty(key).GetProperty("fullName").GetString();

    [Fact]
    public async Task La_vista_previa_dice_quien_firma_hoy_y_quien_firmara_sin_modificar_nada()
    {
        await SeedGrantAsync(_companyA);
        await SeedSignerAsync("Bruno Prueba", [(_companyA, "organismo")]);
        var ana = await CreateFlitAsync("Ana Alba", approved: true);

        var preview = await PreviewAsync(ana, _companyA);

        preview.GetProperty("operation").GetString().Should().Be("assign");
        preview.GetProperty("identityApproved").GetBoolean().Should().BeTrue();
        var office = Office(preview);
        office.GetProperty("replaced").GetBoolean().Should().BeTrue();
        Name(office, "current").Should().Be("Bruno Prueba");
        Name(office, "next").Should().Be("Ana Alba");
        (await RowsAsync(_companyA)).Should().BeEmpty();
    }

    [Fact]
    public async Task Sin_validacion_aprobada_sigue_firmando_el_anterior()
    {
        await SeedGrantAsync(_companyA);
        await SeedSignerAsync("Bruno Prueba", [(_companyA, "organismo")]);
        var ana = await CreateFlitAsync("Ana Alba", approved: false);

        var preview = await PreviewAsync(ana, _companyA);

        preview.GetProperty("identityApproved").GetBoolean().Should().BeFalse();
        Name(Office(preview), "next").Should().Be("Bruno Prueba");
    }

    /// <summary>Épica #15144: identificarse en un trámite como comprador o vendedor no aprueba al mandatario.</summary>
    [Theory]
    [InlineData("comprador")]
    [InlineData("vendedor")]
    public async Task La_identidad_aprobada_como_parte_de_un_tramite_no_aprueba_al_mandatario(string parte)
    {
        await SeedGrantAsync(_companyA);
        await SeedSignerAsync("Bruno Prueba", [(_companyA, "organismo")]);
        var ana = await CreateFlitAsync("Ana Alba", approved: false);

        await using var db = NewDb();
        var ficha = await db.MandateSigners.AsNoTracking().SingleAsync(s => s.Id == ana, Ct);
        var platform = await db.Tenants.AsNoTracking()
            .Where(t => t.TenantType == "FLIT" && t.IsActive).Select(t => t.Id).FirstAsync(Ct);
        // En la compañía asociada y en la Plataforma (donde vive la validación propia del Mandatario de FLIT).
        var ajenas = new[] { _companyA, platform }.Select(tenant => new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(), TenantId = tenant, PartyRole = parte, Name = ficha.FullName,
            PortalSolicitudRef = $"EPICA15144-{Guid.NewGuid():N}"[..30], PortalParte = parte,
            DocumentType = ficha.DocumentType!, DocumentNumber = ficha.DocumentNumber!,
            Email = "flit@ejemplo.test", RegisteredEmail = "flit@ejemplo.test",
            Status = BiometricEstados.Aprobado, TokenHash = Guid.NewGuid().ToString("N"),
            ValidatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
            CreatedAt = DateTimeOffset.UtcNow,
        }).ToList();
        db.ProcedureInstanceBiometricValidations.AddRange(ajenas);
        await db.SaveChangesAsync(Ct);

        try
        {
            AuthenticateSuperAdmin();
            var data = (await _client.GetFromJsonAsync<JsonElement>($"{Url}/{ana}", Ct)).GetProperty("data");
            data.GetProperty("identityStatus").GetString().Should().Be("none");

            var preview = await PreviewAsync(ana, _companyA);
            preview.GetProperty("identityApproved").GetBoolean().Should().BeFalse();
            Name(Office(preview), "next").Should().Be("Bruno Prueba");

            // Sigue pendiente de SU validación: el enlace propio se puede enviar.
            (await _client.PostAsync($"{Url}/{ana}/identity-validation/resend", null, Ct))
                .StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            var ids = ajenas.Select(v => v.Id).ToList();
            await db.ProcedureInstanceBiometricValidations.Where(v => ids.Contains(v.Id)).ExecuteDeleteAsync(Ct);
        }
    }

    [Fact]
    public async Task El_mandato_institucional_no_se_reemplaza()
    {
        await SeedGrantAsync(_companyA);
        await using (var db = NewDb())
        {
            db.CompanyOtMandateRules.Add(new CompanyOtMandateRuleEntity
            {
                Id = Guid.NewGuid(), CompanyTenantId = _companyA, TransitOfficeId = _officeA,
                AssignmentMode = "institutional", CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }

        var ana = await CreateFlitAsync("Ana Alba", approved: true);

        var office = Office(await PreviewAsync(ana, _companyA));

        office.GetProperty("replaced").GetBoolean().Should().BeFalse();
        office.GetProperty("next").GetProperty("status").GetString().Should().Be("not_applicable");
    }

    [Fact]
    public async Task Asignar_reemplazar_y_quitar_deja_una_activa_auditada_y_conserva_la_configuracion_anterior()
    {
        await SeedGrantAsync(_companyA);
        var bruno = await SeedSignerAsync("Bruno Prueba", [(_companyA, "organismo")]);
        var ana = await CreateFlitAsync("Ana Alba", approved: true);
        var carla = await CreateFlitAsync("Carla Ensayo", approved: true);

        (await PutAsync(ana, _companyA, await PreviewAsync(ana, _companyA))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync($"{Url}/{ana}/assignments")).EnumerateArray().Should().ContainSingle();
        (await RowsAsync(_child)).Should().BeEmpty("las hijas no heredan");

        var replace = await PreviewAsync(carla, _companyA);
        replace.GetProperty("operation").GetString().Should().Be("replace");
        replace.GetProperty("warning").GetString().Should().Contain("Ana Alba").And.Contain("Carla Ensayo");
        Name(Office(replace), "current").Should().Be("Ana Alba");
        (await PutAsync(carla, _companyA, replace)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await RowsAsync(_companyA)).Where(r => r.IsActive).Should().ContainSingle().Which.MandateSignerId.Should().Be(carla);

        var remove = await PreviewAsync(carla, _companyA, "remove");
        Name(Office(remove), "next").Should().Be("Bruno Prueba");
        var fingerprint = remove.GetProperty("fingerprint").GetString();
        (await _client.DeleteAsync(Assignment(carla, _companyA, $"?previewFingerprint={fingerprint}"), Ct))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await RowsAsync(_companyA)).Should().HaveCount(2).And.OnlyContain(r => !r.IsActive && r.RemovedBy == _superAdminUser);
        await AssertSignerUntouchedAsync(bruno);
        await using var db = NewDb();
        var audit = await db.TenantConfigAuditLogs.AsNoTracking()
            .Where(a => a.TenantId == _companyA && a.EntityName == "flit_mandatary_assignment")
            .OrderBy(a => a.ChangedAt).ToListAsync(Ct);
        audit.Select(a => a.FieldName).Should().Equal("assigned", "replaced", "removed");
        audit.Should().OnlyContain(a => a.ChangedBy == _superAdminUser);
        audit[1].OldValue.Should().Contain(ana.ToString());
        audit[1].NewValue.Should().Contain(carla.ToString());
    }

    [Fact]
    public async Task Una_vista_previa_desactualizada_responde_409_y_no_aplica_nada()
    {
        await SeedGrantAsync(_companyA);
        var ana = await CreateFlitAsync("Ana Alba", approved: true);
        var preview = await PreviewAsync(ana, _companyA);

        await SeedSignerAsync("Bruno Prueba", [(_companyA, "organismo")]);
        var response = await PutAsync(ana, _companyA, preview);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("vista_previa_desactualizada");
        (await RowsAsync(_companyA)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("compania")]
    [InlineData("organismo")]
    public async Task Otros_perfiles_no_asignan_ni_gestionan_la_ficha(string perfil)
    {
        await SeedGrantAsync(_companyA);
        var ana = await CreateFlitAsync("Ana Alba", approved: true);
        (await PutAsync(ana, _companyA, await PreviewAsync(ana, _companyA))).StatusCode.Should().Be(HttpStatusCode.OK);
        if (perfil == "compania")
        {
            AuthenticateCompanyA();
        }
        else
        {
            AuthenticateOt();
        }

        var put = await _client.PutAsJsonAsync(Assignment(ana, _companyA), new { previewFingerprint = "x" }, Ct);
        var delete = await _client.DeleteAsync(Assignment(ana, _companyA, "?previewFingerprint=x"), Ct);
        new[] { put.StatusCode, delete.StatusCode }.Should().AllBeEquivalentTo(HttpStatusCode.Forbidden);

        var url = perfil == "compania" ? Company(_companyA, ana) : Hub(ana);
        (await _client.DeleteAsync(url, Ct)).StatusCode
            .Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await _client.PostAsync(url + "/inactivate", null, Ct)).StatusCode
            .Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await RowsAsync(_companyA)).Should().ContainSingle(r => r.IsActive);
    }

    [Fact]
    public async Task El_reenvio_devuelve_las_companias_asignadas()
    {
        var ana = await CreateFlitAsync("Ana Alba", approved: false);
        (await PutAsync(ana, _companyA, await PreviewAsync(ana, _companyA))).StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await _client.PostAsync($"{Url}/{ana}/identity-validation/resend", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("companies").EnumerateArray()
            .Should().ContainSingle().Which.GetProperty("companyTenantId").GetGuid().Should().Be(_companyA);
    }

    [Fact]
    public async Task El_de_FLIT_asociado_no_cuenta_como_mandatario_del_organismo()
    {
        await SeedGrantAsync(_companyA);
        var ana = await CreateFlitAsync("Ana Alba", approved: true);
        await using (var db = NewDb())
        {
            // Dato imposible por la API (el de FLIT no tiene organismo): se fuerza para probar la exclusión.
            db.MandateSignerTransitOffices.Add(new MandateSignerTransitOffice
            {
                Id = Guid.NewGuid(), MandateSignerId = ana, TransitOfficeId = _officeA, IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            db.MandateSignerAssociatedCompanies.Add(new MandateSignerAssociatedCompany
            {
                Id = Guid.NewGuid(), MandateSignerId = ana, TransitOfficeId = _officeA,
                AssociatedCompanyTenantId = _companyA, IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }

        AuthenticateSuperAdmin();
        var office = Office(await PreviewAsync(ana, _companyA));

        office.GetProperty("current").GetProperty("status").GetString().Should().Be("none");
    }

    [Theory]
    [InlineData(true, "Ana Alba")]
    [InlineData(false, "Bruno Prueba")]
    public async Task La_compania_y_el_organismo_ven_quien_firma_sin_datos_personales(bool approved, string firma)
    {
        await SeedGrantAsync(_companyA);
        await SeedSignerAsync("Bruno Prueba", [(_companyA, "organismo")]);
        var ana = await CreateFlitAsync("Ana Alba", approved);
        (await PutAsync(ana, _companyA, await PreviewAsync(ana, _companyA))).StatusCode.Should().Be(HttpStatusCode.OK);

        // El directorio real (el que usa el trámite) entrega la asignación a la compañía y no a su hija.
        await using (var scope = CreateScope())
        {
            var directory = scope.ServiceProvider.GetRequiredService<IMandateSignerDirectory>();
            var assigned = await directory.GetFlitAssignedAsync(_companyA, Ct);
            assigned!.Id.Should().Be(ana);
            assigned.EsFlit.Should().BeTrue();
            MandateSignerDefaultResolver.FlitPuedeFirmar(assigned).Should().Be(approved);
            (await directory.GetFlitAssignedAsync(_child, Ct)).Should().BeNull();
        }

        AuthenticateCompanyA();
        var response = await _client.GetAsync($"/api/v1/admin/companies/{_companyA}/mandate-signers/flit", Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var body = await response.Content.ReadAsStringAsync(Ct);
        body.Should().NotContain("flit@ejemplo.test").And.NotContain("document");
        var view = JsonDocument.Parse(body).RootElement.GetProperty("assignment");
        view.GetProperty("fullName").GetString().Should().Be("Ana Alba");
        view.GetProperty("identityApproved").GetBoolean().Should().Be(approved);
        var signer = view.GetProperty("offices").EnumerateArray().Single().GetProperty("signer");
        signer.GetProperty("fullName").GetString().Should().Be(firma);
        signer.GetProperty("isFlit").GetBoolean().Should().Be(approved);

        AuthenticateOt();
        var ot = await _client.GetAsync($"/api/v1/admin/transit-offices/{_officeA}/mandate-signers/flit", Ct);
        ot.StatusCode.Should().Be(HttpStatusCode.OK, await ot.Content.ReadAsStringAsync(Ct));
        var item = (await ot.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("companyTenantId").GetGuid() == _companyA);
        item.GetProperty("signer").GetProperty("fullName").GetString().Should().Be(firma);

        (await _client.GetAsync($"/api/v1/admin/transit-offices/{Guid.NewGuid()}/mandate-signers/flit", Ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task El_DDL_228_se_aplica_dos_veces()
    {
        var sql = EmbeddedDdl.LoadUp("228-HU15263-mandatario-flit-asignaciones.sql");
        await using var db = NewDb();

        await db.Database.ExecuteSqlRawAsync(sql, Ct);
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Infrastructure.IdentityHelp;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Infrastructure.Tests.IdentityHelp;

/// <summary>
/// Épica #14777 — <c>POST /api/v1/public/manual-capture/{token}/help</c> con el pipeline HTTP real y PostgreSQL real (la base local
/// migrada): 202 con <c>{ solicitudId, ticketId, reenvio }</c>, 400 por campo, 404, 429 (5 por hora por validación), enlaces
/// vencidos o en estado terminal aceptados, y reenvío sobre la misma cabecera. El despacho en segundo plano se apaga
/// (<c>IdentityHelp:Enabled=false</c>): aquí solo se prueba el registro, que NO llama a Azure DevOps ni a SMTP.
/// <para>Uso: <c>var (id, token) = await SeedAsync(); var r = await _client.PostAsJsonAsync(Url(token), new { novedad = "..." })</c>.</para>
/// </summary>
public sealed class ManualCaptureHelpEndpointTests : IClassFixture<ManualCaptureHelpEndpointTests.Factory>, IDisposable
{
    private readonly Factory _factory;
    private readonly HttpClient _client;
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly List<Guid> _validaciones = [];
    private readonly List<Guid> _personas = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ManualCaptureHelpEndpointTests(Factory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        using var db = NewDb();
        db.Tenants.Add(new Tenant
        {
            Id = _tenant, Code = $"E14777-{Guid.NewGuid():N}"[..20], LegalName = "Compania Epica14777", TaxId = $"{Random.Shared.NextInt64(100_000_000_000L, 999_999_999_999L)}",
            TenantType = "RENTING", IsGroupParent = false, IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
        });
        db.SaveChanges();
    }

    private static string Url(string token) => $"/api/v1/public/manual-capture/{token}/help";

    private sealed record Ayuda(string SolicitudId, string? TicketId, bool Reenvio);

    [Fact]
    public async Task Post_anonimo_responde_202_con_el_contrato_y_persiste_cabecera_y_detalle_sin_llamar_a_nadie()
    {
        var (id, token) = await SeedAsync();

        var response = await _client.PostAsJsonAsync(Url(token), new { novedad = "  No me carga la cámara  ", paso = "rostro" }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(Ct));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["solicitudId", "ticketId", "reenvio"]);
        json.RootElement.GetProperty("ticketId").ValueKind.Should().Be(JsonValueKind.Null);
        json.RootElement.GetProperty("reenvio").GetBoolean().Should().BeFalse();
        var solicitudId = Guid.Parse(json.RootElement.GetProperty("solicitudId").GetString()!);

        await using var db = NewDb();
        var header = await db.Database.SqlQuery<HeaderRow>(
            $"SELECT id, tenant_id, validation_id, ticket_id, email_status, ticket_status FROM tramites.identity_help_requests WHERE validation_id = {id}")
            .SingleAsync(Ct);
        header.Id.Should().Be(solicitudId);
        header.TenantId.Should().Be(_tenant, "la solicitud toma el tenant de la validación");
        header.TicketId.Should().BeNull();
        header.EmailStatus.Should().Be("pendiente");
        header.TicketStatus.Should().Be("pendiente");
        var entry = await db.Database.SqlQuery<EntryRow>(
            $"SELECT novedad, paso, email_sent_at IS NULL AS email_pendiente, ticket_synced_at IS NULL AS ticket_pendiente FROM tramites.identity_help_request_entries WHERE request_id = {solicitudId}")
            .SingleAsync(Ct);
        entry.Novedad.Should().Be("No me carga la cámara");
        entry.Paso.Should().Be("rostro");
        entry.EmailPendiente.Should().BeTrue();
        entry.TicketPendiente.Should().BeTrue();
    }

    [Fact]
    public async Task Segundo_envio_es_reenvio_sobre_la_misma_cabecera_y_suma_un_detalle()
    {
        var (id, token) = await SeedAsync();
        var primero = await (await _client.PostAsJsonAsync(Url(token), new { novedad = "Primera" }, Ct)).Content.ReadFromJsonAsync<Ayuda>(Ct);

        var response = await _client.PostAsJsonAsync(Url(token), new { novedad = "Segunda", paso = "firma" }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var segundo = await response.Content.ReadFromJsonAsync<Ayuda>(Ct);
        segundo!.Reenvio.Should().BeTrue();
        segundo.SolicitudId.Should().Be(primero!.SolicitudId, "una cabecera por validación");
        await using var db = NewDb();
        (await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM tramites.identity_help_requests WHERE validation_id = {id}").SingleAsync(Ct))
            .Should().Be(1);
        (await db.Database.SqlQuery<int>(
            $"SELECT count(*)::int AS \"Value\" FROM tramites.identity_help_request_entries WHERE request_id = {Guid.Parse(primero.SolicitudId)}")
            .SingleAsync(Ct)).Should().Be(2);
    }

    [Fact]
    public async Task Reenvio_con_ticket_ya_creado_devuelve_el_ticketId_como_texto()
    {
        var (id, token) = await SeedAsync();
        await _client.PostAsJsonAsync(Url(token), new { novedad = "Primera" }, Ct);
        await using (var db = NewDb())
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE tramites.identity_help_requests SET ticket_id = 13456, ticket_status = 'creado' WHERE validation_id = {id}", Ct);
        }

        var response = await _client.PostAsJsonAsync(Url(token), new { novedad = "Otra vez" }, Ct);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("ticketId").GetString().Should().Be("13456");
        json.RootElement.GetProperty("reenvio").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task El_repositorio_resuelve_el_ticket_de_la_cabecera_solo_cuando_ya_existe()
    {
        var (id, token) = await SeedAsync();
        var ayuda = await (await _client.PostAsJsonAsync(Url(token), new { novedad = "Ayuda" }, Ct)).Content.ReadFromJsonAsync<Ayuda>(Ct);
        var solicitud = Guid.Parse(ayuda!.SolicitudId);
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<Flit.Tramites.Domain.Repositories.IProcedureInstanceRepository>();

        (await repo.GetIdentityHelpTicketIdsAsync([solicitud], Ct)).Should().BeEmpty("el ticket aún no se crea");

        await using (var db = NewDb())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE tramites.identity_help_requests SET ticket_id = 14999 WHERE validation_id = {id}", Ct);
        }

        (await repo.GetIdentityHelpTicketIdsAsync([solicitud, Guid.NewGuid()], Ct)).Should().BeEquivalentTo(
            new Dictionary<Guid, int> { [solicitud] = 14999 });
    }

    [Fact]
    public async Task El_almacen_del_despacho_reclama_carga_marca_y_cierra_contra_PostgreSQL()
    {
        var (id, token) = await SeedAsync();
        var ayuda = await (await _client.PostAsJsonAsync(Url(token), new { novedad = "Primera", paso = "firma" }, Ct)).Content.ReadFromJsonAsync<Ayuda>(Ct);
        await _client.PostAsJsonAsync(Url(token), new { novedad = "Segunda" }, Ct);
        var solicitud = Guid.Parse(ayuda!.SolicitudId);
        var now = DateTimeOffset.UtcNow;
        using var scope = _factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IIdentityHelpDispatchStore>();

        var claimed = await store.ClaimAsync(now, TimeSpan.FromMinutes(3), 50, Ct);
        claimed.Should().Contain(solicitud);
        (await store.ClaimAsync(now, TimeSpan.FromMinutes(3), 50, Ct)).Should().NotContain(solicitud, "el arrendamiento la protege de otra réplica");

        var ctx = (await store.LoadAsync(solicitud, now, Ct))!;
        ctx.Header.ValidationId.Should().Be(id);
        ctx.Header.TicketId.Should().BeNull();
        ctx.ClientName.Should().Be("Persona Epica14777");
        ctx.CompanyName.Should().Be("Compania Epica14777");
        ctx.Entries.Select(e => e.Novedad).Should().Equal("Primera", "Segunda");
        ctx.Entries.Should().OnlyContain(e => e.EmailPending && e.EmailDue && e.TicketPending && e.TicketDue);

        await store.MarkEmailSentAsync(ctx.Entries[0].Id, now, Ct);
        await store.MarkEmailFailedAsync(ctx.Entries[1].Id, now.AddMinutes(10), Ct);
        (await store.MarkTicketCreatedAsync(solicitud, 14500, [ctx.Entries[0].Id, ctx.Entries[1].Id], now, Ct)).Should().BeTrue();
        (await store.MarkTicketCreatedAsync(solicitud, 99999, [], now, Ct)).Should().BeFalse("la cabecera ya tenía ticket");
        await store.FinishAsync(solicitud, 2, new string('x', 200), 1, null, now, Ct);

        var after = (await store.LoadAsync(solicitud, now, Ct))!;
        after.Header.TicketId.Should().Be(14500);
        var pendiente = after.Entries.Should().ContainSingle("la primera ya salió y quedó reflejada en el ticket").Subject;
        pendiente.Novedad.Should().Be("Segunda");
        pendiente.EmailPending.Should().BeTrue();
        pendiente.EmailDue.Should().BeFalse("el reintento espera");
        pendiente.EmailAttempts.Should().Be(1);
        pendiente.TicketPending.Should().BeFalse();

        await using var db = NewDb();
        var header = await db.Database.SqlQuery<HeaderRow>(
            $"SELECT id, tenant_id, validation_id, ticket_id, email_status, ticket_status FROM tramites.identity_help_requests WHERE id = {solicitud}")
            .SingleAsync(Ct);
        header.EmailStatus.Should().Be("fallido");
        (await db.Database.SqlQuery<string>($"SELECT email_last_error AS \"Value\" FROM tramites.identity_help_requests WHERE id = {solicitud}").SingleAsync(Ct))
            .Should().HaveLength(60, "el código de error se trunca a la columna");
        header.TicketStatus.Should().Be("creado");
        (await store.ClaimAsync(now.AddMinutes(1), TimeSpan.FromMinutes(3), 50, Ct)).Should().NotContain(solicitud, "la espera del correo aún no vence");
        (await store.ClaimAsync(now.AddMinutes(11), TimeSpan.FromMinutes(3), 50, Ct)).Should().Contain(solicitud, "vencida la espera vuelve a la cola");
    }

    [Fact]
    public async Task El_almacen_guarda_y_expone_el_ticket_huerfano_hasta_que_se_promueve()
    {
        var (_, token) = await SeedAsync();
        var ayuda = await (await _client.PostAsJsonAsync(Url(token), new { novedad = "Ayuda" }, Ct)).Content.ReadFromJsonAsync<Ayuda>(Ct);
        var solicitud = Guid.Parse(ayuda!.SolicitudId);
        using var scope = _factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IIdentityHelpDispatchStore>();

        await store.SaveOrphanTicketAsync(solicitud, 4242, Ct);
        var ctx = (await store.LoadAsync(solicitud, DateTimeOffset.UtcNow, Ct))!;
        ctx.Header.TicketId.Should().BeNull();
        ctx.Header.OrphanTicketId.Should().Be(4242);

        (await store.MarkTicketCreatedAsync(solicitud, 4242, [], DateTimeOffset.UtcNow, Ct)).Should().BeTrue();
        var after = (await store.LoadAsync(solicitud, DateTimeOffset.UtcNow, Ct))!;
        after.Header.TicketId.Should().Be(4242);
        after.Header.OrphanTicketId.Should().BeNull();
    }

    [Fact]
    public void El_endpoint_publico_de_ayuda_limita_el_cuerpo_a_8_KB()
    {
        // TestServer no aplica IHttpMaxRequestBodySizeFeature (Kestrel sí, y responde 413): se verifica el metadato que Kestrel consume,
        // el mismo mecanismo del envío de la captura.
        var endpoint = _factory.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/api/v1/public/manual-capture/{token}/help");

        var limit = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata>();

        limit.Should().NotBeNull();
        limit!.MaxRequestBodySize.Should().Be(8 * 1024);
    }

    [Fact]
    public async Task Token_desconocido_responde_404_con_codigo_aunque_el_cuerpo_sea_invalido()
    {
        var response = await _client.PostAsJsonAsync(Url(BiometricToken.Generate()), new { novedad = "" }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("code").GetString().Should().Be("not_found");
    }

    [Fact]
    public async Task Token_de_otro_proveedor_responde_404()
    {
        var (_, token) = await SeedAsync(provider: BiometricProviders.Mock, status: BiometricEstados.Enviado);

        (await _client.PostAsJsonAsync(Url(token), new { novedad = "Ayuda" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("""{"novedad":""}""")]
    [InlineData("""{"novedad":"    "}""")]
    [InlineData("""{"paso":"rostro"}""")]
    [InlineData("""{}""")]
    public async Task Novedad_vacia_responde_400_con_errors_por_campo(string body)
    {
        var (id, token) = await SeedAsync();

        var response = await _client.PostAsync(Url(token), new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var error = json.RootElement.GetProperty("errors").EnumerateArray().Should().ContainSingle().Subject;
        error.GetProperty("field").GetString().Should().Be("novedad");
        error.GetProperty("message").GetString().Should().Be("Describe el problema para poder ayudarte.");
        await using var db = NewDb();
        (await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM tramites.identity_help_requests WHERE validation_id = {id}").SingleAsync(Ct))
            .Should().Be(0, "un cuerpo inválido no deja rastro");
    }

    [Fact]
    public async Task Novedad_de_mas_de_1000_caracteres_responde_400_y_de_1000_exactos_202()
    {
        var (_, token) = await SeedAsync();

        (await _client.PostAsJsonAsync(Url(token), new { novedad = new string('a', 1001) }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.PostAsJsonAsync(Url(token), new { novedad = new string('a', 1000) }, Ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Theory]
    [InlineData(BiometricEstados.ManualActivo, true)]
    [InlineData(BiometricEstados.PendienteRevisionManual, false)]
    [InlineData(BiometricEstados.Aprobado, false)]
    [InlineData(BiometricEstados.Rechazado, true)]
    public async Task Acepta_enlaces_vencidos_y_en_estado_terminal(string status, bool vencido)
    {
        var (_, token) = await SeedAsync(status: status, expiresAt: vencido ? DateTimeOffset.UtcNow.AddMinutes(-30) : null);

        (await _client.PostAsJsonAsync(Url(token), new { novedad = "Necesito ayuda", paso = "terminal" }, Ct)).StatusCode
            .Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task El_sexto_envio_de_la_hora_para_la_misma_validacion_responde_429()
    {
        var (_, token) = await SeedAsync();

        for (var i = 1; i <= 5; i++)
        {
            (await _client.PostAsJsonAsync(Url(token), new { novedad = $"Intento {i}" }, Ct)).StatusCode
                .Should().Be(HttpStatusCode.Accepted, $"el envío {i} entra en el tope");
        }

        var sexto = await _client.PostAsJsonAsync(Url(token), new { novedad = "Intento 6" }, Ct);

        sexto.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        using var json = JsonDocument.Parse(await sexto.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("code").GetString().Should().Be("demasiadas_solicitudes");
    }

    private async Task<(Guid Id, string Token)> SeedAsync(
        string status = BiometricEstados.ManualActivo,
        string provider = BiometricProviders.Manual,
        DateTimeOffset? expiresAt = null)
    {
        await using var db = NewDb();
        var now = DateTimeOffset.UtcNow;
        var documento = $"9{Random.Shared.NextInt64(10_000_000, 99_999_999)}";
        var persona = new Person
        {
            Id = Guid.NewGuid(), TenantId = _tenant, DocumentType = "CC", DocumentNumber = documento,
            FullName = "Persona Epica14777", Email = $"p{documento}@example.test", PersonType = PersonTypes.Natural, CreatedAt = now,
        };
        db.Persons.Add(persona);
        await db.SaveChangesAsync(Ct);
        _personas.Add(persona.Id);

        var token = BiometricToken.Generate();
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(), TenantId = _tenant, ProcedureInstanceId = null, PersonId = persona.Id,
            Name = persona.FullName, DocumentType = "CC", DocumentNumber = documento, Email = persona.Email,
            RegisteredEmail = persona.Email, Status = status, Provider = provider,
            TokenHash = BiometricToken.Hash(token), ExpiresAt = expiresAt ?? now.AddHours(20),
            ManualActivatedAt = provider == BiometricProviders.Manual ? now.AddHours(-4) : null,
            ManualActivatedBy = provider == BiometricProviders.Manual ? Guid.NewGuid() : null,
            CreatedAt = now.AddDays(-1),
        };
        db.ProcedureInstanceBiometricValidations.Add(v);
        await db.SaveChangesAsync(Ct);
        _validaciones.Add(v.Id);
        return (v.Id, token);
    }

    private FlitDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<FlitDbContext>();

    public void Dispose()
    {
        using var db = NewDb();
        // La cabecera y el detalle caen en cascada con la validación.
        db.ProcedureInstanceBiometricValidations.Where(v => _validaciones.Contains(v.Id)).ExecuteDelete();
        db.Persons.Where(p => _personas.Contains(p.Id)).ExecuteDelete();
        db.Tenants.Where(t => t.Id == _tenant).ExecuteDelete();
    }

    /// <summary>Host de pruebas con el despacho en segundo plano apagado (no hay red ni SMTP en estas pruebas).</summary>
    public sealed class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseSetting("IdentityHelp:Enabled", "false");
    }

    private sealed class HeaderRow
    {
        public Guid Id { get; set; }

        public Guid TenantId { get; set; }

        public Guid ValidationId { get; set; }

        public int? TicketId { get; set; }

        public string EmailStatus { get; set; } = string.Empty;

        public string TicketStatus { get; set; } = string.Empty;
    }

    private sealed class EntryRow
    {
        public string Novedad { get; set; } = string.Empty;

        public string? Paso { get; set; }

        public bool EmailPendiente { get; set; }

        public bool TicketPendiente { get; set; }
    }
}

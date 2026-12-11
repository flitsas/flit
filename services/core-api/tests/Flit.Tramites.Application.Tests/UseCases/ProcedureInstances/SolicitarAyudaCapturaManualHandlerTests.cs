using System.Text.Json;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.ManualCapture;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.ReadModels;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Épica #14777 — <see cref="SolicitarAyudaCapturaManualHandler"/> (<c>POST /public/manual-capture/{token}/help</c>): token sin
/// exigir vigencia, validación del cuerpo, tope de 5 envíos por hora por validación, reenvío y evento de tracking
/// <c>identidad_ayuda_solicitada</c>. Además, el evento <c>identidad_solicitada</c> de los casos de uso que crean la validación y su
/// lectura en el tracking (<see cref="GetProcedureInstanceHandler.BuildEventsAsync"/>).
/// <para>Uso: <c>await new SolicitarAyudaCapturaManualHandler(repo, store, clock).HandleAsync(new(token, novedad, paso, ip), ct)</c>.</para>
/// </summary>
public sealed class SolicitarAyudaCapturaManualHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
    private const string Token = "token-de-prueba-de-ayuda";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IIdentityHelpRequestStore _store = Substitute.For<IIdentityHelpRequestStore>();
    private readonly List<ProcedureInstanceEvent> _events = [];

    public SolicitarAyudaCapturaManualHandlerTests()
    {
        _repo.AddEventAsync(Arg.Do<ProcedureInstanceEvent>(_events.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _store.CountEntriesSinceAsync(Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(0);
        _store.RegisterAsync(Arg.Any<IdentityHelpRegistration>(), Arg.Any<CancellationToken>())
            .Returns(ci => new IdentityHelpRegistered(Guid.NewGuid(), null, false));
    }

    private SolicitarAyudaCapturaManualHandler Sut() => new(_repo, _store, new FixedTime(Now));

    private ProcedureInstanceBiometricValidation Fila(
        string provider = BiometricProviders.Manual,
        string status = BiometricEstados.ManualActivo,
        DateTimeOffset? expiresAt = null,
        bool tramite = true)
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            ProcedureInstanceId = tramite ? Guid.NewGuid() : null,
            PartyRole = "vendedor",
            Name = "Ana Prueba",
            DocumentType = "CC",
            DocumentNumber = "900111222",
            Email = "ana@example.test",
            Status = status,
            Provider = provider,
            TokenHash = BiometricToken.Hash(Token),
            ExpiresAt = expiresAt ?? Now.AddHours(20),
        };
        _repo.GetBiometricByTokenHashAsync(BiometricToken.Hash(Token), Arg.Any<CancellationToken>()).Returns(v);
        return v;
    }

    private Task<(SolicitarAyudaCapturaManualResult? Result, string? Error, IReadOnlyList<ManualCaptureHelpFieldError>? FieldErrors)> Pedir(
        string? novedad = "No me carga la cámara", string? paso = "rostro", string token = Token) =>
        Sut().HandleAsync(new SolicitarAyudaCapturaManualCommand(token, novedad, paso, "203.0.113.7"), Ct);

    // ── 404 ─────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("desconocido")]
    public async Task Token_vacio_o_desconocido_responde_not_found_aunque_el_cuerpo_sea_invalido(string token)
    {
        var (result, error, fieldErrors) = await Pedir(novedad: null, token: token);

        result.Should().BeNull();
        error.Should().Be(ManualCaptureErrors.NotFound);
        fieldErrors.Should().BeNull();
        await _store.DidNotReceive().RegisterAsync(Arg.Any<IdentityHelpRegistration>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Token_de_otro_proveedor_responde_not_found()
    {
        Fila(provider: BiometricProviders.Mock, status: BiometricEstados.Enviado);

        var (_, error, _) = await Pedir();

        error.Should().Be(ManualCaptureErrors.NotFound);
    }

    // ── Acepta cualquier estado del enlace ──────────────────────────────────────────────────

    [Theory]
    [InlineData(BiometricEstados.ManualActivo, false)]
    [InlineData(BiometricEstados.ManualActivo, true)] // enlace vencido
    [InlineData(BiometricEstados.PendienteRevisionManual, false)]
    [InlineData(BiometricEstados.Aprobado, false)]
    [InlineData(BiometricEstados.Rechazado, true)]
    public async Task Acepta_enlaces_vencidos_y_en_estado_terminal(string status, bool vencido)
    {
        Fila(status: status, expiresAt: vencido ? Now.AddMinutes(-30) : null);

        var (result, error, _) = await Pedir();

        error.Should().BeNull();
        result.Should().NotBeNull();
        await _store.Received(1).RegisterAsync(Arg.Any<IdentityHelpRegistration>(), Arg.Any<CancellationToken>());
    }

    // ── 400 ─────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    public async Task Novedad_vacia_responde_400_con_el_mensaje_del_contrato(string? novedad)
    {
        Fila();

        var (result, error, fieldErrors) = await Pedir(novedad);

        result.Should().BeNull();
        error.Should().Be(ManualCaptureErrors.CuerpoInvalido);
        fieldErrors.Should().ContainSingle().Which.Should().Be(
            new ManualCaptureHelpFieldError("novedad", "Describe el problema para poder ayudarte."));
        await _store.DidNotReceive().RegisterAsync(Arg.Any<IdentityHelpRegistration>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Novedad_de_mas_de_1000_caracteres_responde_400_pero_exactamente_1000_pasa()
    {
        Fila();

        var (_, tooLong, errors) = await Pedir(new string('a', 1001));
        var (ok, okError, _) = await Pedir(new string('a', 1000));

        tooLong.Should().Be(ManualCaptureErrors.CuerpoInvalido);
        errors.Should().ContainSingle().Which.Field.Should().Be("novedad");
        okError.Should().BeNull();
        ok.Should().NotBeNull();
    }

    [Fact]
    public async Task La_novedad_se_recorta_antes_de_validar_y_de_guardar()
    {
        Fila();

        await Pedir("   Sin cámara   \n");

        await _store.Received(1).RegisterAsync(
            Arg.Is<IdentityHelpRegistration>(r => r.Novedad == "Sin cámara"), Arg.Any<CancellationToken>());
    }

    // ── 429 ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Con_5_envios_en_la_ultima_hora_responde_429_y_no_registra()
    {
        var v = Fila();
        _store.CountEntriesSinceAsync(v.Id, Now.AddHours(-1), Arg.Any<CancellationToken>()).Returns(5);

        var (result, error, _) = await Pedir();

        result.Should().BeNull();
        error.Should().Be(ManualCaptureErrors.DemasiadasSolicitudes);
        await _store.DidNotReceive().RegisterAsync(Arg.Any<IdentityHelpRegistration>(), Arg.Any<CancellationToken>());
        _events.Should().BeEmpty();
    }

    [Fact]
    public async Task Con_4_envios_en_la_ultima_hora_todavia_acepta()
    {
        var v = Fila();
        _store.CountEntriesSinceAsync(v.Id, Now.AddHours(-1), Arg.Any<CancellationToken>()).Returns(4);

        var (_, error, _) = await Pedir();

        error.Should().BeNull();
    }

    // ── 202 / reenvío ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Primer_envio_devuelve_la_solicitud_sin_ticket_ni_reenvio_y_guarda_el_contexto_del_servidor()
    {
        var v = Fila();
        var solicitud = Guid.NewGuid();
        _store.RegisterAsync(Arg.Any<IdentityHelpRegistration>(), Arg.Any<CancellationToken>())
            .Returns(new IdentityHelpRegistered(solicitud, null, false));

        var (result, error, _) = await Pedir("No carga la cámara", " Rostro ");

        error.Should().BeNull();
        result.Should().Be(new SolicitarAyudaCapturaManualResult(solicitud.ToString(), null, false));
        await _store.Received(1).RegisterAsync(
            Arg.Is<IdentityHelpRegistration>(r =>
                r.TenantId == v.TenantId && r.ValidationId == v.Id && r.ProcedureInstanceId == v.ProcedureInstanceId
                && r.Novedad == "No carga la cámara" && r.Paso == "rostro" && r.Ip == "203.0.113.7" && r.Now == Now),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reenvio_devuelve_el_mismo_ticket_como_texto_y_reenvio_verdadero()
    {
        Fila();
        var solicitud = Guid.NewGuid();
        _store.RegisterAsync(Arg.Any<IdentityHelpRegistration>(), Arg.Any<CancellationToken>())
            .Returns(new IdentityHelpRegistered(solicitud, 13456, true));

        var (result, _, _) = await Pedir();

        result.Should().Be(new SolicitarAyudaCapturaManualResult(solicitud.ToString(), "13456", true));
    }

    [Theory]
    [InlineData("datos", "datos")]
    [InlineData("TERMINAL", "terminal")]
    [InlineData("firma", "firma")]
    [InlineData("enviando", "enviando")]
    [InlineData("paso-raro", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public async Task El_paso_es_de_la_lista_cerrada_o_null_y_nunca_bloquea(string? paso, string? esperado)
    {
        Fila();

        var (_, error, _) = await Pedir(paso: paso);

        error.Should().BeNull();
        await _store.Received(1).RegisterAsync(Arg.Is<IdentityHelpRegistration>(r => r.Paso == esperado), Arg.Any<CancellationToken>());
    }

    // ── Tracking ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Deja_el_evento_de_tracking_sin_autor_con_novedad_paso_rol_y_solicitud()
    {
        var v = Fila();
        var solicitud = Guid.NewGuid();
        _store.RegisterAsync(Arg.Any<IdentityHelpRegistration>(), Arg.Any<CancellationToken>())
            .Returns(new IdentityHelpRegistered(solicitud, null, false));

        await Pedir("Me sale error", "anverso");

        var evento = _events.Should().ContainSingle().Subject;
        evento.Tipo.Should().Be("identidad_ayuda_solicitada");
        evento.CreatedBy.Should().BeNull("lo pide el cliente");
        evento.TenantId.Should().Be(v.TenantId);
        evento.ProcedureInstanceId.Should().Be(v.ProcedureInstanceId!.Value);
        evento.CreatedAt.Should().Be(Now);
        using var doc = JsonDocument.Parse(evento.Payload);
        doc.RootElement.GetProperty("party_role").GetString().Should().Be("vendedor");
        doc.RootElement.GetProperty("novedad").GetString().Should().Be("Me sale error");
        doc.RootElement.GetProperty("paso").GetString().Should().Be("anverso");
        doc.RootElement.GetProperty("solicitud_id").GetGuid().Should().Be(solicitud);
        await _repo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task El_evento_no_lleva_documento_token_ni_ip()
    {
        Fila();

        await Pedir();

        var payload = _events.Single().Payload;
        payload.Should().NotContain("900111222").And.NotContain(Token).And.NotContain("203.0.113.7");
    }

    [Fact]
    public async Task Sin_tramite_prevalidacion_standalone_registra_pero_no_deja_evento()
    {
        Fila(tramite: false);

        var (result, error, _) = await Pedir();

        error.Should().BeNull();
        result.Should().NotBeNull();
        _events.Should().BeEmpty();
    }

    // ── Lectura del tracking ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Tracking_ayuda_solicitada_expone_novedad_paso_rol_y_ticket_resuelto_al_leer_sin_autor()
    {
        var solicitud = Guid.NewGuid();
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
        _repo.GetIdentityHelpTicketIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, int> { [solicitud] = 14999 });
        var evento = Evento(
            "identidad_ayuda_solicitada",
            $$"""{"party_role":"comprador","novedad":"No puedo firmar","paso":"firma","solicitud_id":"{{solicitud}}"}""",
            createdBy: null);

        var dtos = await GetProcedureInstanceHandler.BuildEventsAsync(_repo, [evento], Ct);

        var dto = dtos.Should().ContainSingle().Subject;
        dto.Tipo.Should().Be("identidad_ayuda_solicitada");
        dto.CreatedByName.Should().BeNull();
        dto.PartyRole.Should().Be("comprador");
        dto.HelpNovedad.Should().Be("No puedo firmar");
        dto.HelpPaso.Should().Be("firma");
        dto.HelpTicketId.Should().Be("14999");
    }

    [Fact]
    public async Task Tracking_ayuda_solicitada_sin_ticket_todavia_devuelve_helpTicketId_nulo()
    {
        var solicitud = Guid.NewGuid();
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
        _repo.GetIdentityHelpTicketIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, int>());
        var evento = Evento(
            "identidad_ayuda_solicitada", $$"""{"party_role":null,"novedad":"Ayuda","paso":null,"solicitud_id":"{{solicitud}}"}""", null);

        var dto = (await GetProcedureInstanceHandler.BuildEventsAsync(_repo, [evento], Ct)).Single();

        dto.HelpTicketId.Should().BeNull();
        dto.HelpPaso.Should().BeNull();
        dto.HelpNovedad.Should().Be("Ayuda");
    }

    [Fact]
    public async Task Tracking_identidad_solicitada_expone_usuario_rol_y_compania_y_trae_el_rol_de_la_parte()
    {
        var usuario = Guid.NewGuid();
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [usuario] = "Laura Gestora" });
        _repo.GetUserEmailsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
        _repo.GetUserCompaniasAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [usuario] = "Compañía Actual S.A.S." });
        var evento = Evento(
            "identidad_solicitada",
            """{"party_role":"vendedor","user_role":"AdminCompany","user_company":"Compañía de Entonces S.A.S."}""",
            usuario);

        var dto = (await GetProcedureInstanceHandler.BuildEventsAsync(_repo, [evento], Ct)).Single();

        dto.Tipo.Should().Be("identidad_solicitada");
        dto.CreatedByName.Should().Be("Laura Gestora");
        dto.PartyRole.Should().Be("vendedor");
        dto.RequestedByRole.Should().Be("AdminCompany");
        dto.RequestedByCompany.Should().Be("Compañía de Entonces S.A.S.", "la compañía se congela en el payload");
    }

    [Fact]
    public async Task Tracking_identidad_solicitada_sin_compania_en_el_payload_cae_a_la_del_usuario()
    {
        var usuario = Guid.NewGuid();
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [usuario] = "Laura" });
        _repo.GetUserEmailsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
        _repo.GetUserCompaniasAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [usuario] = "Compañía Actual S.A.S." });
        var evento = Evento("identidad_solicitada", """{"party_role":"comprador","user_role":null,"user_company":null}""", usuario);

        var dto = (await GetProcedureInstanceHandler.BuildEventsAsync(_repo, [evento], Ct)).Single();

        dto.RequestedByRole.Should().BeNull();
        dto.RequestedByCompany.Should().Be("Compañía Actual S.A.S.");
    }

    [Fact]
    public async Task Tracking_de_un_tramite_historico_sin_los_eventos_nuevos_no_falla()
    {
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
        var historico = Evento("identidad_manual_rechazada", """{"party_role":"comprador","rejection_reason_label":"Borrosa"}""", null);

        var dtos = await GetProcedureInstanceHandler.BuildEventsAsync(_repo, [historico], Ct);

        dtos.Should().ContainSingle().Which.HelpNovedad.Should().BeNull();
        await _repo.DidNotReceive().GetIdentityHelpTicketIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    // ── identidad_solicitada al crear la validación desde el trámite ────────────────────────

    [Fact]
    public async Task Iniciar_validacion_con_usuario_deja_identidad_solicitada_con_usuario_rol_y_compania()
    {
        var tenant = Guid.NewGuid();
        var id = Guid.NewGuid();
        var usuario = Guid.NewGuid();
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = id,
            TenantId = tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "FT1-0000012",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _repo.GetByIdWithBiometricsAndActorsAsync(id, tenant, Arg.Any<CancellationToken>()).Returns(instance);
        _repo.ListLinkedProceduresByIdentityDocumentsAsync(
                Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<(string DocumentType, string DocumentNumber)>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, IReadOnlyList<LinkedProcedureSummary>>());
        _repo.ListInFlightByDocumentAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<ProcedureInstanceBiometricValidation>());
        _repo.FindVigenteApprovedByDocumentAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((ProcedureInstanceBiometricValidation?)null);
        _repo.GetUserCompaniasAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [usuario] = "Compañía Demo S.A.S." });

        var (_, error, _) = await new IniciarBiometriaHandler(_repo).HandleAsync(
            id, tenant, new IniciarBiometriaInput("vendedor", "Juan Perez", "CC", "123456", "juan@x.com"),
            new IdentityRequestedBy(usuario, "AdminCompany"), Ct);

        error.Should().BeNull();
        var evento = _events.Should().ContainSingle(e => e.Tipo == "identidad_solicitada").Subject;
        evento.CreatedBy.Should().Be(usuario);
        evento.ProcedureInstanceId.Should().Be(id);
        using var doc = JsonDocument.Parse(evento.Payload);
        doc.RootElement.GetProperty("party_role").GetString().Should().Be("vendedor");
        doc.RootElement.GetProperty("user_role").GetString().Should().Be("AdminCompany");
        doc.RootElement.GetProperty("user_company").GetString().Should().Be("Compañía Demo S.A.S.");
        evento.Payload.Should().NotContain("123456", "el documento nunca va al tracking");
    }

    [Fact]
    public async Task Registrar_identidad_solicitada_sin_usuario_no_deja_nada()
    {
        await IdentidadSolicitadaEvento.RegistrarAsync(_repo, Guid.NewGuid(), Guid.NewGuid(), "comprador", null, Now, Ct);

        _events.Should().BeEmpty();
    }

    private static ProcedureInstanceEvent Evento(string tipo, string payload, Guid? createdBy) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        ProcedureInstanceId = Guid.NewGuid(),
        Tipo = tipo,
        CreatedAt = Now,
        CreatedBy = createdBy,
        Payload = payload,
    };

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

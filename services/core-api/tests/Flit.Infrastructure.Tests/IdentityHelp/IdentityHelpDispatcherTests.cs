using Flit.DrFlit.Application.Abstractions;
using Flit.DrFlit.Application.SupportCases;
using Flit.Infrastructure.IdentityHelp;
using Flit.Infrastructure.Notifications;
using Flit.Modules.Security.Domain.Auth;
using Flit.Platform.Sdk;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Flit.Infrastructure.Tests.IdentityHelp;

/// <summary>
/// Épica #14777 — <see cref="IdentityHelpDispatcher"/>: el despacho en segundo plano de la solicitud de ayuda de la captura manual.
/// Correo a soporte y ticket son canales independientes: el primer envío CREA el Bug, los reenvíos COMENTAN el mismo, un reenvío que
/// llega antes de que exista el ticket se acumula, un fallo se reintenta con espera creciente y nunca se pierde nada.
/// <para>Uso: <c>await dispatcher.DispatchOneAsync(requestId, ct)</c> con un almacén en memoria (<see cref="FakeStore"/>).</para>
/// </summary>
public sealed class IdentityHelpDispatcherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeStore _store = new();
    private readonly IEmailSender _email = Substitute.For<IEmailSender>();
    private readonly IDrFlitSupportCaseGateway _gateway = Substitute.For<IDrFlitSupportCaseGateway>();
    private readonly IDrFlitSupportCaseSettings _settings = Substitute.For<IDrFlitSupportCaseSettings>();
    private readonly MutableTime _clock = new(T0);
    private readonly IdentityHelpOptions _options = new();
    private readonly List<EmailMessage> _sent = [];
    private readonly List<DrFlitSupportTicket> _tickets = [];
    private readonly List<(int WorkItem, string Html)> _comments = [];

    public IdentityHelpDispatcherTests()
    {
        _settings.DeployEnvironment.Returns(DrFlitDeployEnvironment.QA);
        _gateway.ResolveAffectedModule(Arg.Any<string?>()).Returns(ci => ci.Arg<string?>() ?? "Otros Tramites");
        _email.SendAsync(Arg.Do<EmailMessage>(_sent.Add), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent);
        _gateway.CreateBugAsync(Arg.Do<DrFlitSupportTicket>(_tickets.Add), Arg.Any<IReadOnlyList<DrFlitTicketAttachment>>(), Arg.Any<CancellationToken>())
            .Returns(new DrFlitBugCreationResult(true, 777, "https://ado.example/777", 0, null));
        _gateway.AddCommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(DrFlitCommentResult.Ok);
        _gateway.When(g => g.AddCommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(ci => _comments.Add((ci.ArgAt<int>(0), ci.ArgAt<string>(1))));
    }

    private IdentityHelpDispatcher Sut() => new(
        _store, _email, _gateway, _settings, Options.Create(_options),
        Options.Create(new NotificationEmailAssetsOptions { BaseUrl = "https://app.flit.example/email-assets" }),
        _clock, NullLogger<IdentityHelpDispatcher>.Instance);

    // ── Primer envío ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Primer_envio_crea_el_Bug_con_origen_y_modulo_y_manda_el_correo_a_soporte()
    {
        _store.AddEntry("No me carga la cámara", "rostro");

        var summary = await Sut().DispatchOneAsync(_store.RequestId, Ct);

        summary.Should().Be(new IdentityHelpDispatchSummary(1, 1, 0, 1, 0, 0));
        var ticket = _tickets.Should().ContainSingle().Subject;
        ticket.OriginPrefix.Should().Be("[ Validación de identidad ]");
        ticket.Title.Should().Be("Solicitud de ayuda en validación de identidad · FT1-0000012");
        ticket.AffectedModule.Should().Be("Validación de Identidad");
        ticket.Environment.Should().Be(DrFlitDeployEnvironment.QA);
        ticket.RequesterName.Should().Be("Ana Prueba");
        ticket.RequesterEmail.Should().Be("ana@example.test");
        ticket.Detail.Should().Contain("No me carga la cámara").And.Contain("Foto del rostro").And.Contain("FT1-0000012");
        _store.TicketId.Should().Be(777);
        _store.Entries.Should().OnlyContain(e => e.TicketSynced && e.EmailSent);
        _store.Finished.Should().ContainSingle().Which.Should().Be(new FinishRecord(null, null));

        var mail = _sent.Should().ContainSingle().Subject;
        mail.ToEmail.Should().Be("soporte@flitsas.com");
        mail.Subject.Should().Be("Solicitud de ayuda en validación de identidad · FT1-0000012");
        mail.TemplateKey.Should().Be("identidad.solicitud-ayuda");
        mail.TenantId.Should().Be(PlatformTenants.Plataforma, "es un aviso interno por el canal SMTP de FLIT");
    }

    [Fact]
    public async Task El_correo_trae_la_novedad_y_el_contexto_pero_nunca_documento_ni_token()
    {
        _store.AddEntry("Dice <b>error</b> al subir", "anverso");

        await Sut().DispatchOneAsync(_store.RequestId, Ct);

        var html = System.Net.WebUtility.HtmlDecode(_sent.Single().HtmlBody);
        _sent.Single().HtmlBody.Should().NotContain("<b>error</b>", "la novedad del cliente va codificada");
        html.Should().Contain("Dice <b>error</b> al subir")
            .And.Contain("Documento (anverso)")
            .And.Contain("FT1-0000012")
            .And.Contain(_store.ValidationId.ToString())
            .And.Contain("Ana Prueba")
            .And.Contain("ana@example.test")
            .And.Contain("Compañía Demo S.A.S.")
            .And.Contain("vendedor");
        // El contexto del despacho no trae documento ni token: ni el correo ni el ticket pueden llevarlos.
        html.Should().NotContain("900111222").And.NotContain("/verificacion/");
        _tickets.Single().Detail.Should().NotContain("900111222").And.NotContain("/verificacion/");
    }

    // ── Reenvíos ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Reenvio_con_ticket_existente_agrega_un_comentario_al_mismo_Bug_y_no_crea_otro()
    {
        _store.TicketId = 555;
        _store.AddEntry("Sigo sin poder", "firma");

        var summary = await Sut().DispatchOneAsync(_store.RequestId, Ct);

        summary.Should().Be(new IdentityHelpDispatchSummary(1, 1, 0, 0, 1, 0));
        await _gateway.DidNotReceive().CreateBugAsync(
            Arg.Any<DrFlitSupportTicket>(), Arg.Any<IReadOnlyList<DrFlitTicketAttachment>>(), Arg.Any<CancellationToken>());
        var (workItem, html) = _comments.Should().ContainSingle().Subject;
        workItem.Should().Be(555);
        html.Should().Contain("Sigo sin poder").And.Contain("Firma");
        _store.Entries.Single().TicketSynced.Should().BeTrue();
        _store.TicketId.Should().Be(555);
    }

    [Fact]
    public async Task Reenvios_que_llegan_antes_de_que_exista_el_ticket_se_acumulan_en_una_sola_creacion()
    {
        _store.AddEntry("Primera novedad", "datos");
        _store.AddEntry("Segunda novedad", "rostro");

        await Sut().DispatchOneAsync(_store.RequestId, Ct);

        var ticket = _tickets.Should().ContainSingle().Subject;
        ticket.Detail.Should().Contain("Primera novedad").And.Contain("Segunda novedad");
        _comments.Should().BeEmpty("lo acumulado entra al crear el ticket");
        _store.Entries.Should().OnlyContain(e => e.TicketSynced);
        _sent.Should().HaveCount(2, "un correo por cada envío del cliente");
    }

    [Fact]
    public async Task Despues_de_crear_el_ticket_un_envio_nuevo_se_comenta_en_el_siguiente_ciclo()
    {
        _store.AddEntry("Primera", "datos");
        await Sut().DispatchOneAsync(_store.RequestId, Ct);
        _tickets.Should().ContainSingle();

        _store.AddEntry("Otra vez", "firma");
        await Sut().DispatchOneAsync(_store.RequestId, Ct);

        _tickets.Should().ContainSingle("no se crea un segundo Bug");
        _comments.Should().ContainSingle().Which.WorkItem.Should().Be(777);
    }

    // ── Fallos y reintentos ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Fallo_al_crear_el_ticket_deja_la_entrada_pendiente_con_espera_y_el_correo_igual_sale_y_luego_reintenta()
    {
        _gateway.CreateBugAsync(Arg.Any<DrFlitSupportTicket>(), Arg.Any<IReadOnlyList<DrFlitTicketAttachment>>(), Arg.Any<CancellationToken>())
            .Returns(DrFlitBugCreationResult.Failed("http_503"));
        _store.AddEntry("Ayuda", "firma");

        var first = await Sut().DispatchOneAsync(_store.RequestId, Ct);

        first.TicketsFallidos.Should().Be(1);
        first.CorreosEnviados.Should().Be(1, "un canal no bloquea al otro");
        var entry = _store.Entries.Single();
        entry.EmailSent.Should().BeTrue();
        entry.TicketSynced.Should().BeFalse();
        entry.TicketNextAttemptAt.Should().Be(T0.AddSeconds(30), "primer fallo: espera base");
        _store.TicketId.Should().BeNull();
        _store.Finished.Single().Should().Be(new FinishRecord(null, "http_503"));

        // Antes de vencer la espera no se vuelve a intentar.
        _clock.Now = T0.AddSeconds(10);
        (await Sut().DispatchOneAsync(_store.RequestId, Ct)).TicketsCreados.Should().Be(0);
        await _gateway.Received(1).CreateBugAsync(
            Arg.Any<DrFlitSupportTicket>(), Arg.Any<IReadOnlyList<DrFlitTicketAttachment>>(), Arg.Any<CancellationToken>());

        // Vencida la espera, el proveedor ya responde: se crea y se refleja todo, sin repetir el correo.
        _gateway.CreateBugAsync(Arg.Any<DrFlitSupportTicket>(), Arg.Any<IReadOnlyList<DrFlitTicketAttachment>>(), Arg.Any<CancellationToken>())
            .Returns(new DrFlitBugCreationResult(true, 888, null, 0, null));
        _clock.Now = T0.AddMinutes(2);
        var retry = await Sut().DispatchOneAsync(_store.RequestId, Ct);

        retry.TicketsCreados.Should().Be(1);
        _store.TicketId.Should().Be(888);
        _store.Entries.Single().TicketSynced.Should().BeTrue();
        _sent.Should().ContainSingle("el correo ya había salido");
    }

    [Fact]
    public async Task La_espera_crece_con_cada_fallo_y_tiene_tope()
    {
        _gateway.CreateBugAsync(Arg.Any<DrFlitSupportTicket>(), Arg.Any<IReadOnlyList<DrFlitTicketAttachment>>(), Arg.Any<CancellationToken>())
            .Returns(DrFlitBugCreationResult.Failed("timeout"));
        _store.AddEntry("Ayuda", null);
        var esperas = new List<TimeSpan>();

        for (var i = 0; i < 9; i++)
        {
            await Sut().DispatchOneAsync(_store.RequestId, Ct);
            esperas.Add(_store.Entries.Single().TicketNextAttemptAt!.Value - _clock.Now);
            _clock.Now = _store.Entries.Single().TicketNextAttemptAt!.Value;
        }

        esperas.Take(4).Should().Equal(
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(240));
        esperas.Max().Should().Be(TimeSpan.FromMinutes(60), "tope configurable de la espera");
    }

    [Fact]
    public async Task Fallo_del_correo_no_frena_el_ticket_y_el_correo_se_reintenta()
    {
        _email.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>())
            .Returns(EmailSendResult.Failed(EmailSendOutcome.ProviderUnavailable));
        _store.AddEntry("Ayuda", "datos");

        var summary = await Sut().DispatchOneAsync(_store.RequestId, Ct);

        summary.CorreosFallidos.Should().Be(1);
        summary.TicketsCreados.Should().Be(1, "el ticket sale aunque el correo falle");
        var entry = _store.Entries.Single();
        entry.EmailSent.Should().BeFalse();
        entry.EmailNextAttemptAt.Should().Be(T0.AddSeconds(30));
        _store.Finished.Single().Should().Be(new FinishRecord("ProviderUnavailable", null));
    }

    [Fact]
    public async Task Sin_PAT_configurado_el_ticket_queda_pendiente_con_espera_larga_y_el_correo_sale()
    {
        _gateway.CreateBugAsync(Arg.Any<DrFlitSupportTicket>(), Arg.Any<IReadOnlyList<DrFlitTicketAttachment>>(), Arg.Any<CancellationToken>())
            .Returns(DrFlitBugCreationResult.Failed("not_configured"));
        _store.AddEntry("Ayuda", "datos");

        var summary = await Sut().DispatchOneAsync(_store.RequestId, Ct);

        summary.CorreosEnviados.Should().Be(1);
        var entry = _store.Entries.Single();
        entry.TicketSynced.Should().BeFalse();
        entry.TicketNextAttemptAt.Should().Be(T0.AddMinutes(60), "no se insiste cada medio minuto sin credenciales");
    }

    [Fact]
    public async Task Fallo_al_comentar_conserva_el_orden_y_reintenta_solo_lo_pendiente()
    {
        _store.TicketId = 555;
        _store.AddEntry("Uno", "datos");
        _store.AddEntry("Dos", "firma");
        _gateway.AddCommentAsync(555, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DrFlitCommentResult.Failed("http_503"));

        await Sut().DispatchOneAsync(_store.RequestId, Ct);

        _store.Entries.Select(e => e.TicketSynced).Should().Equal(false, false);
        await _gateway.Received(1).AddCommentAsync(555, Arg.Any<string>(), Arg.Any<CancellationToken>());

        _gateway.AddCommentAsync(555, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(DrFlitCommentResult.Ok);
        _clock.Now = T0.AddMinutes(5);
        await Sut().DispatchOneAsync(_store.RequestId, Ct);

        _store.Entries.Should().OnlyContain(e => e.TicketSynced);
    }

    [Fact]
    public async Task Una_excepcion_inesperada_en_un_canal_no_pierde_la_solicitud_ni_frena_el_otro_y_libera_el_arrendamiento()
    {
        _gateway.CreateBugAsync(Arg.Any<DrFlitSupportTicket>(), Arg.Any<IReadOnlyList<DrFlitTicketAttachment>>(), Arg.Any<CancellationToken>())
            .Returns<DrFlitBugCreationResult>(_ => throw new InvalidOperationException("boom con ana@example.test"));
        _store.AddEntry("Ayuda", "datos");

        var summary = await Sut().DispatchOneAsync(_store.RequestId, Ct);

        summary.CorreosEnviados.Should().Be(1);
        summary.TicketsFallidos.Should().Be(1);
        _store.Entries.Single().TicketSynced.Should().BeFalse();
        _store.Finished.Should().ContainSingle("siempre se libera el arrendamiento");
        _store.Finished.Single().TicketError.Should().Be("InvalidOperationException", "solo el tipo, nunca el mensaje (puede traer PII)");
    }

    [Fact]
    public async Task Sin_correo_de_soporte_configurado_no_envia_y_lo_deja_pendiente_sin_romper_el_ticket()
    {
        _options.SupportEmail = " ";
        _store.AddEntry("Ayuda", "datos");

        var summary = await Sut().DispatchOneAsync(_store.RequestId, Ct);

        summary.CorreosEnviados.Should().Be(0);
        summary.TicketsCreados.Should().Be(1);
        await _email.DidNotReceive().SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>());
        _store.Entries.Single().EmailSent.Should().BeFalse();
    }

    [Fact]
    public async Task RunAsync_reclama_y_despacha_todas_las_solicitudes_del_lote()
    {
        _store.AddEntry("Ayuda", "datos");

        var summary = await Sut().RunAsync(Ct);

        summary.Solicitudes.Should().Be(1);
        _store.Claimed.Should().Be(1);
        _tickets.Should().ContainSingle();
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 60)]
    [InlineData(5, 480)]
    [InlineData(8, 3600)]
    [InlineData(50, 3600)]
    public void Backoff_es_exponencial_desde_la_base_con_tope(int intentos, int segundosEsperados) =>
        new IdentityHelpOptions().Backoff(intentos).TotalSeconds.Should().Be(segundosEsperados);

    // ── Fakes ───────────────────────────────────────────────────────────────────────────────

    private sealed record FinishRecord(string? EmailError, string? TicketError);

    private sealed class MutableTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeEntry(Guid id, string novedad, string? paso, DateTimeOffset createdAt)
    {
        public Guid Id { get; } = id;

        public string Novedad { get; } = novedad;

        public string? Paso { get; } = paso;

        public DateTimeOffset CreatedAt { get; } = createdAt;

        public bool EmailSent { get; set; }

        public int EmailAttempts { get; set; }

        public DateTimeOffset? EmailNextAttemptAt { get; set; }

        public bool TicketSynced { get; set; }

        public int TicketAttempts { get; set; }

        public DateTimeOffset? TicketNextAttemptAt { get; set; }
    }

    /// <summary>Almacén en memoria del despacho: misma semántica de «pendiente / vencido» que el SQL real.</summary>
    private sealed class FakeStore : IIdentityHelpDispatchStore
    {
        public Guid RequestId { get; } = Guid.NewGuid();

        public Guid ValidationId { get; } = Guid.NewGuid();

        public int? TicketId { get; set; }

        public int Claimed { get; private set; }

        public List<FakeEntry> Entries { get; } = [];

        public List<FinishRecord> Finished { get; } = [];

        public void AddEntry(string novedad, string? paso) =>
            Entries.Add(new FakeEntry(Guid.NewGuid(), novedad, paso, T0.AddSeconds(Entries.Count)));

        public Task<IReadOnlyList<Guid>> ClaimAsync(DateTimeOffset now, TimeSpan lease, int batch, CancellationToken ct = default)
        {
            Claimed++;
            return Task.FromResult<IReadOnlyList<Guid>>([RequestId]);
        }

        public Task<HelpDispatchContext?> LoadAsync(Guid requestId, DateTimeOffset now, CancellationToken ct = default)
        {
            var entries = Entries
                .Where(e => !e.EmailSent || !e.TicketSynced)
                .Select(e => new HelpDispatchEntry(
                    e.Id, e.Novedad, e.Paso, e.CreatedAt,
                    !e.EmailSent, !e.EmailSent && (e.EmailNextAttemptAt is null || e.EmailNextAttemptAt <= now), e.EmailAttempts,
                    !e.TicketSynced, !e.TicketSynced && (e.TicketNextAttemptAt is null || e.TicketNextAttemptAt <= now), e.TicketAttempts))
                .ToList();
            return Task.FromResult<HelpDispatchContext?>(new HelpDispatchContext(
                new HelpDispatchHeader(RequestId, Guid.NewGuid(), ValidationId, Guid.NewGuid(), TicketId),
                entries, "Ana Prueba", "ana@example.test", 2, "vendedor", "FT1-0000012", "Compañía Demo S.A.S."));
        }

        public Task MarkEmailSentAsync(Guid entryId, DateTimeOffset now, CancellationToken ct = default)
        {
            var e = Entries.Single(x => x.Id == entryId);
            e.EmailSent = true;
            e.EmailAttempts++;
            e.EmailNextAttemptAt = null;
            return Task.CompletedTask;
        }

        public Task MarkEmailFailedAsync(Guid entryId, DateTimeOffset nextAttemptAt, CancellationToken ct = default)
        {
            var e = Entries.Single(x => x.Id == entryId);
            e.EmailAttempts++;
            e.EmailNextAttemptAt = nextAttemptAt;
            return Task.CompletedTask;
        }

        public Task MarkTicketCreatedAsync(Guid requestId, int ticketId, IReadOnlyCollection<Guid> entryIds, DateTimeOffset now, CancellationToken ct = default)
        {
            TicketId = ticketId;
            foreach (var e in Entries.Where(x => entryIds.Contains(x.Id)))
            {
                e.TicketSynced = true;
                e.TicketAttempts++;
                e.TicketNextAttemptAt = null;
            }

            return Task.CompletedTask;
        }

        public Task MarkTicketSyncedAsync(Guid entryId, DateTimeOffset now, CancellationToken ct = default)
        {
            var e = Entries.Single(x => x.Id == entryId);
            e.TicketSynced = true;
            e.TicketAttempts++;
            e.TicketNextAttemptAt = null;
            return Task.CompletedTask;
        }

        public Task MarkTicketFailedAsync(Guid entryId, DateTimeOffset nextAttemptAt, CancellationToken ct = default)
        {
            var e = Entries.Single(x => x.Id == entryId);
            e.TicketAttempts++;
            e.TicketNextAttemptAt = nextAttemptAt;
            return Task.CompletedTask;
        }

        public Task FinishAsync(
            Guid requestId, int emailAttempts, string? emailError, int ticketAttempts, string? ticketError, DateTimeOffset now, CancellationToken ct = default)
        {
            Finished.Add(new FinishRecord(emailError, ticketError));
            return Task.CompletedTask;
        }
    }
}

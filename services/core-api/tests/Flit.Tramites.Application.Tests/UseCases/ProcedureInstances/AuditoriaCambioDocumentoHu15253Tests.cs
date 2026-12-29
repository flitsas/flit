using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #15253 — cada cambio con motivo deja línea de auditoría en el mismo guardado, y los consolidados armados antes del
/// cambio salen del trámite porque contienen el documento anterior.
/// </summary>
public sealed class AuditoriaCambioDocumentoHu15253Tests
{
    private static readonly byte[] Pdf = "%PDF-1.7 sintetico"u8.ToArray();

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IResolvedChecklistMatrixProvider _matrix = Substitute.For<IResolvedChecklistMatrixProvider>();
    private readonly IDocumentTypeCatalog _catalog = Substitute.For<IDocumentTypeCatalog>();
    private readonly IAttachmentStorage _storage = Substitute.For<IAttachmentStorage>();
    private readonly List<ProcedureInstanceAttachmentVersion> _versiones = [];
    private readonly List<ProcedureInstanceEvent> _events = [];
    private readonly Guid _id = Guid.NewGuid();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public AuditoriaCambioDocumentoHu15253Tests()
    {
        _repo.AddEventAsync(Arg.Do<ProcedureInstanceEvent>(e => _events.Add(e)), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _repo.When(r => r.Add(Arg.Any<ProcedureInstanceAttachmentVersion>()))
            .Do(c => _versiones.Add(c.Arg<ProcedureInstanceAttachmentVersion>()));
        _repo.ListAttachmentIdsReferencedByRevocationAsync(_id, _tenant, Arg.Any<CancellationToken>())
            .Returns(new List<Guid>());
        _catalog.ListSystemGeneratedCodesAsync(Arg.Any<CancellationToken>())
            .Returns(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        _catalog.ListNamesAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        _matrix.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ResolvedChecklistDoc> { new("soat", "SOAT", false, 0) });
        _storage.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFile("ruta/nueva", "hash-servidor", Pdf.Length));
    }

    [Fact]
    public async Task AC1_Reemplazo_AuditaTramiteDocumentoSuperAdminMotivoFechaEIp()
    {
        var anterior = Adjunto("soat");
        Instance(TramiteEstado.Aprobado, anterior);
        var registro = new RegistroCambioDocumentoFalso(_repo);

        var (result, error) = await CargarAsync("soat", registro, ip: "203.0.113.7");

        error.Should().BeNull();
        var linea = registro.Cambios.Should().ContainSingle().Subject;
        linea.Should().BeEquivalentTo(new
        {
            TenantId = _tenant,
            TramiteId = _id,
            Radicado = "TRM-2026-000002",
            Documento = "soat",
            Operacion = CambioDocumentoAuditado.Reemplazo,
            UsuarioId = (Guid?)_userId,
            Motivo = "Corrección del expediente",
            ClientIp = "203.0.113.7",
            AttachmentId = (Guid?)result!.AttachmentId,
            Archivo = "nuevo.pdf",
        });
        linea.AnterioresIds.Should().Equal(anterior.Id);
        linea.AnterioresArchivos.Should().Equal("soat_previo.pdf");
        linea.Fecha.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task AC1_PrimeraCarga_SeAuditaComoAlta()
    {
        Instance(TramiteEstado.Aprobado);
        var registro = new RegistroCambioDocumentoFalso(_repo);

        await CargarAsync("soat", registro);

        registro.Cambios.Should().ContainSingle().Which.Operacion.Should().Be(CambioDocumentoAuditado.Alta);
    }

    [Fact]
    public async Task AC1_Retiro_DelSuperAdmin_SeAudita()
    {
        var adjunto = Adjunto("soat");
        Instance(TramiteEstado.Borrador, adjunto);
        var registro = new RegistroCambioDocumentoFalso(_repo);

        var error = await new DeleteAttachmentHandler(_repo, _storage, registro: registro).HandleAsync(
            _id, _tenant, adjunto.Id, _userId, new RetiroSuperAdmin(" No correspondía ", "198.51.100.4"), _ct);

        error.Should().BeNull();
        registro.Cambios.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Documento = "soat",
            Operacion = CambioDocumentoAuditado.Retiro,
            UsuarioId = (Guid?)_userId,
            Motivo = "No correspondía",
            ClientIp = "198.51.100.4",
            AttachmentId = (Guid?)null,
        });
    }

    [Fact]
    public async Task AC2_SiNoSePuedeAuditar_NoSeGuardaNada()
    {
        Instance(TramiteEstado.Aprobado, Adjunto("soat"));
        var registro = new RegistroCambioDocumentoFalso(_repo) { Falla = new InvalidOperationException("sin auditoría") };

        var intento = () => CargarAsync("soat", registro);

        await intento.Should().ThrowAsync<InvalidOperationException>();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC2_RetiroDeSuperAdmin_SinRegistroDeAuditoria_NoSeEjecuta()
    {
        var adjunto = Adjunto("soat");
        Instance(TramiteEstado.Borrador, adjunto);

        var intento = () => new DeleteAttachmentHandler(_repo, _storage).HandleAsync(
            _id, _tenant, adjunto.Id, _userId, new RetiroSuperAdmin("No correspondía"), _ct);

        await intento.Should().ThrowAsync<InvalidOperationException>();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("consolidado", "system")]
    [InlineData("consolidado", "user")]
    [InlineData("consolidado", "migration")]
    [InlineData("consolidado_maestro", "system")]
    public async Task Reemplazo_RetiraElConsolidadoAnterior_AlAlmacenReservado_SinBorrarElBinario(string tipo, string source)
    {
        var anterior = Adjunto("soat");
        var consolidado = Adjunto(tipo, source);
        var instance = Instance(TramiteEstado.Aprobado, anterior, consolidado);
        var registro = new RegistroCambioDocumentoFalso(_repo);

        var (result, _) = await CargarAsync("soat", registro);

        instance.Attachments.Should().ContainSingle().Which.Id.Should().Be(result!.AttachmentId);
        _versiones.Select(v => v.Id).Should().BeEquivalentTo([anterior.Id, consolidado.Id]);
        _storage.DidNotReceive().Delete(Arg.Any<string>());
        result.PreviousAttachmentIds.Should().Equal([anterior.Id], "el consolidado no es un anterior del documento");
        registro.Cambios.Single().ConsolidadosRetiradosIds.Should().Equal(consolidado.Id);
    }

    [Fact]
    public async Task PrimeraCarga_SinNadaQueRetirar_DejaElConsolidado()
    {
        var consolidado = Adjunto("consolidado", "user");
        var instance = Instance(TramiteEstado.Aprobado, consolidado);

        await CargarAsync("soat", new RegistroCambioDocumentoFalso(_repo));

        instance.Attachments.Should().Contain(consolidado);
        _versiones.Should().BeEmpty();
    }

    [Fact]
    public async Task RetiroDelSuperAdmin_RetiraTambienElConsolidado()
    {
        var adjunto = Adjunto("soat");
        var maestro = Adjunto("consolidado_maestro", "system");
        var instance = Instance(TramiteEstado.Borrador, adjunto, maestro);

        await new DeleteAttachmentHandler(_repo, _storage, registro: new RegistroCambioDocumentoFalso(_repo))
            .HandleAsync(_id, _tenant, adjunto.Id, _userId, new RetiroSuperAdmin("No correspondía"), _ct);

        instance.Attachments.Should().BeEmpty();
        _versiones.Select(v => v.Id).Should().BeEquivalentTo([adjunto.Id, maestro.Id]);
        _storage.DidNotReceive().Delete(Arg.Any<string>());
    }

    [Fact]
    public async Task LaLineaDeTiempo_DiceQueElCambioLoHizoUnSuperAdmin()
    {
        Instance(TramiteEstado.Aprobado, Adjunto("soat"));
        await CargarAsync("soat", new RegistroCambioDocumentoFalso(_repo));
        var evento = _events.Single();

        StatusHistoryModificacionLectura.TryProject(
            evento.Tipo, evento.Id, evento.CreatedAt, evento.CreatedBy, evento.Payload, out var fila).Should().BeTrue();

        fila.ActorRol.Should().Be("Super Admin");
    }

    [Fact]
    public void LaLineaDeTiempo_DeUnEventoSinRolGuardado_NoLoInventa()
    {
        StatusHistoryModificacionLectura.TryProject(
                "documento_cargado_admin", Guid.NewGuid(), DateTimeOffset.UtcNow, _userId,
                """{"tipo":"soat","observacion":"x"}""", out var fila)
            .Should().BeTrue();

        fila.ActorRol.Should().BeNull();
    }

    private ProcedureInstance Instance(string status, params ProcedureInstanceAttachment[] adjuntos)
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = _id,
            TenantId = _tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000002",
            Status = status,
            ChecklistEstado = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        foreach (var a in adjuntos)
            instance.Attachments.Add(a);
        _repo.GetByIdWithAttachmentsAsync(_id, _tenant, _ct).Returns(instance);
        _repo.GetByIdWithChecklistGraphAsync(_id, _tenant, _ct).Returns(instance);
        return instance;
    }

    private ProcedureInstanceAttachment Adjunto(string tipo, string source = "user") => new()
    {
        Id = Guid.NewGuid(),
        TenantId = _tenant,
        ProcedureInstanceId = _id,
        Tipo = tipo,
        Filename = $"{tipo}_previo.pdf",
        Mimetype = "application/pdf",
        Source = source,
        StoragePath = $"ruta/{Guid.NewGuid():N}",
        UploadedAt = DateTimeOffset.UtcNow.AddDays(-1),
    };

    private Task<(AdminCargarDocumentoResult? Result, string? Error)> CargarAsync(
        string tipo, IRegistroCambioDocumento registro, string? ip = null) =>
        new AdminCargarDocumentoHandler(
            _repo, _storage, new AdminDocumentoTiposHandler(new GetChecklistHandler(_repo, _matrix, _catalog), _repo, _catalog),
            registro, new AttachmentValidator(_catalog)).HandleAsync(
            _id,
            _tenant,
            new AdminCargarDocumentoInput(
                tipo, "Corrección del expediente", "nuevo.pdf", "application/pdf", Pdf.Length, new MemoryStream(Pdf),
                ClientIp: ip),
            _userId,
            _ct);
}

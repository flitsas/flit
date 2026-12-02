using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances.Tracking;

// Épica #14781 — el PDF de tracking muestra EXACTAMENTE lo que la pantalla: mismas filas, todas las páginas,
// orden ascendente, y el alcance del propio detalle (tenant y familia).
public sealed class TrackingPdfContentTests
{
    private static readonly Guid InstanceId = Guid.NewGuid();
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid GestorId = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 15, 0, 0, TimeSpan.Zero);

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();

    private static List<ProcedureInstanceStatusHistoryEntry> Estados(int n) =>
        Enumerable.Range(0, n)
            .Select(i => new ProcedureInstanceStatusHistoryEntry(
                Guid.NewGuid(), i == 0 ? null : $"e{i - 1}", $"e{i}", T0.AddMinutes(i * 2), GestorId, "Ana Gestora", i % 7 == 0 ? $"motivo {i}" : null))
            .ToList();

    private static List<ProcedureInstanceModificacionEntry> Datos(int n) =>
        Enumerable.Range(0, n)
            .Select(i => new ProcedureInstanceModificacionEntry(
                Guid.NewGuid(), "Placa", "placa", $"AAA{i:000}", $"BBB{i:000}", T0.AddMinutes(i * 2 + 1), GestorId, "Ana Gestora", "Empresa Uno"))
            .ToList();

    private void Paginar(List<ProcedureInstanceStatusHistoryEntry> estados, List<ProcedureInstanceModificacionEntry> datos)
    {
        // Mismo orden descendente que el repositorio real, paginado por skip/take.
        var e = estados.OrderByDescending(x => x.ChangedAt).ThenByDescending(x => x.Id).ToList();
        var d = datos.OrderByDescending(x => x.ChangedAt).ThenByDescending(x => x.Id).ToList();
        _repo.GetStatusHistoryPageAsync(InstanceId, TenantId, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => (((IReadOnlyList<ProcedureInstanceStatusHistoryEntry>)e.Skip(ci.ArgAt<int>(2)).Take(ci.ArgAt<int>(3)).ToList()), e.Count));
        _repo.GetModificacionesPageAsync(InstanceId, TenantId, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => (((IReadOnlyList<ProcedureInstanceModificacionEntry>)d.Skip(ci.ArgAt<int>(2)).Take(ci.ArgAt<int>(3)).ToList()), d.Count));
    }

    [Fact]
    public async Task MasDeCienMovimientos_SeLeenTodasLasPaginasSinCorte_YEnOrdenAscendente()
    {
        var ct = TestContext.Current.CancellationToken;
        Paginar(Estados(250), Datos(130));

        var (rows, error) = await new GetStatusHistoryHandler(_repo).HandleAllAsync(InstanceId, TenantId, ct);

        error.Should().BeNull();
        var lista = rows!;
        lista.Should().HaveCount(380);
        lista.Select(r => r.Id).Distinct().Should().HaveCount(380, "ningún movimiento se duplica entre páginas");
        lista.Select(r => r.ChangedAt).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task HastaCienMovimientos_MismosCamposQueLaPaginaDelStatusHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        Paginar(Estados(30), Datos(20));
        var handler = new GetStatusHistoryHandler(_repo);

        var (todos, _) = await handler.HandleAllAsync(InstanceId, TenantId, ct);
        var (pagina, _) = await handler.HandleAsync(InstanceId, TenantId, 1, 100, ct);

        todos!.OrderByDescending(m => m.ChangedAt).ThenByDescending(m => m.Id)
            .Should().BeEquivalentTo(pagina!.Modificaciones, o => o.WithStrictOrdering(),
                "el PDF muestra los mismos campos que el JSON de la pantalla");
    }

    [Fact]
    public async Task SinMovimientos_DevuelveListaVacia_NoError()
    {
        var ct = TestContext.Current.CancellationToken;
        Paginar([], []);

        var (rows, error) = await new GetStatusHistoryHandler(_repo).HandleAllAsync(InstanceId, TenantId, ct);

        error.Should().BeNull();
        rows.Should().BeEmpty();
    }

    [Fact]
    public async Task TramiteDeOtroTenant_NoEncontrado()
    {
        var ct = TestContext.Current.CancellationToken;
        _repo.GetStatusHistoryPageAsync(InstanceId, TenantId, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns((ValueTuple<IReadOnlyList<ProcedureInstanceStatusHistoryEntry>, int>?)null);

        var (rows, error) = await new GetStatusHistoryHandler(_repo).HandleAllAsync(InstanceId, TenantId, ct);

        rows.Should().BeNull();
        error.Should().NotBeNull();
    }

    private static ProcedureInstance Instancia() => new()
    {
        Id = InstanceId,
        TenantId = TenantId,
        ReferenceNumber = "FT1-0000123",
        Plate = "ABC123",
        CreatedByUserId = GestorId,
        ProcedureType = ProcedureTypeFixture.Matricula,
    };

    private GetTrackingPdfContentHandler Handler(IProcedureFamilyPermissionGate? gate = null) =>
        new(_repo, new GetStatusHistoryHandler(_repo), gate);

    [Fact]
    public async Task Contenido_LlevaCabeceraYResponsableDelGestor()
    {
        var ct = TestContext.Current.CancellationToken;
        Paginar(Estados(3), []);
        _repo.GetByIdWithDetailsAsync(InstanceId, TenantId, Arg.Any<CancellationToken>()).Returns(Instancia());
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [GestorId] = "Ana Gestora" });
        _repo.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [TenantId] = "Empresa Uno" });

        var (content, error) = await Handler().HandleAsync(InstanceId, TenantId, ct);

        error.Should().BeNull();
        content!.Header.Should().Be(new TrackingPdfHeader("FT1-0000123", "ABC123", "Empresa Uno", null, "Ana Gestora"));
        content.Rows.Should().HaveCount(3);
        content.Rows.Select(r => r.Fecha).Should().BeInAscendingOrder();
        content.Rows.Should().OnlyContain(r => r.Responsable == "Ana Gestora");
        content.Rows[1].Detalle.Should().Be("E0 → E1");
        content.Rows.Should().OnlyContain(r => r.Tipo == "estado");
    }

    [Fact]
    public async Task MotivoYEtiqueta_SeSanean_ConLasPalabrasProhibidas()
    {
        var ct = TestContext.Current.CancellationToken;
        var estado = new ProcedureInstanceStatusHistoryEntry(
            Guid.NewGuid(), "a", "b", T0, GestorId, "Ana", "Rechazo por validación manual de Kyverum simulado (migración V1) del proveedor");
        var dato = new ProcedureInstanceModificacionEntry(
            Guid.NewGuid(), "Etiqueta manual", "x", "proveedor", "migrado", T0.AddMinutes(1), GestorId, "Ana", "Empresa");
        Paginar([estado], [dato]);
        _repo.GetByIdWithDetailsAsync(InstanceId, TenantId, Arg.Any<CancellationToken>()).Returns(Instancia());
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<Guid, string>());
        _repo.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<Guid, string>());

        var (content, _) = await Handler().HandleAsync(InstanceId, TenantId, ct);

        var texto = string.Join("\n", content!.Rows.SelectMany(r => new[] { r.Detalle, r.Motivo }));
        foreach (var p in TrackingPdfSaneo.PalabrasProhibidas)
            texto.Should().NotContainEquivalentOf(p);
    }

    [Fact]
    public async Task OtroTenantOFueraDeAlcance_NoSeGeneraContenido()
    {
        var ct = TestContext.Current.CancellationToken;
        _repo.GetByIdWithDetailsAsync(InstanceId, TenantId, Arg.Any<CancellationToken>()).Returns((ProcedureInstance?)null);

        var (content, error) = await Handler().HandleAsync(InstanceId, TenantId, ct);

        content.Should().BeNull();
        error.Should().Be(GetTrackingPdfContentHandler.NoEncontrado);
    }

    [Fact]
    public async Task FamiliaSinPermisoDeLectura_EsFueraDeAlcance()
    {
        var ct = TestContext.Current.CancellationToken;
        _repo.GetByIdWithDetailsAsync(InstanceId, TenantId, Arg.Any<CancellationToken>()).Returns(Instancia());
        var gate = Substitute.For<IProcedureFamilyPermissionGate>();
        gate.CanRead(Arg.Any<Flit.Tramites.Domain.Enums.ProcedureFamily>()).Returns(false);

        var (content, error) = await Handler(gate).HandleAsync(InstanceId, TenantId, ct);

        content.Should().BeNull();
        error.Should().Be(GetTrackingPdfContentHandler.FueraDeAlcance);
        await _repo.DidNotReceive().GetStatusHistoryPageAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reasignacion_ElResponsableDeEsaFilaEsElGestorNuevo()
    {
        var ct = TestContext.Current.CancellationToken;
        var nuevoId = Guid.NewGuid();
        var cuando = T0.AddMinutes(10);
        var reasignacion = new ProcedureInstanceModificacionEntry(
            Guid.NewGuid(), "Reasignación de gestor", "reasignacion_gestor", "", "Reasignación de gestor", cuando, GestorId, "Ana Gestora", "Empresa Uno");
        Paginar(Estados(2), [reasignacion]);
        var instancia = Instancia();
        instancia.Events.Add(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(), TenantId = TenantId, ProcedureInstanceId = InstanceId, Tipo = "reasignar_gestor_admin",
            CreatedAt = cuando, CreatedBy = GestorId,
            Payload = $$"""{"new_assigned_to_user_id":"{{nuevoId}}"}""",
        });
        _repo.GetByIdWithDetailsAsync(InstanceId, TenantId, Arg.Any<CancellationToken>()).Returns(instancia);
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [GestorId] = "Ana Gestora", [nuevoId] = "Beto Nuevo" });
        _repo.GetUserEmailsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
        _repo.GetUserCompaniasAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());

        var (content, _) = await Handler().HandleAsync(InstanceId, TenantId, ct);

        content!.Rows.Single(r => r.Detalle.StartsWith("Reasignación de gestor")).Responsable.Should().Be("Beto Nuevo");
        content.Rows.Where(r => !r.Detalle.StartsWith("Reasignación de gestor")).Should().OnlyContain(r => r.Responsable == "Ana Gestora");
    }
}

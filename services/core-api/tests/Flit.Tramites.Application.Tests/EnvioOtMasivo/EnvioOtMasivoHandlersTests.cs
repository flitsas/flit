using Flit.Tramites.Application.EnvioOtMasivo;
using Flit.Tramites.Domain.Entities.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;
using static Flit.Tramites.Application.Tests.EnvioOtMasivo.EnvioOtMasivoTestKit;

namespace Flit.Tramites.Application.Tests.EnvioOtMasivo;

/// <summary>HU #14910 — vista previa, creación idempotente (clave global), consulta y reintento.</summary>
public sealed class EnvioOtMasivoHandlersTests
{
    private static readonly Guid Usuario = Guid.NewGuid();
    private readonly FakeEnvioOtMasivoRepository _repo = new();

    private EnvioOtMasivoCrearLoteHandler Crear(IProcedureInstanceRepository tramites, IProcedureInstanceOwnerLookup? owners = null) =>
        new(new EnvioOtMasivoEvaluador(tramites, FirmaGate(), owners ?? Owners()), _repo, TimeProvider.System);

    // ── AC1: vista previa ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task VistaPrevia_ResumenPorVeredicto_YCompaniaSoloParaSuperAdmin()
    {
        var a = Tramite(TenantA, "RA");
        var b = Tramite(TenantB, "RB");
        var repo = Repo(a, b);
        var sut = new EnvioOtMasivoVistaPreviaHandler(new EnvioOtMasivoEvaluador(repo, FirmaGate(), Owners(a, b)), repo);

        var sa = await sut.HandleAsync(SuperAdmin(), Lote("LT-1", a, b), Ct);
        var user = await sut.HandleAsync(Compania(TenantA), Lote("LT-1", a, b), Ct);

        sa.Resumen.Should().Be(new EnvioOtMasivoResumen(2, 0, 0, 0, 0, 0));
        sa.Companias.Should().ContainKey(TenantA).And.ContainKey(TenantB);
        user.Resumen.Should().Be(new EnvioOtMasivoResumen(1, 0, 0, 0, 1, 0));
        user.Companias.Should().BeEmpty("el usuario de compañía no recibe nombres de otras compañías");
        user.Items[1].TenantId.Should().BeNull();
    }

    // ── AC2: crear lote ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Crear_ComoUsuarioDeCompania_LoteMixto_NoFallaEntero_ElAjenoEsNoEncontrado()
    {
        var propio1 = Tramite(TenantA, "R1");
        var propio2 = Tramite(TenantA, "R2", "preasignacion");
        var ajeno = Tramite(TenantB, "R3");
        var sut = Crear(Repo(propio1, propio2, ajeno));

        var r = await sut.HandleAsync(Compania(TenantA), Usuario, Lote("LT-0001", propio1, propio2, ajeno), Ct);

        r.Creacion.Should().Be(EnvioOtMasivoCreacion.Creado);
        (r.Total, r.Listos, r.Omitidos, r.Estado).Should().Be((3, 1, 2, "en_cola"));
        var lote = _repo.Lotes.Single();
        (lote.TenantId, lote.Origen, lote.ScopeTenantId, lote.CreatedBy).Should().Be((TenantA, "tramites", (Guid?)null, Usuario));
        var items = lote.Items.OrderBy(i => i.Linea).ToList();
        items.Select(i => (i.Resultado, i.Codigo)).Should().Equal(
            ("pendiente", null), ("omitido", "no_asignado"), ("omitido", "no_encontrado"));
        items[0].TenantId.Should().Be(TenantA);
        items[2].TenantId.Should().BeNull("no se guarda la compañía ajena");
        items[2].Detalle.Should().Be(items.Single(i => i.Codigo == "no_encontrado").Detalle);
    }

    [Fact]
    public async Task Crear_ComoSuperAdmin_LoteMixto_GuardaElTenantDeCadaItem_SinTenantEnElLote()
    {
        var a = Tramite(TenantA, "RA");
        var b = Tramite(TenantB, "RB");
        var sut = Crear(Repo(a, b), Owners(a, b));

        var r = await sut.HandleAsync(SuperAdmin(), Usuario, Lote("LT-0002", a, b), Ct);

        r.Listos.Should().Be(2);
        var lote = _repo.Lotes.Single();
        (lote.TenantId, lote.Origen, lote.ScopeTenantId).Should().Be(((Guid?)null, "superadmin", (Guid?)null));
        lote.Items.OrderBy(i => i.Linea).Select(i => i.TenantId).Should().Equal(TenantA, TenantB);
    }

    [Fact]
    public async Task Crear_SuperAdminAcotado_GuardaElScope_YLosDeOtraCompaniaSonNoEncontrado()
    {
        var a = Tramite(TenantA, "RA");
        var b = Tramite(TenantB, "RB");
        var sut = Crear(Repo(a, b), Owners(a, b));

        await sut.HandleAsync(SuperAdmin(TenantA), Usuario, Lote("LT-0003", a, b), Ct);

        var lote = _repo.Lotes.Single();
        lote.ScopeTenantId.Should().Be(TenantA);
        lote.Items.OrderBy(i => i.Linea).Select(i => i.Codigo).Should().Equal(null, "no_encontrado");
    }

    [Fact]
    public async Task Crear_SinNadaListo_NaceTerminado()
    {
        var t = Tramite(TenantA, "R1", "entregado");

        var r = await Crear(Repo(t)).HandleAsync(Compania(TenantA), Usuario, Lote("LT-1", t), Ct);

        r.Estado.Should().Be("terminado");
        _repo.Lotes.Single().FinishedAt.Should().NotBeNull();
        _repo.Items.Single().Codigo.Should().Be("ya_entregado");
    }

    // ── AC6: idempotencia por clave GLOBAL ───────────────────────────────────────────────────────────

    [Fact]
    public async Task ClaveRepetidaEnLaMismaCompania_DevuelveElMismoLote_SinCrearOtro()
    {
        var t = Tramite(TenantA, "R1");
        var sut = Crear(Repo(t));
        var primero = await sut.HandleAsync(Compania(TenantA), Usuario, Lote("LT-0001", t), Ct);

        var segundo = await sut.HandleAsync(Compania(TenantA), Usuario, Lote("LT-0001", t), Ct);

        segundo.Creacion.Should().Be(EnvioOtMasivoCreacion.Existente);
        segundo.BatchId.Should().Be(primero.BatchId);
        _repo.Lotes.Should().HaveCount(1);
    }

    [Fact]
    public async Task ClaveDeUnLoteDeOtraCompania_Es409ClaveEnUso_SinRevelarNada()
    {
        var a = Tramite(TenantA, "RA");
        var b = Tramite(TenantB, "RB");
        var repo = Repo(a, b);
        await Crear(repo).HandleAsync(Compania(TenantA), Usuario, Lote("LT-0001", a), Ct);

        var r = await Crear(repo).HandleAsync(Compania(TenantB), Usuario, Lote("LT-0001", b), Ct);

        r.Creacion.Should().Be(EnvioOtMasivoCreacion.ClaveEnUso);
        r.BatchId.Should().Be(Guid.Empty);
        (r.Total, r.Listos, r.Estado).Should().Be((0, 0, string.Empty));
        _repo.Lotes.Should().HaveCount(1);
    }

    [Fact]
    public async Task ClaveDeUnLoteDeSuperAdmin_ParaUnUsuarioDeCompania_Es409_YElSuperAdminVeCualquiera()
    {
        var a = Tramite(TenantA, "RA");
        var repo = Repo(a);
        var owners = Owners(a);
        var creado = await Crear(repo, owners).HandleAsync(SuperAdmin(), Usuario, Lote("LT-0009", a), Ct);

        var compania = await Crear(repo, owners).HandleAsync(Compania(TenantA), Usuario, Lote("LT-0009", a), Ct);
        var otraVez = await Crear(repo, owners).HandleAsync(SuperAdmin(), Usuario, Lote("LT-0009", a), Ct);

        compania.Creacion.Should().Be(EnvioOtMasivoCreacion.ClaveEnUso);
        otraVez.Creacion.Should().Be(EnvioOtMasivoCreacion.Existente);
        otraVez.BatchId.Should().Be(creado.BatchId);
    }

    [Fact]
    public async Task SuperAdmin_ReenviaLaClaveDeUnLoteDeCompania_Es200ConElMismoLote()
    {
        var a = Tramite(TenantA, "RA");
        var repo = Repo(a);
        var creado = await Crear(repo).HandleAsync(Compania(TenantA), Usuario, Lote("LT-0010", a), Ct);

        var r = await Crear(repo, Owners(a)).HandleAsync(SuperAdmin(), Usuario, Lote("LT-0010", a), Ct);

        r.Creacion.Should().Be(EnvioOtMasivoCreacion.Existente);
        r.BatchId.Should().Be(creado.BatchId);
    }

    [Fact]
    public async Task CarreraDeIdempotencia_SiElGuardadoPierdeLaClave_DevuelveElGanador()
    {
        var t = Tramite(TenantA, "R1");
        var repo = Substitute.For<IEnvioOtMasivoRepository>();
        var ganador = new EnvioOtMasivoLote { Id = Guid.NewGuid(), TenantId = TenantA, Clave = "LT-5", Total = 1, Listos = 1 };
        repo.GetByClaveAsync("LT-5", Arg.Any<CancellationToken>()).Returns((EnvioOtMasivoLote?)null, ganador);
        repo.TryAddAsync(Arg.Any<EnvioOtMasivoLote>(), Arg.Any<CancellationToken>()).Returns(false);
        var sut = new EnvioOtMasivoCrearLoteHandler(
            new EnvioOtMasivoEvaluador(Repo(t), FirmaGate(), Owners()), repo, TimeProvider.System);

        var r = await sut.HandleAsync(Compania(TenantA), Usuario, Lote("LT-5", t), Ct);

        r.Creacion.Should().Be(EnvioOtMasivoCreacion.Existente);
        r.BatchId.Should().Be(ganador.Id);
    }

    // ── AC3: consulta (404 fuera de alcance) ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Consulta_ContadoresYAlcance()
    {
        var a = Tramite(TenantA, "RA");
        var b = Tramite(TenantA, "RB", "entregado");
        var repo = Repo(a, b);
        var creado = await Crear(repo).HandleAsync(Compania(TenantA), Usuario, Lote("LT-1", a, b), Ct);
        var sut = new EnvioOtMasivoConsultaHandler(_repo, repo);

        var propio = await sut.GetAsync(TenantA, creado.BatchId, Ct);
        var ajeno = await sut.GetAsync(TenantB, creado.BatchId, Ct);
        var superAdmin = await sut.GetAsync(null, creado.BatchId, Ct);

        propio!.Should().BeEquivalentTo(new { Clave = "LT-1", Estado = "en_cola", Total = 2, Pendientes = 1, Omitidos = 1, Entregados = 0, Fallidos = 0, CreadoPor = Usuario });
        ajeno.Should().BeNull("un lote de otra compañía es 404");
        superAdmin.Should().NotBeNull();
    }

    [Fact]
    public async Task Items_Paginan_Filtran_YSoloElSuperAdminVeCompania()
    {
        var a = Tramite(TenantA, "RA");
        var b = Tramite(TenantB, "RB", "entregado");
        var repo = Repo(a, b);
        var creado = await Crear(repo, Owners(a, b)).HandleAsync(SuperAdmin(), Usuario, Lote("LT-1", a, b), Ct);
        var sut = new EnvioOtMasivoConsultaHandler(_repo, repo);

        var (todos, _) = await sut.ListItemsAsync(null, creado.BatchId, null, 1, 50, Ct);
        var (omitidos, _) = await sut.ListItemsAsync(null, creado.BatchId, "omitido", 1, 50, Ct);
        var (invalido, error) = await sut.ListItemsAsync(null, creado.BatchId, "raro", 1, 50, Ct);
        var (ajeno, _) = await sut.ListItemsAsync(TenantA, creado.BatchId, null, 1, 50, Ct);

        todos!.TotalCount.Should().Be(2);
        todos.Items.Select(i => i.Compania).Should().Equal("Compañía A", "Compañía B");
        omitidos!.Items.Should().ContainSingle().Which.Codigo.Should().Be("ya_entregado");
        (invalido, error).Should().Be(((EnvioOtMasivoItemsPagina?)null, "resultado_invalido"));
        ajeno.Should().BeNull("el lote del Super Admin no existe para un usuario de compañía");
    }

    [Fact]
    public async Task ItemsParaUsuarioDeCompania_NoLlevanTenantNiCompania()
    {
        var a = Tramite(TenantA, "RA");
        var repo = Repo(a);
        var creado = await Crear(repo).HandleAsync(Compania(TenantA), Usuario, Lote("LT-1", a), Ct);

        var (pagina, _) = await new EnvioOtMasivoConsultaHandler(_repo, repo).ListItemsAsync(TenantA, creado.BatchId, null, 1, 50, Ct);

        pagina!.Items.Single().Should().Match<EnvioOtMasivoItemDto>(i => i.TenantId == null && i.Compania == null);
    }

    // ── AC7: reintentar ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Reintentar_PasaSoloLosFallidosAPendiente_YReencolaElLote()
    {
        var lote = LoteConItems(EnvioOtMasivoEstado.Terminado,
            EnvioOtMasivoResultado.Entregado, EnvioOtMasivoResultado.Fallido, EnvioOtMasivoResultado.Omitido, EnvioOtMasivoResultado.Fallido);

        var r = await new EnvioOtMasivoReintentarHandler(_repo, TimeProvider.System).HandleAsync(TenantA, lote.Id, Ct);

        r.Should().Be(new EnvioOtMasivoReintento(lote.Id, "en_cola", 2));
        lote.Items.OrderBy(i => i.Linea).Select(i => i.Resultado).Should().Equal("entregado", "pendiente", "omitido", "pendiente");
    }

    [Fact]
    public async Task Reintentar_SinFallidos_NoReencola()
    {
        var lote = LoteConItems(EnvioOtMasivoEstado.Terminado, EnvioOtMasivoResultado.Entregado);

        var r = await new EnvioOtMasivoReintentarHandler(_repo, TimeProvider.System).HandleAsync(TenantA, lote.Id, Ct);

        r!.Reintentados.Should().Be(0);
        r.Estado.Should().Be("terminado");
        _repo.Llamadas.Should().NotContain(c => c.Op == "reopen");
    }

    [Fact]
    public async Task Reintentar_LoteDeOtraCompania_Es404()
    {
        var lote = LoteConItems(EnvioOtMasivoEstado.Terminado, EnvioOtMasivoResultado.Fallido);

        var r = await new EnvioOtMasivoReintentarHandler(_repo, TimeProvider.System).HandleAsync(TenantB, lote.Id, Ct);

        r.Should().BeNull();
        lote.Items.Single().Resultado.Should().Be("fallido", "no se toca nada de un lote ajeno");
    }

    private EnvioOtMasivoLote LoteConItems(string estado, params string[] resultados)
    {
        var lote = new EnvioOtMasivoLote
        {
            Id = Guid.NewGuid(), TenantId = TenantA, Clave = "LT-" + Guid.NewGuid().ToString("N")[..6], Estado = estado,
            Total = resultados.Length, CreatedBy = Usuario,
        };
        for (var i = 0; i < resultados.Length; i++)
            lote.Items.Add(new EnvioOtMasivoItem
            {
                Id = Guid.NewGuid(), LoteId = lote.Id, TenantId = TenantA, Linea = i + 2, ProcedureInstanceId = Guid.NewGuid(),
                Radicado = "R" + i, Resultado = resultados[i], Codigo = resultados[i] == "fallido" ? "soat_no_vigente" : null,
            });
        _repo.Lotes.Add(lote);
        return lote;
    }
}


using FluentAssertions;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>
/// HU #15004 (Épica #14676) — AC «Fallo parcial»: <c>POST /lotes/{id}/reintentar</c> a nivel de caso de uso. El repositorio es un
/// doble: aquí se prueba la traducción de estados a códigos de negocio, el filtrado por el dueño del token y que no se adjunta nada.
/// </summary>
public sealed class CargaDocumentosReintentoTests
{
    private static readonly Guid Compania = Guid.Parse("15004000-0000-4000-8000-0000000000c9");
    private static readonly Guid Dueno = Guid.Parse("15004000-0000-4000-8000-0000000000a9");
    private static readonly Guid LoteId = Guid.Parse("15004000-0000-4000-8000-0000000000b9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (ReintentarLoteCargaDocumentosHandler Handler, ICargaDocumentosReintentoRepository Repo, ICargaDocumentosLoteRepository Lotes)
        Armar(ReintentarLoteResultado resultado)
    {
        var repo = Substitute.For<ICargaDocumentosReintentoRepository>();
        repo.ReintentarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<Guid>?>(),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(resultado));
        var lotes = Substitute.For<ICargaDocumentosLoteRepository>();
        lotes.ObtenerDelPrincipalAsync(LoteId, Compania, Dueno, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CargaDocumentosBatch?>(
            new CargaDocumentosBatch
            {
                Id = LoteId, TenantId = Compania, PrincipalKey = Dueno, RequestedByUserId = Dueno,
                Status = CargaDocumentosLoteEstado.Confirmando, TotalTramites = 1, FilesCount = 10,
                ConfirmedAt = DateTimeOffset.UtcNow.AddMinutes(-5),
            }));
        lotes.ObtenerSettingsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(CargaDocumentosSettings.Default));
        var ocr = Substitute.For<ICargaDocumentosOcrSwitch>();
        ocr.GetAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new CargaDocumentosOcrConfig(true, 200)));
        var confirmacion = Substitute.For<ICargaDocumentosConfirmacionRepository>();
        confirmacion.ObtenerAvanceConfirmacionAsync(LoteId, Compania, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AvanceConfirmacionLote(8, 0, 2)));
        return (new ReintentarLoteCargaDocumentosHandler(repo, new GetLoteCargaDocumentosHandler(lotes, ocr, confirmacion)), repo, lotes);
    }

    private static CargaDocumentosPrincipal Principal(Guid? compania = null) =>
        CargaDocumentosPrincipal.DeUsuario(Dueno, CargaDocumentosPerfil.Gestor, compania ?? Compania);

    [Fact]
    public async Task AC_fallo_parcial_el_reintento_devuelve_el_lote_confirmando_con_el_nuevo_avance_y_filtra_por_el_dueno()
    {
        var (handler, repo, _) = Armar(new ReintentarLoteResultado(ReintentarLoteEstado.Reintentado, 2));

        var r = await handler.HandleAsync(Principal(), LoteId, null, Ct);

        r.Ok.Should().BeTrue();
        r.Valor!.Id.Should().Be(LoteId);
        r.Valor.Estado.Should().Be(CargaDocumentosLoteEstado.Confirmando);
        r.Valor.Avance!.ArchivosAdjuntados.Should().Be(8);
        r.Valor.Avance.ArchivosPorConfirmar.Should().Be(2, "los 2 fallidos vuelven a la cola");
        await repo.Received(1).ReintentarAsync(
            LoteId, Compania, Dueno, Dueno, Arg.Is<IReadOnlyCollection<Guid>?>(x => x == null), Arg.Any<DateTimeOffset>(), Ct);
    }

    [Fact]
    public async Task Con_archivoIds_solo_se_piden_esos_archivos()
    {
        var (handler, repo, _) = Armar(new ReintentarLoteResultado(ReintentarLoteEstado.Reintentado, 1));
        var a = Guid.NewGuid();

        (await handler.HandleAsync(Principal(), LoteId, [a], Ct)).Ok.Should().BeTrue();

        await repo.Received(1).ReintentarAsync(
            LoteId, Compania, Dueno, Dueno, Arg.Is<IReadOnlyCollection<Guid>?>(x => x!.Single() == a), Arg.Any<DateTimeOffset>(), Ct);
    }

    [Fact]
    public async Task Doble_clic_con_el_lote_ya_confirmando_es_exito_con_el_mismo_lote()
    {
        var (handler, _, _) = Armar(new ReintentarLoteResultado(ReintentarLoteEstado.YaReintentando));

        var r = await handler.HandleAsync(Principal(), LoteId, null, Ct);

        r.Ok.Should().BeTrue();
        r.Valor!.Id.Should().Be(LoteId);
    }

    [Theory]
    [InlineData(ReintentarLoteEstado.NoEncontrado, "lote_no_encontrado")]
    [InlineData(ReintentarLoteEstado.NoReintentable, "lote_no_reintentable")]
    [InlineData(ReintentarLoteEstado.Expirado, "lote_expirado")]
    public async Task Traduce_cada_estado_a_su_error_de_negocio(ReintentarLoteEstado estado, string codigo)
    {
        var (handler, _, _) = Armar(new ReintentarLoteResultado(estado));

        var r = await handler.HandleAsync(Principal(), LoteId, null, Ct);

        r.Ok.Should().BeFalse();
        r.Error!.Codigo.Should().Be(codigo);
    }

    [Fact]
    public async Task Si_el_dueno_ya_empezo_otra_carga_es_lote_activo_con_su_id()
    {
        var otro = Guid.NewGuid();
        var (handler, _, _) = Armar(new ReintentarLoteResultado(ReintentarLoteEstado.LoteActivo, 0, otro));

        var r = await handler.HandleAsync(Principal(), LoteId, null, Ct);

        r.Error!.Codigo.Should().Be("lote_activo");
        r.Error.LoteActivoId.Should().Be(otro);
    }

    [Fact]
    public async Task Sin_compania_elegida_es_no_encontrado_y_no_toca_la_base()
    {
        var (handler, repo, _) = Armar(new ReintentarLoteResultado(ReintentarLoteEstado.Reintentado, 1));

        var r = await handler.HandleAsync(CargaDocumentosPrincipal.DeUsuario(Dueno, CargaDocumentosPerfil.SuperAdmin, null), LoteId, null, Ct);

        r.Error!.Codigo.Should().Be("lote_no_encontrado");
        repo.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(CargaDocumentosMotivos.ErrorAlmacenamiento, true)]
    [InlineData(CargaDocumentosMotivos.ErrorTecnico, true)]
    [InlineData(CargaDocumentosMotivos.YaCargado, false)]
    [InlineData(CargaDocumentosMotivos.YaCargadoFlito, false)]
    [InlineData(CargaDocumentosMotivos.PrendaSinDecision, false)]
    [InlineData(CargaDocumentosMotivos.EstadoNoEditable, false)]
    [InlineData(CargaDocumentosMotivos.TramiteNoDisponible, false)]
    [InlineData(CargaDocumentosMotivos.ArchivoCorrupto, false)]
    [InlineData(null, false)]
    public void Solo_los_fallos_tecnicos_son_reintentables(string? motivo, bool esperado) =>
        CargaDocumentosMotivos.EsReintentable(motivo).Should().Be(esperado);
}

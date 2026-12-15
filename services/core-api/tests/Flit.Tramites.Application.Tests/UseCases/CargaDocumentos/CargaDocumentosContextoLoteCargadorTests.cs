using FluentAssertions;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.ConsolidadoLotes;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #15001 — la foto del lote se arma con UNA lectura de estados y UNA de faltantes para todo el conjunto congelado.</summary>
public sealed class CargaDocumentosContextoLoteCargadorTests
{
    private static readonly Guid Compania = Guid.NewGuid();

    private static ProcedureInstance Tramite(string n, string estado = TramiteEstado.Borrador) => new()
    {
        Id = Guid.NewGuid(), TenantId = Compania, ProcedureType = ProcedureTypeFixture.Traspaso, ProcedureTypeId = ProcedureTypeFixture.Traspaso.Id,
        ReferenceNumber = $"FLT-{n}", Plate = $"ABC{n}", Status = estado, ChecklistEstado = "{}", CreatedAt = DateTimeOffset.UtcNow,
    };

    private static (CargaDocumentosContextoLoteCargador Cargador, ProcesoRepoFalso Proceso, EstadoReaderFalso Estados, FaltantesReaderFalso Lector) Crear(
        params ProcedureInstance[] tramites)
    {
        var matriz = Substitute.For<IResolvedChecklistMatrixProvider>();
        matriz.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ResolvedChecklistDoc>>([new ResolvedChecklistDoc("soat", "SOAT", true, 1)]));
        var catalogo = Substitute.For<IDocumentTypeCatalog>();
        catalogo.ListSystemGeneratedCodesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "mandato" }));
        catalogo.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult<DocumentTypeRule?>(ci.Arg<string>() == "soat" ? new DocumentTypeRule("soat", [], 0) : null));

        var proceso = new ProcesoRepoFalso();
        proceso.Referencias.AddRange(tramites.Select(t => new ProcedureInstanceRef(t.Id, t.TenantId, t.ReferenceNumber, t.Plate)));
        var estados = new EstadoReaderFalso(tramites.Select(t => new TramiteEstadoLectura(t.Id, t.Status, t.SubsanacionActiva)).ToArray());
        var lector = new FaltantesReaderFalso(tramites.Select(t => new TramiteParaFaltantes(t, [])).ToArray());
        var faltantes = new GetFaltantesDocumentalesHandler(
            new ResolverTramitesCargablesHandler(
                new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen([new ResolverFalso(ConsolidadoExportOrigin.Tramites)])), estados),
            lector,
            new CamaraComercioRequirementResolver(Substitute.For<ISignatureVaultPolicy>(), Substitute.For<IProcedureDeedResolver>()),
            matriz,
            catalogo);
        return (new CargaDocumentosContextoLoteCargador(proceso, estados, faltantes), proceso, estados, lector);
    }

    [Fact]
    public async Task Carga_estados_y_faltantes_en_bloque_una_vez_para_todo_el_lote_y_bloquea_el_que_cambio_de_estado()
    {
        var a = Tramite("001");
        var b = Tramite("002");
        var asignado = Tramite("003", TramiteEstado.Asignado);
        var (cargador, proceso, estados, lector) = Crear(a, b, asignado);
        var lote = Guid.NewGuid();

        var ctx = await cargador.CargarAsync(lote, Compania, TestContext.Current.CancellationToken);

        proceso.ConsultasReferencias.Should().ContainSingle().Which.Should().Be((lote, Compania));
        estados.Llamadas.Should().Be(1);
        lector.Llamadas.Should().Be(1, "una carga por lote, no por trámite");
        ctx.De(a.Id)!.Editable.Should().BeTrue();
        ctx.De(a.Id)!.Faltantes.Select(f => f.DocTipo).Should().Equal("soat");
        ctx.De(asignado.Id)!.Editable.Should().BeFalse("pasó a Asignado mientras tanto: sus ítems quedan bloqueados");
        ctx.De(asignado.Id)!.Faltantes.Should().BeEmpty();
        ctx.De(Guid.NewGuid()).Should().BeNull();
    }

    [Fact]
    public async Task Un_lote_sin_tramites_vigentes_da_un_contexto_vacio_sin_leer_nada_mas()
    {
        var (cargador, _, estados, lector) = Crear();

        var ctx = await cargador.CargarAsync(Guid.NewGuid(), Compania, TestContext.Current.CancellationToken);

        ctx.Tramites.Should().BeEmpty();
        (estados.Llamadas, lector.Llamadas).Should().Be((0, 0));
    }
}

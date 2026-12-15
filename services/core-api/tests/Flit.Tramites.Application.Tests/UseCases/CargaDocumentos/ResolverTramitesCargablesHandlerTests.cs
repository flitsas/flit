using FluentAssertions;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities.ConsolidadoLotes;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #14994 — elegibilidad por estado, gate FLITO y respuesta indistinguible entre «no visible» y «no existe».</summary>
public sealed class ResolverTramitesCargablesHandlerTests
{
    private static readonly Guid Compania = Guid.NewGuid();
    private static readonly Guid OtraCompania = Guid.NewGuid();
    private static readonly CargaDocumentosPrincipal Principal =
        CargaDocumentosPrincipal.DeUsuario(Guid.NewGuid(), CargaDocumentosPerfil.Gestor, Compania);

    private static ProcedureInstanceRef Tramite(Guid tenant, string n) =>
        new(Guid.NewGuid(), tenant, $"FLT-{n}", $"AAA{n}");

    private static (ResolverTramitesCargablesHandler Handler, EstadoReaderFalso Estados) Crear(
        ProcedureInstanceRef[] universo, params TramiteEstadoLectura[] estados)
    {
        var lector = new EstadoReaderFalso(estados);
        var visibilidad = new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen(
            [new ResolverFalso(ConsolidadoExportOrigin.Tramites, universo)]));
        return (new ResolverTramitesCargablesHandler(visibilidad, lector), lector);
    }

    [Fact]
    public async Task Borrador_y_subsanacion_son_elegibles_y_un_tramite_enviado_no()
    {
        var borrador = Tramite(Compania, "001");
        var subsanacion = Tramite(Compania, "002");
        var rechazadoConFlag = Tramite(Compania, "003");
        var enviado = Tramite(Compania, "004");
        var (handler, _) = Crear(
            [borrador, subsanacion, rechazadoConFlag, enviado],
            new TramiteEstadoLectura(borrador.Id, TramiteEstado.Borrador, false),
            new TramiteEstadoLectura(subsanacion.Id, TramiteEstado.Subsanacion, false),
            new TramiteEstadoLectura(rechazadoConFlag.Id, TramiteEstado.Rechazado, true),
            new TramiteEstadoLectura(enviado.Id, TramiteEstado.Asignado, false));

        var r = await handler.HandleAsync(Principal, [borrador.Id, subsanacion.Id, rechazadoConFlag.Id, enviado.Id], TestContext.Current.CancellationToken);

        r.Elegibles.Select(e => e.Id).Should().BeEquivalentTo([borrador.Id, subsanacion.Id, rechazadoConFlag.Id]);
        r.NoDisponibles.Should().ContainSingle()
            .Which.Should().Be(new TramiteNoDisponible(
                enviado.Id, CargaDocumentosNoDisponible.NoEditable, CargaDocumentosNoDisponible.MotivoNoEditable));
    }

    [Fact]
    public async Task Rechazado_sin_subsanacion_activa_no_es_elegible()
    {
        var t = Tramite(Compania, "001");
        var (handler, _) = Crear([t], new TramiteEstadoLectura(t.Id, TramiteEstado.Rechazado, false));

        var r = await handler.HandleAsync(Principal, [t.Id], TestContext.Current.CancellationToken);

        r.Elegibles.Should().BeEmpty();
        r.NoDisponibles.Single().Codigo.Should().Be(CargaDocumentosNoDisponible.NoEditable);
    }

    [Fact]
    public async Task Tramite_bloqueado_por_el_gate_FLITO_es_no_elegible_con_ese_codigo()
    {
        var t = Tramite(Compania, "001");
        var (handler, _) = Crear([t], new TramiteEstadoLectura(t.Id, TramiteEstado.Borrador, false, "adjunto_bloqueado_flito"));

        var r = await handler.HandleAsync(Principal, [t.Id], TestContext.Current.CancellationToken);

        r.Elegibles.Should().BeEmpty();
        r.NoDisponibles.Single().Codigo.Should().Be("adjunto_bloqueado_flito");
    }

    [Fact]
    public async Task No_visible_y_no_existe_devuelven_la_misma_estructura()
    {
        var propio = Tramite(Compania, "001");
        var ajeno = Tramite(OtraCompania, "002");
        var inexistente = Guid.NewGuid();
        // El universo del resolver incluye el ajeno (fuga simulada): la defensa lo descarta igual que a un inexistente.
        var lector = new EstadoReaderFalso(new TramiteEstadoLectura(propio.Id, TramiteEstado.Borrador, false));
        var visibilidad = new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen(
            [new ResolverFalso(ConsolidadoExportOrigin.Tramites, propio, ajeno) { Filtra = false }]));
        var handler = new ResolverTramitesCargablesHandler(visibilidad, lector);

        var r = await handler.HandleAsync(Principal, [propio.Id, ajeno.Id, inexistente], TestContext.Current.CancellationToken);

        r.Elegibles.Select(e => e.Id).Should().Equal(propio.Id);
        r.NoDisponibles.Should().HaveCount(2);
        r.NoDisponibles.Select(n => (n.Codigo, n.Motivo)).Distinct().Should().ContainSingle()
            .Which.Should().Be((CargaDocumentosNoDisponible.NoEncontrado, CargaDocumentosNoDisponible.MotivoNoEncontrado));
    }

    [Fact]
    public async Task Ids_repetidos_se_procesan_una_sola_vez()
    {
        var t = Tramite(Compania, "001");
        var (handler, _) = Crear([t], new TramiteEstadoLectura(t.Id, TramiteEstado.Borrador, false));

        var r = await handler.HandleAsync(Principal, [t.Id, t.Id, t.Id], TestContext.Current.CancellationToken);

        r.Elegibles.Should().ContainSingle();
        r.NoDisponibles.Should().BeEmpty();
    }

    [Fact]
    public async Task Cien_tramites_se_resuelven_con_una_sola_lectura_de_estado()
    {
        var universo = Enumerable.Range(1, 100).Select(i => Tramite(Compania, i.ToString("D3"))).ToArray();
        var estados = universo.Select(t => new TramiteEstadoLectura(t.Id, TramiteEstado.Borrador, false)).ToArray();
        var (handler, lector) = Crear(universo, estados);

        var r = await handler.HandleAsync(Principal, universo.Select(u => u.Id).ToList(), TestContext.Current.CancellationToken);

        r.Elegibles.Should().HaveCount(100);
        lector.Llamadas.Should().Be(1);
    }

    [Fact]
    public async Task Solo_el_perfil_OT_pide_lectura_entre_tenants()
    {
        var t = Tramite(Guid.NewGuid(), "001");
        var lector = new EstadoReaderFalso(new TramiteEstadoLectura(t.Id, TramiteEstado.Borrador, false));
        var visibilidad = new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen(
            [new ResolverFalso(ConsolidadoExportOrigin.OtBandeja, t)]));
        var handler = new ResolverTramitesCargablesHandler(visibilidad, lector);

        await handler.HandleAsync(
            CargaDocumentosPrincipal.DeUsuario(Guid.NewGuid(), CargaDocumentosPerfil.Ot, Guid.NewGuid()), [t.Id], TestContext.Current.CancellationToken);

        lector.UltimoCruzaTenants.Should().BeTrue();
    }

    [Fact]
    public async Task Sin_ids_no_consulta_nada()
    {
        var (handler, lector) = Crear([]);

        var r = await handler.HandleAsync(Principal, [], TestContext.Current.CancellationToken);

        r.Elegibles.Should().BeEmpty();
        r.NoDisponibles.Should().BeEmpty();
        lector.Llamadas.Should().Be(0);
    }
}

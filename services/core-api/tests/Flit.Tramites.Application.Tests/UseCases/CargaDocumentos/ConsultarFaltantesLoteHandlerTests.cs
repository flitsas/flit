using FluentAssertions;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.ConsolidadoLotes;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #14993 — selección por ids o por ID/placa, tope de 100, vacía, duplicados y «no encontrado» sin pistas.</summary>
public sealed class ConsultarFaltantesLoteHandlerTests
{
    private static readonly Guid Compania = Guid.NewGuid();
    private static readonly Guid OtraCompania = Guid.NewGuid();
    private static readonly CargaDocumentosPrincipal Principal =
        CargaDocumentosPrincipal.DeUsuario(Guid.NewGuid(), CargaDocumentosPerfil.Gestor, Compania);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ProcedureInstance Tramite(string n, Guid? tenant = null, string estado = TramiteEstado.Borrador, string? placa = null) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenant ?? Compania,
        ProcedureType = ProcedureTypeFixture.Traspaso,
        ProcedureTypeId = ProcedureTypeFixture.Traspaso.Id,
        ReferenceNumber = $"FLT-{n}",
        Plate = placa ?? $"ABC{n}",
        Status = estado,
        ChecklistEstado = "{}",
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private sealed class ReferenciaReaderFalso(params ProcedureInstance[] universo) : ICargaDocumentosReferenciaReader
    {
        public int Llamadas { get; private set; }
        public Guid? UltimoTenant { get; private set; }

        public Task<IReadOnlyList<ProcedureInstanceRef>> BuscarAsync(
            Guid tenantId, IReadOnlyCollection<string> ids, IReadOnlyCollection<string> placas, CancellationToken ct = default)
        {
            Llamadas++;
            UltimoTenant = tenantId;
            IReadOnlyList<ProcedureInstanceRef> r = universo
                .Where(u => u.TenantId == tenantId
                            && (ids.Contains(u.ReferenceNumber.ToUpperInvariant())
                                || (u.Plate is not null && placas.Contains(u.Plate.ToUpperInvariant()))))
                .Select(u => new ProcedureInstanceRef(u.Id, u.TenantId, u.ReferenceNumber, u.Plate))
                .ToList();
            return Task.FromResult(r);
        }
    }

    private static (ConsultarFaltantesLoteHandler Handler, FaltantesReaderFalso Lector, ReferenciaReaderFalso Refs) Crear(
        params ProcedureInstance[] universo)
    {
        var refs = universo.Select(t => new ProcedureInstanceRef(t.Id, t.TenantId, t.ReferenceNumber, t.Plate)).ToArray();
        var estados = new EstadoReaderFalso(universo.Select(t => new TramiteEstadoLectura(t.Id, t.Status, t.SubsanacionActiva)).ToArray());
        // El resolver falso de «tramites» devuelve el universo completo del que pida (la visibilidad real recorta por tenant).
        var visibilidad = new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen(
            [new ResolverFalso(ConsolidadoExportOrigin.Tramites, refs)]));
        var cargables = new ResolverTramitesCargablesHandler(visibilidad, estados);
        var lector = new FaltantesReaderFalso(universo.Select(t => new TramiteParaFaltantes(t, [])).ToArray());
        var faltantes = new GetFaltantesDocumentalesHandler(
            cargables,
            lector,
            new CamaraComercioRequirementResolver(Substitute.For<ISignatureVaultPolicy>(), Substitute.For<IProcedureDeedResolver>()));
        var referencias = new ReferenciaReaderFalso(universo);
        return (new ConsultarFaltantesLoteHandler(cargables, faltantes, referencias), lector, referencias);
    }

    [Fact]
    public async Task Doce_ids_visibles_y_editables_devuelven_un_item_por_tramite()
    {
        var ts = Enumerable.Range(1, 12).Select(i => Tramite(i.ToString("000"))).ToArray();
        var (handler, _, _) = Crear(ts);

        var r = await handler.HandleAsync(Principal, [.. ts.Select(t => t.Id)], null, Ct);

        r.Items.Should().HaveCount(12);
        r.NoDisponibles.Should().BeEmpty();
    }

    [Fact]
    public async Task Un_tramite_no_editable_sale_en_noDisponibles_con_su_motivo()
    {
        var bueno = Tramite("001");
        var enviado = Tramite("002", estado: TramiteEstado.Asignado);
        var (handler, _, _) = Crear(bueno, enviado);

        var r = await handler.HandleAsync(Principal, [bueno.Id, enviado.Id], null, Ct);

        r.Items.Should().ContainSingle().Which.InstanceId.Should().Be(bueno.Id);
        r.NoDisponibles.Should().ContainSingle().Which.Should().Be(new NoDisponibleLoteDto(
            enviado.Id, null, CargaDocumentosNoDisponible.NoEditable, CargaDocumentosNoDisponible.MotivoNoEditable));
    }

    [Fact]
    public async Task Mas_de_100_lanza_ExcedeTope_y_no_lee_nada()
    {
        var (handler, lector, refs) = Crear();
        var ids = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToList();

        var act = () => handler.HandleAsync(Principal, ids, null, Ct);

        var ex = (await act.Should().ThrowAsync<ExcedeTopeTramitesException>()).Which;
        ex.Pedidos.Should().Be(101);
        ex.Maximo.Should().Be(100);
        lector.Llamadas.Should().Be(0);
        refs.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task El_tope_cuenta_ids_y_referencias_juntos()
    {
        var (handler, _, refs) = Crear();
        var ids = Enumerable.Range(0, 60).Select(_ => Guid.NewGuid()).ToList();
        var tramites = Enumerable.Range(0, 41).Select(i => new CargaDocumentosReferencia($"FLT-{i:000}", null)).ToList();

        var act = () => handler.HandleAsync(Principal, ids, tramites, Ct);

        await act.Should().ThrowAsync<ExcedeTopeTramitesException>();
        refs.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task Cien_exactos_pasan()
    {
        var (handler, _, _) = Crear();
        var ids = Enumerable.Range(0, 100).Select(_ => Guid.NewGuid()).ToList();

        var r = await handler.HandleAsync(Principal, ids, null, Ct);

        r.NoDisponibles.Should().HaveCount(100);
    }

    [Fact]
    public async Task Lista_vacia_nula_o_solo_vacios_lanza_SeleccionVacia()
    {
        var (handler, _, _) = Crear();

        await Assert_vacia(handler, null, null);
        await Assert_vacia(handler, [], []);
        await Assert_vacia(handler, [Guid.Empty], [new CargaDocumentosReferencia(" ", null)]);
    }

    private static async Task Assert_vacia(
        ConsultarFaltantesLoteHandler h, IReadOnlyCollection<Guid>? ids, IReadOnlyCollection<CargaDocumentosReferencia>? refs)
    {
        var act = () => h.HandleAsync(Principal, ids, refs, Ct);
        await act.Should().ThrowAsync<SeleccionVaciaException>();
    }

    [Fact]
    public async Task Ids_repetidos_se_procesan_una_sola_vez()
    {
        var t = Tramite("001");
        var (handler, _, _) = Crear(t);

        var r = await handler.HandleAsync(Principal, [t.Id, t.Id, t.Id], null, Ct);

        r.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Id_de_otra_compania_es_indistinguible_de_uno_inexistente()
    {
        var ajeno = Tramite("001", OtraCompania);
        var (handler, _, _) = Crear(ajeno);
        var inexistente = Guid.NewGuid();

        var r = await handler.HandleAsync(Principal, [ajeno.Id, inexistente], null, Ct);

        r.Items.Should().BeEmpty();
        r.NoDisponibles.Select(n => (n.Codigo, n.Motivo)).Should().OnlyContain(x =>
            x.Codigo == CargaDocumentosNoDisponible.NoEncontrado && x.Motivo == CargaDocumentosNoDisponible.MotivoNoEncontrado);
        r.NoDisponibles.Select(n => n.InstanceId).Should().BeEquivalentTo([(Guid?)ajeno.Id, inexistente]);
    }

    [Fact]
    public async Task Por_id_legible_y_por_placa_dan_el_mismo_resultado_que_por_instanceId()
    {
        var a = Tramite("001");
        var b = Tramite("002");
        var (handler, _, _) = Crear(a, b);

        var porRef = await handler.HandleAsync(
            Principal, null, [new CargaDocumentosReferencia("flt-001", null), new CargaDocumentosReferencia(null, "abc-002")], Ct);
        var porId = await handler.HandleAsync(Principal, [a.Id, b.Id], null, Ct);

        porRef.Items.Select(i => i.InstanceId).Should().BeEquivalentTo(porId.Items.Select(i => i.InstanceId));
        porRef.Items.Should().HaveCount(2);
        porRef.NoDisponibles.Should().BeEmpty();
    }

    [Fact]
    public async Task Referencia_y_id_del_mismo_tramite_se_cuentan_una_vez_en_la_consulta()
    {
        var t = Tramite("001");
        var (handler, lector, _) = Crear(t);

        var r = await handler.HandleAsync(Principal, [t.Id], [new CargaDocumentosReferencia("FLT-001", "ABC001")], Ct);

        r.Items.Should().ContainSingle();
        lector.Llamadas.Should().Be(1);
    }

    [Fact]
    public async Task Referencia_ajena_inexistente_o_con_placa_distinta_es_no_encontrada_con_el_mismo_texto()
    {
        var ajeno = Tramite("001", OtraCompania);
        var propio = Tramite("002");
        var (handler, _, _) = Crear(ajeno, propio);

        var r = await handler.HandleAsync(
            Principal,
            null,
            [
                new CargaDocumentosReferencia("FLT-001", null),   // otra compañía
                new CargaDocumentosReferencia("FLT-999", null),   // inexistente
                new CargaDocumentosReferencia("FLT-002", "ZZZ999"), // id propio pero placa distinta
            ],
            Ct);

        r.Items.Should().BeEmpty();
        r.NoDisponibles.Should().HaveCount(3).And.OnlyContain(n =>
            n.InstanceId == null
            && n.Codigo == CargaDocumentosNoDisponible.NoEncontrado
            && n.Motivo == CargaDocumentosNoDisponible.MotivoNoEncontrado);
        r.NoDisponibles.Select(n => n.Referencia).Should().BeEquivalentTo(["FLT-001", "FLT-999", "FLT-002"]);
    }

    [Fact]
    public async Task Placa_ambigua_se_informa_como_no_encontrada_sin_pistas()
    {
        var a = Tramite("001", placa: "SAME123");
        var b = Tramite("002", placa: "SAME123");
        var (handler, _, _) = Crear(a, b);

        var r = await handler.HandleAsync(Principal, null, [new CargaDocumentosReferencia(null, "same123")], Ct);

        r.Items.Should().BeEmpty();
        r.NoDisponibles.Should().ContainSingle().Which.Should().Be(new NoDisponibleLoteDto(
            null, "SAME123", CargaDocumentosNoDisponible.NoEncontrado, CargaDocumentosNoDisponible.MotivoNoEncontrado));
    }

    [Fact]
    public async Task Placa_con_un_tramite_cerrado_y_uno_editable_resuelve_el_editable()
    {
        var cerrado = Tramite("001", estado: TramiteEstado.Aprobado, placa: "SAME123");
        var abierto = Tramite("002", placa: "SAME123");
        var (handler, _, _) = Crear(cerrado, abierto);

        var r = await handler.HandleAsync(Principal, null, [new CargaDocumentosReferencia(null, "SAME123")], Ct);

        r.Items.Should().ContainSingle().Which.InstanceId.Should().Be(abierto.Id);
    }

    [Fact]
    public async Task Referencia_a_tramite_propio_no_editable_dice_por_que()
    {
        var enviado = Tramite("001", estado: TramiteEstado.Asignado);
        var (handler, _, _) = Crear(enviado);

        var r = await handler.HandleAsync(Principal, null, [new CargaDocumentosReferencia("FLT-001", null)], Ct);

        r.NoDisponibles.Should().ContainSingle().Which.Should().Be(new NoDisponibleLoteDto(
            enviado.Id, "FLT-001", CargaDocumentosNoDisponible.NoEditable, CargaDocumentosNoDisponible.MotivoNoEditable));
    }

    [Fact]
    public async Task La_busqueda_por_referencia_usa_la_compania_del_principal()
    {
        var t = Tramite("001");
        var (handler, _, refs) = Crear(t);

        await handler.HandleAsync(Principal, null, [new CargaDocumentosReferencia("FLT-001", null)], Ct);

        refs.UltimoTenant.Should().Be(Compania);
    }

    [Fact]
    public async Task Perfil_OT_no_resuelve_referencias_y_no_busca()
    {
        var t = Tramite("001");
        var (handler, _, refs) = Crear(t);
        var ot = CargaDocumentosPrincipal.DeUsuario(Guid.NewGuid(), CargaDocumentosPerfil.Ot, Compania);

        var r = await handler.HandleAsync(ot, null, [new CargaDocumentosReferencia("FLT-001", null)], Ct);

        r.Items.Should().BeEmpty();
        r.NoDisponibles.Should().ContainSingle().Which.Codigo.Should().Be(CargaDocumentosNoDisponible.NoEncontrado);
        refs.Llamadas.Should().Be(0);
    }
}

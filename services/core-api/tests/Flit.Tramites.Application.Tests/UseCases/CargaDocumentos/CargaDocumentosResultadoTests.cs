using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Resultado;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>
/// HU #15006 (Épica #14676, Feature #15000) — resultado del lote: totales, motivo exacto, faltantes recalculados, pendientes del
/// trámite, lote ajeno, estados no terminales, vencimiento, trámites que el dueño ya no ve y ausencia de N+1.
/// </summary>
public sealed class CargaDocumentosResultadoTests
{
    private static readonly Guid Compania = Guid.Parse("15006000-0000-4000-8000-0000000000c1");
    private static readonly Guid Usuario = Guid.Parse("15006000-0000-4000-8000-0000000000a1");
    private static readonly Guid T1 = Guid.Parse("15006000-0000-4000-8000-000000000011");
    private static readonly Guid T2 = Guid.Parse("15006000-0000-4000-8000-000000000012");
    private static readonly Guid T3 = Guid.Parse("15006000-0000-4000-8000-000000000013");
    private static readonly DateTimeOffset Ahora = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CargaDocumentosPrincipal Principal(Guid? usuario = null) =>
        CargaDocumentosPrincipal.DeUsuario(usuario ?? Usuario, CargaDocumentosPerfil.Gestor, Compania);

    private sealed class ArchivosFalsos(List<CargaDocumentosFile> archivos) : ICargaDocumentosRevisionRepository
    {
        public int Lecturas { get; private set; }

        public Task<IReadOnlyList<CargaDocumentosFile>> ObtenerArchivosAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
        {
            Lecturas++;
            return Task.FromResult<IReadOnlyList<CargaDocumentosFile>>(archivos.ToList());
        }

        public Task<GuardarDecisionesEstado> GuardarDecisionesAsync(
            Guid loteId, Guid tenantId, Guid principalKey, IReadOnlyList<DecisionArchivoAplicar> decisiones, DateTimeOffset ahora, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class ContextoFalso(CargaDocumentosContextoLote foto) : ICargaDocumentosContextoProveedor
    {
        public int Cargas { get; private set; }

        public Task<CargaDocumentosContextoLote> CargarAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
        {
            Cargas++;
            return Task.FromResult(foto);
        }
    }

    private sealed class VisibilidadFalsa(params Guid[] visibles) : ICargaDocumentosVisibilidad
    {
        public int Llamadas { get; private set; }

        public Task<IReadOnlyList<ProcedureInstanceRef>> ResolverVisiblesAsync(
            CargaDocumentosPrincipal principal, IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
        {
            Llamadas++;
            return Task.FromResult<IReadOnlyList<ProcedureInstanceRef>>(
                ids.Where(visibles.Contains).Select(i => new ProcedureInstanceRef(i, Compania, "X", null)).ToList());
        }
    }

    private sealed class Escenario
    {
        public required RepositorioLoteFalso Lotes { get; init; }
        public required ArchivosFalsos Archivos { get; init; }
        public required ContextoFalso Contexto { get; init; }
        public required VisibilidadFalsa Visibilidad { get; init; }
        public required CargaDocumentosBatch Lote { get; init; }
        public required List<CargaDocumentosFile> Lista { get; init; }

        public ConsultarResultadoLoteCargaDocumentosHandler Handler() =>
            new(Lotes, Archivos, Contexto, Visibilidad, new FakeTime(Ahora));
    }

    private sealed class FakeTime(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    private static FaltanteDocumentalDto Faltante(string tipo, bool obligatorio = true, bool cargable = true) =>
        new(tipo, tipo.ToUpperInvariant(), obligatorio, FaltanteOrigen.Checklist, cargable, cargable ? null : "x", $"{tipo}.pdf", true);

    private static Escenario Armar(
        string estado = CargaDocumentosLoteEstado.CompletadoParcial, DateTimeOffset? vence = null, DateTimeOffset? purgado = null,
        Guid[]? visibles = null)
    {
        var lote = new CargaDocumentosBatch
        {
            Id = Guid.Parse("15006000-0000-4000-8000-000000000001"), TenantId = Compania, PrincipalKey = Usuario, RequestedByUserId = Usuario,
            Status = estado, FinishedAt = Ahora.AddMinutes(-5), ExpiresAt = vence ?? Ahora.AddHours(20), PurgedAt = purgado, TotalTramites = 3,
        };
        var lotes = new RepositorioLoteFalso();
        lotes.Lotes.Add(lote);
        foreach (var (id, cod, placa) in new[] { (T1, "FT1-1", "ABC123"), (T2, "FT1-2", "XYZ987"), (T3, "FT1-3", "QQQ111") })
            lotes.Tramites.Add(new CargaDocumentosBatchTramite
            {
                Id = Guid.NewGuid(), TenantId = Compania, BatchId = lote.Id, ProcedureInstanceId = id, TramiteCode = cod, Plate = placa, ProcedureId = "traspaso",
            });

        var foto = new CargaDocumentosContextoLote(lote.Id, new Dictionary<Guid, TramiteContextoLote>
        {
            // T1: sigue faltando el RTM y el acreedor de prenda no se carga en lote.
            [T1] = new(new ProcedureInstanceRef(T1, Compania, "FT1-1", "ABC123"), true, [Faltante("rtm"), Faltante("acreedor", cargable: false)], [], 0),
            // T2: solo queda un opcional → Completo.
            [T2] = new(new ProcedureInstanceRef(T2, Compania, "FT1-2", "XYZ987"), true, [Faltante("transformacion_color", obligatorio: false)], [], 0),
            // T3: ya no admite cambios.
            [T3] = new(new ProcedureInstanceRef(T3, Compania, "FT1-3", "QQQ111"), false, [], [], 0),
        });
        var lista = new List<CargaDocumentosFile>();
        return new Escenario
        {
            Lotes = lotes, Archivos = new ArchivosFalsos(lista), Contexto = new ContextoFalso(foto), Lote = lote, Lista = lista,
            Visibilidad = new VisibilidadFalsa(visibles ?? [T1, T2, T3]),
        };
    }

    private static CargaDocumentosFile Archivo(
        Escenario e, string nombre, Guid? instancia, string? tipo, string confirm, string? motivo = null)
    {
        var f = new CargaDocumentosFile
        {
            Id = Guid.NewGuid(), TenantId = Compania, BatchId = e.Lote.Id, OriginalName = nombre, TargetInstanceId = instancia,
            ProposedDocTipo = tipo, AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado, ConfirmStatus = confirm, ConfirmReasonCode = motivo,
            AttachmentId = confirm == CargaDocumentosConfirmEstado.Adjuntado ? Guid.NewGuid() : null,
        };
        e.Lista.Add(f);
        return f;
    }

    private static Escenario ConResultados()
    {
        var e = Armar();
        Archivo(e, "soat.pdf", T1, "soat", CargaDocumentosConfirmEstado.Adjuntado);
        Archivo(e, "rtm.pdf", T1, "rtm", CargaDocumentosConfirmEstado.Omitido, CargaDocumentosMotivos.DesmarcadoPorUsuario);
        Archivo(e, "factura.pdf", T2, "factura", CargaDocumentosConfirmEstado.Adjuntado);
        Archivo(e, "tarjeta.pdf", T2, "tarjeta", CargaDocumentosConfirmEstado.Fallido, CargaDocumentosMotivos.ErrorAlmacenamiento);
        Archivo(e, "suelto.pdf", null, "soat", CargaDocumentosConfirmEstado.Omitido, CargaDocumentosMotivos.CarpetaNoSeleccionada);
        return e;
    }

    [Fact]
    public async Task Totales_cuentaCargadosNoCargadosYTramites_sinReemplazos()
    {
        var e = ConResultados();

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Ok.Should().BeTrue();
        r.Valor!.Resumen.Should().Be(new ResumenResultadoLoteDto(2, 3, 0, 3, 1, 1));
        r.Valor.Estado.Should().Be(CargaDocumentosLoteEstado.CompletadoParcial);
        r.Valor.PorArchivo.Should().HaveCount(5);
    }

    [Theory]
    [InlineData(CargaDocumentosMotivos.DesmarcadoPorUsuario, "desmarcaste")]
    [InlineData(CargaDocumentosMotivos.OcrNoCoincide, "no coincide")]
    [InlineData(CargaDocumentosMotivos.YaCargado, "ya tenía")]
    [InlineData(CargaDocumentosMotivos.SinTipo, "tipo")]
    [InlineData(CargaDocumentosMotivos.CarpetaNoSeleccionada, "seleccionado")]
    [InlineData(CargaDocumentosMotivos.EstadoNoEditable, "no admite cambios")]
    [InlineData(CargaDocumentosMotivos.PrendaSinDecision, "prenda")]
    [InlineData(CargaDocumentosMotivos.YaCargadoFlito, "primero")]
    [InlineData(CargaDocumentosMotivos.ErrorAlmacenamiento, "almacenamiento")]
    public void CatalogoCerrado_cadaMotivoTieneTextoClaro(string codigo, string fragmento)
    {
        CargaDocumentosResultadoTextos.Motivo(codigo).Should().Contain(fragmento);
        CargaDocumentosResultadoTextos.Motivo(codigo).Should().NotBe(CargaDocumentosResultadoTextos.Motivo("codigo_desconocido"));
    }

    [Fact]
    public async Task MotivoExacto_porArchivoYPorTramite()
    {
        var e = ConResultados();

        var v = (await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!;

        var t1 = v.PorTramite.Single(t => t.InstanceId == T1);
        t1.ArchivosCargados.Should().ContainSingle().Which.Should().Match<ArchivoResultadoDto>(a =>
            a.Nombre == "soat.pdf" && a.DocTipo == "soat" && a.Estado == "cargado" && a.MotivoCodigo == null && a.Placa == "ABC123");
        t1.ArchivosNoCargados.Should().ContainSingle().Which.MotivoCodigo.Should().Be(CargaDocumentosMotivos.DesmarcadoPorUsuario);
        v.PorArchivo.Single(a => a.Nombre == "tarjeta.pdf").Should().Match<ArchivoResultadoDto>(a =>
            a.Estado == "no_cargado" && a.MotivoCodigo == "error_almacenamiento" && a.Motivo!.Contains("almacenamiento"));
        v.PorArchivo.Single(a => a.Nombre == "suelto.pdf").Should().Match<ArchivoResultadoDto>(a => a.InstanceId == null && a.Placa == null);
    }

    [Fact]
    public async Task FaltantesRestantes_pendientesDelTramite_completoYNoEditable()
    {
        var e = ConResultados();

        var v = (await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!;

        var t1 = v.PorTramite.Single(t => t.InstanceId == T1);
        t1.Situacion.Should().Be(ResultadoTramiteSituacion.FaltanDocumentos);
        t1.Faltantes.Select(f => f.DocTipo).Should().Equal("rtm", "acreedor");
        t1.Faltantes.Single(f => f.DocTipo == "acreedor").Should().Match<FaltanteResultadoDto>(f =>
            f.PendienteEnTramite && f.Texto == "Se completa en el trámite.");
        t1.Faltantes.Single(f => f.DocTipo == "rtm").PendienteEnTramite.Should().BeFalse();

        var t2 = v.PorTramite.Single(t => t.InstanceId == T2);
        t2.Situacion.Should().Be(ResultadoTramiteSituacion.Completo);
        t2.SituacionTexto.Should().Be("Completo");

        v.PorTramite.Single(t => t.InstanceId == T3).Situacion.Should().Be(ResultadoTramiteSituacion.NoEditable);
    }

    [Fact]
    public async Task SinNPlusUno_unaLecturaDeCadaFuenteSinImportarCuantosTramitesYArchivos()
    {
        var e = ConResultados();
        for (var i = 0; i < 100; i++)
            Archivo(e, $"x{i}.pdf", T1, "soat", CargaDocumentosConfirmEstado.Adjuntado);

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Ok.Should().BeTrue();
        e.Archivos.Lecturas.Should().Be(1);
        e.Contexto.Cargas.Should().Be(1);
        e.Visibilidad.Llamadas.Should().Be(1);
    }

    [Fact]
    public async Task UnTramiteQueElDuenoYaNoVe_NoSeRevelaNiEnArchivosNiEnCifras()
    {
        var e = Armar(visibles: [T1, T2]);
        Archivo(e, "soat.pdf", T1, "soat", CargaDocumentosConfirmEstado.Adjuntado);
        Archivo(e, "secreto.pdf", T3, "soat", CargaDocumentosConfirmEstado.Adjuntado);

        var v = (await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!;

        v.PorTramite.Select(t => t.InstanceId).Should().Equal(T1, T2);
        v.PorArchivo.Should().ContainSingle().Which.Nombre.Should().Be("soat.pdf");
        v.Resumen.Cargados.Should().Be(1);
        v.Resumen.Tramites.Should().Be(2);
    }

    [Fact]
    public async Task LoteAjeno_oInexistente_404SinPistas()
    {
        var e = ConResultados();

        var ajeno = await e.Handler().HandleAsync(Principal(Guid.NewGuid()), e.Lote.Id, Ct);
        var inexistente = await e.Handler().HandleAsync(Principal(), Guid.NewGuid(), Ct);
        var sinCompania = await e.Handler().HandleAsync(
            CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.SuperAdmin, null), e.Lote.Id, Ct);

        foreach (var r in new[] { ajeno, inexistente, sinCompania })
            r.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
        e.Archivos.Lecturas.Should().Be(0);
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Subiendo)]
    [InlineData(CargaDocumentosLoteEstado.Analizando)]
    [InlineData(CargaDocumentosLoteEstado.ListoRevision)]
    [InlineData(CargaDocumentosLoteEstado.Confirmando)]
    [InlineData(CargaDocumentosLoteEstado.Cancelado)]
    [InlineData(CargaDocumentosLoteEstado.Fallido)]
    public async Task LoteNoTerminado_409_resultadoNoDisponible_sinLeerNada(string estado)
    {
        var e = Armar(estado);

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Error!.Codigo.Should().Be("resultado_no_disponible");
        e.Archivos.Lecturas.Should().Be(0);
        e.Contexto.Cargas.Should().Be(0);
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Expirado, false, false)]
    [InlineData(CargaDocumentosLoteEstado.Completado, true, false)]
    [InlineData(CargaDocumentosLoteEstado.CompletadoParcial, false, true)]
    public async Task LoteVencidoOPurgado_409_loteExpirado_sinDescifrarNiLeerArchivos(string estado, bool purgado, bool vencido)
    {
        var e = Armar(estado, vence: vencido ? Ahora.AddMinutes(-1) : null, purgado: purgado ? Ahora.AddMinutes(-2) : null);

        var r = await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteExpirado);
        e.Archivos.Lecturas.Should().Be(0);
    }

    [Fact]
    public async Task Reemplazados_cuentaLosAdjuntadosConMarcaDeReemplazo_yNoLosDesmarcadosNiLosFallidos()
    {
        var e = ConResultados();
        Archivo(e, "reemplazo1.pdf", T1, "soat", CargaDocumentosConfirmEstado.Adjuntado).DecisionReplace = true;
        Archivo(e, "reemplazo2.pdf", T2, "factura", CargaDocumentosConfirmEstado.Adjuntado).DecisionReplace = true;
        Archivo(e, "fallo.pdf", T2, "factura", CargaDocumentosConfirmEstado.Fallido, CargaDocumentosMotivos.ErrorAlmacenamiento).DecisionReplace = true;

        var v = (await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!;

        v.Resumen.Reemplazados.Should().Be(2);
        v.Resumen.Cargados.Should().Be(4, "un reemplazo también es un documento cargado");
        v.PorArchivo.Where(a => a.Reemplazado).Select(a => a.Nombre).Should().BeEquivalentTo("reemplazo1.pdf", "reemplazo2.pdf");
    }

    [Fact]
    public async Task SePuedeConsultarDeNuevoMientrasNoExpire_yElResultadoEsElMismo()
    {
        var e = ConResultados();

        var a = (await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!;
        var b = (await e.Handler().HandleAsync(Principal(), e.Lote.Id, Ct)).Valor!;

        b.Resumen.Should().Be(a.Resumen);
        b.PorArchivo.Select(x => x.ArchivoId).Should().Equal(a.PorArchivo.Select(x => x.ArchivoId));
    }
}

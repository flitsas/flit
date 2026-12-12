using System.IO.Compression;
using System.Text;
using FluentAssertions;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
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

/// <summary>
/// HU #14998 (Feature #14995, Épica #14676) — plantilla zip: carpeta <c>ID_placa/</c> y <c>faltantes.txt</c> por trámite, a partir de
/// los faltantes REALES (cadena completa de la HU #14993), y ida y vuelta con el lector del zip de la recepción (HU #14997).
/// </summary>
public sealed class GenerarPlantillaCargaHandlerTests
{
    private static readonly Guid Compania = Guid.NewGuid();
    private static readonly CargaDocumentosPrincipal Principal =
        CargaDocumentosPrincipal.DeUsuario(Guid.NewGuid(), CargaDocumentosPerfil.Gestor, Compania);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly byte[] Pdf = "%PDF-1.4\n1 0 obj<<>>endobj\n"u8.ToArray();

    private readonly IResolvedChecklistMatrixProvider _matriz = Substitute.For<IResolvedChecklistMatrixProvider>();
    private readonly IDocumentTypeCatalog _catalogo = Substitute.For<IDocumentTypeCatalog>();
    private readonly ISignatureVaultPolicy _baul = Substitute.For<ISignatureVaultPolicy>();
    private readonly IProcedureDeedResolver _escrituras = Substitute.For<IProcedureDeedResolver>();

    public GenerarPlantillaCargaHandlerTests()
    {
        _matriz.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ResolvedChecklistDoc>>(
                [new ResolvedChecklistDoc("soat", "SOAT", true, 1), new ResolvedChecklistDoc("liquidacion_impuesto", "Liquidación de impuesto", true, 2)]));
        _catalogo.ListSystemGeneratedCodesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string>()));
        _catalogo.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult<DocumentTypeRule?>(
                ci.Arg<string>() is "soat" or "liquidacion_impuesto" ? new DocumentTypeRule(ci.Arg<string>(), [], 0) : null));
        _escrituras.ResolvePresenceForActorsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<ProcedureInstanceActor>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ActorDeedPresence>>([]));
    }

    private static ProcedureInstance Tramite(string n, Guid? tenant = null, string estado = TramiteEstado.Borrador, string? placa = null) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenant ?? Compania,
        ProcedureType = ProcedureTypeFixture.Traspaso,
        ProcedureTypeId = ProcedureTypeFixture.Traspaso.Id,
        ReferenceNumber = $"FT1-{n}",
        Plate = placa ?? $"ABC{n}",
        Status = estado,
        ChecklistEstado = "{}",
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private sealed class ReferenciasVacias : Flit.Tramites.Domain.Repositories.ICargaDocumentosReferenciaReader
    {
        public Task<IReadOnlyList<ProcedureInstanceRef>> BuscarAsync(
            Guid tenantId, IReadOnlyCollection<string> ids, IReadOnlyCollection<string> placas, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProcedureInstanceRef>>([]);
    }

    private (GenerarPlantillaCargaHandler Handler, FaltantesReaderFalso Lector) Crear(params ProcedureInstance[] universo)
    {
        var refs = universo.Select(t => new ProcedureInstanceRef(t.Id, t.TenantId, t.ReferenceNumber, t.Plate)).ToArray();
        var estados = new EstadoReaderFalso(universo.Select(t => new TramiteEstadoLectura(t.Id, t.Status, t.SubsanacionActiva)).ToArray());
        var cargables = new ResolverTramitesCargablesHandler(
            new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen([new ResolverFalso(ConsolidadoExportOrigin.Tramites, refs)])),
            estados);
        var lector = new FaltantesReaderFalso(universo.Select(t => new TramiteParaFaltantes(t, [])).ToArray());
        var faltantes = new GetFaltantesDocumentalesHandler(
            cargables, lector, new CamaraComercioRequirementResolver(_baul, _escrituras), _matriz, _catalogo);
        return (new GenerarPlantillaCargaHandler(new ConsultarFaltantesLoteHandler(cargables, faltantes, new ReferenciasVacias())), lector);
    }

    private static async Task<ZipArchive> Zip(PlantillaCargaDatos datos)
    {
        var ms = new MemoryStream();
        await GenerarPlantillaCargaHandler.EscribirZipAsync(ms, datos, Ct);
        ms.Position = 0;
        return new ZipArchive(ms, ZipArchiveMode.Read);
    }

    private static string Texto(ZipArchive zip, string ruta)
    {
        using var s = zip.GetEntry(ruta)!.Open();
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    [Fact]
    public async Task Tres_tramites_elegibles_generan_una_carpeta_ID_placa_con_su_faltantes_txt()
    {
        var ts = new[] { Tramite("0000101", placa: "AAA123"), Tramite("0000102", placa: "BBB456"), Tramite("0000103", placa: "CCC789") };
        var (handler, _) = Crear(ts);

        var datos = await handler.HandleAsync(Principal, [.. ts.Select(t => t.Id)], null, Ct);
        using var zip = await Zip(datos);

        zip.Entries.Select(e => e.FullName).Should().BeEquivalentTo(
        [
            "FT1-0000101_AAA123/", "FT1-0000101_AAA123/faltantes.txt",
            "FT1-0000102_BBB456/", "FT1-0000102_BBB456/faltantes.txt",
            "FT1-0000103_CCC789/", "FT1-0000103_CCC789/faltantes.txt",
        ]);
        var txt = Texto(zip, "FT1-0000101_AAA123/faltantes.txt");
        txt.Should().Contain("soat.pdf - SOAT (obligatorio)").And.Contain("liquidacion_impuesto.pdf - Liquidación de impuesto (obligatorio)");
        txt.Should().Contain("Trámite FT1-0000101 - Placa AAA123").And.Contain("\r\n");
        GenerarPlantillaCargaHandler.NombreArchivoZip.Should().Be("plantilla-carga.zip");
    }

    [Fact]
    public async Task Prenda_sin_decision_no_lista_el_documento_y_explica_que_se_completa_primero_en_el_tramite()
    {
        var t = Tramite("001");
        t.FieldValues.Add(new ProcedureInstanceFieldValue { FieldKey = "runt_tiene_prendas", ValueText = "SI" });
        var (handler, _) = Crear(t);

        using var zip = await Zip(await handler.HandleAsync(Principal, [t.Id], null, Ct));
        var txt = Texto(zip, "FT1-001_ABC001/faltantes.txt");

        txt.Should().NotContain("prenda_registro.pdf").And.NotContain("prenda_");
        txt.Should().Contain("se completan primero en el trámite").And.Contain("decisión de prenda");
        txt.Should().Contain("soat.pdf", "los demás documentos siguen siendo cargables");
    }

    [Fact]
    public async Task Camara_de_comercio_incluye_el_rol_del_actor_en_el_nombre_sugerido()
    {
        var t = Tramite("001");
        t.Actors.Add(new ProcedureInstanceActor
        {
            Id = Guid.NewGuid(), TenantId = t.TenantId, ProcedureInstanceId = t.Id,
            ActorType = "vendedor", DocumentType = "NIT", DocumentNumber = "900123456", PersonType = "juridica",
        });
        var (handler, _) = Crear(t);

        using var zip = await Zip(await handler.HandleAsync(Principal, [t.Id], null, Ct));

        Texto(zip, "FT1-001_ABC001/faltantes.txt").Should().Contain("camara_comercio_vendedor.pdf");
    }

    [Fact]
    public async Task Un_tramite_de_otra_compania_no_genera_carpeta_ni_pista()
    {
        var propio = Tramite("001");
        var ajeno = Tramite("002", tenant: Guid.NewGuid());
        var (handler, _) = Crear(propio, ajeno);

        var datos = await handler.HandleAsync(Principal, [propio.Id, ajeno.Id], null, Ct);
        using var zip = await Zip(datos);

        zip.Entries.Select(e => e.FullName).Should().OnlyContain(n => n.StartsWith("FT1-001_ABC001/", StringComparison.Ordinal));
        Encoding.UTF8.GetString(await Bytes(datos)).Should().NotContain("FT1-002").And.NotContain("ABC002");
    }

    [Fact]
    public async Task Si_ninguno_es_elegible_lanza_PlantillaSinTramites_sin_distinguir_ajeno_de_inexistente()
    {
        var ajeno = Tramite("002", tenant: Guid.NewGuid());
        var (handler, _) = Crear(ajeno);

        var act = () => handler.HandleAsync(Principal, [ajeno.Id, Guid.NewGuid()], null, Ct);

        await act.Should().ThrowAsync<PlantillaSinTramitesException>();
    }

    [Fact]
    public async Task Un_tramite_no_editable_no_genera_carpeta()
    {
        var bueno = Tramite("001");
        var enviado = Tramite("002", estado: TramiteEstado.Asignado);
        var (handler, _) = Crear(bueno, enviado);

        var datos = await handler.HandleAsync(Principal, [bueno.Id, enviado.Id], null, Ct);
        using var zip = await Zip(datos);

        datos.NoDisponibles.Should().ContainSingle();
        zip.Entries.Should().OnlyContain(e => e.FullName.StartsWith("FT1-001_ABC001/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("FT1-001", "ABC123", "FT1-001_ABC123")]
    [InlineData("ft1-001", "abc-123", "FT1-001_ABC123")]
    [InlineData("../FT1_001", "A/B\\C:1", "FT1001_ABC1")]
    [InlineData("FT1-001", null, "FT1-001_SINPLACA")]
    [InlineData("FT1-001", "  ", "FT1-001_SINPLACA")]
    [InlineData("///", "ABC123", "TRAMITE_ABC123")]
    public void Nombre_de_carpeta_solo_usa_caracteres_seguros(string id, string? placa, string esperado)
    {
        var carpeta = PlantillaCargaNombres.Carpeta(id, placa);

        carpeta.Should().Be(esperado);
        carpeta.Should().NotContainAny("/", "\\", "..", ":", " ");
        ZipPlantillaLector.IdDeCarpeta(carpeta).Should().Be(PlantillaCargaNombres.SegmentoId(id).Length == 0 ? "TRAMITE" : PlantillaCargaNombres.SegmentoId(id));
    }

    [Fact]
    public async Task Cien_tramites_se_generan_con_una_sola_lectura_del_grafo_y_en_menos_de_5_segundos()
    {
        var ts = Enumerable.Range(1, 100).Select(i => Tramite(i.ToString("0000000"))).ToArray();
        var (handler, lector) = Crear(ts);

        var reloj = System.Diagnostics.Stopwatch.StartNew();
        var datos = await handler.HandleAsync(Principal, [.. ts.Select(t => t.Id)], null, Ct);
        using var zip = await Zip(datos);
        reloj.Stop();

        reloj.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        lector.Llamadas.Should().Be(1, "una lectura por lote, sin N+1");
        zip.Entries.Count(e => e.Name == "faltantes.txt").Should().Be(100);
    }

    [Fact]
    public async Task Mas_de_100_lanza_ExcedeTope_y_no_lee_nada()
    {
        var (handler, lector) = Crear();

        var act = () => handler.HandleAsync(Principal, [.. Enumerable.Range(0, 101).Select(_ => Guid.NewGuid())], null, Ct);

        await act.Should().ThrowAsync<ExcedeTopeTramitesException>();
        lector.Llamadas.Should().Be(0);
    }

    // ───────────────── Ida y vuelta: plantilla generada → zip subido → cada archivo a su trámite ─────────────────

    [Fact]
    public async Task Ida_y_vuelta_la_plantilla_llenada_se_asigna_a_cada_tramite_por_el_ID_de_su_carpeta()
    {
        var a = Tramite("0000101", placa: "AAA123");
        var b = Tramite("0000102", placa: "BBB456");
        var (handler, _) = Crear(a, b);
        var datos = await handler.HandleAsync(Principal, [a.Id, b.Id], null, Ct);

        // La persona descarga la plantilla y deja un PDF dentro de cada carpeta.
        var lleno = new MemoryStream();
        await GenerarPlantillaCargaHandler.EscribirZipAsync(lleno, datos, Ct);
        lleno.Position = 0;
        using (var edit = new ZipArchive(lleno, ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach (var carpeta in new[] { "FT1-0000101_AAA123", "FT1-0000102_BBB456" })
            {
                using var s = edit.CreateEntry($"{carpeta}/soat.pdf").Open();
                s.Write(Pdf);
            }
        }

        lleno.Position = 0;
        var repo = new RepositorioLoteFalso();
        var temporales = new TemporalesFalsos();
        var ocr = new OcrSwitchFalso();
        var principalKey = Guid.NewGuid();
        var loteId = Guid.NewGuid();
        await repo.CrearAsync(new NuevoLoteCarga(
            loteId, Compania, principalKey, "Gestor", "tramites", "usuario", principalKey, "manual", null, null, "zip", true,
            [1, 2, 3, 4],
            [
                new NuevoTramiteLote(a.Id, a.ReferenceNumber, a.Plate, "traspaso", null, null),
                new NuevoTramiteLote(b.Id, b.ReferenceNumber, b.Plate, "traspaso", null, null),
            ],
            DateTimeOffset.UtcNow), Ct);
        var subir = new SubirArchivoCargaDocumentosHandler(repo, temporales, ocr);
        var principal = CargaDocumentosPrincipal.DeUsuario(principalKey, CargaDocumentosPerfil.Gestor, Compania);

        var r = await subir.HandleAsync(
            new SubirArchivoCargaDocumentosCommand(principal, loteId, "plantilla-carga.zip", lleno, lleno.Length, null), Ct);

        r.Ok.Should().BeTrue(r.Error?.Mensaje);
        r.Recibidos.Should().HaveCount(2, "faltantes.txt y las carpetas vacías no se guardan");
        r.Rechazados.Should().BeEmpty();
        r.Recibidos.Single(x => x.Carpeta == "FT1-0000101_AAA123").InstanceId.Should().Be(a.Id);
        r.Recibidos.Single(x => x.Carpeta == "FT1-0000102_BBB456").InstanceId.Should().Be(b.Id);
    }

    [Fact]
    public async Task Ida_y_vuelta_un_ID_con_caracteres_fuera_del_conjunto_seguro_tambien_se_asigna()
    {
        // El ID de negocio trae «_» y espacio: la carpeta de la plantilla los depura y la recepción aplica la misma regla.
        var t = Tramite("001");
        t.ReferenceNumber = "FT 1_001";
        var carpeta = PlantillaCargaNombres.Carpeta(t.ReferenceNumber, t.Plate);
        var repo = new RepositorioLoteFalso();
        var principalKey = Guid.NewGuid();
        var loteId = Guid.NewGuid();
        await repo.CrearAsync(new NuevoLoteCarga(
            loteId, Compania, principalKey, "Gestor", "tramites", "usuario", principalKey, "manual", null, null, "zip", true, [1],
            [new NuevoTramiteLote(t.Id, t.ReferenceNumber, t.Plate, "traspaso", null, null)], DateTimeOffset.UtcNow), Ct);
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var s = zip.CreateEntry($"{carpeta}/soat.pdf").Open();
            s.Write(Pdf);
        }

        ms.Position = 0;
        var r = await new SubirArchivoCargaDocumentosHandler(repo, new TemporalesFalsos(), new OcrSwitchFalso()).HandleAsync(
            new SubirArchivoCargaDocumentosCommand(
                CargaDocumentosPrincipal.DeUsuario(principalKey, CargaDocumentosPerfil.Gestor, Compania), loteId, "p.zip", ms, ms.Length, null), Ct);

        r.Recibidos.Should().ContainSingle().Which.InstanceId.Should().Be(t.Id);
    }

    private static async Task<byte[]> Bytes(PlantillaCargaDatos datos)
    {
        using var ms = new MemoryStream();
        using (var zip = await Zip(datos))
            foreach (var e in zip.Entries.Where(e => e.Length > 0))
            {
                using var s = e.Open();
                s.CopyTo(ms);
            }

        return ms.ToArray();
    }
}

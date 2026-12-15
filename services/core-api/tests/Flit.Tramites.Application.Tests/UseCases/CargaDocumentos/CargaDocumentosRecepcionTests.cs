using System.IO.Compression;
using FluentAssertions;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Entities.ConsolidadoLotes;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>
/// HU #14997 (Feature #14995, Épica #14676) — recepción del lote: crear (por trámite y por zip), subir archivos, límites,
/// idempotencia, un lote activo por principal, aislamiento y zip hostil. Un caso por escenario Gherkin de la HU.
/// </summary>
public sealed class CargaDocumentosRecepcionTests
{
    private static readonly Guid CompaniaA = Guid.NewGuid();
    private static readonly Guid CompaniaB = Guid.NewGuid();
    private static readonly Guid UsuarioA = Guid.NewGuid();
    private static readonly Guid UsuarioB = Guid.NewGuid();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly byte[] Pdf = "%PDF-1.4\n1 0 obj<<>>endobj\n"u8.ToArray();
    private static readonly byte[] Exe = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00];

    private static CargaDocumentosPrincipal Principal(Guid usuario, Guid? tenant = null, CargaDocumentosPerfil perfil = CargaDocumentosPerfil.Gestor) =>
        CargaDocumentosPrincipal.DeUsuario(usuario, perfil, tenant ?? CompaniaA);

    private static ProcedureInstanceRef Tramite(Guid tenant, int n) =>
        new(Guid.NewGuid(), tenant, $"FT1-{n:D7}", $"AAA{n:D3}");

    private sealed class Entorno
    {
        public required RepositorioLoteFalso Repo { get; init; }
        public required TemporalesFalsos Temporales { get; init; }
        public required CrearLoteCargaDocumentosHandler Crear { get; init; }
        public required SubirArchivoCargaDocumentosHandler Subir { get; init; }
        public required GetLoteCargaDocumentosHandler Leer { get; init; }
        public required IReadOnlyList<ProcedureInstanceRef> Universo { get; init; }
    }

    private static Entorno Montar(
        IReadOnlyList<ProcedureInstanceRef> universo,
        Func<ProcedureInstanceRef, string>? estado = null,
        bool ocr = true,
        int maxZipMb = 200,
        CargaDocumentosSettings? settings = null)
    {
        var repo = new RepositorioLoteFalso { Settings = settings ?? CargaDocumentosSettings.Default };
        var temporales = new TemporalesFalsos();
        var switchOcr = new OcrSwitchFalso(ocr, maxZipMb);
        var visibilidad = new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen([
            new ResolverFalso(ConsolidadoExportOrigin.Tramites, universo.ToArray()),
            new ResolverFalso(ConsolidadoExportOrigin.Superadmin, universo.ToArray()),
        ]));
        var estados = new EstadoReaderFalso(universo
            .Select(u => new TramiteEstadoLectura(u.Id, estado?.Invoke(u) ?? "borrador", false)).ToArray());
        var lector = new TramiteReaderFalso(universo.Select(u => (u, "traspaso", (string?)("VIN" + u.Plate))).ToArray());
        var resolver = new CargaDocumentosResolverTramites(new ResolverTramitesCargablesHandler(visibilidad, estados), lector);
        return new Entorno
        {
            Repo = repo,
            Temporales = temporales,
            Universo = universo,
            Crear = new CrearLoteCargaDocumentosHandler(resolver, lector, repo, temporales, switchOcr),
            Subir = new SubirArchivoCargaDocumentosHandler(repo, temporales, switchOcr),
            Leer = new GetLoteCargaDocumentosHandler(repo, switchOcr),
        };
    }

    private static CrearLoteCargaDocumentosCommand Comando(
        CargaDocumentosPrincipal principal, IEnumerable<ProcedureInstanceRef> tramites, string origen = "por_tramite",
        string? clave = null, string? confirmacion = null) =>
        new(principal, "Gestor", origen, confirmacion, tramites.Select(t => t.Id).ToList(), null, clave);

    private static SubirArchivoCargaDocumentosCommand Subida(
        CargaDocumentosPrincipal principal, Guid lote, byte[] contenido, string nombre = "doc.pdf", Guid? instanceId = null, long? longitud = null) =>
        new(principal, lote, nombre, new MemoryStream(contenido), longitud ?? contenido.Length, instanceId);

    private static byte[] Zip(params (string Ruta, byte[] Contenido)[] entradas)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (ruta, contenido) in entradas)
            {
                var e = zip.CreateEntry(ruta);
                using var s = e.Open();
                s.Write(contenido);
            }
        }

        return ms.ToArray();
    }

    private static async Task<Guid> CrearLoteAsync(Entorno e, CargaDocumentosPrincipal p, string origen, IEnumerable<ProcedureInstanceRef>? tramites = null)
    {
        var r = await e.Crear.HandleAsync(Comando(p, tramites ?? e.Universo, origen), Ct);
        r.Error.Should().BeNull();
        return r.Lote!.Id;
    }

    // ───────────────────────────── Crear lote ─────────────────────────────

    [Fact]
    public async Task Crear_lote_por_tramite_con_5_elegibles_queda_en_subiendo_con_el_conjunto_congelado()
    {
        var universo = Enumerable.Range(1, 5).Select(i => Tramite(CompaniaA, i)).ToList();
        var e = Montar(universo, ocr: false);

        var r = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo), Ct);

        r.Creado.Should().BeTrue();
        r.Repetido.Should().BeFalse();
        r.Lote!.Estado.Should().Be("subiendo");
        r.Lote.TotalTramites.Should().Be(5);
        r.Lote.Origen.Should().Be("porTramite");
        r.Lote.Canal.Should().Be("tramites");
        r.Lote.OcrHabilitado.Should().BeFalse("el lote guarda el valor del interruptor al crearlo");
        e.Repo.Tramites.Should().HaveCount(5);
        e.Repo.Creados.Single().DekEnvuelta.Should().NotBeEmpty();
        e.Repo.Creados.Single().Tramites.Should().OnlyContain(t => t.ProcedureId == "traspaso" && t.Vin != null);
    }

    [Fact]
    public async Task Mas_de_100_tramites_responde_con_error_claro_y_no_crea_el_lote()
    {
        var universo = Enumerable.Range(1, 101).Select(i => Tramite(CompaniaA, i)).ToList();
        var e = Montar(universo);

        var r = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ExcedeTopeTramites);
        r.Error.Mensaje.Should().Contain("100").And.Contain("Quita 1");
        e.Repo.Lotes.Should().BeEmpty();
    }

    [Fact]
    public async Task Tramite_que_paso_a_radicado_no_entra_y_se_informa_estado_no_editable()
    {
        var universo = Enumerable.Range(1, 3).Select(i => Tramite(CompaniaA, i)).ToList();
        var radicado = universo[1];
        var e = Montar(universo, estado: u => u.Id == radicado.Id ? "radicado" : "borrador");

        var r = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo), Ct);

        r.Lote!.TotalTramites.Should().Be(2);
        e.Repo.Tramites.Select(t => t.ProcedureInstanceId).Should().NotContain(radicado.Id);
        var no = r.NoDisponibles.Single();
        no.InstanceId.Should().Be(radicado.Id);
        no.Codigo.Should().Be(CargaDocumentosNoDisponible.NoEditable);
        no.Motivo.Should().Be(CargaDocumentosNoDisponible.MotivoNoEditable);
    }

    [Fact]
    public async Task Si_ninguno_es_elegible_no_se_crea_lote()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo, estado: _ => "radicado");

        var r = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.SinTramitesElegibles);
        r.NoDisponibles.Should().ContainSingle();
        e.Repo.Lotes.Should().BeEmpty();
    }

    [Fact]
    public async Task Un_lote_activo_por_principal_responde_409_apuntando_al_activo()
    {
        var universo = Enumerable.Range(1, 2).Select(i => Tramite(CompaniaA, i)).ToList();
        var e = Montar(universo);
        var primero = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo), Ct);

        var segundo = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo), Ct);

        segundo.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteActivo);
        segundo.Error.LoteActivoId.Should().Be(primero.Lote!.Id);
        e.Repo.Lotes.Should().HaveCount(1);
    }

    [Fact]
    public async Task Otro_principal_si_puede_tener_su_propio_lote()
    {
        var universo = Enumerable.Range(1, 2).Select(i => Tramite(CompaniaA, i)).ToList();
        var e = Montar(universo);
        await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo), Ct);

        var otro = await e.Crear.HandleAsync(Comando(Principal(UsuarioB), universo), Ct);

        otro.Creado.Should().BeTrue();
    }

    [Fact]
    public async Task Idempotencia_misma_clave_y_mismo_contenido_devuelve_el_lote_sin_duplicar()
    {
        var universo = Enumerable.Range(1, 3).Select(i => Tramite(CompaniaA, i)).ToList();
        var e = Montar(universo);
        var primero = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo, clave: "envio-1"), Ct);

        // Mismo contenido en otro orden: la huella no depende del orden.
        var repetido = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo.AsEnumerable().Reverse(), clave: "envio-1"), Ct);

        repetido.Creado.Should().BeTrue();
        repetido.Repetido.Should().BeTrue();
        repetido.Lote!.Id.Should().Be(primero.Lote!.Id);
        e.Repo.Lotes.Should().HaveCount(1);
        e.Repo.Tramites.Should().HaveCount(3, "no se duplican trámites");
        e.Repo.Auditoria.Should().Contain(a => a.Evento == CargaDocumentosAuditEvento.IdempotenciaRepetida);
    }

    [Fact]
    public async Task Idempotencia_misma_clave_con_otro_contenido_es_conflicto()
    {
        var universo = Enumerable.Range(1, 3).Select(i => Tramite(CompaniaA, i)).ToList();
        var e = Montar(universo);
        await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo.Take(2), clave: "envio-1"), Ct);

        var distinto = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo, clave: "envio-1"), Ct);

        distinto.Error!.Codigo.Should().Be(CargaDocumentosErrores.IdempotenciaConflicto);
    }

    [Fact]
    public async Task Idempotencia_la_misma_clave_en_otro_tenant_crea_un_lote_distinto()
    {
        var a = Tramite(CompaniaA, 1);
        var b = Tramite(CompaniaB, 2);
        var e = Montar([a, b]);
        var enA = await e.Crear.HandleAsync(Comando(Principal(UsuarioA, CompaniaA), [a], clave: "k"), Ct);

        var enB = await e.Crear.HandleAsync(Comando(Principal(UsuarioB, CompaniaB), [b], clave: "k"), Ct);

        enB.Creado.Should().BeTrue();
        enB.Repetido.Should().BeFalse();
        enB.Lote!.Id.Should().NotBe(enA.Lote!.Id);
    }

    [Fact]
    public async Task Idempotencia_la_misma_clave_de_otra_persona_no_revela_el_lote_ajeno()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo, clave: "k"), Ct);

        var ajeno = await e.Crear.HandleAsync(Comando(Principal(UsuarioB), universo, clave: "k"), Ct);

        ajeno.Error!.Codigo.Should().Be(CargaDocumentosErrores.IdempotenciaConflicto);
        ajeno.Lote.Should().BeNull();
    }

    [Fact]
    public async Task Canal_no_registrado_responde_400()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var principal = Principal(UsuarioA) with { Canal = "pn_web" };

        var r = await e.Crear.HandleAsync(Comando(principal, universo), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.CanalNoRegistrado);
        e.Repo.Lotes.Should().BeEmpty();
    }

    [Fact]
    public async Task Confirmacion_automatica_por_regla_esta_prevista_pero_no_habilitada()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);

        var r = await e.Crear.HandleAsync(Comando(Principal(UsuarioA), universo, confirmacion: "automatica_por_regla"), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ConfirmacionAutomaticaNoHabilitada);
        e.Repo.Lotes.Should().BeEmpty();
    }

    [Fact]
    public async Task Sin_compania_elegida_el_super_admin_no_crea_lote()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var principal = CargaDocumentosPrincipal.DeUsuario(UsuarioA, CargaDocumentosPerfil.SuperAdmin, null);

        var r = await e.Crear.HandleAsync(Comando(principal, universo), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.CompaniaRequerida);
    }

    [Fact]
    public async Task Seleccion_vacia_y_origen_invalido_son_400()
    {
        var e = Montar([Tramite(CompaniaA, 1)]);

        (await e.Crear.HandleAsync(Comando(Principal(UsuarioA), []), Ct)).Error!.Codigo.Should().Be(CargaDocumentosErrores.SeleccionVacia);
        (await e.Crear.HandleAsync(Comando(Principal(UsuarioA), e.Universo, origen: "correo"), Ct)).Error!.Codigo
            .Should().Be(CargaDocumentosErrores.OrigenInvalido);
    }

    [Fact]
    public async Task Identificacion_por_id_y_por_placa_dentro_del_alcance_del_solicitante()
    {
        var mia1 = Tramite(CompaniaA, 1);
        var mia2 = Tramite(CompaniaA, 2);
        var ajena = Tramite(CompaniaB, 3);
        var e = Montar([mia1, mia2, ajena]);
        var cmd = new CrearLoteCargaDocumentosCommand(
            Principal(UsuarioA), "Gestor", "por_tramite", null, null,
            [new TramiteSolicitado(mia1.ReferenceNumber, null), new TramiteSolicitado(null, mia2.Plate), new TramiteSolicitado(null, ajena.Plate), new TramiteSolicitado("FT1-9999999", null)],
            null);

        var r = await e.Crear.HandleAsync(cmd, Ct);

        r.Lote!.TotalTramites.Should().Be(2);
        e.Repo.Tramites.Select(t => t.ProcedureInstanceId).Should().BeEquivalentTo([mia1.Id, mia2.Id]);
        e.Repo.Tramites.Should().OnlyContain(t => t.RequestedReference != null);
        // Una placa de otra compañía y un ID inexistente salen IGUAL: sin pistas de que existan.
        r.NoDisponibles.Should().HaveCount(2).And.OnlyContain(n => n.Codigo == "no_encontrado" && n.Motivo == CargaDocumentosNoDisponible.MotivoNoEncontrado);
        r.NoDisponibles.Select(n => n.Referencia).Should().BeEquivalentTo([ajena.Plate, "FT1-9999999"]);
    }

    // ───────────────────────────── Subir archivos ─────────────────────────────

    [Fact]
    public async Task Por_tramite_8_archivos_en_5_filas_quedan_cada_uno_atado_a_su_fila()
    {
        var universo = Enumerable.Range(1, 5).Select(i => Tramite(CompaniaA, i)).ToList();
        var e = Montar(universo);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "por_tramite");

        for (var i = 0; i < 8; i++)
        {
            var fila = universo[i % 5];
            var r = await e.Subir.HandleAsync(Subida(p, lote, Pdf, $"doc{i}.pdf", fila.Id), Ct);
            r.Ok.Should().BeTrue();
            r.Recibidos.Single().InstanceId.Should().Be(fila.Id);
        }

        e.Repo.Archivos.Should().HaveCount(8);
        e.Repo.Lotes.Single().FilesCount.Should().Be(8);
        e.Repo.Lotes.Single().Status.Should().Be("subiendo");
        e.Temporales.Guardados.Should().HaveCount(8);
        e.Repo.Archivos.Should().OnlyContain(a => a.Archivo.Mimetype == "application/pdf" && a.Archivo.StoragePath.StartsWith("tmp/") && a.Archivo.Sha256.Length == 64);
    }

    [Fact]
    public async Task Por_tramite_una_fila_que_no_es_del_lote_se_rechaza_sin_revelar_nada()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "por_tramite");

        var r = await e.Subir.HandleAsync(Subida(p, lote, Pdf, instanceId: Guid.NewGuid()), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.TramiteNoSeleccionado);
        r.Error.Mensaje.Should().Be(CargaDocumentosErrores.MensajeNoEncontrado);
        e.Repo.Archivos.Should().BeEmpty();
    }

    [Fact]
    public async Task Archivo_invalido_exe_vacio_o_de_mas_de_20_MB_se_rechaza_con_motivo_exacto_y_el_lote_sigue()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "por_tramite");

        var exe = await e.Subir.HandleAsync(Subida(p, lote, Exe, "instalador.pdf"), Ct); // la extensión engaña; los bytes no
        var vacio = await e.Subir.HandleAsync(Subida(p, lote, []), Ct);
        var grande = await e.Subir.HandleAsync(Subida(p, lote, Pdf, longitud: 21L * 1024 * 1024), Ct);
        var bueno = await e.Subir.HandleAsync(Subida(p, lote, Pdf), Ct);

        exe.Error!.Codigo.Should().Be(CargaDocumentosErrores.FormatoNoAdmitido);
        exe.Error.Mensaje.Should().Be(CargaDocumentosErrores.MensajeFormato);
        vacio.Error!.Codigo.Should().Be(CargaDocumentosErrores.ArchivoVacio);
        vacio.Error.Mensaje.Should().Be("El archivo está vacío.");
        grande.Error!.Codigo.Should().Be(CargaDocumentosErrores.ArchivoMuyGrande);
        grande.Error.Mensaje.Should().Be("Supera el máximo de 20 MB por archivo.");
        bueno.Ok.Should().BeTrue("el resto del lote sigue");
        e.Repo.Archivos.Should().HaveCount(1);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1 }, "image/jpeg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 }, "image/png")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x45, 0x42, 0x50, 0x56, 0x50 }, "image/webp")]
    public async Task Acepta_JPG_PNG_y_WEBP_por_sus_bytes(byte[] contenido, string mime)
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "por_tramite");

        var r = await e.Subir.HandleAsync(Subida(p, lote, contenido, "foto.bin"), Ct);

        r.Ok.Should().BeTrue();
        e.Repo.Archivos.Single().Archivo.Mimetype.Should().Be(mime);
    }

    [Fact]
    public async Task Zip_asocia_cada_archivo_al_tramite_del_ID_de_su_carpeta_y_la_placa_no_decide()
    {
        var a = Tramite(CompaniaA, 101);
        var b = Tramite(CompaniaA, 102);
        var e = Montar([a, b]);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip");
        // La carpeta de b trae una placa que NO es la de b: igual se asocia por el ID.
        var zip = Zip(
            ($"{a.ReferenceNumber}_{a.Plate}/soat.pdf", Pdf),
            ($"{a.ReferenceNumber}_{a.Plate}/faltantes.txt", "soat.pdf — SOAT (obligatorio)"u8.ToArray()),
            ($"{b.ReferenceNumber}_ZZZ999/cedula.pdf", Pdf));

        var r = await e.Subir.HandleAsync(Subida(p, lote, zip, "plantilla.zip"), Ct);

        r.Ok.Should().BeTrue();
        r.Recibidos.Should().HaveCount(2, "faltantes.txt no se guarda");
        r.Recibidos.Single(x => x.Nombre == "soat.pdf").InstanceId.Should().Be(a.Id);
        r.Recibidos.Single(x => x.Nombre == "cedula.pdf").InstanceId.Should().Be(b.Id);
        r.Rechazados.Should().BeEmpty();
        e.Repo.Archivos.Should().HaveCount(2);
    }

    [Fact]
    public async Task Zip_con_carpeta_de_un_ID_no_seleccionado_deja_los_archivos_sin_asignar()
    {
        var a = Tramite(CompaniaA, 101);
        var otraCompania = Tramite(CompaniaB, 500); // existe, pero no es del lote
        var e = Montar([a, otraCompania]);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip", [a]);
        var zip = Zip(
            ($"{a.ReferenceNumber}_{a.Plate}/soat.pdf", Pdf),
            ($"{otraCompania.ReferenceNumber}_{otraCompania.Plate}/soat.pdf", Pdf),
            ("FT1-0000999_QQQ111/soat.pdf", Pdf));

        var r = await e.Subir.HandleAsync(Subida(p, lote, zip), Ct);

        r.Recibidos.Should().HaveCount(3);
        // Mismo resultado para un ID de otra compañía que para uno inexistente: nada distingue.
        r.Recibidos.Count(x => x.InstanceId == null).Should().Be(2);
        r.Rechazados.Should().BeEmpty();
        e.Repo.Archivos.Count(x => x.Archivo.TargetInstanceId == null).Should().Be(2);
        e.Repo.Archivos.Single(x => x.Archivo.TargetInstanceId == a.Id).Archivo.FolderCode.Should().Be($"{a.ReferenceNumber}_{a.Plate}");
    }

    [Fact]
    public async Task Zip_mayor_al_limite_vigente_se_rechaza_indicando_el_limite_y_no_guarda_nada()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo, maxZipMb: 50);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip");

        var r = await e.Subir.HandleAsync(Subida(p, lote, Zip(("a/x.pdf", Pdf)), longitud: 51L * 1024 * 1024), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ArchivoMuyGrande);
        r.Error.Mensaje.Should().Be("Supera el máximo de 50 MB para el comprimido.");
        e.Repo.Archivos.Should().BeEmpty();
        e.Temporales.Guardados.Should().BeEmpty();
    }

    [Fact]
    public async Task Zip_con_rutas_hostiles_descarta_esas_entradas_con_motivo_y_guarda_el_resto()
    {
        var a = Tramite(CompaniaA, 101);
        var e = Montar([a]);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip");
        var zip = Zip(
            ("../../evil.pdf", Pdf),
            ("/etc/passwd.pdf", Pdf),
            ("C:\\Windows\\x.pdf", Pdf),
            ($"{a.ReferenceNumber}_{a.Plate}/..\\fuga.pdf", Pdf),
            ($"{a.ReferenceNumber}_{a.Plate}/ok.pdf", Pdf),
            ("__MACOSX/._ok.pdf", Pdf));

        var r = await e.Subir.HandleAsync(Subida(p, lote, zip), Ct);

        r.Ok.Should().BeTrue();
        r.Recibidos.Single().Nombre.Should().Be("ok.pdf");
        r.Rechazados.Should().HaveCount(4).And.OnlyContain(x => x.Codigo == CargaDocumentosErrores.RutaInsegura);
        e.Repo.Archivos.Should().HaveCount(1);
    }

    [Fact]
    public async Task Zip_cuya_suma_descomprimida_excede_el_limite_se_rechaza_completo()
    {
        var a = Tramite(CompaniaA, 101);
        var e = Montar([a], settings: new CargaDocumentosSettings { MaxTotalMb = 1 });
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip");
        var relleno = new byte[700 * 1024];
        Array.Copy(Pdf, relleno, Pdf.Length);
        var zip = Zip(($"{a.ReferenceNumber}_x/a.pdf", relleno), ($"{a.ReferenceNumber}_x/b.pdf", relleno));

        var r = await e.Subir.HandleAsync(Subida(p, lote, zip), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ZipDemasiadoGrande);
        e.Repo.Archivos.Should().BeEmpty("el zip se rechaza completo");
    }

    [Fact]
    public async Task Zip_con_mas_archivos_que_el_tope_del_lote_se_rechaza_completo()
    {
        var a = Tramite(CompaniaA, 101);
        var e = Montar([a], settings: new CargaDocumentosSettings { MaxFilesPerBatch = 2 });
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip");
        var zip = Zip(("c/1.pdf", Pdf), ("c/2.pdf", Pdf), ("c/3.pdf", Pdf));

        var r = await e.Subir.HandleAsync(Subida(p, lote, zip), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ExcedeTopeArchivos);
        r.Error.Mensaje.Should().Be("La carga admite hasta 2 archivos.");
        e.Repo.Archivos.Should().BeEmpty();
    }

    [Fact]
    public async Task Zip_con_entradas_invalidas_las_informa_una_a_una_sin_frenar_el_resto()
    {
        var a = Tramite(CompaniaA, 101);
        var e = Montar([a]);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip");
        var carpeta = $"{a.ReferenceNumber}_{a.Plate}";
        var anidado = Zip(("x/y.pdf", Pdf));
        var zip = Zip(
            ($"{carpeta}/programa.exe", Exe),
            ($"{carpeta}/vacio.pdf", []),
            ($"{carpeta}/otro.zip", anidado),
            ($"{carpeta}/bueno.pdf", Pdf));

        var r = await e.Subir.HandleAsync(Subida(p, lote, zip), Ct);

        r.Recibidos.Single().Nombre.Should().Be("bueno.pdf");
        r.Rechazados.Should().Contain(x => x.Nombre == "programa.exe" && x.Codigo == CargaDocumentosErrores.FormatoNoAdmitido);
        r.Rechazados.Should().Contain(x => x.Nombre == "vacio.pdf" && x.Codigo == CargaDocumentosErrores.ArchivoVacio);
        r.Rechazados.Should().Contain(x => x.Nombre == "otro.zip" && x.Codigo == CargaDocumentosErrores.ZipAnidado);
    }

    [Fact]
    public async Task Zip_danado_se_rechaza_con_mensaje_claro()
    {
        var e = Montar([Tramite(CompaniaA, 1)]);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip");
        var danado = new byte[] { 0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 };

        var r = await e.Subir.HandleAsync(Subida(p, lote, danado), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ZipInvalido);
        r.Error.Mensaje.Should().Contain("dañado");
    }

    [Fact]
    public async Task Cada_modo_solo_admite_su_tipo_de_entrada()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var p = Principal(UsuarioA);
        var porTramite = await CrearLoteAsync(e, p, "por_tramite");
        var zip = Zip(("c/1.pdf", Pdf));

        (await e.Subir.HandleAsync(Subida(p, porTramite, zip), Ct)).Error!.Codigo.Should().Be(CargaDocumentosErrores.FormatoNoAdmitido);

        // Se libera el cupo del activo para crear uno en modo zip.
        e.Repo.Lotes.Single().Status = CargaDocumentosLoteEstado.Cancelado;
        var enZip = await CrearLoteAsync(e, p, "zip");
        var r = await e.Subir.HandleAsync(Subida(p, enZip, Pdf), Ct);
        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.FormatoNoAdmitido);
        r.Error.Mensaje.Should().Be(CargaDocumentosErrores.MensajeFormatoZip);
    }

    [Fact]
    public async Task Un_lote_que_ya_no_esta_subiendo_no_admite_archivos()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "por_tramite");
        e.Repo.Lotes.Single().Status = CargaDocumentosLoteEstado.EnCola;

        var r = await e.Subir.HandleAsync(Subida(p, lote, Pdf), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoAdmiteArchivos);
    }

    [Fact]
    public async Task Tope_de_archivos_por_lote_en_modo_por_tramite()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo, settings: new CargaDocumentosSettings { MaxFilesPerBatch = 2 });
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "por_tramite");
        await e.Subir.HandleAsync(Subida(p, lote, Pdf), Ct);
        await e.Subir.HandleAsync(Subida(p, lote, Pdf), Ct);

        var tercero = await e.Subir.HandleAsync(Subida(p, lote, Pdf), Ct);

        tercero.Error!.Codigo.Should().Be(CargaDocumentosErrores.ExcedeTopeArchivos);
    }

    // ───────────────────────────── Aislamiento ─────────────────────────────

    [Fact]
    public async Task Otro_usuario_o_otro_tenant_recibe_404_al_subir_y_al_leer()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var dueno = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, dueno, "por_tramite");

        var otroUsuario = Principal(UsuarioB);
        var otroTenant = Principal(UsuarioA, CompaniaB);

        foreach (var intruso in new[] { otroUsuario, otroTenant })
        {
            (await e.Leer.PorIdAsync(intruso, lote, Ct)).Should().BeNull();
            var r = await e.Subir.HandleAsync(Subida(intruso, lote, Pdf), Ct);
            r.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
            r.Error.Mensaje.Should().Be("No encontramos esta carga.");
        }

        (await e.Leer.PorIdAsync(dueno, lote, Ct)).Should().NotBeNull();
        e.Repo.Archivos.Should().BeEmpty();
    }

    [Fact]
    public async Task Lote_activo_se_rehidrata_solo_para_su_dueno()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo);
        var dueno = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, dueno, "por_tramite");

        (await e.Leer.ActivoAsync(dueno, Ct))!.Id.Should().Be(lote);
        (await e.Leer.ActivoAsync(Principal(UsuarioB), Ct)).Should().BeNull();
        (await e.Leer.ActivoAsync(Principal(UsuarioA, CompaniaB), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task El_lote_leido_expone_limites_vigentes_y_canal()
    {
        var universo = new List<ProcedureInstanceRef> { Tramite(CompaniaA, 1) };
        var e = Montar(universo, maxZipMb: 120);
        var p = Principal(UsuarioA);
        var lote = await CrearLoteAsync(e, p, "zip");

        var dto = await e.Leer.PorIdAsync(p, lote, Ct);

        dto!.Limites.MaxZipMb.Should().Be(120);
        dto.Limites.MaxAdjuntoMb.Should().Be(20);
        dto.Limites.MaxArchivos.Should().Be(600);
        dto.Canal.Should().Be("tramites");
        dto.TipoPrincipal.Should().Be("usuario");
        dto.Origen.Should().Be("zip");
    }

    // ───────────────────────────── Piezas puras ─────────────────────────────

    [Theory]
    [InlineData("FT1-0000101_AAA123", "FT1-0000101")]
    [InlineData("ft1-0000101_aaa123", "FT1-0000101")]
    [InlineData("FT1-0000101", "FT1-0000101")]
    [InlineData("  FT1-0000101_X ", "FT1-0000101")]
    [InlineData(null, "")]
    public void IdDeCarpeta_lee_solo_el_ID(string? carpeta, string esperado) =>
        ZipPlantillaLector.IdDeCarpeta(carpeta).Should().Be(esperado);

    [Theory]
    [InlineData("a/b.pdf", false)]
    [InlineData("../b.pdf", true)]
    [InlineData("a/../../b.pdf", true)]
    [InlineData("/abs.pdf", true)]
    [InlineData("\\abs.pdf", true)]
    [InlineData("C:/x.pdf", true)]
    [InlineData("a\\..\\b.pdf", true)]
    public void Rutas_inseguras(string ruta, bool insegura) =>
        ZipPlantillaLector.EsRutaInsegura(ruta).Should().Be(insegura);

    [Fact]
    public void La_huella_de_idempotencia_no_depende_del_orden_ni_de_mayusculas()
    {
        var x = Guid.NewGuid();
        var y = Guid.NewGuid();
        var a = CargaDocumentosIdempotencia.CalcularHash("zip", "manual", [x, y], [("ft1-1", " aaa-111 ")]);
        var b = CargaDocumentosIdempotencia.CalcularHash("zip", "manual", [y, x], [("FT1-1", "AAA111")]);
        var c = CargaDocumentosIdempotencia.CalcularHash("por_tramite", "manual", [y, x], [("FT1-1", "AAA111")]);

        a.Should().Be(b);
        a.Should().NotBe(c);
    }
}

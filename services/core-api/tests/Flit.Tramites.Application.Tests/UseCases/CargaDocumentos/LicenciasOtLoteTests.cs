using FluentAssertions;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Entities.ConsolidadoLotes;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #15066 — crear el lote de licencias del OT (alcance, estado, Quipux, tope) y recibir solo PDF.</summary>
public sealed class LicenciasOtLoteTests
{
    private static readonly Guid TenantOt = Guid.NewGuid();
    private static readonly Guid Cliente1 = Guid.NewGuid();
    private static readonly Guid Cliente2 = Guid.NewGuid();
    private static readonly Guid Usuario = Guid.NewGuid();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly byte[] Pdf = "%PDF-1.4\n1 0 obj<<>>endobj\n"u8.ToArray();

    private sealed class PuertoFalso(bool quipux = false) : ICargaLicenciasOtPuerto
    {
        public Task<bool> QuipuxSoloLecturaAsync(Guid otTenantId, CancellationToken ct = default) => Task.FromResult(quipux);

        public Task<AdjuntoLicenciaResultado> AdjuntarAsync(
            Guid otTenantId, Guid instanceId, Guid clientTenantId, Flit.Tramites.Application.UseCases.ProcedureInstances.UploadAttachmentInput input,
            Guid? uploadedBy, System.Text.Json.Nodes.JsonObject ocrPrecomputado, CancellationToken ct = default) =>
            Task.FromResult(new AdjuntoLicenciaResultado(Guid.NewGuid(), null));
    }

    private static CargaDocumentosPrincipal Principal() =>
        CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.Ot, TenantOt, Guid.NewGuid());

    private static ProcedureInstanceRef Tramite(Guid tenant, int n) => new(Guid.NewGuid(), tenant, $"FT2-{n:D7}", $"AAA{n:D3}");

    private static (CrearLoteLicenciasOtHandler Crear, RepositorioLoteFalso Repo, SubirArchivoCargaDocumentosHandler Subir) Montar(
        IReadOnlyList<ProcedureInstanceRef> visibles, Func<ProcedureInstanceRef, string> estado, bool quipux = false)
    {
        var repo = new RepositorioLoteFalso { Settings = CargaDocumentosSettings.Default };
        var temporales = new TemporalesFalsos();
        var ocr = new OcrSwitchFalso(true);
        var visibilidad = new CargaDocumentosVisibilidad(new LoteSeleccionResolverPorOrigen([
            new ResolverFalso(ConsolidadoExportOrigin.OtBandeja, visibles.ToArray()),
        ]));
        var estados = new EstadoReaderFalso(visibles.Select(u => new TramiteEstadoLectura(u.Id, estado(u), false)).ToArray());
        var lector = new TramiteReaderFalso(visibles.Select(u => (u, "traspaso", (string?)("VIN" + u.Plate))).ToArray());
        return (new CrearLoteLicenciasOtHandler(visibilidad, estados, lector, repo, temporales, ocr, new PuertoFalso(quipux)),
            repo, new SubirArchivoCargaDocumentosHandler(repo, temporales, ocr));
    }

    [Fact]
    public async Task Crear_solo_incluye_entregado_y_aprobado_dentro_del_alcance_en_varios_clientes()
    {
        var entregado = Tramite(Cliente1, 1);
        var aprobado = Tramite(Cliente2, 2);
        var enRevision = Tramite(Cliente1, 3);
        var fueraDeAlcance = Tramite(Guid.NewGuid(), 4);
        var visibles = new[] { entregado, aprobado, enRevision };
        var (crear, repo, _) = Montar(visibles, t => t.Id == entregado.Id ? "entregado" : t.Id == aprobado.Id ? "aprobado" : "en_revision");

        var r = await crear.HandleAsync(
            new CrearLoteLicenciasOtCommand(Principal(), "OT", [entregado.Id, aprobado.Id, enRevision.Id, fueraDeAlcance.Id], null), Ct);

        r.Creado.Should().BeTrue();
        r.Lote!.Tipo.Should().Be(CargaDocumentosTipoLote.LicenciasOt);
        r.Lote.TotalTramites.Should().Be(2);
        r.NoDisponibles.Select(n => n.InstanceId).Should().BeEquivalentTo([enRevision.Id, fueraDeAlcance.Id]);
        r.NoDisponibles.Select(n => n.Motivo).Distinct().Should().ContainSingle("sin pistas: mismo texto para todos");
        repo.Creados.Single().Tipo.Should().Be(CargaDocumentosTipoLote.LicenciasOt);
    }

    [Fact]
    public async Task Crear_con_Quipux_responde_QUIPUX_READONLY_y_no_crea_nada()
    {
        var t = Tramite(Cliente1, 1);
        var (crear, repo, _) = Montar([t], _ => "entregado", quipux: true);

        var r = await crear.HandleAsync(new CrearLoteLicenciasOtCommand(Principal(), "OT", [t.Id], null), Ct);

        r.Creado.Should().BeFalse();
        r.Error!.Codigo.Should().Be(LicenciasOtErrores.QuipuxReadonly);
        repo.Creados.Should().BeEmpty();
    }

    [Fact]
    public async Task Crear_sin_tramites_elegibles_responde_sin_tramites_elegibles()
    {
        var t = Tramite(Cliente1, 1);
        var (crear, _, _) = Montar([t], _ => "borrador");

        var r = await crear.HandleAsync(new CrearLoteLicenciasOtCommand(Principal(), "OT", [t.Id], null), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.SinTramitesElegibles);
        r.NoDisponibles.Should().ContainSingle();
    }

    [Fact]
    public async Task Crear_con_mas_de_100_tramites_rechaza_con_tope()
    {
        var lista = Enumerable.Range(1, 101).Select(i => Tramite(Cliente1, i)).ToList();
        var (crear, repo, _) = Montar(lista, _ => "entregado");

        var r = await crear.HandleAsync(new CrearLoteLicenciasOtCommand(Principal(), "OT", lista.Select(x => x.Id).ToList(), null), Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ExcedeTopeTramites);
        repo.Creados.Should().BeEmpty();
    }

    [Fact]
    public async Task Crear_con_perfil_no_OT_se_rechaza()
    {
        var t = Tramite(Cliente1, 1);
        var (crear, _, _) = Montar([t], _ => "entregado");
        var gestor = CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.Gestor, TenantOt);

        var r = await crear.HandleAsync(new CrearLoteLicenciasOtCommand(gestor, "x", [t.Id], null), Ct);

        r.Creado.Should().BeFalse();
    }

    [Fact]
    public async Task Subir_en_un_lote_de_licencias_solo_admite_PDF()
    {
        var t = Tramite(Cliente1, 1);
        var (crear, _, subir) = Montar([t], _ => "entregado");
        var lote = (await crear.HandleAsync(new CrearLoteLicenciasOtCommand(Principal(), "OT", [t.Id], null), Ct)).Lote!;
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];

        var rechazado = await subir.HandleAsync(
            new SubirArchivoCargaDocumentosCommand(Principal(), lote.Id, "foto.png", new MemoryStream(png), png.Length, null), Ct);
        var aceptado = await subir.HandleAsync(
            new SubirArchivoCargaDocumentosCommand(Principal(), lote.Id, "LT.pdf", new MemoryStream(Pdf), Pdf.Length, null), Ct);

        rechazado.Ok.Should().BeFalse();
        rechazado.Error!.Codigo.Should().Be(CargaDocumentosErrores.FormatoNoAdmitido);
        aceptado.Ok.Should().BeTrue();
        aceptado.Recibidos.Should().ContainSingle();
    }
}

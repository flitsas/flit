using System.Security.Cryptography;
using System.Text;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>
/// Épica #14676 (ruta «ver archivo» de la revisión) — abrir un archivo del lote: dueño en su compañía, estados con temporales vivos,
/// tipos visibles, descifrado por la lectura del lote y traza <c>archivo_abierto</c>. Repositorios y temporales en memoria.
/// </summary>
public sealed class CargaDocumentosAbrirArchivoTests
{
    private static readonly Guid Compania = Guid.Parse("14676000-0000-4000-8000-0000000000c1");
    private static readonly Guid OtraCompania = Guid.Parse("14676000-0000-4000-8000-0000000000c2");
    private static readonly Guid Usuario = Guid.Parse("14676000-0000-4000-8000-0000000000a1");
    private static readonly Guid Otro = Guid.Parse("14676000-0000-4000-8000-0000000000a2");
    private static readonly Guid LoteId = Guid.Parse("14676000-0000-4000-8000-0000000000b1");
    private static readonly Guid ArchivoId = Guid.Parse("14676000-0000-4000-8000-0000000000d1");

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 contenido de prueba");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class LectorFalso(params CargaDocumentosFile[] archivos) : ICargaDocumentosArchivoLector
    {
        public Task<CargaDocumentosFile?> ObtenerParaAbrirAsync(Guid loteId, Guid tenantId, Guid archivoId, CancellationToken ct = default) =>
            Task.FromResult(archivos.FirstOrDefault(a => a.Id == archivoId && a.BatchId == loteId && a.TenantId == tenantId && !a.IsZip));
    }

    private sealed class TemporalesConContenido(byte[]? contenido, bool corrupto = false) : ICargaDocumentosTemporales
    {
        public int Lecturas { get; private set; }

        public byte[] GenerarDekEnvuelta() => [1];

        public Task<StoredFile> GuardarAsync(byte[] dekEnvuelta, Guid loteId, Guid archivoId, Stream contenidoEnClaro, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public async Task<bool> LeerAsync(byte[]? dekEnvuelta, Guid loteId, Guid archivoId, string storagePath, Stream destinoEnClaro, CancellationToken ct = default)
        {
            Lecturas++;
            if (corrupto)
                throw new CryptographicException("etiqueta inválida");
            if (contenido is null)
                return false;
            await destinoEnClaro.WriteAsync(contenido, ct);
            return true;
        }

        public void Descartar(IEnumerable<string> storagePaths)
        {
        }
    }

    private sealed class Escenario
    {
        public required RepositorioLoteFalso Lotes { get; init; }
        public required TemporalesConContenido Temporales { get; init; }
        public required CargaDocumentosBatch Lote { get; init; }
        public required CargaDocumentosFile Archivo { get; init; }

        public IAperturasArchivoGate Gate { get; init; } = new AperturasArchivoGate();

        public AbrirArchivoCargaDocumentosHandler Handler() => new(Lotes, new LectorFalso(Archivo), Temporales, Gate);
    }

    private static Escenario Armar(
        string estado = CargaDocumentosLoteEstado.ListoRevision,
        string mime = CargaDocumentosFormato.Pdf,
        byte[]? contenido = null,
        bool corrupto = false,
        DateTimeOffset? purgado = null,
        string? ruta = "tmp/archivo")
    {
        var lote = new CargaDocumentosBatch
        {
            Id = LoteId, TenantId = Compania, PrincipalKey = Usuario, RequestedByUserId = Usuario,
            Status = estado, PurgedAt = purgado, DekWrapped = [1, 2, 3],
        };
        var lotes = new RepositorioLoteFalso();
        lotes.Lotes.Add(lote);
        var archivo = new CargaDocumentosFile
        {
            Id = ArchivoId, TenantId = Compania, BatchId = LoteId, OriginalName = "ABC123 soat.pdf", Mimetype = mime,
            SizeBytes = 10, StoragePath = ruta,
        };
        return new Escenario { Lotes = lotes, Temporales = new TemporalesConContenido(contenido ?? Pdf, corrupto), Lote = lote, Archivo = archivo };
    }

    private static CargaDocumentosPrincipal Principal(Guid? usuario = null, Guid? compania = null, CargaDocumentosPerfil perfil = CargaDocumentosPerfil.Gestor) =>
        CargaDocumentosPrincipal.DeUsuario(usuario ?? Usuario, perfil, compania ?? Compania);

    private static async Task<byte[]> Leer(ArchivoParaAbrir a)
    {
        using var ms = new MemoryStream();
        await a.Contenido.CopyToAsync(ms, Ct);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.ListoRevision)]
    [InlineData(CargaDocumentosLoteEstado.Analizando)]
    public async Task ElDueno_abreElArchivo_conSuContenidoDescifradoYLaTraza(string estado)
    {
        var e = Armar(estado);

        var r = await e.Handler().HandleAsync(Principal(), LoteId, ArchivoId, Ct);

        r.Ok.Should().BeTrue();
        await using var abierto = r.Valor!;
        abierto.ContentType.Should().Be("application/pdf");
        abierto.NombreArchivo.Should().Be("ABC123 soat.pdf");
        (await Leer(abierto)).Should().Equal(Pdf);
        e.Lotes.Auditoria.Should().ContainSingle(a => a.LoteId == LoteId && a.Evento == CargaDocumentosAuditEvento.ArchivoAbierto);
    }

    [Fact]
    public async Task ElSuperAdmin_conLaCompaniaQueAcota_abreSuPropioLote()
    {
        var e = Armar();

        var r = await e.Handler().HandleAsync(Principal(perfil: CargaDocumentosPerfil.SuperAdmin), LoteId, ArchivoId, Ct);

        r.Ok.Should().BeTrue();
        await r.Valor!.DisposeAsync();
    }

    [Fact]
    public async Task ElSuperAdminSinCompaniaElegida_404()
    {
        var e = Armar();
        var principal = CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.SuperAdmin, null);

        var r = await e.Handler().HandleAsync(principal, LoteId, ArchivoId, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
    }

    [Fact]
    public async Task OtroUsuarioDeLaMismaCompania_404_SinLeerNiAuditar()
    {
        var e = Armar();

        var r = await e.Handler().HandleAsync(Principal(Otro), LoteId, ArchivoId, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
        e.Temporales.Lecturas.Should().Be(0);
        e.Lotes.Auditoria.Should().BeEmpty();
    }

    [Fact]
    public async Task OtraCompania_404_IgualQueUnLoteInexistente()
    {
        var e = Armar();

        var ajeno = await e.Handler().HandleAsync(Principal(compania: OtraCompania), LoteId, ArchivoId, Ct);
        var inexistente = await e.Handler().HandleAsync(Principal(), Guid.NewGuid(), ArchivoId, Ct);

        ajeno.Error.Should().Be(inexistente.Error);
        ajeno.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
        e.Temporales.Lecturas.Should().Be(0);
    }

    [Fact]
    public async Task UnArchivoQueNoEsDelLote_404_IgualQueUnLoteAjeno()
    {
        var e = Armar();

        var r = await e.Handler().HandleAsync(Principal(), LoteId, Guid.NewGuid(), Ct);

        r.Error.Should().Be((await e.Handler().HandleAsync(Principal(Otro), LoteId, ArchivoId, Ct)).Error);
        e.Lotes.Auditoria.Should().BeEmpty();
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Cancelado)]
    [InlineData(CargaDocumentosLoteEstado.Expirado)]
    [InlineData(CargaDocumentosLoteEstado.Completado)]
    [InlineData(CargaDocumentosLoteEstado.CompletadoParcial)]
    [InlineData(CargaDocumentosLoteEstado.Fallido)]
    [InlineData(CargaDocumentosLoteEstado.Confirmando)]
    [InlineData(CargaDocumentosLoteEstado.Subiendo)]
    public async Task ConElLoteCerradoOSinTemporales_410_SinLeerNiAuditar(string estado)
    {
        var e = Armar(estado);

        var r = await e.Handler().HandleAsync(Principal(), LoteId, ArchivoId, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ArchivoNoDisponible);
        e.Temporales.Lecturas.Should().Be(0);
        e.Lotes.Auditoria.Should().BeEmpty();
    }

    [Theory]
    [InlineData("purgado")]
    [InlineData("sin_ruta")]
    [InlineData("objeto_ausente")]
    [InlineData("dek_destruida")]
    public async Task ConElArchivoPurgado_410(string caso)
    {
        var e = caso switch
        {
            "purgado" => Armar(purgado: DateTimeOffset.UtcNow),
            "sin_ruta" => Armar(ruta: null),
            "dek_destruida" => Armar(corrupto: true),
            _ => Armar(),
        };
        if (caso == "objeto_ausente")
            e = new Escenario { Lotes = e.Lotes, Temporales = new TemporalesConContenido(null), Lote = e.Lote, Archivo = e.Archivo };

        var r = await e.Handler().HandleAsync(Principal(), LoteId, ArchivoId, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ArchivoNoDisponible);
        e.Lotes.Auditoria.Should().BeEmpty("sin entregar contenido no hay lectura que auditar");
    }

    [Theory]
    [InlineData("application/zip")]
    [InlineData("text/html")]
    [InlineData("image/svg+xml")]
    public async Task UnTipoNoPermitido_415_SinLeerElContenido(string mime)
    {
        var e = Armar(mime: mime);

        var r = await e.Handler().HandleAsync(Principal(), LoteId, ArchivoId, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ArchivoTipoNoVisible);
        e.Temporales.Lecturas.Should().Be(0);
        e.Lotes.Auditoria.Should().BeEmpty();
    }

    [Fact]
    public async Task ElContenidoQueNoCoincideConElTipoRegistrado_415()
    {
        var e = Armar(contenido: Encoding.ASCII.GetBytes("<html><script>alert(1)</script></html>"));

        var r = await e.Handler().HandleAsync(Principal(), LoteId, ArchivoId, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.ArchivoTipoNoVisible);
        e.Lotes.Auditoria.Should().BeEmpty();
    }

    [Theory]
    [InlineData("../../etc/pas\"swd\r\n.pdf", "pas" + "swd.pdf")]
    [InlineData("C:\\Users\\yo\\factura 1.pdf", "factura 1.pdf")]
    [InlineData("   ", "documento.pdf")]
    [InlineData("foto", "foto.pdf")]
    [InlineData("año ñandú.pdf", "año ñandú.pdf")]
    public void ElNombreSeSaneaSinRutasNiControlNiComillas(string original, string esperado) =>
        AbrirArchivoCargaDocumentosHandler.NombreSeguro(original, CargaDocumentosFormato.Pdf).Should().Be(esperado);

    [Fact]
    public async Task LaTerceraAperturaSimultaneaDeLaMismaPersona_429_YAlCerrarUnaSeLibera()
    {
        var e = Armar();
        var h = e.Handler();
        var uno = await h.HandleAsync(Principal(), LoteId, ArchivoId, Ct);
        var dos = await h.HandleAsync(Principal(), LoteId, ArchivoId, Ct);

        var tres = await h.HandleAsync(Principal(), LoteId, ArchivoId, Ct);

        tres.Error!.Codigo.Should().Be(CargaDocumentosErrores.DemasiadasAperturas);
        tres.Error.Mensaje.Should().Be("Estás abriendo muchos archivos a la vez. Espera un momento.");
        e.Lotes.Auditoria.Should().HaveCount(2, "la rechazada no lee ni audita");

        await uno.Valor!.DisposeAsync();
        var cuatro = await h.HandleAsync(Principal(), LoteId, ArchivoId, Ct);
        cuatro.Ok.Should().BeTrue("al cerrar una apertura se libera su cupo");
        await dos.Valor!.DisposeAsync();
        await cuatro.Valor!.DisposeAsync();
    }

    [Fact]
    public async Task UnaAperturaQueFalla_noRetieneElCupo()
    {
        var e = Armar(corrupto: true);
        var h = e.Handler();

        for (var i = 0; i < 5; i++)
            (await h.HandleAsync(Principal(), LoteId, ArchivoId, Ct)).Error!.Codigo.Should().Be(CargaDocumentosErrores.ArchivoNoDisponible);
    }

    [Fact]
    public async Task ElTopeGlobalSeAplicaEntrePersonas()
    {
        var gate = new AperturasArchivoGate(maxGlobal: 1, maxPorUsuario: 2, esperaGlobal: TimeSpan.FromMilliseconds(30));
        var a = await gate.TryAcquireAsync(Usuario, Ct);
        var b = await gate.TryAcquireAsync(Otro, Ct);

        a.Should().NotBeNull();
        b.Should().BeNull("el servicio ya tiene su máximo");
        a!.Dispose();
        (await gate.TryAcquireAsync(Otro, Ct)).Should().NotBeNull();
    }

    [Fact]
    public void ElBarridoBorraSoloLosResiduosViejos_YLaAperturaUsaElDirectorioDedicado()
    {
        var dir = Path.Combine(Path.GetTempPath(), "flit-ver-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            CargaDocumentosVerTemporales.Asegurar(dir);
            var viejo = Path.Combine(dir, "viejo.tmp");
            var reciente = Path.Combine(dir, "reciente.tmp");
            File.WriteAllText(viejo, "x");
            File.WriteAllText(reciente, "x");
            File.SetLastWriteTimeUtc(viejo, DateTime.UtcNow.AddHours(-2));

            CargaDocumentosVerTemporales.LimpiarResiduos(CargaDocumentosVerTemporales.EdadMaximaResiduo, dir).Should().Be(1);

            File.Exists(viejo).Should().BeFalse();
            File.Exists(reciente).Should().BeTrue();
            CargaDocumentosVerTemporales.LimpiarResiduos(TimeSpan.FromHours(1), Path.Combine(dir, "no-existe")).Should().Be(0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }

        using (var f = CargaDocumentosVerTemporales.Crear())
            Path.GetDirectoryName(f.Name).Should().Be(CargaDocumentosVerTemporales.Directorio);
    }

    [Fact]
    public async Task LaTrazaGuardaSoloElIdDelArchivo_SinNombreNiContenido()
    {
        var e = Armar();
        var lotes = Substitute.For<ICargaDocumentosLoteRepository>();
        lotes.ObtenerDelPrincipalAsync(LoteId, Compania, Usuario, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CargaDocumentosBatch?>(e.Lote));
        var handler = new AbrirArchivoCargaDocumentosHandler(lotes, new LectorFalso(e.Archivo), e.Temporales, new AperturasArchivoGate());

        var r = await handler.HandleAsync(Principal(), LoteId, ArchivoId, Ct);

        await r.Valor!.DisposeAsync();
        await lotes.Received(1).RegistrarAuditoriaAsync(
            Compania, LoteId, CargaDocumentosAuditEvento.ArchivoAbierto, Usuario,
            Arg.Is<string>(d => d == $"{{\"archivoId\":\"{ArchivoId:D}\"}}" && !d.Contains("soat", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }
}

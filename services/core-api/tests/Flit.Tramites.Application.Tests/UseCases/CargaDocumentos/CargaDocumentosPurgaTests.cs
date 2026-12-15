using System.IO.Compression;
using FluentAssertions;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>
/// HU #14999 (Feature #14995, Épica #14676) — expiración y limpieza de temporales del lote: cancelación, expiración por inactividad,
/// lote confirmado, idempotencia, aislamiento y barrido de objetos huérfanos de un zip que abortó. Un caso por escenario Gherkin.
/// </summary>
public sealed class CargaDocumentosPurgaTests
{
    private static readonly Guid Compania = Guid.NewGuid();
    private static readonly Guid Usuario = Guid.NewGuid();
    private static readonly DateTimeOffset Ahora = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly byte[] Pdf = "%PDF-1.4\n1 0 obj<<>>endobj\n"u8.ToArray();

    private sealed class Reloj(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    private static CargaDocumentosPrincipal Principal(Guid? usuario = null, Guid? tenant = null) =>
        CargaDocumentosPrincipal.DeUsuario(usuario ?? Usuario, CargaDocumentosPerfil.Gestor, tenant ?? Compania);

    private static CargaDocumentosBatch Lote(
        RepositorioLoteFalso repo, string estado, TimeSpan inactividad, Guid? usuario = null, Guid? tenant = null,
        DateTimeOffset? expira = null, DateTimeOffset? termino = null, int archivos = 2)
    {
        var lote = new CargaDocumentosBatch
        {
            Id = Guid.NewGuid(),
            TenantId = tenant ?? Compania,
            PrincipalKey = usuario ?? Usuario,
            RequestedByUserId = usuario ?? Usuario,
            Status = estado,
            DekWrapped = [1, 2, 3, 4],
            LastActivityAt = Ahora - inactividad,
            ExpiresAt = expira,
            FinishedAt = termino,
            CreatedAt = Ahora - inactividad,
        };
        repo.Lotes.Add(lote);
        for (var i = 0; i < archivos; i++)
            repo.Archivos.Add((lote.Id, new NuevoArchivoLote(Guid.NewGuid(), null, "x.pdf", null, "application/pdf", 10, "s", $"obj/{lote.Id:N}/{i}")));
        return lote;
    }

    private static (PurgarCargaDocumentosVencidosHandler Handler, TemporalesFalsos Temporales) Purgador(RepositorioLoteFalso repo)
    {
        var temporales = new TemporalesFalsos();
        return (new PurgarCargaDocumentosVencidosHandler(repo, temporales, null, new Reloj(Ahora)), temporales);
    }

    // ── Cancelación ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cancelar_un_lote_no_confirmado_destruye_la_clave_borra_temporales_y_lo_deja_cancelado()
    {
        var repo = new RepositorioLoteFalso();
        var lote = Lote(repo, "listo_revision", TimeSpan.FromHours(1));
        var temporales = new TemporalesFalsos();

        var r = await new CancelarLoteCargaDocumentosHandler(repo, temporales, new Reloj(Ahora)).HandleAsync(Principal(), lote.Id, Ct);

        r.Ok.Should().BeTrue();
        lote.Status.Should().Be("cancelado");
        lote.DekWrapped.Should().BeNull("borrado criptográfico");
        lote.PurgedAt.Should().Be(Ahora);
        temporales.Descartados.Should().HaveCount(2);
        repo.Auditoria.Should().Contain((lote.Id, "lote_cancelado"));
    }

    [Fact]
    public async Task Cancelar_dos_veces_no_falla_ni_borra_nada_mas()
    {
        var repo = new RepositorioLoteFalso();
        var lote = Lote(repo, "subiendo", TimeSpan.FromHours(1));
        var temporales = new TemporalesFalsos();
        var handler = new CancelarLoteCargaDocumentosHandler(repo, temporales, new Reloj(Ahora));

        await handler.HandleAsync(Principal(), lote.Id, Ct);
        var descartadosTrasLaPrimera = temporales.Descartados.Count;
        var segunda = await handler.HandleAsync(Principal(), lote.Id, Ct);

        segunda.Ok.Should().BeTrue();
        temporales.Descartados.Should().HaveCount(descartadosTrasLaPrimera);
        repo.Auditoria.Count(a => a.Evento == "lote_cancelado").Should().Be(1);
    }

    [Fact]
    public async Task Cancelar_un_lote_ajeno_responde_como_si_no_existiera_y_no_toca_nada()
    {
        var repo = new RepositorioLoteFalso();
        var lote = Lote(repo, "subiendo", TimeSpan.FromHours(1));
        var temporales = new TemporalesFalsos();
        var handler = new CancelarLoteCargaDocumentosHandler(repo, temporales, new Reloj(Ahora));

        var otroUsuario = await handler.HandleAsync(Principal(usuario: Guid.NewGuid()), lote.Id, Ct);
        var otraCompania = await handler.HandleAsync(Principal(tenant: Guid.NewGuid()), lote.Id, Ct);

        otroUsuario.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
        otraCompania.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoEncontrado);
        lote.Status.Should().Be("subiendo");
        lote.DekWrapped.Should().NotBeNull();
        temporales.Descartados.Should().BeEmpty();
    }

    [Theory]
    [InlineData("confirmando")]
    [InlineData("completado")]
    [InlineData("completado_parcial")]
    public async Task Un_lote_que_se_confirma_o_ya_termino_no_se_cancela(string estado)
    {
        var repo = new RepositorioLoteFalso();
        var lote = Lote(repo, estado, TimeSpan.FromHours(1));

        var r = await new CancelarLoteCargaDocumentosHandler(repo, new TemporalesFalsos(), new Reloj(Ahora)).HandleAsync(Principal(), lote.Id, Ct);

        r.Error!.Codigo.Should().Be(CargaDocumentosErrores.LoteNoCancelable);
        lote.DekWrapped.Should().NotBeNull();
    }

    // ── Expiración ──────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("subiendo")]
    [InlineData("en_cola")]
    [InlineData("analizando")]
    [InlineData("listo_revision")]
    public async Task Un_lote_no_confirmado_sin_actividad_hace_7_dias_se_purga_y_queda_expirado(string estado)
    {
        var repo = new RepositorioLoteFalso();
        var viejo = Lote(repo, estado, TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        var reciente = Lote(repo, estado, TimeSpan.FromDays(6), usuario: Guid.NewGuid());
        var (handler, temporales) = Purgador(repo);

        var r = await handler.HandleAsync(Ct);

        r.Should().Be(new PurgaCargaResultado(1, 1, 0));
        viejo.Status.Should().Be("expirado");
        viejo.DekWrapped.Should().BeNull();
        viejo.PurgedAt.Should().Be(Ahora);
        repo.Auditoria.Should().Contain((viejo.Id, "lote_purgado"));
        reciente.Status.Should().Be(estado);
        reciente.DekWrapped.Should().NotBeNull();
        temporales.Descartados.Should().OnlyContain(ruta => ruta.StartsWith($"obj/{viejo.Id:N}/", StringComparison.Ordinal),
            "solo se descartan objetos del lote purgado");
    }

    [Fact]
    public async Task Los_dias_de_inactividad_salen_de_la_configuracion_del_motor()
    {
        var repo = new RepositorioLoteFalso { Settings = new CargaDocumentosSettings { InactivityExpiryDays = 2 } };
        var lote = Lote(repo, "listo_revision", TimeSpan.FromDays(3));
        var (handler, _) = Purgador(repo);

        (await handler.HandleAsync(Ct)).Purgados.Should().Be(1);
        lote.Status.Should().Be("expirado");
    }

    // ── Lote confirmado ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Un_lote_terminado_con_expires_at_vencido_se_purga_y_conserva_su_estado_de_resultado()
    {
        var repo = new RepositorioLoteFalso();
        var lote = Lote(repo, "completado_parcial", TimeSpan.FromHours(30), expira: Ahora.AddMinutes(-1), termino: Ahora - TimeSpan.FromHours(25));
        var (handler, temporales) = Purgador(repo);

        (await handler.HandleAsync(Ct)).Purgados.Should().Be(1);

        lote.Status.Should().Be("completado_parcial", "el resultado se sigue consultando");
        lote.DekWrapped.Should().BeNull();
        temporales.Descartados.Should().HaveCount(2);
    }

    [Fact]
    public async Task Un_lote_terminado_sin_expires_at_se_purga_pasada_la_retencion_de_24_horas()
    {
        var repo = new RepositorioLoteFalso();
        var pasado = Lote(repo, "completado", TimeSpan.FromHours(30), termino: Ahora - TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1));
        var dentro = Lote(repo, "completado", TimeSpan.FromHours(30), usuario: Guid.NewGuid(), termino: Ahora - TimeSpan.FromHours(23));
        var (handler, _) = Purgador(repo);

        (await handler.HandleAsync(Ct)).Purgados.Should().Be(1);

        pasado.DekWrapped.Should().BeNull();
        dentro.DekWrapped.Should().NotBeNull();
    }

    [Fact]
    public async Task Un_lote_confirmando_nunca_se_purga_aunque_este_viejo()
    {
        var repo = new RepositorioLoteFalso();
        var lote = Lote(repo, "confirmando", TimeSpan.FromDays(30), expira: Ahora.AddDays(-20));
        var (handler, _) = Purgador(repo);

        (await handler.HandleAsync(Ct)).Vencidos.Should().Be(0);
        lote.DekWrapped.Should().NotBeNull("la clave sigue en uso por la confirmación");
    }

    // ── Idempotencia y aislamiento ──────────────────────────────────────────────────────

    [Fact]
    public async Task La_limpieza_dos_veces_no_falla_ni_borra_nada_adicional()
    {
        var repo = new RepositorioLoteFalso();
        Lote(repo, "listo_revision", TimeSpan.FromDays(8));
        var (handler, temporales) = Purgador(repo);

        var primera = await handler.HandleAsync(Ct);
        var tras = temporales.Descartados.Count;
        var segunda = await handler.HandleAsync(Ct);

        primera.Purgados.Should().Be(1);
        segunda.Should().Be(new PurgaCargaResultado(0, 0, 0));
        temporales.Descartados.Should().HaveCount(tras);
        repo.Auditoria.Count(a => a.Evento == "lote_purgado").Should().Be(1);
    }

    [Fact]
    public async Task Un_lote_ya_adelantado_por_otro_ciclo_no_cuenta_como_purgado_ni_como_fallo()
    {
        var repo = new RepositorioLoteFalso();
        var lote = Lote(repo, "listo_revision", TimeSpan.FromDays(8));
        var temporales = new TemporalesFalsos();
        // Entre la lectura y el lock el dueño volvió a tener actividad: el repositorio lo reevalúa y no lo purga.
        var repoQueRevive = new RepositorioQueRevive(repo, lote);

        var r = await new PurgarCargaDocumentosVencidosHandler(repoQueRevive, temporales, null, new Reloj(Ahora)).HandleAsync(Ct);

        r.Should().Be(new PurgaCargaResultado(1, 0, 0));
        lote.DekWrapped.Should().NotBeNull();
        temporales.Descartados.Should().BeEmpty();
    }

    [Fact]
    public async Task La_limpieza_solo_borra_objetos_del_lote_purgado_y_un_fallo_no_frena_a_los_demas()
    {
        var repo = new RepositorioLoteFalso();
        var roto = Lote(repo, "listo_revision", TimeSpan.FromDays(9), usuario: Guid.NewGuid());
        var sano = Lote(repo, "subiendo", TimeSpan.FromDays(9), usuario: Guid.NewGuid());
        var ajeno = Lote(repo, "subiendo", TimeSpan.FromDays(1), usuario: Guid.NewGuid());
        repo.PurgaFalla.Add(roto.Id);
        var (handler, temporales) = Purgador(repo);

        var r = await handler.HandleAsync(Ct);

        r.Should().Be(new PurgaCargaResultado(2, 1, 1));
        sano.Status.Should().Be("expirado");
        roto.DekWrapped.Should().NotBeNull("se reintenta en el ciclo siguiente");
        ajeno.DekWrapped.Should().NotBeNull();
        temporales.Descartados.Should().OnlyContain(ruta => ruta.StartsWith($"obj/{sano.Id:N}/", StringComparison.Ordinal));
    }

    // ── Huérfanos de un zip que abortó ──────────────────────────────────────────────────

    /// <summary>Temporales que fallan al guardar el N-ésimo objeto (cae el almacenamiento a mitad del zip).</summary>
    private sealed class TemporalesQueFallan(int fallaEnElN) : ICargaDocumentosTemporales
    {
        public List<string> Subidos { get; } = [];
        public List<string> Descartados { get; } = [];

        public byte[] GenerarDekEnvuelta() => [1, 2, 3, 4];

        public Task<StoredFile> GuardarAsync(byte[] dekEnvuelta, Guid loteId, Guid archivoId, Stream contenidoEnClaro, CancellationToken ct = default)
        {
            if (Subidos.Count + 1 == fallaEnElN)
                throw new IOException("almacenamiento caído");
            var ruta = $"obj/{archivoId:N}";
            Subidos.Add(ruta);
            return Task.FromResult(new StoredFile(ruta, "cifrado", 40));
        }

        public Task<bool> LeerAsync(byte[]? dekEnvuelta, Guid loteId, Guid archivoId, string storagePath, Stream destinoEnClaro, CancellationToken ct = default) =>
            Task.FromResult(false);

        public void Descartar(IEnumerable<string> storagePaths) => Descartados.AddRange(storagePaths);
    }

    private static byte[] Zip(params (string Ruta, byte[] Contenido)[] entradas)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (ruta, contenido) in entradas)
            {
                using var s = zip.CreateEntry(ruta).Open();
                s.Write(contenido);
            }
        }

        return ms.ToArray();
    }

    private static (RepositorioLoteFalso Repo, CargaDocumentosBatch Lote) LoteZip()
    {
        var repo = new RepositorioLoteFalso();
        var lote = Lote(repo, "subiendo", TimeSpan.Zero, archivos: 0);
        lote.Origin = CargaDocumentosOrigen.Zip;
        return (repo, lote);
    }

    [Fact]
    public async Task Zip_que_aborta_a_mitad_descarta_los_objetos_ya_subidos_que_no_tienen_fila()
    {
        var (repo, lote) = LoteZip();
        var temporales = new TemporalesQueFallan(fallaEnElN: 3);
        var zip = Zip(("FT1_x/1.pdf", Pdf), ("FT1_x/2.pdf", Pdf), ("FT1_x/3.pdf", Pdf));
        var handler = new SubirArchivoCargaDocumentosHandler(repo, temporales, new OcrSwitchFalso());

        var act = () => handler.HandleAsync(
            new SubirArchivoCargaDocumentosCommand(Principal(), lote.Id, "p.zip", new MemoryStream(zip), zip.Length, null), Ct);

        await act.Should().ThrowAsync<IOException>();
        temporales.Subidos.Should().HaveCount(2);
        temporales.Descartados.Should().BeEquivalentTo(temporales.Subidos, "ninguno llegó a tener fila en la base");
        repo.Archivos.Should().BeEmpty();
    }

    [Fact]
    public async Task Zip_recibido_completo_no_descarta_nada()
    {
        var (repo, lote) = LoteZip();
        var temporales = new TemporalesQueFallan(fallaEnElN: 99);
        var zip = Zip(("FT1_x/1.pdf", Pdf), ("FT1_x/2.pdf", Pdf));

        var r = await new SubirArchivoCargaDocumentosHandler(repo, temporales, new OcrSwitchFalso()).HandleAsync(
            new SubirArchivoCargaDocumentosCommand(Principal(), lote.Id, "p.zip", new MemoryStream(zip), zip.Length, null), Ct);

        r.Ok.Should().BeTrue();
        temporales.Descartados.Should().BeEmpty();
        repo.Archivos.Should().HaveCount(2);
    }

    /// <summary>Repositorio que simula que el lote volvió a tener actividad entre la lectura y el lock.</summary>
    private sealed class RepositorioQueRevive(RepositorioLoteFalso interno, CargaDocumentosBatch lote) : ICargaDocumentosLoteRepository
    {
        public Task<CargaDocumentosSettings> ObtenerSettingsAsync(CancellationToken ct = default) => interno.ObtenerSettingsAsync(ct);
        public Task<CargaDocumentosBatch?> ObtenerDelPrincipalAsync(Guid loteId, Guid tenantId, Guid principalKey, CancellationToken ct = default) => interno.ObtenerDelPrincipalAsync(loteId, tenantId, principalKey, ct);
        public Task<CargaDocumentosBatch?> ObtenerActivoAsync(Guid principalKey, CancellationToken ct = default) => interno.ObtenerActivoAsync(principalKey, ct);
        public Task<CargaDocumentosBatch?> ObtenerPorIdempotenciaAsync(Guid tenantId, string canal, string clave, CancellationToken ct = default) => interno.ObtenerPorIdempotenciaAsync(tenantId, canal, clave, ct);
        public Task<IReadOnlyList<CargaDocumentosBatchTramite>> ObtenerTramitesAsync(Guid loteId, Guid tenantId, CancellationToken ct = default) => interno.ObtenerTramitesAsync(loteId, tenantId, ct);
        public Task<CrearLoteCargaResultado> CrearAsync(NuevoLoteCarga nuevo, CancellationToken ct = default) => interno.CrearAsync(nuevo, ct);
        public Task<AgregarArchivosResultado> AgregarArchivosAsync(Guid loteId, Guid tenantId, Guid principalKey, IReadOnlyList<NuevoArchivoLote> archivos, int maxArchivos, long maxBytes, DateTimeOffset ahora, CancellationToken ct = default) => interno.AgregarArchivosAsync(loteId, tenantId, principalKey, archivos, maxArchivos, maxBytes, ahora, ct);
        public Task RegistrarAuditoriaAsync(Guid tenantId, Guid loteId, string evento, Guid? actorUserId, string? detalleJson, CancellationToken ct = default) => interno.RegistrarAuditoriaAsync(tenantId, loteId, evento, actorUserId, detalleJson, ct);
        public Task<IReadOnlyList<LotePurgableCarga>> ObtenerPurgablesAsync(PoliticaPurgaCarga politica, int max, CancellationToken ct = default) => interno.ObtenerPurgablesAsync(politica, max, ct);
        public Task<CancelarLoteCargaResultado> CancelarAsync(Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, DateTimeOffset ahora, CancellationToken ct = default) => interno.CancelarAsync(loteId, tenantId, principalKey, actorUserId, ahora, ct);

        public Task<PurgaLoteCargaResultado> PurgarAsync(Guid loteId, Guid tenantId, PoliticaPurgaCarga politica, CancellationToken ct = default)
        {
            lote.LastActivityAt = politica.Ahora;
            return interno.PurgarAsync(loteId, tenantId, politica, ct);
        }
    }
}

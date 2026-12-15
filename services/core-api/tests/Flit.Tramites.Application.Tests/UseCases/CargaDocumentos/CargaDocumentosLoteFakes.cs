using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>Repositorio en memoria que reproduce las restricciones del DDL 217 relevantes a la recepción.</summary>
internal sealed class RepositorioLoteFalso : ICargaDocumentosLoteRepository
{
    public CargaDocumentosSettings Settings { get; set; } = CargaDocumentosSettings.Default;
    public List<CargaDocumentosBatch> Lotes { get; } = [];
    public List<NuevoLoteCarga> Creados { get; } = [];
    public List<CargaDocumentosBatchTramite> Tramites { get; } = [];
    public List<(Guid LoteId, NuevoArchivoLote Archivo)> Archivos { get; } = [];
    public List<(Guid LoteId, string Evento)> Auditoria { get; } = [];

    public Task<CargaDocumentosSettings> ObtenerSettingsAsync(CancellationToken ct = default) => Task.FromResult(Settings);

    public Task<CargaDocumentosBatch?> ObtenerDelPrincipalAsync(Guid loteId, Guid tenantId, Guid principalKey, CancellationToken ct = default) =>
        Task.FromResult(Lotes.FirstOrDefault(l => l.Id == loteId && l.TenantId == tenantId && l.PrincipalKey == principalKey));

    public Task<CargaDocumentosBatch?> ObtenerActivoAsync(Guid principalKey, CancellationToken ct = default) =>
        Task.FromResult(Lotes.FirstOrDefault(l => l.PrincipalKey == principalKey && CargaDocumentosLoteEstado.Activos.Contains(l.Status)));

    public Task<CargaDocumentosBatch?> ObtenerPorIdempotenciaAsync(Guid tenantId, string canal, string clave, CancellationToken ct = default) =>
        Task.FromResult(Lotes.FirstOrDefault(l => l.TenantId == tenantId && l.Channel == canal && l.IdempotencyKey == clave));

    public Task<IReadOnlyList<CargaDocumentosBatchTramite>> ObtenerTramitesAsync(Guid loteId, Guid tenantId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CargaDocumentosBatchTramite>>(Tramites.Where(t => t.BatchId == loteId && t.TenantId == tenantId).ToList());

    public Task<CrearLoteCargaResultado> CrearAsync(NuevoLoteCarga nuevo, CancellationToken ct = default)
    {
        Creados.Add(nuevo);
        var lote = new CargaDocumentosBatch
        {
            Id = nuevo.Id,
            TenantId = nuevo.TenantId,
            RequestedByUserId = nuevo.UsuarioId,
            Channel = nuevo.Canal,
            PrincipalType = nuevo.TipoPrincipal,
            PrincipalKey = nuevo.PrincipalKey,
            ConfirmationMode = nuevo.ModoConfirmacion,
            IdempotencyKey = nuevo.IdempotencyKey,
            RequestHash = nuevo.RequestHash,
            Origin = nuevo.Origen,
            Kind = nuevo.Tipo,
            OcrApplied = nuevo.OcrAplicado,
            TotalTramites = nuevo.Tramites.Count,
            DekWrapped = nuevo.DekEnvuelta,
            CreatedAt = nuevo.Ahora,
        };
        Lotes.Add(lote);
        foreach (var t in nuevo.Tramites)
        {
            Tramites.Add(new CargaDocumentosBatchTramite
            {
                Id = Guid.NewGuid(),
                TenantId = nuevo.TenantId,
                BatchId = lote.Id,
                ProcedureInstanceId = t.InstanceId,
                TramiteCode = t.TramiteCode,
                Plate = t.Plate,
                ProcedureId = t.ProcedureId,
                Vin = t.Vin,
                RequestedReference = t.RequestedReference,
            });
        }

        return Task.FromResult(new CrearLoteCargaResultado(CrearLoteCargaEstado.Creado, lote));
    }

    public Task<AgregarArchivosResultado> AgregarArchivosAsync(
        Guid loteId, Guid tenantId, Guid principalKey, IReadOnlyList<NuevoArchivoLote> archivos,
        int maxArchivos, long maxBytes, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var lote = Lotes.FirstOrDefault(l => l.Id == loteId && l.TenantId == tenantId && l.PrincipalKey == principalKey);
        if (lote is null)
            return Task.FromResult(new AgregarArchivosResultado(AgregarArchivosEstado.LoteNoEncontrado));
        if (lote.Status != CargaDocumentosLoteEstado.Subiendo)
            return Task.FromResult(new AgregarArchivosResultado(AgregarArchivosEstado.LoteNoAdmiteArchivos));
        if (lote.FilesCount + archivos.Count > maxArchivos)
            return Task.FromResult(new AgregarArchivosResultado(AgregarArchivosEstado.ExcedeTopeArchivos));
        if (Archivos.Where(a => a.LoteId == loteId).Sum(a => a.Archivo.SizeBytes) + archivos.Sum(a => a.SizeBytes) > maxBytes)
            return Task.FromResult(new AgregarArchivosResultado(AgregarArchivosEstado.ExcedeTopeBytes));

        foreach (var a in archivos)
            Archivos.Add((loteId, a));
        lote.FilesCount += archivos.Count;
        return Task.FromResult(new AgregarArchivosResultado(AgregarArchivosEstado.Agregado, lote.FilesCount));
    }

    public Task RegistrarAuditoriaAsync(Guid tenantId, Guid loteId, string evento, Guid? actorUserId, string? detalleJson, CancellationToken ct = default)
    {
        Auditoria.Add((loteId, evento));
        return Task.CompletedTask;
    }

    // ── HU #14999: purga y cancelación en memoria (misma semántica que el repositorio real) ──
    public List<Guid> PurgasLanzadas { get; } = [];
    public HashSet<Guid> PurgaFalla { get; } = [];
    public List<string> RutasPorLote { get; } = [];

    private static readonly string[] NoTerminales = ["subiendo", "en_cola", "analizando", "listo_revision"];
    private static readonly string[] Terminales = ["completado", "completado_parcial", "fallido", "cancelado", "expirado"];

    private static bool Vencido(CargaDocumentosBatch l, PoliticaPurgaCarga p) =>
        l.PurgedAt is null && l.Status != "confirmando"
        && ((l.ExpiresAt is { } e && e <= p.Ahora)
            || (NoTerminales.Contains(l.Status) && l.LastActivityAt <= p.LimiteInactividad)
            || (Terminales.Contains(l.Status) && l.ExpiresAt is null && (l.FinishedAt ?? l.UpdatedAt ?? l.LastActivityAt) <= p.LimiteRetencion));

    public Task<IReadOnlyList<LotePurgableCarga>> ObtenerPurgablesAsync(PoliticaPurgaCarga politica, int max, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LotePurgableCarga>>(
            Lotes.Where(l => Vencido(l, politica)).Take(max).Select(l => new LotePurgableCarga(l.Id, l.TenantId)).ToList());

    public Task<PurgaLoteCargaResultado> PurgarAsync(Guid loteId, Guid tenantId, PoliticaPurgaCarga politica, CancellationToken ct = default)
    {
        PurgasLanzadas.Add(loteId);
        if (PurgaFalla.Contains(loteId))
            throw new InvalidOperationException("fallo simulado");
        var lote = Lotes.FirstOrDefault(l => l.Id == loteId && l.TenantId == tenantId);
        if (lote is null || !Vencido(lote, politica))
            return Task.FromResult(PurgaLoteCargaResultado.NoPurgado);
        return Task.FromResult(Purgar(lote, "expirado", "lote_purgado", politica.Ahora));
    }

    public Task<CancelarLoteCargaResultado> CancelarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var lote = Lotes.FirstOrDefault(l => l.Id == loteId && l.TenantId == tenantId && l.PrincipalKey == principalKey);
        if (lote is null)
            return Task.FromResult(new CancelarLoteCargaResultado(CancelarLoteCargaEstado.NoEncontrado));
        if (lote.Status == "cancelado")
            return Task.FromResult(new CancelarLoteCargaResultado(CancelarLoteCargaEstado.YaCancelado));
        if (!NoTerminales.Contains(lote.Status))
            return Task.FromResult(new CancelarLoteCargaResultado(CancelarLoteCargaEstado.NoCancelable));
        return Task.FromResult(new CancelarLoteCargaResultado(CancelarLoteCargaEstado.Cancelado, Purgar(lote, "cancelado", "lote_cancelado", ahora)));
    }

    private PurgaLoteCargaResultado Purgar(CargaDocumentosBatch lote, string estadoSiNoTerminal, string evento, DateTimeOffset ahora)
    {
        var rutas = Archivos.Where(a => a.LoteId == lote.Id).Select(a => a.Archivo.StoragePath).ToList();
        lote.DekWrapped = null;
        lote.PurgedAt = ahora;
        if (!Terminales.Contains(lote.Status))
            lote.Status = estadoSiNoTerminal;
        Auditoria.Add((lote.Id, evento));
        return new PurgaLoteCargaResultado(true, lote.Status, rutas);
    }
}

/// <summary>Temporales falsos: guarda los bytes en memoria (nada va a un bucket) y registra qué se cifró.</summary>
internal sealed class TemporalesFalsos : ICargaDocumentosTemporales
{
    public Dictionary<Guid, byte[]> Guardados { get; } = [];

    public byte[] GenerarDekEnvuelta() => [1, 2, 3, 4];

    public async Task<StoredFile> GuardarAsync(byte[] dekEnvuelta, Guid loteId, Guid archivoId, Stream contenidoEnClaro, CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        await contenidoEnClaro.CopyToAsync(ms, ct);
        Guardados[archivoId] = ms.ToArray();
        return new StoredFile($"tmp/{archivoId:N}", "cifrado", ms.Length + 36);
    }

    public Task<bool> LeerAsync(byte[]? dekEnvuelta, Guid loteId, Guid archivoId, string storagePath, Stream destinoEnClaro, CancellationToken ct = default) =>
        Task.FromResult(false);

    public List<string> Descartados { get; } = [];

    public void Descartar(IEnumerable<string> storagePaths) => Descartados.AddRange(storagePaths);
}

internal sealed class OcrSwitchFalso(bool ocr = true, int maxZipMb = 200) : ICargaDocumentosOcrSwitch
{
    public Task<CargaDocumentosOcrConfig> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new CargaDocumentosOcrConfig(ocr, maxZipMb));
}

internal sealed class TramiteReaderFalso(params (ProcedureInstanceRef Ref, string Tipo, string? Vin)[] tramites) : ICargaDocumentosTramiteReader
{
    public int LlamadasDatos { get; private set; }

    public Task<IReadOnlyList<TramiteDatosLote>> LeerDatosAsync(IReadOnlyCollection<ProcedureInstanceRef> refs, bool cruzaTenants, CancellationToken ct = default)
    {
        LlamadasDatos++;
        var ids = refs.Select(r => r.Id).ToHashSet();
        return Task.FromResult<IReadOnlyList<TramiteDatosLote>>(
            tramites.Where(t => ids.Contains(t.Ref.Id)).Select(t => new TramiteDatosLote(t.Ref.Id, t.Tipo, t.Vin)).ToList());
    }

    public Task<IReadOnlyList<TramiteCandidato>> BuscarCandidatosAsync(
        IReadOnlyCollection<string> referencias, IReadOnlyCollection<string> placas, Guid? tenantId, bool cruzaTenants, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TramiteCandidato>>(tramites
            .Where(t => tenantId is null || t.Ref.TenantId == tenantId)
            .Where(t => referencias.Contains(t.Ref.ReferenceNumber.ToUpperInvariant())
                || (t.Ref.Plate is not null && placas.Contains(t.Ref.Plate.ToUpperInvariant())))
            .Select(t => new TramiteCandidato(t.Ref.Id, t.Ref.TenantId, t.Ref.ReferenceNumber, t.Ref.Plate))
            .ToList());
}

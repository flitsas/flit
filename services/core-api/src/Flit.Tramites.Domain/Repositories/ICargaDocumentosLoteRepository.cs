using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>Trámite del conjunto congelado que se inserta junto con el lote.</summary>
public sealed record NuevoTramiteLote(
    Guid InstanceId,
    string TramiteCode,
    string? Plate,
    string ProcedureId,
    string? Vin,
    string? RequestedReference);

/// <summary>Lote nuevo con su conjunto de trámites y su DEK ya envuelta.</summary>
public sealed record NuevoLoteCarga(
    Guid Id,
    Guid TenantId,
    Guid? UsuarioId,
    string? RolCodigo,
    string Canal,
    string TipoPrincipal,
    Guid PrincipalKey,
    string ModoConfirmacion,
    string? IdempotencyKey,
    string? RequestHash,
    string Origen,
    bool OcrAplicado,
    byte[] DekEnvuelta,
    IReadOnlyList<NuevoTramiteLote> Tramites,
    DateTimeOffset Ahora,
    string Tipo = CargaDocumentosTipoLote.Documentos);

public enum CrearLoteCargaEstado
{
    /// <summary>Lote insertado.</summary>
    Creado,

    /// <summary>Misma clave de idempotencia y mismo contenido: se devuelve el lote ya creado.</summary>
    Repetido,

    /// <summary>La clave ya existe con otro contenido (o de otro principal): no se crea nada.</summary>
    IdempotenciaConflicto,

    /// <summary>El principal ya tiene un lote activo.</summary>
    LoteActivo,
}

public sealed record CrearLoteCargaResultado(CrearLoteCargaEstado Estado, CargaDocumentosBatch? Lote, Guid? LoteActivoId = null);

/// <summary>Archivo ya guardado (cifrado) listo para registrarse en el lote.</summary>
public sealed record NuevoArchivoLote(
    Guid Id,
    Guid? TargetInstanceId,
    string OriginalName,
    string? FolderCode,
    string Mimetype,
    long SizeBytes,
    string Sha256,
    string StoragePath);

public enum AgregarArchivosEstado
{
    Agregado,
    LoteNoEncontrado,
    LoteNoAdmiteArchivos,
    ExcedeTopeArchivos,
    ExcedeTopeBytes,
}

public sealed record AgregarArchivosResultado(AgregarArchivosEstado Estado, int TotalArchivos = 0);

/// <summary>
/// Épica #14676 (HU #14999, ADR-0100 §11) — plazos de la purga ya calculados por quien llama a partir de
/// <see cref="CargaDocumentosSettings"/>: <see cref="LimiteInactividad"/> = ahora − <c>inactivity_expiry_days</c> y
/// <see cref="LimiteRetencion"/> = ahora − <c>retention_hours</c>. Se vuelven a evaluar dentro de la transacción de cada lote.
/// </summary>
public sealed record PoliticaPurgaCarga(DateTimeOffset Ahora, DateTimeOffset LimiteInactividad, DateTimeOffset LimiteRetencion);

/// <summary>Lote vencido que la purga debe procesar (siempre con su compañía: el worker no tiene JWT).</summary>
public sealed record LotePurgableCarga(Guid LoteId, Guid TenantId);

/// <summary>Por qué se purga un lote; queda en el detalle de <c>lote_purgado</c> / <c>lote_cancelado</c> (sin datos personales).</summary>
public static class MotivoPurgaCarga
{
    public const string Cancelacion = "cancelacion";
    public const string Inactividad = "inactividad";
    public const string Retencion = "retencion";
}

/// <param name="Purgado"><c>false</c> si ya no era purgable (otro ciclo o la persona lo purgó antes): idempotente, no toca nada.</param>
/// <param name="EstadoFinal">Estado del lote tras la purga.</param>
/// <param name="RutasAlmacen">Ubicaciones temporales que tenían los archivos, para el borrado best-effort del almacenamiento.</param>
public sealed record PurgaLoteCargaResultado(bool Purgado, string? EstadoFinal, IReadOnlyList<string> RutasAlmacen)
{
    public static PurgaLoteCargaResultado NoPurgado { get; } = new(false, null, []);
}

public enum CancelarLoteCargaEstado
{
    /// <summary>Cancelado ahora (temporales borrados, lote «cancelado»).</summary>
    Cancelado,

    /// <summary>Ya estaba cancelado: repetir no falla ni borra nada más.</summary>
    YaCancelado,

    /// <summary>No existe, o es de otra persona o compañía (indistinguibles).</summary>
    NoEncontrado,

    /// <summary>El lote ya está confirmándose o terminó: no se cancela.</summary>
    NoCancelable,
}

public sealed record CancelarLoteCargaResultado(CancelarLoteCargaEstado Estado, PurgaLoteCargaResultado? Purga = null);

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100) — persistencia del lote de carga masiva de documentos: creación (con su conjunto de
/// trámites, idempotencia y «un lote activo por principal») y recepción de archivos. Todas las consultas del dueño filtran
/// por <c>tenant_id</c> Y por <c>principal_key</c>: un lote ajeno es indistinguible de uno inexistente. El análisis, la
/// confirmación y la purga (F3 y HU 2.4) amplían este puerto.
/// </summary>
public interface ICargaDocumentosLoteRepository
{
    /// <summary>Parámetros del motor (fila única); los valores por defecto del DDL si la fila no existe.</summary>
    Task<CargaDocumentosSettings> ObtenerSettingsAsync(CancellationToken ct = default);

    /// <summary>Lote por id, solo si es del principal en esa compañía; <c>null</c> en cualquier otro caso. Sin trámites.</summary>
    Task<CargaDocumentosBatch?> ObtenerDelPrincipalAsync(Guid loteId, Guid tenantId, Guid principalKey, CancellationToken ct = default);

    /// <summary>Lote activo del principal (cualquier compañía: el índice único es por principal), o <c>null</c>.</summary>
    Task<CargaDocumentosBatch?> ObtenerActivoAsync(Guid principalKey, CancellationToken ct = default);

    /// <summary>Lote ya creado con esa clave de idempotencia en la compañía y el canal, o <c>null</c>. Sin trámites.</summary>
    Task<CargaDocumentosBatch?> ObtenerPorIdempotenciaAsync(Guid tenantId, string canal, string clave, CancellationToken ct = default);

    /// <summary>Trámites congelados del lote (acotado por compañía y lote).</summary>
    Task<IReadOnlyList<CargaDocumentosBatchTramite>> ObtenerTramitesAsync(Guid loteId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Crea el lote, su conjunto de trámites y la auditoría <c>lote_creado</c> en UNA transacción. Traduce el 23505 sobre
    /// <c>uq_cd_batches_active_per_principal</c> a <see cref="CrearLoteCargaEstado.LoteActivo"/> y sobre
    /// <c>uq_cd_batches_idempotency</c> a <see cref="CrearLoteCargaEstado.Repetido"/> o <see cref="CrearLoteCargaEstado.IdempotenciaConflicto"/>.
    /// </summary>
    Task<CrearLoteCargaResultado> CrearAsync(NuevoLoteCarga nuevo, CancellationToken ct = default);

    /// <summary>
    /// Registra archivos ya guardados en un lote <c>subiendo</c> del principal, bajo lock del lote: verifica el estado, el tope de
    /// archivos y el tope de bytes del lote, inserta las filas y actualiza <c>files_count</c> y <c>last_activity_at</c>.
    /// </summary>
    Task<AgregarArchivosResultado> AgregarArchivosAsync(
        Guid loteId,
        Guid tenantId,
        Guid principalKey,
        IReadOnlyList<NuevoArchivoLote> archivos,
        int maxArchivos,
        long maxBytes,
        DateTimeOffset ahora,
        CancellationToken ct = default);

    /// <summary>Auditoría append-only; <paramref name="detalleJson"/> sin datos personales.</summary>
    Task RegistrarAuditoriaAsync(
        Guid tenantId, Guid loteId, string evento, Guid? actorUserId, string? detalleJson, CancellationToken ct = default);

    /// <summary>
    /// HU #14999 — lotes vencidos aún sin purgar, de cualquier compañía (el worker no tiene JWT). Vence: (a) <c>expires_at</c> ≤ ahora;
    /// (b) un lote no terminal (<c>subiendo</c>, <c>en_cola</c>, <c>analizando</c>, <c>listo_revision</c>) sin actividad desde
    /// <see cref="PoliticaPurgaCarga.LimiteInactividad"/>; (c) un lote terminal sin <c>expires_at</c> cuyo fin pasó el
    /// <see cref="PoliticaPurgaCarga.LimiteRetencion"/>. Nunca devuelve un lote <c>confirmando</c>: su clave sigue en uso.
    /// </summary>
    Task<IReadOnlyList<LotePurgableCarga>> ObtenerPurgablesAsync(PoliticaPurgaCarga politica, int max, CancellationToken ct = default);

    /// <summary>
    /// HU #14999 — purga UN lote en una transacción con lock: borrado criptográfico (<c>dek_wrapped</c> a <c>NULL</c>, porque el
    /// borrado del almacenamiento es no-op), <c>storage_path</c>, <c>ocr_data</c> y <c>ocr_message</c> a <c>NULL</c>, <c>purged_at</c>,
    /// estado «expirado» si no era terminal, y <c>lote_purgado</c> en la auditoría. Reevalúa la vigencia bajo el lock: si el lote ya se
    /// purgó, se confirmó/está confirmándose o volvió a tener actividad, devuelve <see cref="PurgaLoteCargaResultado.NoPurgado"/>.
    /// Se conservan nombre, tipo, trámite y resultado de cada archivo.
    /// </summary>
    Task<PurgaLoteCargaResultado> PurgarAsync(Guid loteId, Guid tenantId, PoliticaPurgaCarga politica, CancellationToken ct = default);

    /// <summary>
    /// HU #14999 — cancela un lote propio no confirmado y lo purga en la MISMA transacción (estado «cancelado», <c>lote_cancelado</c>).
    /// Un lote ajeno es indistinguible de uno inexistente. Cancelar dos veces no falla.
    /// </summary>
    Task<CancelarLoteCargaResultado> CancelarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, DateTimeOffset ahora, CancellationToken ct = default);
}

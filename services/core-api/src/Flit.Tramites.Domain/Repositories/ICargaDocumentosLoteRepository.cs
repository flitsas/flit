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
    DateTimeOffset Ahora);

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
}

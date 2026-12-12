using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Domain.Repositories;

public enum ConfirmarLoteEstado
{
    /// <summary><c>listo_revision → confirmando</c> en esta llamada.</summary>
    Confirmado,

    /// <summary>Ya estaba confirmándose o terminado (doble clic o reintento): no cambia nada.</summary>
    YaConfirmado,

    /// <summary>No existe, o es de otra persona o compañía (indistinguibles).</summary>
    NoEncontrado,

    /// <summary>El lote no está en <c>listo_revision</c> (analizando, cancelado, fallido…).</summary>
    NoListo,

    /// <summary>El lote venció o ya se purgó.</summary>
    Expirado,
}

/// <summary>Cierre de UN archivo en la confirmación: <see cref="CargaDocumentosConfirmEstado"/> + motivo + adjunto creado.</summary>
/// <param name="Estado"><c>adjuntado</c>, <c>omitido</c> (no se iba a cargar) o <c>fallido</c> (se iba a cargar y no se pudo).</param>
/// <param name="Motivo">Código de <see cref="CargaDocumentosMotivos"/>; <c>null</c> solo con <c>adjuntado</c>.</param>
public sealed record ResultadoConfirmacionArchivo(string Estado, string? Motivo, Guid? AdjuntoId = null);

/// <summary>Lote cuya confirmación terminó, con sus conteos por resultado (solo números: sin nombres ni contenido).</summary>
public sealed record LoteConfirmacionCerrado(
    Guid LoteId, Guid TenantId, Guid? RequestedByUserId, string EstadoFinal, int Adjuntados, int Fallidos, int Omitidos);

/// <summary>Conteo de la confirmación de un lote para el avance (<c>GET /lotes/{id}</c>).</summary>
public sealed record AvanceConfirmacionLote(int Adjuntados, int NoCargados, int PorConfirmar);

/// <summary>Adjunto vigente de un trámite, solo lo necesario para decidir si cargar otro igual duplicaría o reemplazaría.</summary>
public sealed record AdjuntoVigenteTramite(
    Guid Id, string Tipo, string Filename, long SizeBytes, string Source, string? Provider, DateTimeOffset UploadedAt, Guid? UploadedBy);

/// <summary>
/// Épica #14676 (HU #15004, ADR-0100 §5.8) — puerto de la CONFIRMACIÓN del lote: la transición <c>listo_revision → confirmando</c> y la
/// cola de adjuntado por archivo del worker (mismo patrón que el análisis: <c>FOR UPDATE SKIP LOCKED</c>, lease, intentos). Todo
/// lleva <c>tenant_id</c> y <c>batch_id</c>. NUNCA escribe en <c>procedure_instance_attachments</c>: el adjunto lo crea
/// <c>UploadAttachmentHandler</c> y aquí solo se registra su id.
/// </summary>
public interface ICargaDocumentosConfirmacionRepository
{
    /// <summary>
    /// Bajo el lock del lote y del dueño: <c>listo_revision → confirmando</c> (<c>confirmed_at</c>, <c>last_activity_at</c>), reinicia los
    /// intentos de los archivos analizados, cierra como <c>omitido</c> los que no se analizaron (error) con su motivo y deja la
    /// auditoría <c>lote_confirmado</c>. Idempotente: un lote ya confirmándose o terminado devuelve <see cref="ConfirmarLoteEstado.YaConfirmado"/>.
    /// </summary>
    Task<ConfirmarLoteEstado> ConfirmarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, int marcados, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>
    /// Reclama el siguiente archivo por adjuntar (analizado, <c>confirm_status = pendiente</c>, sin lease vigente) de un lote
    /// <c>confirmando</c>, con equidad entre lotes y sin dos archivos del MISMO trámite en vuelo a la vez. Cada reclamo cuenta un
    /// intento. <c>null</c> si no hay nada.
    /// </summary>
    Task<ArchivoLoteReclamado?> ReclamarSiguienteConfirmacionAsync(
        string reclamante, int leaseSegundos, CancellationToken ct = default);

    /// <summary>
    /// Cierra el archivo (<c>pendiente → adjuntado|omitido|fallido</c>) y, si se adjuntó, suma <c>confirmed_count</c> en la misma
    /// transacción. <c>false</c> si ya estaba cerrado (otra ejecución) o el lote ya no está <c>confirmando</c>: no duplica contadores.
    /// </summary>
    Task<bool> GuardarConfirmacionAsync(
        Guid tenantId, Guid loteId, Guid archivoId, ResultadoConfirmacionArchivo resultado, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>Deja el archivo pendiente con reintento después de <paramref name="reintentoEn"/> (fallo técnico transitorio).</summary>
    Task<bool> ReprogramarConfirmacionAsync(
        Guid tenantId, Guid loteId, Guid archivoId, DateTimeOffset reintentoEn, CancellationToken ct = default);

    /// <summary>
    /// Lotes <c>confirmando</c> sin archivos pendientes → <c>completado</c> (todo lo marcado quedó cargado) o <c>completado_parcial</c>
    /// (algo marcado quedó sin cargar), con <c>finished_at</c>, <c>expires_at = finished_at + retención</c> (la purga borra entonces los
    /// temporales) y auditoría <c>lote_finalizado</c>. Hasta <paramref name="max"/> lotes por llamada.
    /// </summary>
    Task<IReadOnlyList<LoteConfirmacionCerrado>> CerrarLotesConfirmadosAsync(
        int max, int retencionHoras, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>Conteo del avance de la confirmación de un lote (una consulta agregada, sin traer filas).</summary>
    Task<AvanceConfirmacionLote> ObtenerAvanceConfirmacionAsync(Guid loteId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Adjuntos NO históricos del trámite, leídos en este momento (no de la foto del lote): sirve para no reemplazar lo que otro cargó
    /// mientras se revisaba y para reconocer un adjunto ya creado por un intento anterior del mismo archivo.
    /// </summary>
    Task<IReadOnlyList<AdjuntoVigenteTramite>> ObtenerAdjuntosVigentesAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct = default);
}

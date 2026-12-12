namespace Flit.Tramites.Domain.Repositories;

public enum ReintentarLoteEstado
{
    /// <summary><c>completado_parcial → confirmando</c> en esta llamada, con al menos un archivo devuelto a la cola.</summary>
    Reintentado,

    /// <summary>El lote ya está <c>confirmando</c> (doble clic sobre el mismo reintento): no cambia nada.</summary>
    YaReintentando,

    /// <summary>No existe, o es de otra persona o compañía (indistinguibles).</summary>
    NoEncontrado,

    /// <summary>No está <c>completado_parcial</c>, o no hay ningún archivo con motivo técnico reintentable.</summary>
    NoReintentable,

    /// <summary>El lote venció o ya se purgó (sus temporales y su clave ya no existen).</summary>
    Expirado,

    /// <summary>El principal ya tiene OTRO lote activo (el cupo de «un lote activo por principal» está ocupado).</summary>
    LoteActivo,
}

/// <param name="Reintentados">Archivos devueltos a la cola en esta llamada (0 salvo con <see cref="ReintentarLoteEstado.Reintentado"/>).</param>
/// <param name="LoteActivoId">Solo con <see cref="ReintentarLoteEstado.LoteActivo"/>: el lote que ocupa el cupo.</param>
public sealed record ReintentarLoteResultado(ReintentarLoteEstado Estado, int Reintentados = 0, Guid? LoteActivoId = null);

/// <summary>
/// Épica #14676 (HU #15004, AC «Fallo parcial», ADR-0100 §5.8) — puerto del REINTENTO MANUAL de los archivos que quedaron
/// <c>fallido</c> por una causa técnica (<c>error_almacenamiento</c>, <c>error_tecnico</c>) en un lote <c>completado_parcial</c>.
/// Los fallos de negocio (ya cargado, prenda, estado no editable…) no se reintentan: no cambian por repetir el intento.
/// Todo lleva <c>tenant_id</c> y el dueño del lote; SQL solo parametrizado.
/// </summary>
public interface ICargaDocumentosReintentoRepository
{
    /// <summary>
    /// Bajo el lock del lote y del dueño: <c>completado_parcial → confirmando</c>, devuelve a <c>pendiente</c> los archivos
    /// reintentables (todos, o solo <paramref name="archivoIds"/>), reinicia sus intentos y su lease, limpia <c>finished_at</c> y
    /// <c>expires_at</c> hasta el nuevo cierre y refresca <c>last_activity_at</c>. Auditoría <c>lote_confirmado</c> solo con
    /// contadores. Idempotente: un lote ya <c>confirmando</c> devuelve <see cref="ReintentarLoteEstado.YaReintentando"/>.
    /// </summary>
    Task<ReintentarLoteResultado> ReintentarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, IReadOnlyCollection<Guid>? archivoIds,
        DateTimeOffset ahora, CancellationToken ct = default);
}

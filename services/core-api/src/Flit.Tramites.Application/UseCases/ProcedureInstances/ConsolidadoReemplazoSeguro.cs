using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Un consolidado que se sustituye: el binario ya subido, su fila nueva y las filas anteriores retiradas.</summary>
public sealed record SustitucionConsolidado(
    StoredFile Nuevo,
    ProcedureInstanceAttachment Adjunto,
    IReadOnlyList<ProcedureInstanceAttachment> Previos);

/// <summary>
/// HU #12797 (Épica #12760) — sustitución del PDF consolidado en tres tiempos, compartida por
/// <see cref="GenerarConsolidadoHandler"/>, <see cref="GenerarConsolidadoMaestroHandler"/> y
/// <see cref="CargarConsolidadoExternoHandler"/>. Antes cada handler borraba el binario anterior
/// <b>antes</b> de subir el nuevo y guardar: si la subida o el <c>SaveChanges</c> fallaban, el trámite
/// se quedaba apuntando a un objeto ya borrado (o sin consolidado).
///
/// <para>Orden garantizado:</para>
/// <list type="number">
///   <item>El handler sube el nuevo binario (<c>IAttachmentStorage.SaveAsync</c>). Si falla, no se ha
///   tocado nada: la fila sigue apuntando al anterior y su binario existe.</item>
///   <item><see cref="RetirarFilas"/> quita las filas previas del grafo y el handler registra la nueva;
///   ambas cosas viajan en el MISMO <c>SaveChanges</c> (atómico).</item>
///   <item><see cref="ConfirmarAsync"/> guarda; solo si el guardado confirma se borran los binarios
///   anteriores. Si el guardado falla se compensa: se borra el binario NUEVO (huérfano) y se restaura
///   el grafo en memoria; la BD conserva la fila anterior y la bandera de vigencia sin subir.</item>
/// </list>
///
/// <para>Claves por versión: el adaptador real (<c>FileManagerAttachmentStorage</c>) crea un registro
/// nuevo en cada <c>SaveAsync</c> (POST /files ⇒ id nuevo), así que dos versiones nunca comparten
/// clave. Aun así, si un backend devolviera la misma ruta para el nuevo y el anterior, ese binario NO se
/// borra: sería borrar el recién confirmado.</para>
///
/// <para><b>Transacción ambiente (HU #12797, F2).</b> Si el caso de uso corre dentro de una transacción
/// abierta por quien lo envuelve (el scope de tenant de la consola OT), el <c>SaveChanges</c> NO confirma
/// nada: los borrados se difieren hasta el commit real
/// (<see cref="IProcedureInstanceRepository.TryDeferUntilTransactionEnds"/>) y, si esa transacción se
/// revierte, se borra el binario NUEVO (huérfano) en lugar de los anteriores.</para>
///
/// <para><b>Maestro radicado (HU #12787 AC2, F1).</b> <see cref="RetirarFilas"/> nunca retira un adjunto
/// de <c>protegidos</c> (los referenciados por una radicación ante Quipux): ni su fila ni su binario.</para>
/// </summary>
public static partial class ConsolidadoReemplazoSeguro
{
    /// <summary>Consolidados previos del <paramref name="tipo"/> a sustituir. No los modifica.</summary>
    public static IReadOnlyList<ProcedureInstanceAttachment> Previos(ProcedureInstance instance, string tipo)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Attachments
            .Where(a => string.Equals(a.Tipo, tipo, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    /// Retira las FILAS de <paramref name="previos"/> (colección en memoria + repositorio). El binario
    /// en storage NO se toca: lo borra <see cref="ConfirmarAsync"/> tras confirmar el guardado.
    /// <para>HU #12787 (AC2) — los de <paramref name="protegidos"/> (adjuntos referenciados por una
    /// radicación ante Quipux) se conservan: ni fila ni binario. Devuelve los que SÍ se retiraron, que es
    /// la lista que debe recibir <see cref="ConfirmarAsync"/>.</para>
    /// </summary>
    public static IReadOnlyList<ProcedureInstanceAttachment> RetirarFilas(
        ProcedureInstance instance,
        IProcedureInstanceRepository repo,
        IReadOnlyList<ProcedureInstanceAttachment> previos,
        IReadOnlySet<Guid>? protegidos = null)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(previos);

        var retirados = new List<ProcedureInstanceAttachment>(previos.Count);
        foreach (var prev in previos)
        {
            if (protegidos is not null && protegidos.Contains(prev.Id))
                continue;
            instance.Attachments.Remove(prev);
            repo.RemoveAttachment(prev);
            retirados.Add(prev);
        }

        return retirados;
    }

    /// <summary>
    /// Confirma la sustitución: <c>SaveChanges</c> y, solo si confirma, borra los binarios previos.
    /// <list type="bullet">
    ///   <item>Fallo del guardado (cualquier excepción, incluida la cancelación): borra el binario
    ///   <paramref name="nuevo"/> para no dejar huérfano, re-agrega <paramref name="previos"/> y quita
    ///   <paramref name="nuevoAdjunto"/> de la colección en memoria, ejecuta
    ///   <paramref name="revertirEnMemoria"/> (p. ej. devolver la bandera de vigencia a su valor
    ///   anterior) y relanza. La BD no cambió: la transacción de <c>SaveChanges</c> es atómica.</item>
    ///   <item>Fallo al borrar un binario previo TRAS confirmar: NO revienta la petición. El trámite ya
    ///   apunta al nuevo y es consistente; el anterior queda como objeto huérfano recuperable (el
    ///   file-manager ni siquiera expone borrado y lo recoge su job de ciclo de vida). Se registra una
    ///   advertencia con la ruta para su limpieza.</item>
    /// </list>
    /// </summary>
    public static Task ConfirmarAsync(
        ProcedureInstance instance,
        IProcedureInstanceRepository repo,
        IAttachmentStorage storage,
        StoredFile nuevo,
        ProcedureInstanceAttachment nuevoAdjunto,
        IReadOnlyList<ProcedureInstanceAttachment> previos,
        Action? revertirEnMemoria,
        ILogger? logger,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(nuevo);
        ArgumentNullException.ThrowIfNull(nuevoAdjunto);
        ArgumentNullException.ThrowIfNull(previos);

        return ConfirmarAsync(
            instance, repo, storage, [new SustitucionConsolidado(nuevo, nuevoAdjunto, previos)], revertirEnMemoria, logger, ct);
    }

    /// <summary>
    /// Bug #15315 — igual que la sobrecarga de un documento, para VARIAS sustituciones que viajan en el mismo
    /// <c>SaveChanges</c> (la carga manual reemplaza el consolidado del gestor y el maestro del OT): se confirman o se
    /// compensan todas juntas.
    /// </summary>
    public static async Task ConfirmarAsync(
        ProcedureInstance instance,
        IProcedureInstanceRepository repo,
        IAttachmentStorage storage,
        IReadOnlyList<SustitucionConsolidado> sustituciones,
        Action? revertirEnMemoria,
        ILogger? logger,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(sustituciones);

        var rutasNuevas = sustituciones.Select(s => s.Nuevo.StoragePath).ToHashSet(StringComparer.Ordinal);
        var rutasPrevias = sustituciones.SelectMany(s => s.Previos).Select(p => p.StoragePath).ToHashSet(StringComparer.Ordinal);

        void BorrarNuevos(string motivo)
        {
            // Misma clave que un previo ⇒ ese binario es el que la fila anterior sigue referenciando.
            foreach (var ruta in rutasNuevas.Where(r => !rutasPrevias.Contains(r)))
                BorrarSinFallar(storage, ruta, logger, motivo);
        }

        void BorrarPrevios()
        {
            foreach (var ruta in rutasPrevias.Where(r => !rutasNuevas.Contains(r)))
                BorrarSinFallar(storage, ruta, logger, "retiro_consolidado_anterior");
        }

        try
        {
            await repo.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            BorrarNuevos("compensacion_guardado_fallido");
            foreach (var sustitucion in sustituciones)
            {
                instance.Attachments.Remove(sustitucion.Adjunto);
                foreach (var prev in sustitucion.Previos)
                {
                    if (!instance.Attachments.Contains(prev))
                        instance.Attachments.Add(prev);
                }
            }
            revertirEnMemoria?.Invoke();
            throw;
        }

        // HU #12797 (F2) — con transacción ambiente el guardado de arriba no confirmó nada: los borrados
        // esperan al commit real. Si esa transacción se revierte, la BD sigue apuntando a los anteriores
        // y el que sobra es el binario nuevo.
        var hayNuevosPropios = rutasNuevas.Any(r => !rutasPrevias.Contains(r));
        var diferido = repo.TryDeferUntilTransactionEnds(
            BorrarPrevios,
            hayNuevosPropios ? () => BorrarNuevos("compensacion_transaccion_revertida") : null);
        if (!diferido)
            BorrarPrevios();
    }

    internal static void BorrarSinFallar(IAttachmentStorage storage, string storagePath, ILogger? logger, string motivo)
    {
        if (string.IsNullOrWhiteSpace(storagePath))
            return;
        try
        {
            storage.Delete(storagePath);
        }
        catch (Exception ex)
        {
            // Sin PII: la ruta es el id opaco del file-manager.
            if (logger is not null)
                LogBorradoFallido(logger, ex, storagePath, motivo);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Consolidado: no se pudo borrar el binario {StoragePath} ({Motivo}); queda como objeto huérfano recuperable.")]
    private static partial void LogBorradoFallido(ILogger logger, Exception ex, string storagePath, string motivo);
}

using System.Security.Cryptography;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.ExternalSync;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;

public enum AdjuntoArchivoDesenlace
{
    /// <summary>Adjuntado al trámite por el camino del trámite.</summary>
    Adjuntado,

    /// <summary>No se iba a cargar (desmarcado por la persona o por el análisis): queda <c>omitido</c> con su motivo.</summary>
    Omitido,

    /// <summary>Se iba a cargar y no se pudo (trámite cambió, bloqueo, error de archivo…): queda <c>fallido</c> con su motivo.</summary>
    Fallido,

    /// <summary>El cierre no se aplicó (lote ya no confirmando o archivo ya cerrado por otra ejecución).</summary>
    NoAplicado,
}

/// <summary>
/// Épica #14676 (HU #15004, ADR-0100 §5.8) — adjunta UN archivo marcado del lote ya reclamado, por el MISMO camino que la carga
/// individual del trámite: <see cref="UploadAttachmentHandler"/> (validaciones, versionado, bitácora de documento,
/// auto-marcado del checklist, «gana quien carga primero» y la invalidación del consolidado). Ninguna ruta del lote escribe en
/// <c>procedure_instance_attachments</c> por su cuenta.
/// <para>Antes de adjuntar revalida, con el estado de AHORA y no el de la revisión: acceso del dueño al trámite, estado editable
/// (el handler del trámite lo vuelve a exigir), prenda sin decisión y lo cargado por FLITO. Lo que ya no se puede cargar queda
/// <c>fallido</c> con motivo claro y el lote sigue; un archivo que la persona no iba a cargar queda <c>omitido</c>.</para>
/// <para>Autoría: el adjunto lleva al dueño del lote (<c>uploaded_by</c>) y la bitácora del trámite lo registra a él. El veredicto OCR
/// del análisis viaja como <c>OcrStatus</c>/<c>OcrReason</c> (HU 3.7); si la persona cambió trámite o tipo, el veredicto no aplica
/// y viaja «skipped» sin motivo.</para>
/// <para>Reintentos sin duplicar: una ejecución repetida (el intento anterior creó el adjunto pero no alcanzó a cerrar el archivo)
/// reconoce su propio adjunto y solo cierra el archivo. Los fallos técnicos (almacenamiento, base, concurrencia del trámite) se
/// PROPAGAN: el procesador decide el reintento con el contador de intentos.</para>
/// <para>Punto de extensión (HU 3.5): <see cref="ResolverYaCargado"/> es el único lugar donde «ya cargado» se decide (reemplazo
/// explícito, «gana quien carga primero», carrera con otra persona y bolsas; HU #15005).</para>
/// </summary>
public sealed class AdjuntarArchivoCargaDocumentosHandler(
    ICargaDocumentosConfirmacionRepository repositorio,
    ICargaDocumentosTemporales temporales,
    CargaDocumentosContextoFresco contexto,
    ICargaDocumentosContextoProveedor cargador,
    ICargaDocumentosAccesoDueno acceso,
    UploadAttachmentHandler subir,
    TimeProvider? reloj = null)
{
    public async Task<AdjuntoArchivoDesenlace> HandleAsync(ArchivoLoteReclamado reclamado, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reclamado);
        var (lote, archivo) = (reclamado.Lote, reclamado.Archivo);
        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();

        // La foto del lote (una carga por lote, vigencia corta) y lo que la revisión decía de este archivo AHORA.
        var foto = await contexto.Cache
            .ObtenerAsync(lote.Id, () => cargador.CargarAsync(lote.Id, lote.TenantId, CancellationToken.None))
            .ConfigureAwait(false);
        var e = CargaDocumentosRevisionRegla.Evaluar(ClasificarContraLaFoto(archivo), foto);

        // 1) Lo que no queda marcado: omitido si nunca se iba a cargar; fallido si se iba a cargar y ya no se puede.
        if (!e.Marcado)
            return await CerrarAsync(lote, archivo, DeNoMarcado(archivo, e), ahora, ct).ConfigureAwait(false);

        var tramite = foto.De(e.InstanceId);
        if (tramite is null || e.DocTipo is not { } tipo)
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.TramiteNoDisponible), ahora, ct).ConfigureAwait(false);

        // 2) Acceso del dueño al trámite. Mismo motivo que «no existe»: no revela el trámite.
        if (!await acceso.TieneAccesoAsync(lote, tramite.Ref.Id, tramite.Ref.TenantId, ct).ConfigureAwait(false))
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.TramiteNoDisponible), ahora, ct).ConfigureAwait(false);

        // 3) Lo vigente en este momento: un intento anterior de ESTE archivo, o lo que otra persona cargó mientras se revisaba.
        var vigentes = await repositorio.ObtenerAdjuntosVigentesAsync(tramite.Ref.Id, tramite.Ref.TenantId, ct).ConfigureAwait(false);
        // «Ya hubo un intento»: más de una ejecución, o un reintento manual (el archivo vuelve a pendiente con el motivo técnico del fallo).
        if ((archivo.Attempts > 1 || CargaDocumentosMotivos.EsReintentable(archivo.ConfirmReasonCode))
            && PropioDeUnIntentoAnterior(vigentes, lote, archivo, tipo) is { } previo)
            return await CerrarAsync(lote, archivo, new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Adjuntado, null, previo.Id), ahora, ct)
                .ConfigureAwait(false);

        // Reemplazo: solo con la marca explícita que la persona dejó sobre un «ya cargado» en la revisión (decision_replace) y que
        // sigue siendo un «ya cargado» marcado con el estado de AHORA. Un archivo marcado «incluir» sin esa marca nunca reemplaza.
        var reemplazoMarcado = archivo.DecisionReplace && e.Reemplazar && PuedeReemplazar(lote.RequestedRoleCode);
        var yaCargado = ResolverYaCargado(tipo, vigentes, reemplazoMarcado);
        if (yaCargado is not null)
            return await CerrarAsync(lote, archivo, Fallido(yaCargado), ahora, ct).ConfigureAwait(false);

        // 4) El contenido: se descifra con la DEK del lote. Dañado o ausente es un resultado del archivo, no un fallo técnico.
        using var contenido = new MemoryStream();
        if (string.IsNullOrWhiteSpace(archivo.StoragePath))
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.ArchivoNoEncontrado), ahora, ct).ConfigureAwait(false);
        try
        {
            if (!await temporales.LeerAsync(lote.DekWrapped, lote.Id, archivo.Id, archivo.StoragePath, contenido, ct).ConfigureAwait(false))
                return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.ArchivoNoEncontrado), ahora, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
        {
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.ArchivoCorrupto), ahora, ct).ConfigureAwait(false);
        }

        contenido.Position = 0;

        // 5) Por el camino del trámite, con la identidad del dueño del lote. Las excepciones (almacenamiento, concurrencia) se propagan.
        var (ocrStatus, ocrReason) = Veredicto(e);
        var entrada = new UploadAttachmentInput(
            tipo,
            NombreSeguro(archivo.OriginalName),
            archivo.Mimetype,
            contenido.Length,
            contenido,
            Provider: null,
            ocrStatus,
            ocrReason,
            ExigeMotivoParaReemplazar: !PuedeReemplazar(lote.RequestedRoleCode));
        var (resultado, error) = await subir
            .HandleAsync(tramite.Ref.Id, tramite.Ref.TenantId, entrada, lote.RequestedByUserId, ct).ConfigureAwait(false);

        var cierre = error is null && resultado is not null
            ? new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Adjuntado, null, resultado.Id)
            : Fallido(MotivoDe(error));
        return await CerrarAsync(lote, archivo, cierre, ahora, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// HU #15250 — el lote no pide motivo: el de un Super Admin nunca reemplaza (queda <c>ya_cargado</c>); para cambiar el
    /// documento usa «Actualizar documento».
    /// </summary>
    internal static bool PuedeReemplazar(string? rolesDelSolicitante) =>
        !(rolesDelSolicitante ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains("SuperAdmin", StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// ÚNICO punto donde se decide qué pasa con un tipo que el trámite YA tiene (HU #15005, opción C), con lo vigente LEÍDO AHORA:
    /// <list type="bullet">
    ///   <item>Bolsas (<see cref="AttachmentRules.TiposMultiples"/>): siempre se agregan, sin conflicto ni reemplazo.</item>
    ///   <item>Lo vigente lo cargó FLITO («gana quien carga primero», HU #13265): nunca se reemplaza, aunque esté marcado.</item>
    ///   <item>Hay algo vigente y NO hay marca explícita de reemplazo (incluye lo que otra persona cargó mientras se revisaba):
    ///   no se pisa; queda <c>ya_cargado</c>.</item>
    ///   <item>Hay algo vigente y hay marca explícita: se adjunta; <see cref="UploadAttachmentHandler"/> retira el anterior con su
    ///   bitácora de reemplazo. Si ya no hay nada vigente, simplemente se agrega.</item>
    /// </list>
    /// </summary>
    /// <param name="reemplazoMarcado">La persona marcó reemplazar este «ya cargado» en la revisión y sigue siéndolo hoy.</param>
    /// <returns>El motivo por el que NO se adjunta, o <c>null</c> si se puede adjuntar.</returns>
    internal static string? ResolverYaCargado(string tipo, IReadOnlyList<AdjuntoVigenteTramite> vigentes, bool reemplazoMarcado)
    {
        if (!AttachmentRules.ReemplazaAlSubir(tipo))
            return null;

        var existentes = vigentes.Where(a => string.Equals(a.Tipo, tipo, StringComparison.OrdinalIgnoreCase)).ToList();
        if (existentes.Any(a => ExternalAttachmentRules.IsFromProvider(a.Provider)))
            return CargaDocumentosMotivos.YaCargadoFlito;

        return existentes.Count > 0 && !reemplazoMarcado ? CargaDocumentosMotivos.YaCargado : null;
    }

    /// <summary>
    /// La revisión solo reclasifica un archivo con decisión de tipo o trámite; sin ella conserva el motivo que dejó el ANÁLISIS. Al
    /// confirmar siempre se reclasifica contra la foto de ahora (estado, prenda, lo ya cargado): se evalúa una copia con el destino
    /// efectivo como «decisión», que no cambia el veredicto OCR (mismo trámite y tipo que se analizaron).
    /// </summary>
    private static CargaDocumentosFile ClasificarContraLaFoto(CargaDocumentosFile f) => new()
    {
        Id = f.Id,
        TenantId = f.TenantId,
        BatchId = f.BatchId,
        TargetInstanceId = f.TargetInstanceId,
        FolderCode = f.FolderCode,
        AnalysisStatus = f.AnalysisStatus,
        ProposedDocTipo = f.ProposedDocTipo,
        DocTipoSource = f.DocTipoSource,
        OcrState = f.OcrState,
        OcrOk = f.OcrOk,
        OcrData = f.OcrData,
        OcrMessage = f.OcrMessage,
        ErrorCode = f.ErrorCode,
        DecisionInclude = f.DecisionInclude,
        DecisionDocTipo = f.DecisionDocTipo ?? f.ProposedDocTipo,
        DecisionInstanceId = f.DecisionInstanceId ?? f.TargetInstanceId,
    };

    private static ResultadoConfirmacionArchivo DeNoMarcado(CargaDocumentosFile f, ArchivoEvaluado e)
    {
        // ¿La persona (o el marcado por defecto del análisis) iba a cargarlo? Entonces algo cambió y es un fallo del ítem.
        var iba = f.DecisionInclude ?? (f.ErrorCode is null && f.DecisionDocTipo is null && f.DecisionInstanceId is null);
        if (iba)
            return Fallido(e.MotivoCodigo ?? (e.DocTipo is null ? CargaDocumentosMotivos.SinTipo : CargaDocumentosMotivos.SinTramite));

        var motivo = f.DecisionInclude == false ? CargaDocumentosMotivos.DesmarcadoPorUsuario : e.MotivoCodigo ?? CargaDocumentosMotivos.DesmarcadoPorUsuario;
        return new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Omitido, motivo);
    }

    /// <summary>Un adjunto del mismo tipo, nombre y tamaño que el dueño creó DESPUÉS de confirmar: lo dejó un intento anterior de este archivo.</summary>
    private static AdjuntoVigenteTramite? PropioDeUnIntentoAnterior(
        IReadOnlyList<AdjuntoVigenteTramite> vigentes, CargaDocumentosBatch lote, CargaDocumentosFile f, string tipo)
    {
        var nombre = NombreSeguro(f.OriginalName);
        return vigentes.FirstOrDefault(a =>
            string.Equals(a.Tipo, tipo, StringComparison.OrdinalIgnoreCase)
            && a.UploadedBy == lote.RequestedByUserId
            && a.SizeBytes == f.SizeBytes
            && string.Equals(a.Filename, nombre, StringComparison.Ordinal)
            && lote.ConfirmedAt is { } desde && a.UploadedAt >= desde);
    }

    /// <summary>Veredicto del análisis; si la persona cambió el destino no se verificó contra él: «skipped» sin motivo.</summary>
    private static (string? Status, string? Reason) Veredicto(ArchivoEvaluado e) =>
        e.Veredicto is null ? (null, null)
        : !e.OcrVerificado ? (VeredictoOcrEstado.Skipped, null)
        : (e.Veredicto.Status, e.Veredicto.Reason);

    private static string NombreSeguro(string original)
    {
        var nombre = Path.GetFileName(original.Replace('\\', '/'));
        return string.IsNullOrWhiteSpace(nombre) ? "file" : nombre;
    }

    /// <summary>Error del handler del trámite → motivo del catálogo cerrado del lote.</summary>
    internal static string MotivoDe(string? error) => error switch
    {
        "not_draft" => CargaDocumentosMotivos.EstadoNoEditable,
        AttachmentRules.MotivoRequerido or AttachmentRules.ProtegidoSuperAdmin => CargaDocumentosMotivos.YaCargado,
        "not_found" => CargaDocumentosMotivos.TramiteNoDisponible,
        ExternalAttachmentRules.BlockedCode => CargaDocumentosMotivos.YaCargadoFlito,
        "invalid_tipo" or "invalid_mime" or "file_too_large" or "missing_file" => CargaDocumentosMotivos.TipoNoCargable,
        _ => CargaDocumentosMotivos.ErrorTecnico,
    };

    private static ResultadoConfirmacionArchivo Fallido(string motivo) =>
        new(CargaDocumentosConfirmEstado.Fallido, motivo);

    private async Task<AdjuntoArchivoDesenlace> CerrarAsync(
        CargaDocumentosBatch lote, CargaDocumentosFile archivo, ResultadoConfirmacionArchivo cierre, DateTimeOffset ahora, CancellationToken ct)
    {
        var aplicado = await repositorio
            .GuardarConfirmacionAsync(lote.TenantId, lote.Id, archivo.Id, cierre, ahora, ct).ConfigureAwait(false);
        if (!aplicado)
            return AdjuntoArchivoDesenlace.NoAplicado;
        return cierre.Estado switch
        {
            CargaDocumentosConfirmEstado.Adjuntado => AdjuntoArchivoDesenlace.Adjuntado,
            CargaDocumentosConfirmEstado.Omitido => AdjuntoArchivoDesenlace.Omitido,
            _ => AdjuntoArchivoDesenlace.Fallido,
        };
    }
}

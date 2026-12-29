using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;

/// <summary>
/// Épica #14676 (HU #15066) — <c>POST .../lotes/{id}/confirmar</c> del lote de licencias: <c>listo_revision → confirmando</c> y deja el
/// adjuntado al worker, archivo por archivo. Solo del dueño y de su tipo de lote; idempotente (un lote ya confirmándose o terminado
/// devuelve el mismo lote). Rechaza con <see cref="LicenciasOtErrores.QuipuxReadonly"/> si el organismo pasó a Quipux, sin nada marcado
/// (<c>sin_documentos_marcados</c>) o con dos archivos marcados para el mismo trámite (<c>decision_no_marcable</c>). NO adjunta aquí
/// ni cambia el estado de ningún trámite.
/// </summary>
public sealed class ConfirmarLoteLicenciasOtHandler(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosConfirmacionRepository confirmacion,
    LicenciasOtContextoCargador cargador,
    ICargaLicenciasOtPuerto puerto,
    GetLoteCargaDocumentosHandler lectura,
    TimeProvider? reloj = null)
{
    public async Task<ResultadoRevision<LoteCargaDocumentosDto>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var acceso = await LicenciasOtAcceso.ResolverAsync(lotes, principal, loteId, exigirListoRevision: false, ct).ConfigureAwait(false);
        if (acceso.Error is { } error)
            return new ResultadoRevision<LoteCargaDocumentosDto>(null, error);
        var lote = acceso.Lote!;

        if (lote.Status is CargaDocumentosLoteEstado.Confirmando or CargaDocumentosLoteEstado.Completado
            or CargaDocumentosLoteEstado.CompletadoParcial)
            return await RespuestaAsync(principal, loteId, ct).ConfigureAwait(false);

        if (lote.Status == CargaDocumentosLoteEstado.Expirado
            || (lote.Status == CargaDocumentosLoteEstado.ListoRevision && lote.PurgedAt is not null))
            return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);
        if (lote.Status != CargaDocumentosLoteEstado.ListoRevision)
            return Falla(CargaDocumentosErrores.LoteNoListo, CargaDocumentosErrores.MensajeLoteNoListo);

        if (await puerto.QuipuxSoloLecturaAsync(lote.TenantId, ct).ConfigureAwait(false))
            return Falla(LicenciasOtErrores.QuipuxReadonly, LicenciasOtReglas.MensajeQuipux);

        var foto = await cargador.CargarAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var marcados = foto.Evaluados.Where(e => e.Marcado).ToList();
        if (marcados.Count == 0)
            return Falla(CargaDocumentosErrores.SinDocumentosMarcados, CargaDocumentosErrores.MensajeSinDocumentosMarcados);
        if (marcados.GroupBy(e => e.InstanceId).Any(g => g.Count() > 1))
            return Falla(CargaDocumentosErrores.DecisionNoMarcable, LicenciasOtReglas.MensajeUnaPorTramite);

        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();
        var estado = await confirmacion
            .ConfirmarAsync(lote.Id, lote.TenantId, Guid.Parse(principal.Clave), principal.UsuarioId, marcados.Count, ahora, ct)
            .ConfigureAwait(false);
        return estado switch
        {
            ConfirmarLoteEstado.Confirmado or ConfirmarLoteEstado.YaConfirmado => await RespuestaAsync(principal, loteId, ct).ConfigureAwait(false),
            ConfirmarLoteEstado.Expirado => Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado),
            ConfirmarLoteEstado.NoListo => Falla(CargaDocumentosErrores.LoteNoListo, CargaDocumentosErrores.MensajeLoteNoListo),
            _ => Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado),
        };
    }

    private async Task<ResultadoRevision<LoteCargaDocumentosDto>> RespuestaAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct)
    {
        var dto = await lectura.PorIdAsync(principal, loteId, ct).ConfigureAwait(false);
        return dto is null
            ? Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado)
            : ResultadoRevision<LoteCargaDocumentosDto>.Exito(dto);
    }

    private static ResultadoRevision<LoteCargaDocumentosDto> Falla(string codigo, string mensaje) =>
        ResultadoRevision<LoteCargaDocumentosDto>.Falla(codigo, mensaje);
}

/// <summary>
/// Épica #14676 (HU #15066, ADR-0100 adenda) — adjunta UNA licencia marcada del lote ya reclamado, REUSANDO
/// <see cref="AdjuntarLicenciaTransitoHandler"/> sin cambiar su comportamiento (PDF con firma, ≤ 20 MB, trámite Entregado/Aprobado,
/// reemplazo de la LT vigente, evento <c>lt_adjuntada</c>, cotejo placa/VIN en la bitácora). El OCR ya calculado en el análisis se pasa
/// como <c>ocrPrecomputado</c>: no se paga dos veces y lo registrado es exactamente lo que la persona vio. NUNCA cambia el estado del trámite.
/// <para>Antes de adjuntar revalida con el estado de AHORA (no el de la revisión): Quipux del organismo, acceso del dueño al trámite,
/// que el trámite siga Entregado/Aprobado y que no haya una LT nueva que nadie decidió reemplazar. Lo que ya no aplica queda
/// <c>fallido</c> con su motivo (<c>quipux_solo_lectura</c>, <c>estado_invalido</c>, <c>tramite_no_disponible</c>, <c>ya_cargado</c>); un archivo que la
/// persona no iba a cargar queda <c>omitido</c>. Los fallos técnicos se PROPAGAN: el procesador decide el reintento.</para>
/// <para>Reintento sin duplicar: reconoce su propio adjunto de un intento anterior y solo cierra el archivo.</para>
/// </summary>
public sealed class AdjuntarLicenciaOtArchivoHandler(
    ICargaDocumentosConfirmacionRepository repositorio,
    ICargaDocumentosTemporales temporales,
    LicenciasOtContextoFresco fresco,
    LicenciasOtContextoCargador cargador,
    ICargaDocumentosAccesoDueno acceso,
    ICargaLicenciasOtLector lector,
    ICargaLicenciasOtPuerto puerto,
    TimeProvider? reloj = null)
{
    public async Task<AdjuntoArchivoDesenlace> HandleAsync(ArchivoLoteReclamado reclamado, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reclamado);
        var (lote, archivo) = (reclamado.Lote, reclamado.Archivo);
        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();

        var foto = await fresco.ObtenerAsync(lote.Id, () => cargador.CargarAsync(lote.Id, lote.TenantId, CancellationToken.None))
            .ConfigureAwait(false);
        var e = foto.De(archivo.Id);

        // 1) Lo que no queda marcado: omitido si nunca se iba a cargar; fallido si se iba a cargar y el estado cambió.
        if (e is null || !e.Marcado)
            return await CerrarAsync(lote, archivo, DeNoMarcado(archivo, e), ahora, ct).ConfigureAwait(false);

        var instancia = e.InstanceId!.Value;
        var tramite = foto.Tramites[instancia];

        // 2) El organismo pasó a Quipux mientras se revisaba.
        if (await puerto.QuipuxSoloLecturaAsync(lote.TenantId, ct).ConfigureAwait(false))
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.QuipuxSoloLectura), ahora, ct).ConfigureAwait(false);

        // 3) Acceso del dueño al trámite. Mismo motivo que «no existe»: no revela el trámite.
        if (!await acceso.TieneAccesoAsync(lote, instancia, tramite.TenantId, ct).ConfigureAwait(false))
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.TramiteNoDisponible), ahora, ct).ConfigureAwait(false);

        // 4) Estado y licencia vigente LEÍDOS AHORA (no de la foto de hace unos segundos).
        var leidas = await lector.LeerAsync([new ProcedureInstanceRef(instancia, tramite.TenantId, tramite.Codigo, tramite.Placa)], ct)
            .ConfigureAwait(false);
        var fresca = leidas.Count > 0 ? leidas[0] : null;
        if (fresca is null)
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.TramiteNoDisponible), ahora, ct).ConfigureAwait(false);
        if (!LicenciasOtReglas.EstadoElegible(fresca.Status))
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.EstadoInvalido), ahora, ct).ConfigureAwait(false);

        if (fresca.Vigente is { } vigente)
        {
            // Un intento anterior de ESTE archivo dejó su adjunto sin alcanzar a cerrar: no se duplica.
            if ((archivo.Attempts > 1 || CargaDocumentosMotivos.EsReintentable(archivo.ConfirmReasonCode))
                && PropioDeUnIntentoAnterior(vigente, lote, archivo))
                return await CerrarAsync(
                    lote, archivo, new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Adjuntado, null, vigente.AttachmentId), ahora, ct)
                    .ConfigureAwait(false);

            // Reemplazo: solo con la marca explícita que la persona dejó. Una LT nueva que apareció mientras se revisaba no se pisa.
            if (!archivo.DecisionReplace)
                return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.YaCargado), ahora, ct).ConfigureAwait(false);
        }

        // 5) El contenido: se descifra con la DEK del lote. Dañado o ausente es un resultado del archivo, no un fallo técnico.
        if (string.IsNullOrWhiteSpace(archivo.StoragePath))
            return await CerrarAsync(lote, archivo, Fallido(CargaDocumentosMotivos.ArchivoNoEncontrado), ahora, ct).ConfigureAwait(false);
        using var contenido = new MemoryStream();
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

        // 6) Por el camino de la LT individual, con la identidad del dueño del lote. Las excepciones técnicas se propagan.
        var entrada = new UploadAttachmentInput(
            AdjuntarLicenciaTransitoHandler.Tipo, NombreSeguro(archivo.OriginalName), CargaDocumentosFormato.Pdf, contenido.Length, contenido);
        var r = await puerto
            .AdjuntarAsync(lote.TenantId, instancia, tramite.TenantId, entrada, lote.RequestedByUserId, OcrPrecomputado(archivo), ct)
            .ConfigureAwait(false);

        var cierre = r.Error is null && r.AdjuntoId is { } adjuntoId
            ? new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Adjuntado, null, adjuntoId)
            : Fallido(MotivoDe(r.Error));
        return await CerrarAsync(lote, archivo, cierre, ahora, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// El OCR del análisis tal cual (sin el veredicto interno del lote). Sin lectura (OCR apagado, caído o archivo pesado) va un objeto
    /// VACÍO, no <c>null</c>: <c>null</c> haría que la LT individual lo analizara de nuevo, saltándose el interruptor y pagando dos veces.
    /// </summary>
    internal static JsonObject OcrPrecomputado(CargaDocumentosFile archivo)
    {
        if (archivo.OcrState != CargaDocumentosOcrEstado.Ok || string.IsNullOrWhiteSpace(archivo.OcrData))
            return new JsonObject();
        try
        {
            if (JsonNode.Parse(archivo.OcrData) is JsonObject data)
            {
                data.Remove(VeredictoOcrArchivo.Propiedad);
                return data;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // JSON dañado: se trata como sin lectura.
        }

        return new JsonObject();
    }

    private static ResultadoConfirmacionArchivo DeNoMarcado(CargaDocumentosFile f, ArchivoLicenciaEvaluado? e)
    {
        if (e is null)
            return Fallido(CargaDocumentosMotivos.TramiteNoDisponible);

        // Se iba a cargar (marca de la persona o marcado por defecto) y el trámite dejó de admitirlo: es un fallo del ítem.
        if (e.MotivoCodigo == CargaDocumentosMotivos.EstadoInvalido && f.DecisionInclude != false)
            return Fallido(CargaDocumentosMotivos.EstadoInvalido);
        if (f.DecisionInclude == true)
            return Fallido(e.MotivoCodigo ?? CargaDocumentosMotivos.SinTramite);

        var motivo = f.DecisionInclude == false ? CargaDocumentosMotivos.DesmarcadoPorUsuario : e.MotivoCodigo ?? CargaDocumentosMotivos.DesmarcadoPorUsuario;
        return new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Omitido, motivo);
    }

    private static bool PropioDeUnIntentoAnterior(LicenciaVigenteLectura v, CargaDocumentosBatch lote, CargaDocumentosFile f) =>
        v.UploadedBy == lote.RequestedByUserId
        && v.SizeBytes == f.SizeBytes
        && string.Equals(v.Filename, NombreSeguro(f.OriginalName), StringComparison.Ordinal)
        && lote.ConfirmedAt is { } desde && v.UploadedAt >= desde;

    private static string NombreSeguro(string original)
    {
        var nombre = Path.GetFileName(original.Replace('\\', '/'));
        return string.IsNullOrWhiteSpace(nombre) ? "licencia_transito.pdf" : nombre;
    }

    /// <summary>Error de <see cref="AdjuntarLicenciaTransitoHandler"/> → motivo del catálogo cerrado del lote.</summary>
    internal static string MotivoDe(string? error) => error switch
    {
        "estado_invalido" => CargaDocumentosMotivos.EstadoInvalido,
        AttachmentRules.ProtegidoSuperAdmin => CargaDocumentosMotivos.YaCargado,
        "not_found" => CargaDocumentosMotivos.TramiteNoDisponible,
        "invalid_mime" or "file_too_large" or "missing_file" => CargaDocumentosMotivos.ArchivoCorrupto,
        _ => CargaDocumentosMotivos.ErrorTecnico,
    };

    private static ResultadoConfirmacionArchivo Fallido(string motivo) => new(CargaDocumentosConfirmEstado.Fallido, motivo);

    private async Task<AdjuntoArchivoDesenlace> CerrarAsync(
        CargaDocumentosBatch lote, CargaDocumentosFile archivo, ResultadoConfirmacionArchivo cierre, DateTimeOffset ahora, CancellationToken ct)
    {
        var aplicado = await repositorio.GuardarConfirmacionAsync(lote.TenantId, lote.Id, archivo.Id, cierre, ahora, ct).ConfigureAwait(false);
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

/// <summary>
/// Épica #14676 (HU #15066) — <c>GET .../lotes/{id}/resultado</c> del lote de licencias terminado: por trámite y por archivo qué se
/// adjuntó, qué se reemplazó y qué no se cargó con su motivo. Solo del dueño; en otro estado, <c>resultado_no_disponible</c>.
/// No descifra nada ni incluye datos del documento. Los trámites siguen en su estado: aquí no hay estados que reportar.
/// </summary>
public sealed class ConsultarResultadoLicenciasOtHandler(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosRevisionRepository archivosRepo,
    TimeProvider? reloj = null)
{
    public async Task<ResultadoRevision<ResultadoLicenciasLoteDto>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var acceso = await LicenciasOtAcceso.ResolverAsync(lotes, principal, loteId, exigirListoRevision: false, ct).ConfigureAwait(false);
        if (acceso.Error is { } error)
            return new ResultadoRevision<ResultadoLicenciasLoteDto>(null, error);
        var lote = acceso.Lote!;

        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();
        if (lote.Status == CargaDocumentosLoteEstado.Expirado)
            return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);
        if (lote.Status is not (CargaDocumentosLoteEstado.Completado or CargaDocumentosLoteEstado.CompletadoParcial))
            return Falla(CargaDocumentosErrores.ResultadoNoDisponible, CargaDocumentosErrores.MensajeResultadoNoDisponible);
        if (lote.PurgedAt is not null || lote.ExpiresAt is { } vence && vence <= ahora)
            return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);

        var tramites = (await lotes.ObtenerTramitesAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false))
            .ToDictionary(t => t.ProcedureInstanceId);
        var archivos = await archivosRepo.ObtenerArchivosAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);

        var items = archivos.Select(f =>
        {
            var instancia = f.DecisionInstanceId ?? f.TargetInstanceId;
            var t = instancia is { } id ? tramites.GetValueOrDefault(id) : null;
            var cargado = f.ConfirmStatus == CargaDocumentosConfirmEstado.Adjuntado;
            var motivo = cargado ? null : f.ConfirmReasonCode ?? f.ErrorCode;
            return new ArchivoResultadoLicenciaDto(
                f.Id, f.OriginalName, t?.ProcedureInstanceId, t?.TramiteCode, t?.Plate,
                cargado ? Resultado.ResultadoArchivoEstado.Cargado : Resultado.ResultadoArchivoEstado.NoCargado,
                cargado ? null : motivo ?? "sin_motivo",
                cargado ? null : LicenciasOtReglas.Texto(motivo),
                cargado && f.DecisionReplace);
        }).ToList();

        var grupos = tramites.Values
            .OrderBy(t => t.TramiteCode, StringComparer.Ordinal)
            .Select(t =>
            {
                var delTramite = items.Where(x => x.InstanceId == t.ProcedureInstanceId).ToList();
                var resultado = delTramite.Any(x => x.Estado == Resultado.ResultadoArchivoEstado.Cargado)
                    ? (delTramite.Any(x => x.Reemplazado) ? "reemplazada" : "adjuntada")
                    : delTramite.Count > 0 ? "no_cargada" : "sin_licencia";
                return new TramiteResultadoLicenciaDto(t.ProcedureInstanceId, t.TramiteCode, t.Plate, resultado, delTramite);
            })
            .ToList();

        var resumen = new ResumenResultadoLicenciasDto(
            items.Count(x => x.Estado == Resultado.ResultadoArchivoEstado.Cargado),
            items.Count(x => x.Estado == Resultado.ResultadoArchivoEstado.NoCargado),
            items.Count(x => x.Reemplazado),
            grupos.Count);
        return ResultadoRevision<ResultadoLicenciasLoteDto>.Exito(
            new ResultadoLicenciasLoteDto(lote.Id, lote.Status, lote.FinishedAt, lote.ExpiresAt, resumen, grupos, items));
    }

    private static ResultadoRevision<ResultadoLicenciasLoteDto> Falla(string codigo, string mensaje) =>
        ResultadoRevision<ResultadoLicenciasLoteDto>.Falla(codigo, mensaje);
}

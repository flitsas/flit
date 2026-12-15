using System.Security.Cryptography;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

public enum AnalisisArchivoDesenlace
{
    /// <summary>Clasificado y guardado (con o sin motivo para dejarlo desmarcado).</summary>
    Analizado,

    /// <summary>El archivo quedó «con error» con motivo exacto; el lote sigue.</summary>
    ConError,

    /// <summary>El cierre no se aplicó (lote cancelado/purgado o el archivo ya estaba cerrado por otra ejecución).</summary>
    NoAplicado,
}

/// <summary>
/// Épica #14676 (HU #15001, ADR-0100) — analiza UN archivo del lote ya reclamado: lo descifra (valida que no esté dañado ni sea
/// de otro formato), corre el paso de OCR (punto de extensión de la HU 3.2), lo ubica en su trámite y tipo y detecta conflictos con
/// lo ya cargado, y guarda el resultado. NO adjunta nada al trámite ni lo reemplaza (eso es la confirmación, HU 3.4).
/// <para>Un archivo dañado o ausente es un resultado (<c>error</c> con código), no una excepción: el lote continúa. Los fallos
/// técnicos transitorios (almacenamiento, base) SÍ se propagan: el procesador decide el reintento con el contador de intentos.</para>
/// <para>Aislamiento: todo se hace con el <c>tenant_id</c> y el <c>batch_id</c> del archivo reclamado.</para>
/// </summary>
public sealed class AnalizarArchivoCargaDocumentosHandler(
    ICargaDocumentosProcesoRepository repositorio,
    ICargaDocumentosTemporales temporales,
    ICargaDocumentosOcrPaso ocr,
    CargaDocumentosContextoCache cache,
    CargaDocumentosContextoLoteCargador cargador,
    TimeProvider? reloj = null,
    LicenciasOt.AnalizarLicenciaOtPaso? licencias = null)
{
    public Task<AnalisisArchivoDesenlace> HandleAsync(ArchivoLoteReclamado reclamado, CancellationToken ct = default) =>
        HandleAsync(reclamado, null, ct);

    /// <param name="presupuestoOcr">Tiempo máximo del OCR de este archivo (menor que el timeout del ítem). <c>null</c> = el del paso.</param>
    public async Task<AnalisisArchivoDesenlace> HandleAsync(
        ArchivoLoteReclamado reclamado, TimeSpan? presupuestoOcr, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reclamado);
        var (lote, archivo) = (reclamado.Lote, reclamado.Archivo);
        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();

        // 1) El contenido: descifra con la DEK del lote. Dañado o ausente es un resultado del archivo, no un fallo del lote.
        var leido = await LeerAsync(lote, archivo, ct).ConfigureAwait(false);
        if (leido.Error is { } codigoError)
        {
            var aplicado = await repositorio
                .MarcarErrorAsync(lote.TenantId, lote.Id, archivo.Id, codigoError, archivo.Attempts, ahora, ct).ConfigureAwait(false);
            return aplicado ? AnalisisArchivoDesenlace.ConError : AnalisisArchivoDesenlace.NoAplicado;
        }

        // HU #15066 — el lote de licencias del OT se analiza con su propio paso (asignación por nombre/OCR y cotejo de la LT); el
        // reclamo, el lease, los intentos y el cierre del archivo son los mismos.
        // Fallar cerrado: un lote de licencias NUNCA cae al análisis de documentos (clasificaría y asignaría tipos de otro dominio).
        if (lote.Kind == CargaDocumentosTipoLote.LicenciasOt)
        {
            if (licencias is null)
                throw new InvalidOperationException("El paso de análisis de licencias del OT no está registrado (error_tecnico).");
            var resultadoLt = await licencias.AnalizarAsync(lote, archivo, leido.Contenido, presupuestoOcr, ct).ConfigureAwait(false);
            var guardadoLt = await repositorio.GuardarAnalisisAsync(lote.TenantId, lote.Id, archivo.Id, resultadoLt, ahora, ct).ConfigureAwait(false);
            return guardadoLt ? AnalisisArchivoDesenlace.Analizado : AnalisisArchivoDesenlace.NoAplicado;
        }

        // 2) La foto del lote (una carga por lote) y el trámite de este archivo.
        var contexto = await cache
            .ObtenerAsync(lote.Id, () => cargador.CargarAsync(lote.Id, lote.TenantId, CancellationToken.None))
            .ConfigureAwait(false);
        var tramite = contexto.De(archivo.TargetInstanceId);

        // 3) Tipo por nombre; el OCR (HU 3.2) puede proponerlo cuando el nombre no lo dice.
        var tipoPorNombre = CargaDocumentosNombreTipo.Proponer(archivo.OriginalName, CargaDocumentosClasificador.TiposConocidos(tramite));
        var paso = await ocr.EjecutarAsync(new OcrPasoEntrada(lote, archivo, leido.Contenido, tramite, tipoPorNombre, presupuestoOcr), ct).ConfigureAwait(false);

        // 4) Trámite destino, tipo y conflictos.
        var clasificacion = CargaDocumentosClasificador.Clasificar(
            archivo.TargetInstanceId, archivo.FolderCode, tipoPorNombre, paso.TipoPropuesto, tramite);

        var guardado = await repositorio.GuardarAnalisisAsync(
            lote.TenantId, lote.Id, archivo.Id,
            new ResultadoAnalisisArchivo(
                clasificacion.TargetInstanceId, clasificacion.DocTipo, clasificacion.Source, clasificacion.MotivoCodigo,
                paso.OcrState, paso.Ok, paso.DataJson, paso.Mensaje),
            ahora, ct).ConfigureAwait(false);
        return guardado ? AnalisisArchivoDesenlace.Analizado : AnalisisArchivoDesenlace.NoAplicado;
    }

    private async Task<(ReadOnlyMemory<byte> Contenido, string? Error)> LeerAsync(
        CargaDocumentosBatch lote, CargaDocumentosFile archivo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(archivo.StoragePath))
            return (default, CargaDocumentosMotivos.ArchivoNoEncontrado);

        using var ms = new MemoryStream();
        try
        {
            if (!await temporales.LeerAsync(lote.DekWrapped, lote.Id, archivo.Id, archivo.StoragePath, ms, ct).ConfigureAwait(false))
                return (default, CargaDocumentosMotivos.ArchivoNoEncontrado);
        }
        catch (CryptographicException)
        {
            // Etiqueta de autenticación inválida o DEK alterada: el contenido no es el que se guardó.
            return (default, CargaDocumentosMotivos.ArchivoCorrupto);
        }
        catch (InvalidDataException)
        {
            return (default, CargaDocumentosMotivos.ArchivoCorrupto);
        }

        var bytes = ms.ToArray();
        if (bytes.Length == 0)
            return (default, CargaDocumentosMotivos.ArchivoCorrupto);

        // El formato real debe ser el que se aceptó al recibirlo.
        var formato = CargaDocumentosFormato.Detectar(bytes.AsSpan(0, Math.Min(bytes.Length, CargaDocumentosFormato.BytesCabecera)));
        if (formato is null || !string.Equals(formato, archivo.Mimetype, StringComparison.Ordinal))
            return (default, CargaDocumentosMotivos.ArchivoCorrupto);

        return (bytes, null);
    }
}

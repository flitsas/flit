using System.Text.Json.Nodes;
using Flit.Tramites.Application.Ocr;
using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>
/// Épica #14676 (HU #15002, ADR-0100) — paso de OCR del worker del lote. Reutiliza SIN modificar el OCR de adjuntos del trámite
/// (<see cref="AnalyzeDocumentHandler"/>: mismos prompts, mismo proveedor, mismo enderezado de PDF) y el clasificador del cargue
/// masivo (<see cref="IDocumentBatchClassifier"/>) para proponer el tipo cuando el nombre no lo dice.
/// <list type="bullet">
///   <item>Con el OCR apagado al crear el lote (<c>ocr_applied</c> congelado) NO se llama al proveedor: <c>omitido_interruptor</c>.</item>
///   <item>Tipo sin prompt de OCR: <c>sin_prompt</c> («Sin OCR»).</item>
///   <item>Con el OCR encendido: identifica o confirma el tipo y cruza PLACA y VIN con el trámite
///   (<see cref="CargaDocumentosEvaluadorOcr"/>, lógica propia de la carga masiva). El veredicto
///   (verified/rejected/skipped + motivo) queda dentro de <c>ocr_data</c> (<see cref="VeredictoOcrArchivo.Propiedad"/>).</item>
///   <item>Un fallo, timeout o falta de cupo del proveedor NUNCA frena el lote: <c>no_disponible</c> con <c>analisis_fallido</c>
///   (<c>skipped</c>); el archivo conserva su tipo por nombre y se puede cargar. Solo se propaga la cancelación del worker
///   (parada del host o timeout del ítem), que el procesador ya sabe reintentar.</item>
///   <item>Respeta el tope de tamaño y de páginas del cargue masivo (<c>excede_tamano</c>) sin gastar una llamada.</item>
/// </list>
/// El consumo de IA se registra igual que en el trámite (ADR-0090: <c>tramites/ocr_documento</c> y <c>ocr_lote</c> para la
/// clasificación). La concurrencia la acota el worker (<c>item_slots</c>): este paso hace como mucho dos llamadas por archivo, en serie.
/// No registra nombres de archivo, placas, VIN ni contenido.
/// </summary>
public sealed class OcrCargaDocumentosPaso(
    AnalyzeDocumentHandler analizador,
    IDocumentBatchClassifier clasificador,
    IIaConsumoAmbito? consumo = null,
    IPdfPageExtractor? pdf = null) : ICargaDocumentosOcrPaso
{
    /// <summary>Presupuesto del OCR de un archivo cuando el worker no lo informa (el timeout del ítem es de 180 s por defecto).</summary>
    public static readonly TimeSpan PresupuestoPorDefecto = TimeSpan.FromSeconds(100);

    public async Task<OcrPasoResultado> EjecutarAsync(OcrPasoEntrada entrada, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entrada);

        // 1) Interruptor apagado al crear el lote: ningún archivo sale al proveedor.
        if (!entrada.Lote.OcrApplied)
            return Resultado(CargaDocumentosOcrEstado.OmitidoInterruptor, VeredictoOcrArchivo.Omitido(VeredictoOcrCodigo.OcrApagado));

        // 2) El nombre ya dijo un tipo que no tiene prompt: se carga sin validación.
        if (entrada.TipoPorNombre is { } porNombre && !DocumentOcrPrompts.IsSupported(porNombre))
            return Resultado(CargaDocumentosOcrEstado.SinPrompt, VeredictoOcrArchivo.Omitido(VeredictoOcrCodigo.SinOcr));

        // 3) Sin trámite (o ya no editable) no hay contra qué cruzar: se evita el gasto; la revisión decide.
        if (entrada.Tramite is not { Editable: true } tramite)
            return NoDisponible(VeredictoOcrCodigo.SinTramite);

        // 4) Tope de tamaño, formato y páginas: sin llamada al proveedor.
        if (entrada.Contenido.Length > AnalyzeDocumentHandler.MaxFileBytes)
            return NoDisponible(VeredictoOcrCodigo.ExcedeTamano);
        if (!EsFormatoLegible(entrada.Archivo.Mimetype))
            return NoDisponible(VeredictoOcrCodigo.Ilegible);
        if (EsPdf(entrada.Archivo.Mimetype) && pdf?.CountPages(entrada.Contenido) is { } paginas && paginas > AnalyzeBatchHandler.MaxPdfPages)
            return NoDisponible(VeredictoOcrCodigo.ExcedeTamano);

        // 5) El OCR vive dentro del presupuesto del ítem: el timeout propio es menor que el del worker, así que un proveedor
        //    lento degrada a «no disponible» en vez de terminar en error técnico.
        using var propio = CancellationTokenSource.CreateLinkedTokenSource(ct);
        propio.CancelAfter(entrada.Presupuesto is { } p && p > TimeSpan.Zero ? p : PresupuestoPorDefecto);
        string? tipoReconocido = null;
        try
        {
            return await LeerAsync(entrada, tramite, t => tipoReconocido = t, propio.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (propio.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return NoDisponible(VeredictoOcrCodigo.AnalisisFallido, tipoReconocido);
        }
#pragma warning disable CA1031 // Un fallo del proveedor nunca frena el lote.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return NoDisponible(VeredictoOcrCodigo.AnalisisFallido, tipoReconocido);
        }
    }

    private async Task<OcrPasoResultado> LeerAsync(
        OcrPasoEntrada entrada, TramiteContextoLote tramite, Action<string> tipoReconocido, CancellationToken ct)
    {
        var contenido = entrada.Contenido;
        var tipo = entrada.TipoPorNombre;
        var propuesto = (string?)null;
        var conClasificador = false;

        // ADR-0090: las llamadas quedan como tramites/ocr_documento; la clasificación abre ocr_lote (igual que /ocr/lote).
        using var ambito = consumo?.Abrir(
            tipo is null ? IaProcesosTramites.OcrLote : IaProcesosTramites.OcrDocumento,
            tramite.Ref.Plate, IaProcesosTramites.EntidadTramite, tramite.Ref.Id.ToString());

        var varios = false;
        if (tipo is null)
        {
            conClasificador = true;
            var esperados = TiposEsperados(tramite);
            if (esperados.Count == 0)
                return Resultado(CargaDocumentosOcrEstado.Ok, new VeredictoOcrArchivo(
                    VeredictoOcrEstado.Skipped, "no_confirmado", VeredictoOcrCodigo.TipoNoReconocido,
                    VeredictoOcrArchivo.Texto(VeredictoOcrCodigo.TipoNoReconocido)));

            var clasificacion = await clasificador.ClassifyAsync(esperados, contenido, entrada.Archivo.Mimetype, ct).ConfigureAwait(false);
            if (!clasificacion.Ok)
                return NoDisponible(VeredictoOcrCodigo.AnalisisFallido);

            if (clasificacion.Documentos.Count == 0)
                return Resultado(CargaDocumentosOcrEstado.Ok, new VeredictoOcrArchivo(
                    VeredictoOcrEstado.Skipped, "no_confirmado", VeredictoOcrCodigo.TipoNoReconocido,
                    VeredictoOcrArchivo.Texto(VeredictoOcrCodigo.TipoNoReconocido)));

            // Un PDF con varios documentos: gana el de mayor confianza (dividirlo es fase 2).
            var mejor = clasificacion.Documentos.OrderByDescending(d => d.Confianza).First();
            varios = clasificacion.Documentos.Count > 1;
            tipo = propuesto = mejor.Tipo;
            tipoReconocido(tipo);
        }

        // Confirma el tipo y extrae los campos con el MISMO análisis del trámite (prompt por tipo).
        var (resultado, falla) = await analizador.HandleAsync(tipo, contenido, ct).ConfigureAwait(false);
        if (falla is not null || resultado?.Data is null)
            return NoDisponible(VeredictoOcrCodigo.AnalisisFallido, propuesto);

        var data = resultado.Data;
        var veredicto = CargaDocumentosEvaluadorOcr.Evaluar(data, tramite.Ref.Plate, tramite.Vin);
        if (varios && veredicto.Status == VeredictoOcrEstado.Verified && veredicto.Codigo == VeredictoOcrCodigo.Ok)
            veredicto = veredicto with
            {
                Codigo = VeredictoOcrCodigo.VariosDocumentos,
                Mensaje = VeredictoOcrArchivo.Texto(VeredictoOcrCodigo.VariosDocumentos),
                Desmarcar = true,
            };

        // El recorte de páginas es del trámite (se sube al expediente); aquí no se guarda ni se usa.
        data.Remove("_paginas_extraidas");
        data.Remove("_paginas_originales");
        data[VeredictoOcrArchivo.Propiedad] = veredicto.ToJson();

        return new OcrPasoResultado(
            CargaDocumentosOcrEstado.Ok,
            TipoPropuesto: conClasificador ? propuesto : null,
            Ok: veredicto.Status == VeredictoOcrEstado.Verified,
            DataJson: data.ToJsonString(),
            Mensaje: veredicto.Codigo);
    }

    /// <summary>Tipos con prompt que el trámite espera: lo que le falta y lo que ya tiene (para marcar «ya cargado»).</summary>
    private static IReadOnlyCollection<string> TiposEsperados(TramiteContextoLote tramite) =>
        [.. tramite.Faltantes.Select(f => f.DocTipo).Concat(tramite.YaCargados.Select(c => c.DocTipo))
            .Where(DocumentOcrPrompts.IsSupported).Distinct(StringComparer.Ordinal)];

    private static bool EsPdf(string mimetype) => string.Equals(mimetype, "application/pdf", StringComparison.Ordinal);

    /// <summary>El modelo de visión lee PDF, JPG y PNG; WEBP se admite como adjunto pero no se lee.</summary>
    private static bool EsFormatoLegible(string mimetype) =>
        mimetype is "application/pdf" or "image/jpeg" or "image/png";

    private static OcrPasoResultado NoDisponible(string codigo, string? tipoPropuesto = null) =>
        new(CargaDocumentosOcrEstado.NoDisponible, tipoPropuesto, Mensaje: codigo);

    private static OcrPasoResultado Resultado(string estado, VeredictoOcrArchivo veredicto) =>
        estado == CargaDocumentosOcrEstado.Ok
            ? new OcrPasoResultado(
                estado, Ok: veredicto.Status == VeredictoOcrEstado.Verified,
                DataJson: new JsonObject { [VeredictoOcrArchivo.Propiedad] = veredicto.ToJson() }.ToJsonString(), Mensaje: veredicto.Codigo)
            : new OcrPasoResultado(estado, Mensaje: veredicto.Codigo);
}

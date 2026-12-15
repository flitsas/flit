using Flit.Tramites.Application.Ocr;
using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>Lo que el paso de OCR recibe de un archivo ya descifrado.</summary>
/// <param name="Contenido">Bytes en claro del archivo (≤ 20 MB). No se guardan ni se registran.</param>
/// <param name="TipoPorNombre">Tipo que propuso el nombre; <c>null</c> = el OCR puede proponerlo (HU 3.2).</param>
/// <param name="Presupuesto">Tiempo máximo del OCR de este archivo, menor que el timeout del ítem del worker: si el proveedor no
/// responde dentro de él, el archivo sigue como «OCR no disponible» en vez de agotar el ítem. <c>null</c> = el del paso.</param>
public sealed record OcrPasoEntrada(
    CargaDocumentosBatch Lote,
    CargaDocumentosFile Archivo,
    ReadOnlyMemory<byte> Contenido,
    TramiteContextoLote? Tramite,
    string? TipoPorNombre,
    TimeSpan? Presupuesto = null);

/// <summary>Resultado del paso de OCR de un archivo.</summary>
/// <param name="OcrState">Uno de <see cref="CargaDocumentosOcrEstado"/>.</param>
/// <param name="TipoPropuesto">Tipo que reconoció el OCR (solo se usa si el nombre no dijo el tipo).</param>
public sealed record OcrPasoResultado(
    string OcrState, string? TipoPropuesto = null, bool? Ok = null, string? DataJson = null, string? Mensaje = null);

/// <summary>
/// Épica #14676 (HU #15001) — PUNTO DE EXTENSIÓN del OCR en el worker. El análisis (HU 3.1) llama a este paso con el contenido
/// del archivo; la HU 3.2 lo implementa con <c>IDocumentOcrAnalyzer</c> / <c>IDocumentBatchClassifier</c>, el cruce de placa y VIN,
/// la tolerancia a fallos y el consumo de IA. Una implementación NO debe lanzar por un fallo del proveedor: devuelve
/// <see cref="CargaDocumentosOcrEstado.NoDisponible"/> y el archivo sigue (el OCR nunca frena el lote).
/// </summary>
public interface ICargaDocumentosOcrPaso
{
    Task<OcrPasoResultado> EjecutarAsync(OcrPasoEntrada entrada, CancellationToken ct = default);
}

/// <summary>
/// Implementación de la HU 3.1: no llama a ningún proveedor. Con el interruptor apagado al crear el lote →
/// <c>omitido_interruptor</c>; con tipo conocido sin prompt de OCR → <c>sin_prompt</c>; en cualquier otro caso →
/// <c>no_disponible</c> («se carga sin validar»), hasta que la HU 3.2 la reemplace.
/// </summary>
public sealed class SinOcrCargaDocumentosPaso : ICargaDocumentosOcrPaso
{
    public const string MensajePendiente = "ocr_no_implementado";

    public Task<OcrPasoResultado> EjecutarAsync(OcrPasoEntrada entrada, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entrada);
        if (!entrada.Lote.OcrApplied)
            return Task.FromResult(new OcrPasoResultado(CargaDocumentosOcrEstado.OmitidoInterruptor));

        if (entrada.TipoPorNombre is { } tipo && !DocumentOcrPrompts.IsSupported(tipo))
            return Task.FromResult(new OcrPasoResultado(CargaDocumentosOcrEstado.SinPrompt));

        return Task.FromResult(new OcrPasoResultado(CargaDocumentosOcrEstado.NoDisponible, Mensaje: MensajePendiente));
    }
}

namespace Flit.Tramites.Application.Storage;

/// <summary>
/// Valor vigente de la configuración global de la carga masiva de documentos (Épica #14676, HU #15009): si cada archivo se lee con OCR
/// y el tamaño máximo del zip en MB. Es de solo lectura para quien carga; solo el Super Admin lo cambia, en Plataforma.
/// </summary>
public sealed record CargaDocumentosOcrConfig(bool OcrEnabled, int MaxZipMb)
{
    /// <summary>Instalación sin valor guardado.</summary>
    public const int DefaultMaxZipMb = 200;

    public static CargaDocumentosOcrConfig Default { get; } = new(true, DefaultMaxZipMb);

    public long MaxZipBytes => MaxZipMb * 1024L * 1024L;
}

/// <summary>
/// Lectura del interruptor de OCR y del límite de zip con una caché corta (15 s): el cambio del Super Admin se nota en menos de ese
/// tiempo. Apagado, la carga masiva guarda los archivos sin OCR; el OCR dentro del trámite no se toca.
/// </summary>
public interface ICargaDocumentosOcrSwitch
{
    Task<CargaDocumentosOcrConfig> GetAsync(CancellationToken cancellationToken = default);
}

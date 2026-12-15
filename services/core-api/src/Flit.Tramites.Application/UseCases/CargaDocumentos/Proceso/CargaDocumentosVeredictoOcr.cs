using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>Catálogo del veredicto que viaja al adjunto (ADR-0085): el mismo de <c>UploadAttachmentInput.OcrStatus</c>.</summary>
public static class VeredictoOcrEstado
{
    public const string Verified = "verified";
    public const string Rejected = "rejected";
    public const string Skipped = "skipped";
}

/// <summary>
/// Códigos del veredicto en la carga masiva. Son más finos que el motivo del adjunto (catálogo cerrado de ADR-0085) porque la
/// revisión necesita decir «placa no coincide», «OCR apagado» o «varios documentos»; <see cref="VeredictoOcrArchivo.Reason"/> es la
/// proyección al catálogo del adjunto.
/// </summary>
public static class VeredictoOcrCodigo
{
    public const string Ok = "ok";
    public const string PlacaNoCoincide = "placa_no_coincide";
    public const string VinNoCoincide = "vin_no_coincide";
    public const string TipoInvalido = "tipo_invalido";
    public const string NoConfirmado = "no_confirmado";
    public const string TipoNoReconocido = "tipo_no_reconocido";
    public const string VariosDocumentos = "varios_documentos";
    public const string OcrApagado = "ocr_apagado";
    public const string SinOcr = "sin_ocr";
    public const string SinTramite = "sin_tramite";
    public const string AnalisisFallido = "analisis_fallido";
    public const string ExcedeTamano = "excede_tamano";
    public const string Ilegible = "ilegible";
}

/// <summary>
/// Épica #14676 (HU #15002) — veredicto OCR de un archivo del lote, listo para que la confirmación (HU 3.4) lo pase a
/// <c>UploadAttachmentInput(OcrStatus, OcrReason)</c>.
/// </summary>
/// <param name="Status"><see cref="VeredictoOcrEstado"/> (verified/rejected/skipped).</param>
/// <param name="Reason">Motivo del catálogo del adjunto (vin_mismatch, tipo_invalido, no_confirmado, ilegible, excede_tamano,
/// analisis_fallido) o <c>null</c>. Nunca texto libre ni datos del documento.</param>
/// <param name="Codigo"><see cref="VeredictoOcrCodigo"/>: lo que la revisión muestra.</param>
/// <param name="Mensaje">Texto para el usuario (puede nombrar el VIN o la placa del documento: vive en <c>ocr_data</c>/<c>ocr_message</c>, que la purga anula; nunca va al adjunto ni a logs).</param>
/// <param name="Desmarcar"><c>true</c> ⇒ el ítem queda desmarcado por defecto por culpa del OCR (no coincide, varios documentos).</param>
public sealed record VeredictoOcrArchivo(string Status, string? Reason, string Codigo, string? Mensaje = null, bool Desmarcar = false)
{
    /// <summary>Propiedad del JSON de <c>ocr_data</c> donde se guarda el veredicto de un archivo con estado <c>ok</c>.</summary>
    public const string Propiedad = "_veredicto";

    private static readonly HashSet<string> Motivos = new(StringComparer.Ordinal)
    {
        "vin_mismatch", "tipo_invalido", "no_confirmado", "ilegible", "excede_tamano", "analisis_fallido",
    };

    /// <summary>Veredicto «OCR no disponible»/«omitido»: <c>skipped</c> con el motivo del catálogo cuando existe.</summary>
    public static VeredictoOcrArchivo Omitido(string codigo) =>
        new(VeredictoOcrEstado.Skipped, Motivos.Contains(codigo) ? codigo : null, codigo, Texto(codigo));

    /// <summary>Texto de negocio de un código sin datos del documento.</summary>
    public static string? Texto(string? codigo) => codigo switch
    {
        VeredictoOcrCodigo.OcrApagado => "OCR apagado.",
        VeredictoOcrCodigo.SinOcr => "Sin OCR para este tipo de documento.",
        VeredictoOcrCodigo.SinTramite => "Sin trámite asignado: no se cruzó con el vehículo.",
        VeredictoOcrCodigo.AnalisisFallido => "OCR no disponible.",
        VeredictoOcrCodigo.ExcedeTamano => "Es muy pesado para leerlo con OCR; se carga sin lectura automática.",
        VeredictoOcrCodigo.Ilegible => "No se pudo leer con OCR; se carga sin lectura automática.",
        VeredictoOcrCodigo.TipoNoReconocido => "No se reconoció el tipo de documento.",
        VeredictoOcrCodigo.VariosDocumentos => "Parece traer varios documentos.",
        VeredictoOcrCodigo.PlacaNoCoincide => "La placa del documento no coincide con la del trámite.",
        VeredictoOcrCodigo.VinNoCoincide => "El VIN del documento no coincide con el del trámite.",
        VeredictoOcrCodigo.TipoInvalido => "El documento no es del tipo esperado.",
        VeredictoOcrCodigo.NoConfirmado => "El análisis no confirmó el documento.",
        _ => null,
    };

    /// <summary>El JSON que se guarda dentro de <c>ocr_data</c>.</summary>
    internal JsonObject ToJson() => new()
    {
        ["status"] = Status,
        ["reason"] = Reason,
        ["codigo"] = Codigo,
        ["mensaje"] = Mensaje,
        ["desmarcar"] = Desmarcar,
    };

    /// <summary>
    /// Lee el veredicto de un archivo ya analizado a partir de lo que dejó el paso de OCR (<c>ocr_state</c>, <c>ocr_data</c>,
    /// <c>ocr_message</c>). Sin veredicto guardado (lote analizado antes de la HU 3.2) devuelve «OCR no disponible».
    /// </summary>
    public static VeredictoOcrArchivo Leer(string ocrState, string? ocrData, string? ocrMessage)
    {
        switch (ocrState)
        {
            case CargaDocumentosOcrEstado.OmitidoInterruptor:
                return Omitido(VeredictoOcrCodigo.OcrApagado);
            case CargaDocumentosOcrEstado.SinPrompt:
                return Omitido(VeredictoOcrCodigo.SinOcr);
            case CargaDocumentosOcrEstado.Ok:
                if (TryLeerGuardado(ocrData, out var guardado))
                    return guardado;
                return Omitido(VeredictoOcrCodigo.AnalisisFallido);
            default:
                return Omitido(string.IsNullOrWhiteSpace(ocrMessage) ? VeredictoOcrCodigo.AnalisisFallido : ocrMessage!.Trim());
        }
    }

    /// <summary>Veredicto de un archivo del lote (ver <see cref="Leer(string, string?, string?)"/>).</summary>
    public static VeredictoOcrArchivo Leer(CargaDocumentosFile archivo)
    {
        ArgumentNullException.ThrowIfNull(archivo);
        return Leer(archivo.OcrState, archivo.OcrData, archivo.OcrMessage);
    }

    private static bool TryLeerGuardado(string? ocrData, out VeredictoOcrArchivo veredicto)
    {
        veredicto = null!;
        if (string.IsNullOrWhiteSpace(ocrData))
            return false;
        try
        {
            if (JsonNode.Parse(ocrData) is not JsonObject raiz || raiz[Propiedad] is not JsonObject v)
                return false;
            var status = v["status"]?.GetValue<string>();
            var codigo = v["codigo"]?.GetValue<string>();
            if (status is not (VeredictoOcrEstado.Verified or VeredictoOcrEstado.Rejected or VeredictoOcrEstado.Skipped) || codigo is null)
                return false;
            veredicto = new VeredictoOcrArchivo(
                status, v["reason"]?.GetValue<string>(), codigo, v["mensaje"]?.GetValue<string>(), v["desmarcar"]?.GetValue<bool>() ?? false);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }
}

/// <summary>
/// Épica #14676 (HU #15002) — comparación PLACA + VIN del documento contra el trámite. Lógica propia de la carga masiva: no toca la
/// validación del OCR dentro del trámite (<c>evaluateOcr</c> del frontend); la replica en servidor para canales sin pantalla de
/// revisión. Un dato ausente en el documento no rechaza (igual que el VIN ausente en el trámite).
/// </summary>
public static class CargaDocumentosEvaluadorOcr
{
    private static readonly char[] Separadores = [',', ';', '/', '\n'];

    /// <summary>VIN o placa sin separadores ni mayúsculas: solo alfanuméricos en mayúscula.</summary>
    public static string Normalizar(string? valor) =>
        new([.. (valor ?? string.Empty).Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant)]);

    /// <param name="data">JSON del prompt del tipo (el mismo del cargue campo a campo).</param>
    /// <param name="placaTramite">Placa del trámite; <c>null</c> = sin dato, no se compara.</param>
    /// <param name="vinTramite">VIN del trámite; <c>null</c> = sin dato, no se compara.</param>
    public static VeredictoOcrArchivo Evaluar(JsonObject data, string? placaTramite, string? vinTramite)
    {
        ArgumentNullException.ThrowIfNull(data);

        var validez = Booleano(data, "es_factura_valida") ?? Booleano(data, "es_valido");
        if (validez == false)
            return Rechazado("tipo_invalido", VeredictoOcrCodigo.TipoInvalido, VeredictoOcrArchivo.Texto(VeredictoOcrCodigo.TipoInvalido));

        var docPlaca = Texto(data, "vehiculo_placa") is { Length: > 0 } p ? p : Texto(data, "placa");
        var placa = Normalizar(placaTramite);
        var placasDoc = Partir(docPlaca);
        if (placa.Length > 0 && placasDoc.Count > 0 && !placasDoc.Contains(placa))
            return Rechazado(
                VeredictoOcrCodigo.NoConfirmado, VeredictoOcrCodigo.PlacaNoCoincide,
                $"La placa del documento es {Resumir(docPlaca)}, no {placa}.");

        var docVin = Texto(data, "vehiculo_vin") is { Length: > 0 } v ? v : Texto(data, "vehiculo_chasis");
        var vin = Normalizar(vinTramite);
        var vinsDoc = Partir(docVin);
        if (vin.Length > 0 && vinsDoc.Count > 0 && !vinsDoc.Contains(vin))
            return Rechazado(
                "vin_mismatch", VeredictoOcrCodigo.VinNoCoincide, $"El VIN del documento es {Resumir(docVin)}, no {vin}.");

        // Un PDF con más páginas de las que ocupa el documento reconocido trae varios documentos: gana el de mayor confianza.
        if (TraeVariosDocumentos(data))
            return new VeredictoOcrArchivo(
                VeredictoOcrEstado.Verified, null, VeredictoOcrCodigo.VariosDocumentos,
                VeredictoOcrArchivo.Texto(VeredictoOcrCodigo.VariosDocumentos), Desmarcar: true);

        return new VeredictoOcrArchivo(VeredictoOcrEstado.Verified, null, VeredictoOcrCodigo.Ok);
    }

    /// <summary>El análisis reporta menos páginas del documento que páginas tiene el archivo.</summary>
    public static bool TraeVariosDocumentos(JsonObject data)
    {
        if (data["total_paginas"] is not JsonValue tp || !tp.TryGetValue<int>(out var total) || total <= 1)
            return false;
        return data["paginas_documento"] is JsonArray pags && pags.Count > 0 && pags.Count < total;
    }

    private static VeredictoOcrArchivo Rechazado(string motivo, string codigo, string? mensaje) =>
        new(VeredictoOcrEstado.Rejected, motivo, codigo, mensaje, Desmarcar: true);

    private static bool? Booleano(JsonObject data, string campo) =>
        data[campo] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    private static string Texto(JsonObject data, string campo) =>
        data[campo] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : string.Empty;

    /// <summary>Un documento puede amparar varios vehículos (declaración de importación): el cruce es por pertenencia.</summary>
    private static HashSet<string> Partir(string valor) =>
        [.. valor.Split(Separadores, StringSplitOptions.RemoveEmptyEntries).Select(Normalizar).Where(s => s.Length > 0)];

    /// <summary>Resume una lista larga («A, B y 48 más»): el mensaje debe seguir siendo legible.</summary>
    private static string Resumir(string valor)
    {
        var partes = valor.Split(Separadores, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return partes.Length <= 2 ? valor : $"{string.Join(", ", partes.Take(2))} y {partes.Length - 2} más";
    }
}

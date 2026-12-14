namespace Flit.Tramites.Domain.Entities.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #15001) — códigos cerrados con los que el worker de análisis deja el motivo de un archivo en
/// <c>carga_documentos_files.error_code</c>. Un archivo con motivo NO queda marcado por defecto (opción C); si el análisis falló
/// de verdad, además <c>analysis_status = 'error'</c>. Sin datos personales: son códigos, el texto lo pone la revisión (HU 3.3).
/// </summary>
public static class CargaDocumentosMotivos
{
    /// <summary>El archivo no trae un tipo reconocible (nombre, y OCR cuando se active): «sin asignar», elige el usuario.</summary>
    public const string SinTipo = "sin_tipo";

    /// <summary>El archivo no tiene trámite y no vino de una carpeta (nada que cruzar): solo se asigna a uno seleccionado.</summary>
    public const string SinTramite = "sin_tramite";

    /// <summary>La carpeta del zip no corresponde a un trámite seleccionado.</summary>
    public const string CarpetaNoSeleccionada = "carpeta_no_seleccionada";

    /// <summary>El tipo no figura entre los faltantes del trámite.</summary>
    public const string TramiteNoNecesita = "tramite_no_necesita";

    /// <summary>El trámite ya tiene ese tipo (opción C): desmarcado, se reemplaza solo con marca explícita (HU 3.5).</summary>
    public const string YaCargado = "ya_cargado";

    /// <summary>El tipo lo cargó antes el cliente externo (FLITO): «gana quien carga primero», nunca se reemplaza.</summary>
    public const string YaCargadoFlito = "ya_cargado_flito";

    /// <summary>Documento de prenda en un trámite sin decisión de prenda vigente (se perdería en el siguiente guardado, Bug #13240).</summary>
    public const string PrendaSinDecision = "prenda_sin_decision";

    /// <summary>El trámite ya no admite cambios (estado, o bloqueo a nivel de trámite).</summary>
    public const string EstadoNoEditable = "estado_no_editable";

    /// <summary>El tipo es un faltante del trámite pero no se puede cargar en lote (acreedor, entidad…).</summary>
    public const string TipoNoCargable = "tipo_no_cargable";

    /// <summary>El trámite del conjunto del lote ya no existe.</summary>
    public const string TramiteNoDisponible = "tramite_no_disponible";

    // ── Desmarcado por defecto por el veredicto OCR (HU #15003 + #15002): el archivo sigue siendo marcable ───────────

    /// <summary>La placa o el VIN del documento no coinciden con los del trámite.</summary>
    public const string OcrNoCoincide = "ocr_no_coincide";

    /// <summary>El OCR dice que el documento no es del tipo esperado.</summary>
    public const string OcrTipoInvalido = "ocr_tipo_invalido";

    /// <summary>El PDF parece traer varios documentos.</summary>
    public const string OcrVariosDocumentos = "ocr_varios_documentos";

    // ── Lote «licencias_ot» (ADR-0100 adenda): motivos propios de la Licencia de Tránsito ───────────────────────────

    /// <summary>El OCR leyó la placa o el VIN de OTRO vehículo: desmarcado, la persona decide.</summary>
    public const string OtroVehiculo = "otro_vehiculo";

    /// <summary>El OCR dice que el documento no parece una Licencia de Tránsito: desmarcado.</summary>
    public const string NoEsLicencia = "no_es_licencia";

    /// <summary>Dos o más archivos del lote para el mismo trámite: ninguno marcado hasta que la persona elige uno.</summary>
    public const string Repetida = "repetida";

    /// <summary>Al confirmar, el trámite ya no está Entregado ni Aprobado.</summary>
    public const string EstadoInvalido = "estado_invalido";

    /// <summary>Al confirmar, el organismo opera con Quipux (solo lectura).</summary>
    public const string QuipuxSoloLectura = "quipux_solo_lectura";

    // ── Errores del archivo (analysis_status = 'error') ──────────────────────────────────────────────────────────────

    /// <summary>El archivo no se pudo descifrar o su contenido no es el formato que declaró: dañado.</summary>
    public const string ArchivoCorrupto = "archivo_corrupto";

    /// <summary>El objeto temporal ya no está en el almacenamiento.</summary>
    public const string ArchivoNoEncontrado = "archivo_no_encontrado";

    /// <summary>Fallo técnico (almacenamiento, base, tiempo agotado) tras los intentos permitidos.</summary>
    public const string ErrorTecnico = "error_tecnico";

    // ── Confirmación (HU #15004): motivo con el que un archivo queda sin cargar en confirm_reason_code ──────────────

    /// <summary>La persona lo desmarcó en la revisión: no se adjunta y así figura en el resultado.</summary>
    public const string DesmarcadoPorUsuario = "desmarcado_por_usuario";

    /// <summary>El almacenamiento (o la base) falló al adjuntar tras los intentos permitidos; el archivo temporal sigue ahí.</summary>
    public const string ErrorAlmacenamiento = "error_almacenamiento";

    /// <summary>
    /// Motivos de un archivo <c>fallido</c> que el reintento manual puede volver a intentar: fallos técnicos que pueden no repetirse.
    /// El resto (ya cargado, prenda, estado no editable, archivo corrupto o ausente…) no cambia por repetir el intento.
    /// </summary>
    public static bool EsReintentable(string? codigo) => codigo is ErrorAlmacenamiento or ErrorTecnico;

    /// <summary>Motivos que son error del archivo (el resto son clasificaciones de un archivo bien analizado).</summary>
    public static bool EsError(string? codigo) =>
        codigo is ArchivoCorrupto or ArchivoNoEncontrado or ErrorTecnico;
}

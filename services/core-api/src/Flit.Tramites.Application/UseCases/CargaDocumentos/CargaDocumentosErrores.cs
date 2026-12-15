namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Error de negocio con código estable (<c>error</c> del ProblemDetails) y texto para la persona usuaria.</summary>
/// <param name="Codigo">Código estable (ADR-0100 §5).</param>
/// <param name="Mensaje">Texto de negocio, sin datos personales ni detalle técnico.</param>
/// <param name="LoteActivoId">Solo en <see cref="CargaDocumentosErrores.LoteActivo"/>: el lote que ocupa el cupo del principal.</param>
public sealed record CargaDocumentosError(string Codigo, string Mensaje, Guid? LoteActivoId = null);

/// <summary>Códigos y textos de la recepción del lote (HU #14997).</summary>
public static class CargaDocumentosErrores
{
    public const string CanalNoRegistrado = "canal_no_registrado";
    public const string CompaniaRequerida = "compania_requerida";
    public const string SeleccionVacia = "seleccion_vacia";
    public const string OrigenInvalido = "origen_invalido";
    public const string ConfirmacionInvalida = "confirmacion_invalida";
    public const string ConfirmacionAutomaticaNoHabilitada = "confirmacion_automatica_no_habilitada";
    public const string ExcedeTopeTramites = "excede_tope_tramites";
    public const string SinTramitesElegibles = "sin_tramites_elegibles";
    public const string LoteActivo = "lote_activo";
    public const string IdempotenciaConflicto = "idempotencia_conflicto";
    public const string ClaveIdempotenciaInvalida = "clave_idempotencia_invalida";

    public const string LoteNoEncontrado = "lote_no_encontrado";
    public const string LoteNoAdmiteArchivos = "lote_no_admite_archivos";
    public const string ArchivoVacio = "archivo_vacio";
    public const string ArchivoMuyGrande = "archivo_muy_grande";
    public const string FormatoNoAdmitido = "formato_no_admitido";
    public const string TramiteNoSeleccionado = "tramite_no_seleccionado";
    public const string ExcedeTopeArchivos = "excede_tope_archivos";
    public const string ExcedeTopeTotal = "excede_tope_total";
    public const string ZipInvalido = "zip_invalido";
    public const string ZipDemasiadoGrande = "zip_excede_descomprimido";
    public const string RutaInsegura = "ruta_insegura";
    public const string ZipAnidado = "zip_anidado";
    public const string ArchivoRequerido = "archivo_requerido";
    public const string LoteSinArchivos = "lote_sin_archivos";
    public const string LoteNoCancelable = "lote_no_cancelable";

    // HU #15003 · revisión del lote.
    public const string LoteNoListo = "lote_no_listo";
    public const string LoteExpirado = "lote_expirado";

    /// <summary>HU #15006: el resultado solo existe con el lote terminado (<c>completado</c> / <c>completado_parcial</c>).</summary>
    public const string ResultadoNoDisponible = "resultado_no_disponible";
    /// <summary>Ruta «ver archivo»: el temporal ya no existe (lote cargado, cancelado, vencido, purgado o contenido dañado). HTTP 410.</summary>
    public const string ArchivoNoDisponible = "archivo_no_disponible";

    /// <summary>Ruta «ver archivo»: el tipo del archivo no se puede mostrar en línea (solo PDF, JPG, PNG y WEBP). HTTP 415.</summary>
    public const string ArchivoTipoNoVisible = "archivo_tipo_no_visible";
    /// <summary>Ruta «ver archivo»: demasiadas aperturas simultáneas (por persona o del servicio). HTTP 429.</summary>
    public const string DemasiadasAperturas = "demasiadas_aperturas";

    public const string DecisionesVacias = "decisiones_vacias";
    public const string DecisionArchivoInvalido = "decision_archivo_invalido";
    public const string DecisionTipoInvalido = "decision_tipo_invalido";
    public const string DecisionTramiteInvalido = "decision_tramite_invalido";
    public const string DecisionNoMarcable = "decision_no_marcable";
    public const string DecisionNoReemplazable = "decision_no_reemplazable";

    // HU #15004 · confirmación del lote.
    public const string SinDocumentosMarcados = "sin_documentos_marcados";
    public const string LoteNoReintentable = "lote_no_reintentable";
    public const string MensajeLoteNoReintentable = "Esta carga no tiene documentos para reintentar.";

    public const string MensajeSeleccionVacia = "Selecciona al menos un trámite.";
    public const string MensajeNoEncontrado = "No encontramos este trámite entre los seleccionados.";
    public const string MensajeCompaniaRequerida = "Elige primero la compañía con la que vas a trabajar.";
    public const string MensajeLoteNoEncontrado = "No encontramos esta carga.";
    public const string MensajeLoteActivo = "Ya tienes una carga en proceso. Termínala o cancélala para iniciar otra.";
    public const string MensajeIdempotencia = "Esta clave ya se usó con otro contenido.";
    public const string MensajeNoAdmiteArchivos = "Esta carga ya está en proceso y no admite más archivos.";
    public const string MensajeLoteSinArchivos = "Agrega al menos un documento.";
    public const string MensajeVacio = "El archivo está vacío.";
    public const string MensajeFormato = "Formato no admitido. Usa PDF, JPG, PNG o WEBP.";
    public const string MensajeFormatoZip = "En esta carga sube el comprimido (.zip) con la plantilla.";
    public const string MensajeZipDanado = "No se pudo abrir el comprimido: puede estar dañado o tener contraseña.";
    public const string MensajeZipAnidado = "Los zip dentro de zip no se procesan.";
    public const string MensajeRutaInsegura = "La ruta del archivo dentro del comprimido no es válida.";
    public const string MensajeConfirmacionAutomatica = "La confirmación automática todavía no está habilitada.";
    public const string MensajeNoCancelable = "Esta carga ya no se puede cancelar.";
    public const string MensajeLoteNoListo = "La revisión todavía no está lista.";
    public const string MensajeResultadoNoDisponible = "El resultado todavía no está disponible.";
    public const string MensajeLoteExpirado = "Esta carga venció. Vuelve a subir los documentos.";
    public const string MensajeArchivoNoDisponible = "Este documento ya no está disponible para verlo. Vuelve a subirlo si lo necesitas.";
    public const string MensajeArchivoTipoNoVisible = "Este tipo de documento no se puede mostrar. Usa PDF, JPG, PNG o WEBP.";
    public const string MensajeDemasiadasAperturas = "Estás abriendo muchos archivos a la vez. Espera un momento.";
    public const string MensajeDecisionesVacias = "No hay decisiones que guardar.";
    public const string MensajeDecisionArchivo = "Este documento no es de la carga.";
    public const string MensajeDecisionTipo = "Este tipo de documento no se puede elegir para este trámite.";
    public const string MensajeDecisionTramite = "Este trámite no está entre los seleccionados.";
    public const string MensajeDecisionNoMarcable = "Este documento no se puede marcar para cargar.";
    public const string MensajeDecisionNoReemplazable = "Este documento no se puede reemplazar.";
    public const string MensajeSinDocumentosMarcados = "No hay documentos marcados para cargar. Marca al menos uno.";
    public const string MensajeCanal = "El canal de origen no está registrado.";

    public static string MensajeTopeTramites(int pedidos, int tope) =>
        $"Puedes cargar hasta {tope} trámites a la vez. Quita {Math.Max(1, pedidos - tope)} de la selección.";

    public static string MensajeArchivoGrande(long maxBytes) =>
        $"Supera el máximo de {maxBytes / (1024 * 1024)} MB por archivo.";

    public static string MensajeZipGrande(int maxMb) =>
        $"Supera el máximo de {maxMb} MB para el comprimido.";

    public static string MensajeTopeArchivos(int tope) => $"La carga admite hasta {tope} archivos.";

    public static string MensajeTopeTotal(int topeMb) => $"La carga admite hasta {topeMb} MB en total.";

    public static string MensajeZipDescomprimido(int topeMb) =>
        $"El contenido del comprimido supera los {topeMb} MB permitidos por carga.";
}

namespace Flit.Tramites.Domain.Entities.CargaDocumentos;

/// <summary>Estados del lote (<c>carga_documentos_batches.status</c>, CHECK <c>ck_cd_batches_status</c> del DDL 217).</summary>
public static class CargaDocumentosLoteEstado
{
    /// <summary>Estado inicial: el lote admite archivos. (No existe «recibido»: el CHECK del DDL 217 no lo admite.)</summary>
    public const string Subiendo = "subiendo";
    public const string EnCola = "en_cola";
    public const string Analizando = "analizando";
    public const string ListoRevision = "listo_revision";
    public const string Confirmando = "confirmando";
    public const string Completado = "completado";
    public const string CompletadoParcial = "completado_parcial";
    public const string Fallido = "fallido";
    public const string Cancelado = "cancelado";
    public const string Expirado = "expirado";

    /// <summary>Estados que ocupan el «un lote activo por principal» (<c>uq_cd_batches_active_per_principal</c>).</summary>
    public static readonly IReadOnlySet<string> Activos = new HashSet<string>(StringComparer.Ordinal)
    {
        Subiendo, EnCola, Analizando, ListoRevision, Confirmando,
    };
}

/// <summary>Modo de entrada del lote (<c>origin</c>).</summary>
public static class CargaDocumentosOrigen
{
    public const string PorTramite = "por_tramite";
    public const string Zip = "zip";

    public static bool EsValido(string? valor) => valor is PorTramite or Zip;
}

/// <summary>Modo de confirmación (<c>confirmation_mode</c>). Hoy solo <see cref="Manual"/> está activo.</summary>
public static class CargaDocumentosConfirmacion
{
    public const string Manual = "manual";
    public const string AutomaticaPorRegla = "automatica_por_regla";
}

/// <summary>Estado de análisis de un archivo (<c>analysis_status</c>).</summary>
public static class CargaDocumentosAnalisisEstado
{
    public const string Pendiente = "pendiente";
    public const string Analizando = "analizando";
    public const string Analizado = "analizado";
    public const string Error = "error";
}

/// <summary>Estado OCR de un archivo (<c>ocr_state</c>).</summary>
public static class CargaDocumentosOcrEstado
{
    public const string Ok = "ok";
    public const string NoDisponible = "no_disponible";
    public const string OmitidoInterruptor = "omitido_interruptor";
    public const string SinPrompt = "sin_prompt";
}

/// <summary>Resultado de confirmar un archivo (<c>confirm_status</c>).</summary>
public static class CargaDocumentosConfirmEstado
{
    public const string Pendiente = "pendiente";
    public const string Adjuntado = "adjuntado";
    public const string Omitido = "omitido";
    public const string Fallido = "fallido";
    public const string Descartado = "descartado";
}

/// <summary>Eventos de la auditoría append-only (<c>carga_documentos_audit.event</c>).</summary>
public static class CargaDocumentosAuditEvento
{
    public const string LoteCreado = "lote_creado";
    public const string AnalisisListo = "analisis_listo";
    public const string LoteConfirmado = "lote_confirmado";
    public const string LoteFinalizado = "lote_finalizado";
    public const string LoteCancelado = "lote_cancelado";
    public const string LotePurgado = "lote_purgado";
    public const string InterruptorOcrApagado = "interruptor_ocr_apagado";
    public const string IdempotenciaRepetida = "idempotencia_repetida";

    /// <summary>Una persona abrió (vio) un archivo temporal del lote en la revisión (Habeas Data). Detalle: solo el id del archivo.</summary>
    public const string ArchivoAbierto = "archivo_abierto";
}

/// <summary>Tipo de lote (<c>carga_documentos_batches.kind</c>, DDL 220).</summary>
public static class CargaDocumentosTipoLote
{
    /// <summary>Carga masiva de documentos de la compañía (ADR-0100). Valor por defecto: los lotes existentes no cambian.</summary>
    public const string Documentos = "documentos";

    /// <summary>Licencias de Tránsito (<c>licencia_transito</c>) que el OT adjunta a trámites Entregados o Aprobados.</summary>
    public const string LicenciasOt = "licencias_ot";

    public static bool EsValido(string? valor) => valor is Documentos or LicenciasOt;
}

/// <summary>Cómo se asignó un archivo de un lote <c>licencias_ot</c> a su trámite (<c>carga_documentos_files.assign_source</c>).</summary>
public static class CargaDocumentosAsignacion
{
    public const string NombreId = "nombre_id";
    public const string NombrePlaca = "nombre_placa";
    public const string NombreVin = "nombre_vin";
    public const string OcrPlaca = "ocr_placa";
    public const string OcrVin = "ocr_vin";

    /// <summary>La persona eligió el trámite en la revisión (no se guarda en la columna: se deduce de <c>decision_instance_id</c>).</summary>
    public const string Manual = "manual";

    /// <summary>Fila subida directamente a un trámite (instanceId en la subida).</summary>
    public const string Fila = "fila";

    public const string Ninguno = "ninguno";
}

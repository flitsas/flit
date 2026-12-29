using System.Text.Json;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.Tracking;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ExternalSync;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Contrato congelado consumido por el frontend (Slice 3 — adjuntos).
/// </summary>
public sealed record AttachmentDto(
    Guid Id,
    string Tipo,
    string Filename,
    string Mimetype,
    long SizeBytes,
    string Sha256,
    string Source,
    DateTimeOffset UploadedAt,
    string? Provider = null,
    /// <summary>True si hay auditoría de firma digital vigente para este adjunto (impronta manual).</summary>
    bool DigitallySigned = false,
    /// <summary>
    /// Bug #14559 (ADR-0085) — veredicto OCR declarado por el cliente al registrar (<c>verified</c>/<c>rejected</c>/<c>skipped</c>)
    /// o null. Informativo: no es compuerta de avance, envío al OT ni validación.
    /// </summary>
    string? OcrStatus = null,
    /// <summary>Bug #14559 (ADR-0085) — código cerrado del motivo (solo con <c>rejected</c>/<c>skipped</c>) o null.</summary>
    string? OcrReason = null,
    /// <summary>
    /// Bug #14604 — versión anterior de un documento que la carga administrativa (o la revocatoria) dejó como histórica: se
    /// muestra y se descarga, pero ya no es el documento vigente del tipo.
    /// </summary>
    bool IsHistorico = false);

public sealed record AttachmentsResponse(IReadOnlyList<AttachmentDto> Attachments);

/// <summary>Metadatos del archivo subido (el endpoint los extrae del <c>IFormFile</c>).</summary>
public sealed record UploadAttachmentInput(
    string Tipo,
    string Filename,
    string Mimetype,
    long SizeBytes,
    Stream Content,
    /// <summary>
    /// Proveedor externo opcional (p. ej. <c>kyverum</c>). Las cargas del gestor lo dejan null.
    /// </summary>
    string? Provider = null,
    /// <summary>
    /// HU #15007 (Épica #14676, ADR-0100) — veredicto OCR opcional, SOLO para el camino interno del lote. Con ambos
    /// null no cambia nada. Los endpoints públicos no los mapean desde el cliente.
    /// </summary>
    string? OcrStatus = null,
    string? OcrReason = null,
    /// <summary>
    /// HU #15250 — carga de un Super Admin: no puede reemplazar sin motivo (<see cref="AttachmentRules.MotivoRequerido"/>).
    /// HU #15251 — y lo que adjunte sin reemplazar queda protegido (<c>IsSuperAdminUpload</c>).
    /// </summary>
    bool ExigeMotivoParaReemplazar = false);

/// <summary>Reglas de validación de adjuntos (compartidas con el contrato del front).</summary>
public static class AttachmentRules
{
    public const long MaxSizeBytes = 20L * 1024 * 1024; // 20 MB

    /// <summary>HU #15250 — el Super Admin intentó reemplazar o eliminar un documento sin motivo.</summary>
    public const string MotivoRequerido = "motivo_requerido";

    /// <summary>
    /// HU #15251 — el documento vigente de ese tipo lo puso el Super Admin: ni el gestor (salvo al subsanar), ni el
    /// portal, ni la licencia de tránsito lo pisan ni le agregan otro al lado.
    /// </summary>
    public const string ProtegidoSuperAdmin = "documento_de_super_admin";

    /// <summary>
    /// HU #15251 — ¿una carga de <paramref name="tipo"/> chocaría con el documento del Super Admin? Los tipos «bolsa»
    /// (<see cref="TiposMultiples"/>) solo agregan, así que no chocan.
    /// </summary>
    public static bool BloqueadoPorSuperAdmin(IEnumerable<ProcedureInstanceAttachment> adjuntos, string tipo) =>
        ReemplazaAlSubir(tipo) && adjuntos.TieneDocumentoDeSuperAdmin(tipo);

    /// <summary>HU #15251 — motivo con el que queda en versiones lo que el gestor reemplaza al subsanar.</summary>
    internal const string MotivoReemplazoEnSubsanacion = "El gestor lo reemplazó al subsanar el trámite.";

    /// <summary>
    /// HU #15251 — ¿puede el gestor, por el asistente, subir <paramref name="tipo"/>? El documento del Super Admin lo
    /// protege salvo en subsanación: ahí el gestor corrige y el anterior pasa al almacén de versiones. Solo para las
    /// cargas del gestor; portal, lotes de integración y licencia de tránsito usan <see cref="BloqueadoPorSuperAdmin"/>.
    /// </summary>
    internal static bool GestorBloqueadoPorSuperAdmin(ProcedureInstance instance, string tipo) =>
        BloqueadoPorSuperAdmin(instance.Attachments, tipo) && !EnSubsanacion(instance);

    private static bool EnSubsanacion(ProcedureInstance instance) =>
        TramiteEstado.PermiteEdicionDatos(instance.Status, instance.SubsanacionActiva)
        && !string.Equals(instance.Status, TramiteEstado.Borrador, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ¿La carga por las vías del asistente retiraría este adjunto? Lo generado por el sistema y lo personalizado por la
    /// compañía se retiran por sus propias vías, nunca de rebote por una carga.
    /// </summary>
    public static List<ProcedureInstanceAttachment> RetiradosAlSubir(
        IEnumerable<ProcedureInstanceAttachment> adjuntos, string tipo) =>
        ReemplazaAlSubir(tipo)
            ? adjuntos
                .Where(a => !a.IsHistorico
                            && string.Equals(a.Tipo, tipo.Trim(), StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(a.Source, "system", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(a.Source, "company", StringComparison.OrdinalIgnoreCase))
                .ToList()
            : [];

    public static readonly IReadOnlySet<string> ValidTipos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "factura", "aduana", "impronta", "soat", "certificado_ambiental", "compraventa",
        "acta_remate", "oficio_judicial", "declaracion_aduana", "comprobante_derechos",
        "acta_entrega", "otro",
        // Documentos del checklist de traspaso (antes sin DocTipo → el front subía con el `key`,
        // que no estaba en este set → 400 "tipo inválido").
        "rtm", "paz_salvo", "cedulas", "cert_tradicion",
        // Prenda / gravamen (IT-3, Feature #10585): un DocTipo por decisión que requiere soporte.
        "prenda_solicitud", "prenda_registro", "prenda_levantamiento",
        // Trámites simultáneos / transformaciones (prototipo Lovable DocSlot + RF33 carrocería).
        "soporte_cambio_color", "soporte_conversion_combustible", "factura_carroceria",
        // Certificado de blindaje: obligatorio en las cuatro opciones del tipo BLINDAJE (niveles y
        // desmonte). El AttachmentValidator ya lo aceptaría por catálogo, pero la validación estática
        // de la vía presigned solo mira este set.
        "certificado_blindaje",
        // HU #10604 (R19) / #10697 — paz y salvo RNMC. RNMC ya NO bloquea el envío al OT (la medida
        // correctiva es informativa): este adjunto queda como OPCIONAL informativo, no como requisito.
        "paz_salvo_rnmc",
        // HU #12572 (Feature #12565) — documento de soporte de una solicitud de revocatoria de un
        // trámite Aprobado. Se sube por su propio endpoint (RequestRevocationHandler, fuera de
        // AllowsUploadInState: el trámite está 'aprobado', no en borrador), pero se registra en este
        // set para que el inventario de tipos siga siendo la fuente única de verdad del catálogo.
        "revocatoria_soporte",
        // Escritura del representante legal CARGADA por el gestor, cuando el representante capturado
        // no está en el módulo de representantes de la compañía y por tanto no tiene escritura que el
        // sistema pueda apalancar del directorio. Un código por rol (misma convención que
        // 'certificado_identidad{_rol}') para que las dos partes de un traspaso puedan cargar cada una
        // la suya. NO se reutiliza 'escritura'/'escritura_comprador': esos son documentos de sistema
        // (is_system_generated) y la limpieza de huérfanos del expediente los retira sin mirar el
        // `source`, así que una carga manual bajo ese código no sobreviviría a la siguiente regeneración.
        "escritura_representante", "escritura_representante_vendedor",
        "escritura_representante_locatario",
        // HU #12774 — certificado de Cámara de Comercio del actor persona jurídica. Misma familia que
        // la escritura (ambos acreditan quién representa a la sociedad) y por eso el mismo trato: un
        // código por rol, carga manual en el paso del actor y fuera de la matriz documental. NO se
        // reutiliza 'camara_comercio': ese es el código del catálogo de paridad FLIT 1.0 y arrastra los
        // datos migrados de V1, donde las tres llaves del legado colapsan en él.
        CamaraComercioAttachmentTipo.Vendedor,
        CamaraComercioAttachmentTipo.Comprador,
        CamaraComercioAttachmentTipo.Locatario,
    };

    public static readonly IReadOnlySet<string> ValidMimetypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf", "image/jpeg", "image/png", "image/webp",
    };

    /// <summary>
    /// Tipos de adjunto que constituyen evidencia de SOAT (HU #10611, Feature #10587): se pueden cargar
    /// con el trámite en <c>asignado</c> (ruta de placa), no solo en borrador — es la vía "cargar PDF"
    /// para registrar el SOAT que exige la aprobación del OT.
    /// </summary>
    public static readonly IReadOnlySet<string> SoatEvidenceTipos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "soat", "soat_manual",
    };

    /// <summary>
    /// Soporte del impuesto departamental que se puede cargar con el trámite en <c>asignado</c>, igual que la
    /// evidencia de SOAT: es la sección «Cargar PDF del impuesto departamental» del modal «Enviar al OT». Es el
    /// mismo código que carga FLITO por la API externa (<see cref="ExternalAttachmentRules.LiquidacionImpuesto"/>),
    /// así que «gana quien carga primero» (HU #13265) aplica igual.
    /// </summary>
    public static readonly IReadOnlySet<string> ImpuestoEvidenceTipos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ExternalAttachmentRules.LiquidacionImpuesto,
    };

    /// <summary>
    /// HU #12046 — tipos que admiten VARIOS adjuntos a la vez. Son bolsas por definición: su nombre no
    /// designa un documento concreto sino "lo demás", así que subir uno nuevo no puede retirar el anterior.
    /// <para>Para todos los demás la casilla es UNA: el checklist mapea tipo → un adjunto, el consolidado
    /// tiene una precedencia por tipo, el FUR y la Licencia de Tránsito reemplazan al regenerarse y la
    /// impronta se protege no regenerando. La subida del gestor era la única que acumulaba, y por eso el
    /// botón decía «Reemplazar archivo» mientras el expediente se quedaba con los dos.</para>
    /// <para>Solo códigos que existen en el catálogo (<c>tramites.document_types</c>): un código
    /// inexistente no protege nada y hace creer que la casilla existe. Aquí estuvo
    /// <c>documentosTramite</c>, que solo existía en una base de pruebas local — lo cubre ahora
    /// <c>AttachmentRulesCatalogParityTests</c>.</para>
    /// </summary>
    public static readonly IReadOnlySet<string> TiposMultiples = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "otro", "anexos_generales",
    };

    /// <summary>
    /// ¿Subir este tipo debe RETIRAR el adjunto anterior del mismo tipo? Gobierna la subida del GESTOR
    /// (<see cref="UploadAttachmentHandler"/>) y el choque con FLITO (<see cref="BloqueadoPorFlito"/>). No
    /// aplica a <c>AdminCargarDocumentoHandler</c> (Bug #14604): «Actualizar documento» del admin siempre
    /// reemplaza, incluidos los tipos «bolsa» — el modal le promete lo mismo al admin sin distinguir tipo.
    /// </summary>
    public static bool ReemplazaAlSubir(string? tipo) =>
        !string.IsNullOrWhiteSpace(tipo) && !TiposMultiples.Contains(tipo.Trim());

    /// <summary>
    /// HU #13265 — «gana quien carga primero»: ¿el gestor que sube/registra/pide presign de <paramref name="tipo"/> chocaría con un
    /// adjunto VIGENTE de ese tipo cargado por el cliente externo (<c>provider = flito</c>)? Solo aplica a los tipos que
    /// reemplazan al subir: en los múltiples (<see cref="TiposMultiples"/>) la carga añade, no reemplaza.
    /// </summary>
    public static bool BloqueadoPorFlito(IEnumerable<ProcedureInstanceAttachment> adjuntos, string tipo) =>
        ReemplazaAlSubir(tipo)
        && adjuntos.Any(a => !a.IsHistorico
                             && ExternalAttachmentRules.IsFromProvider(a.Provider)
                             && string.Equals(a.Tipo, tipo.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsSoatEvidenceTipo(string? tipo) =>
        !string.IsNullOrWhiteSpace(tipo) && SoatEvidenceTipos.Contains(tipo.Trim());

    public static bool IsImpuestoEvidenceTipo(string? tipo) =>
        !string.IsNullOrWhiteSpace(tipo) && ImpuestoEvidenceTipos.Contains(tipo.Trim());

    /// <summary>
    /// ¿Se permite cargar este tipo de adjunto en este estado? Regla general: editable como
    /// borrador (<see cref="TramiteEstado.PermiteEdicionDatos"/> — borrador, rechazado+flag, o
    /// legado <c>subsanacion</c>). Excepción de la ruta de placa (ADR-0059): la evidencia de SOAT
    /// y el soporte del impuesto departamental se pueden cargar con el trámite en <c>asignado</c>, que es
    /// donde el gestor gestiona SOAT e impuestos antes de «Enviar al OT».
    /// <para>La Licencia de Tránsito que emite el OT NO pasa por aquí: tiene su propio gate de estado
    /// en <see cref="AdjuntarLicenciaTransitoHandler"/>, que acepta <c>entregado</c> y <c>aprobado</c>.</para>
    /// </summary>
    public static bool AllowsUploadInState(
        string status,
        string? tipo,
        bool subsanacionActiva = false) =>
        TramiteEstado.PermiteEdicionDatos(status, subsanacionActiva)
        || (string.Equals(status, TramiteEstado.Asignado, StringComparison.OrdinalIgnoreCase)
            && (IsSoatEvidenceTipo(tipo) || IsImpuestoEvidenceTipo(tipo)));

    /// <summary>
    /// Valida tipo/mime/size de un adjunto. Devuelve el código de error (compartido con el contrato
    /// del front) o <c>null</c> si es válido. Reutilizado por la subida multipart y el flujo presigned.
    /// </summary>
    public static string? Validate(string? tipo, string? mimetype, long sizeBytes)
    {
        if (sizeBytes <= 0)
            return "missing_file";
        if (string.IsNullOrWhiteSpace(tipo) || !ValidTipos.Contains(tipo))
            return "invalid_tipo";
        if (string.IsNullOrWhiteSpace(mimetype) || !ValidMimetypes.Contains(mimetype))
            return "invalid_mime";
        if (sizeBytes > MaxSizeBytes)
            return "file_too_large";
        return null;
    }
}

/// <summary>Datos para abrir una subida directa a S3 (presigned): metadata sin binario.</summary>
public sealed record PresignAttachmentInput(
    string Tipo,
    string Filename,
    string Mimetype,
    long SizeBytes,
    /// <summary>HU #15250 — ver <see cref="UploadAttachmentInput.ExigeMotivoParaReemplazar"/>.</summary>
    bool ExigeMotivoParaReemplazar = false);

/// <summary>Presigned upload + id de almacenamiento (ADR-0057: <c>Method</c> = POST|PUT).</summary>
public sealed record PresignAttachmentResponse(
    string StoragePath,
    string Url,
    IReadOnlyDictionary<string, string> Fields,
    string Method = "POST");

/// <summary>Metadata de un adjunto ya subido directo a S3 (flujo presigned), sin binario.</summary>
public sealed record RegisterAttachmentInput(
    string Tipo,
    string Filename,
    string Mimetype,
    long SizeBytes,
    string Sha256,
    string StoragePath,
    /// <summary>Bug #14559 (ADR-0085) — veredicto OCR que el cliente calculó antes de registrar; opcional e informativo.</summary>
    string? OcrStatus = null,
    /// <summary>Bug #14559 (ADR-0085) — código cerrado del motivo del veredicto; opcional.</summary>
    string? OcrReason = null,
    /// <summary>
    /// Bug #14604 — versión anterior de un documento que la carga administrativa (o la revocatoria) dejó como histórica: se
    /// muestra y se descarga, pero ya no es el documento vigente del tipo.
    /// </summary>
    bool IsHistorico = false,
    /// <summary>HU #15250 — ver <see cref="UploadAttachmentInput.ExigeMotivoParaReemplazar"/>.</summary>
    bool ExigeMotivoParaReemplazar = false);

/// <summary>
/// Sube un adjunto: valida tipo/mime/size, persiste el binario vía <see cref="IAttachmentStorage"/>,
/// crea la entidad y auto-marca el ítem de checklist cuyo <c>docTipo</c> coincide con el tipo subido.
/// Solo en estado <c>draft</c> (inmutabilidad, paridad actores/field-values).
/// </summary>
public sealed class UploadAttachmentHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    AttachmentValidator? validator = null,
    IVehicleSignatureImprintRepository? imprintAudit = null)
{
    public async Task<(AttachmentDto? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        UploadAttachmentInput input,
        Guid? uploadedBy = null,
        CancellationToken ct = default)
    {
        if (input.Content is null)
            return (null, "missing_file");
        var validationError = validator is not null
            ? await validator.ValidateAsync(input.Tipo, input.Mimetype, input.SizeBytes, ct)
            : AttachmentRules.Validate(input.Tipo, input.Mimetype, input.SizeBytes);
        if (validationError is not null)
            return (null, validationError);

        // HU #15007 — un status OCR enviado y fuera del catálogo se rechaza (400 en el llamador interno).
        if (input.OcrStatus is not null && !RegisterAttachmentHandler.IsKnownOcrStatus(input.OcrStatus))
            return (null, "invalid_ocr_status");

        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");
        if (!AttachmentRules.AllowsUploadInState(instance.Status, input.Tipo, instance.SubsanacionActiva))
            return (null, "not_draft");

        var tipo = input.Tipo.Trim().ToLowerInvariant();

        // HU #13265 — antes de guardar el binario: si FLITO cargó primero, el gestor no lo reemplaza.
        if (AttachmentRules.BloqueadoPorFlito(instance.Attachments, tipo))
            return (null, ExternalAttachmentRules.BlockedCode);

        // HU #12046 — «Reemplazar archivo» tiene que reemplazar. Antes esto solo añadía: el expediente se
        // quedaba con el documento corregido Y con el que se quiso corregir, el consolidado los metía los
        // dos (ordena por tipo y luego por fecha, sin deduplicar) y la pantalla enseñaba el PRIMERO, o sea
        // el viejo. Misma semántica que ya tenían el FUR y la Licencia de Tránsito.
        // Y reemplaza SOLO lo que es del mismo dueño que la carga. Un documento que generó el sistema
        // (FUR, mandato, certificado de identidad…) o que personalizó la compañía tiene su propio ciclo
        // de vida y no puede desaparecer porque el gestor suba un archivo en la misma casilla: `rtm`,
        // `soat` y otros trece tipos están marcados `is_system_generated` Y son cargables a mano, así
        // que la colisión es real. Es el mismo principio que `AttachmentCleanup` aplica en la dirección
        // contraria —al limpiar lo generado, respeta lo cargado— y que motivó el Bug #11310.
        var previos = AttachmentRules.RetiradosAlSubir(instance.Attachments, tipo);
        if (input.ExigeMotivoParaReemplazar && previos.Count > 0)
            return (null, AttachmentRules.MotivoRequerido);
        if (AttachmentRules.GestorBloqueadoPorSuperAdmin(instance, tipo))
            return (null, AttachmentRules.ProtegidoSuperAdmin);

        // HU #14174 — captura el adjunto anterior ANTES de retirarlo para construir la bitácora.
        var previoParaEvento = previos.Count > 0 ? previos[0] : null;

        var stored = await storage.SaveAsync(id, tipo, input.Filename ?? "file", input.Content, ct);

        // Se retiran DESPUÉS de guardar el nuevo: si el almacenamiento falla, el gestor conserva el que tenía.
        // Soft-delete auditoría + conservar blob firmado (snapshot signed_storage_path).
        // HU #13265 — los binarios retirados se borran DESPUÉS de confirmar: si el motor rechaza la carga («gana quien carga
        // primero», carrera con FLITO) las filas del gestor siguen ahí y no pueden quedarse sin archivo.
        var preservePaths = SoftDeleteImprintAudits(previos, imprintAudit);
        var borrarTrasGuardar = new List<string>();
        foreach (var prev in previos)
        {
            // HU #15251 — el binario del Super Admin se conserva: lo sigue usando su versión.
            if (!preservePaths.Contains(prev.StoragePath) && !prev.IsSuperAdminUpload)
                borrarTrasGuardar.Add(prev.StoragePath);
            instance.Attachments.Remove(prev);
            repo.RemoveAttachment(prev);
        }

        var now = DateTimeOffset.UtcNow;
        var attachment = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = tipo,
            Filename = string.IsNullOrWhiteSpace(input.Filename) ? "file" : input.Filename.Trim(),
            Mimetype = input.Mimetype.Trim().ToLowerInvariant(),
            SizeBytes = stored.SizeBytes,
            Sha256 = stored.Sha256,
            StoragePath = stored.StoragePath,
            Source = "user",
            Provider = string.IsNullOrWhiteSpace(input.Provider) ? null : input.Provider.Trim().ToLowerInvariant(),
            IsSuperAdminUpload = input.ExigeMotivoParaReemplazar,
            UploadedAt = now,
            UploadedBy = uploadedBy,
        };
        // HU #15007 — mismo saneamiento que el registro (Bug #14559); con ambos null no se toca nada.
        if (input.OcrStatus is not null)
            (attachment.OcrStatus, attachment.OcrReason) =
                RegisterAttachmentHandler.NormalizeOcr(input.OcrStatus, input.OcrReason);
        instance.Attachments.Add(attachment);
        // PK store-generated (uuidv7) con Id ya seteado: marcar Added explícito para forzar
        // INSERT. Sin esto, EF infiere Modified por la PK no-default → UPDATE de 0 filas.
        repo.Add(attachment);
        AttachmentRetiro.VersionarDelSuperAdmin(previos, attachment.Id, repo, now, uploadedBy);

        // Auto-marca: si la tipología tiene un ítem cuyo docTipo == tipo subido, lo marca en checklist_estado.
        ChecklistEstadoJson.AutoMark(instance, tipo);

        // HU #14174 — bitácora de documento: una fila dato_modificado por carga o reemplazo.
        // Se añade ANTES del SaveChanges para que quede en la misma transacción.
        var docEvt = AttachmentDocumentEventBuilder.BuildUploadEvent(
            tenantId, id, attachment.Tipo, attachment.Filename, previoParaEvento, uploadedBy, now);
        if (docEvt is not null)
            await repo.AddEventAsync(docEvt, ct);

        // Instancia trackeada (GetByIdWithAttachmentsAsync sin AsNoTracking): el change tracker
        // detecta el attachment nuevo (INSERT) y el cambio de checklist_estado. NO se llama
        // Update(): marcaría el hijo nuevo como Modified → UPDATE de 0 filas en vez de INSERT.
        if (!await SaveGanaElPrimeroAsync(repo, ct))
        {
            // HU #13265 — FLITO cargó ese tipo entre la lectura y el guardado: el binario recién subido no lo referencia nadie.
            storage.Delete(stored.StoragePath);
            return (null, ExternalAttachmentRules.BlockedCode);
        }

        foreach (var path in borrarTrasGuardar)
            storage.Delete(path);

        return (ToDto(attachment), null);
    }

    /// <summary>
    /// HU #13265 — guarda; <c>false</c> si el motor rechazó la carga por «gana quien carga primero» (DDL 131), que es la
    /// carrera con FLITO que las lecturas previas no pueden ver. Cualquier otro error se propaga.
    /// </summary>
    internal static async Task<bool> SaveGanaElPrimeroAsync(IProcedureInstanceRepository repo, CancellationToken ct)
    {
        try
        {
            await repo.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (repo.IsFlitoFirstWinsConflict(ex))
        {
            return false;
        }
    }

    internal static IReadOnlySet<string> SoftDeleteImprintAudits(
        IReadOnlyList<ProcedureInstanceAttachment> previos,
        IVehicleSignatureImprintRepository? imprintAudit)
    {
        if (imprintAudit is null || previos.Count == 0)
            return new HashSet<string>(StringComparer.Ordinal);
        return imprintAudit.SoftDeleteByAttachmentIds(
                   previos.Select(p => p.Id),
                   DateTimeOffset.UtcNow)
               ?? new HashSet<string>(StringComparer.Ordinal);
    }

    internal static AttachmentDto ToDto(ProcedureInstanceAttachment a, bool digitallySigned = false) =>
        new(a.Id, a.Tipo, a.Filename, a.Mimetype, a.SizeBytes, a.Sha256, a.Source, a.UploadedAt, a.Provider, digitallySigned,
            a.OcrStatus, a.OcrReason, a.IsHistorico);
}

/// <summary>
/// Abre una subida directa a S3: valida tipo/mime/size + estado draft y devuelve una presigned POST
/// policy para que el cliente suba el binario SIN que pase por el request del API (PDFs grandes).
/// No crea la fila del adjunto: eso ocurre al registrar la metadata (<see cref="RegisterAttachmentHandler"/>)
/// una vez subido el binario.
/// </summary>
public sealed class PresignAttachmentHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    AttachmentValidator? validator = null)
{
    public async Task<(PresignAttachmentResponse? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        PresignAttachmentInput input,
        CancellationToken ct = default)
    {
        var validationError = validator is not null
            ? await validator.ValidateAsync(input.Tipo, input.Mimetype, input.SizeBytes, ct)
            : AttachmentRules.Validate(input.Tipo, input.Mimetype, input.SizeBytes);
        if (validationError is not null)
            return (null, validationError);

        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");
        if (!AttachmentRules.AllowsUploadInState(instance.Status, input.Tipo, instance.SubsanacionActiva))
            return (null, "not_draft");

        var tipo = input.Tipo.Trim().ToLowerInvariant();

        // HU #13265 — ANTES de emitir la URL: no tiene sentido dejar subir el binario si el registro se va a rechazar.
        if (AttachmentRules.BloqueadoPorFlito(instance.Attachments, tipo))
            return (null, ExternalAttachmentRules.BlockedCode);
        // HU #15250 — tampoco se emite la URL si el registro se va a rechazar.
        if (input.ExigeMotivoParaReemplazar && AttachmentRules.RetiradosAlSubir(instance.Attachments, tipo).Count > 0)
            return (null, AttachmentRules.MotivoRequerido);
        if (AttachmentRules.GestorBloqueadoPorSuperAdmin(instance, tipo))
            return (null, AttachmentRules.ProtegidoSuperAdmin);

        var filename = string.IsNullOrWhiteSpace(input.Filename) ? "file" : input.Filename.Trim();
        var presigned = await storage.CreatePresignedUploadAsync(id, tipo, filename, ct);

        return (new PresignAttachmentResponse(
            presigned.StoragePath,
            presigned.Url,
            presigned.Fields,
            string.IsNullOrWhiteSpace(presigned.Method) ? "POST" : presigned.Method), null);
    }
}

/// <summary>
/// Registra la metadata de un adjunto YA subido directo a S3 (flujo presigned). No recibe el binario:
/// confía en el <c>StoragePath</c> (id del file-manager) y en el <c>Sha256</c>/<c>SizeBytes</c> que el
/// cliente calculó. Aplica las mismas validaciones, estado draft y auto-marca de checklist que la
/// subida multipart.
/// </summary>
public sealed class RegisterAttachmentHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage? storage = null,
    AttachmentValidator? validator = null,
    IVehicleSignatureImprintRepository? imprintAudit = null)
{
    public async Task<(AttachmentDto? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        RegisterAttachmentInput input,
        Guid? uploadedBy = null,
        CancellationToken ct = default)
    {
        var validationError = validator is not null
            ? await validator.ValidateAsync(input.Tipo, input.Mimetype, input.SizeBytes, ct)
            : AttachmentRules.Validate(input.Tipo, input.Mimetype, input.SizeBytes);
        if (validationError is not null)
            return (null, validationError);
        if (string.IsNullOrWhiteSpace(input.StoragePath))
            return (null, "missing_storage_path");
        if (string.IsNullOrWhiteSpace(input.Sha256))
            return (null, "missing_sha256");

        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");
        if (!AttachmentRules.AllowsUploadInState(instance.Status, input.Tipo, instance.SubsanacionActiva))
            return (null, "not_draft");

        var tipo = input.Tipo.Trim().ToLowerInvariant();

        // HU #13265 — mismo bloqueo que la subida multipart (el binario ya está en S3, pero la fila de FLITO no se toca).
        if (AttachmentRules.BloqueadoPorFlito(instance.Attachments, tipo))
            return (null, ExternalAttachmentRules.BlockedCode);

        // Paridad HU #12046 con UploadAttachmentHandler: el front usa presign→register.
        var previos = AttachmentRules.RetiradosAlSubir(instance.Attachments, tipo);
        if (input.ExigeMotivoParaReemplazar && previos.Count > 0)
            return (null, AttachmentRules.MotivoRequerido);
        if (AttachmentRules.GestorBloqueadoPorSuperAdmin(instance, tipo))
            return (null, AttachmentRules.ProtegidoSuperAdmin);

        // HU #14174 — captura el adjunto anterior ANTES de retirarlo para construir la bitácora.
        var previoParaEvento = previos.Count > 0 ? previos[0] : null;

        // HU #13265 — binarios retirados: después de confirmar (ver UploadAttachmentHandler).
        var preservePaths = UploadAttachmentHandler.SoftDeleteImprintAudits(previos, imprintAudit);
        var borrarTrasGuardar = new List<string>();
        foreach (var prev in previos)
        {
            // HU #15251 — el binario del Super Admin se conserva: lo sigue usando su versión.
            if (!preservePaths.Contains(prev.StoragePath) && !prev.IsSuperAdminUpload)
                borrarTrasGuardar.Add(prev.StoragePath);
            instance.Attachments.Remove(prev);
            repo.RemoveAttachment(prev);
        }

        var now = DateTimeOffset.UtcNow;
        var attachment = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = tipo,
            Filename = string.IsNullOrWhiteSpace(input.Filename) ? "file" : input.Filename.Trim(),
            Mimetype = input.Mimetype.Trim().ToLowerInvariant(),
            SizeBytes = input.SizeBytes,
            Sha256 = input.Sha256.Trim().ToLowerInvariant(),
            StoragePath = input.StoragePath.Trim(),
            Source = "user",
            IsSuperAdminUpload = input.ExigeMotivoParaReemplazar,
            UploadedAt = now,
            UploadedBy = uploadedBy,
        };
        // Bug #14559 (ADR-0085) — veredicto OCR declarado por el cliente, normalizado ANTES de asignar (CHECK en minúsculas).
        (attachment.OcrStatus, attachment.OcrReason) = NormalizeOcr(input.OcrStatus, input.OcrReason);
        instance.Attachments.Add(attachment);
        // PK store-generated con Id ya seteado: Added explícito para forzar INSERT (igual que la subida).
        repo.Add(attachment);
        AttachmentRetiro.VersionarDelSuperAdmin(previos, attachment.Id, repo, now, uploadedBy);

        ChecklistEstadoJson.AutoMark(instance, tipo);

        // HU #14174 — bitácora de documento: una fila dato_modificado por carga o reemplazo (presign→register).
        var docEvt = AttachmentDocumentEventBuilder.BuildUploadEvent(
            tenantId, id, attachment.Tipo, attachment.Filename, previoParaEvento, uploadedBy, now);
        if (docEvt is not null)
            await repo.AddEventAsync(docEvt, ct);

        // HU #13265 — carrera con FLITO. El binario ya está en S3 (lo subió el cliente con la URL firmada) y su
        // `storagePath` lo da el cliente: NO se borra (podría apuntar a un archivo ajeno); queda huérfano como cualquier
        // presign sin register.
        if (!await UploadAttachmentHandler.SaveGanaElPrimeroAsync(repo, ct))
            return (null, ExternalAttachmentRules.BlockedCode);

        if (storage is not null)
        {
            foreach (var path in borrarTrasGuardar)
                storage.Delete(path);
        }

        return (UploadAttachmentHandler.ToDto(attachment), null);
    }

    private static readonly HashSet<string> OcrStatuses = new(StringComparer.Ordinal)
    {
        "verified", "rejected", "skipped",
    };

    private static readonly HashSet<string> OcrReasons = new(StringComparer.Ordinal)
    {
        "vin_mismatch", "tipo_invalido", "no_confirmado", "ilegible", "excede_tamano", "analisis_fallido",
    };

    /// <summary>
    /// Bug #14559 (ADR-0085) — trim + minúsculas contra la whitelist. Un status desconocido descarta ambos campos; el motivo
    /// solo se conserva con <c>rejected</c>/<c>skipped</c> y si es un código conocido. Nunca falla (HU #11996: el OCR no
    /// impide cargar).
    /// </summary>
    internal static (string? Status, string? Reason) NormalizeOcr(string? status, string? reason)
    {
        var s = status?.Trim().ToLowerInvariant();
        if (s is null || !OcrStatuses.Contains(s))
            return (null, null);
        var r = reason?.Trim().ToLowerInvariant();
        if (s == "verified" || r is null || !OcrReasons.Contains(r))
            return (s, null);
        return (s, r);
    }

    /// <summary>HU #15007 — el status OCR pertenece al catálogo (verified/rejected/skipped).</summary>
    internal static bool IsKnownOcrStatus(string status) => OcrStatuses.Contains(status.Trim().ToLowerInvariant());
}

/// <summary>
/// Registra por REFERENCIA un adjunto proveniente de la integración con terceros (ICT). El binario ya
/// vive en el File Manager corporativo (mismo backend que core-ict): aquí solo se registra la metadata
/// apuntando al mismo <c>StoragePath</c> (no se re-suben bytes). A diferencia de
/// <see cref="RegisterAttachmentHandler"/> (subida del gestor desde el front), NO aplica el whitelist de
/// tipos/mime del contrato del front: el DocTipo lo resuelve core-ict con su tabla de asociación y puede
/// ser un tipo "loose" (p.ej. <c>contrato_leasing</c>) o un sufijo de parte (p.ej. <c>cedulas_vendedor</c>).
/// Es una escritura de SISTEMA confiable, en el mismo espíritu que la del FUR (Source='system'). Sí
/// conserva los invariantes estructurales (draft + storage_path/sha256 presentes) y el AutoMark del
/// checklist. Idempotente: si ya existe un adjunto con el mismo sha256 en la instancia, no lo duplica
/// (el Job 4 de core-ict podría reintentar la materialización).
/// </summary>
public sealed class RegisterIntegrationAttachmentHandler(IProcedureInstanceRepository repo)
{
    /// <summary>
    /// Registra en LOTE (una sola unidad de trabajo) los adjuntos que llegan en la materialización ICT.
    /// Se hace en un único <c>SaveChanges</c> a propósito: cada AutoMark muta <c>checklist_estado</c> de la
    /// MISMA instancia y el trigger de BD incrementa su token de concurrencia (<c>row_version</c>); registrar
    /// uno por uno (un SaveChanges por adjunto) haría que el segundo UPDATE de la instancia viajara con un
    /// row_version obsoleto → DbUpdateConcurrencyException y toda la materialización fallaría. Al insertar
    /// todos los adjuntos y acumular los AutoMark antes de un único SaveChanges hay UN solo UPDATE de la
    /// instancia (mismo patrón de lista que PutActorsHandler/PatchFieldValuesHandler). Devuelve los DTOs
    /// registrados y la lista de warnings por adjunto (no fatales: el borrador ya existe).
    /// </summary>
    public Task<(IReadOnlyList<AttachmentDto> Registered, IReadOnlyList<string> Warnings)> HandleBatchAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<RegisterAttachmentInput> inputs,
        Guid? uploadedBy = null,
        CancellationToken ct = default) =>
        HandleBatchAsync(id, tenantId, inputs, "ict", uploadedBy, ct: ct);

    /// <summary>
    /// Igual que el lote de ICT, con el origen (<c>source</c>) del adjunto elegido por quien llama. HU #14050: el portal de
    /// persona natural registra «portal»; ICT sigue con «ict» (el otro método).
    /// <para><paramref name="dedupPorTipo"/> (apagado por defecto = comportamiento histórico, dedup solo por sha256): con
    /// <c>true</c> la clave de idempotencia es (tipo + sha256), así el MISMO archivo se registra una vez por cada tipo
    /// documental (p. ej. el portal sube el mismo PDF como <c>tarjeta_propiedad</c> y <c>soporte_cambio_color</c>) y un
    /// reintento del mismo (tipo + sha256) sigue sin duplicar.</para>
    /// </summary>
    public async Task<(IReadOnlyList<AttachmentDto> Registered, IReadOnlyList<string> Warnings)> HandleBatchAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<RegisterAttachmentInput> inputs,
        string source,
        Guid? uploadedBy = null,
        bool dedupPorTipo = false,
        CancellationToken ct = default)
    {
        var registered = new List<AttachmentDto>();
        var warnings = new List<string>();
        if (inputs.Count == 0)
            return (registered, warnings);

        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct);
        if (instance is null)
            return (registered, ["not_found"]);
        if (!TramiteEstado.PermiteEdicionDatos(instance.Status, instance.SubsanacionActiva))
            return (registered, ["not_draft"]);

        // Dedup por sha256 (idempotencia): arranca con lo ya presente en la instancia y va agregando los
        // de este lote; un objeto repetido (mismo hash) no se duplica.
        static string Clave(string? tipo, string sha, bool porTipo) =>
            porTipo ? $"{(tipo ?? string.Empty).Trim().ToLowerInvariant()}|{sha}" : sha;
        var seenSha = instance.Attachments
            .Where(a => !string.IsNullOrEmpty(a.Sha256))
            .Select(a => Clave(a.Tipo, a.Sha256!, dedupPorTipo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = DateTimeOffset.UtcNow;
        var added = 0;
        foreach (var input in inputs)
        {
            var label = string.IsNullOrWhiteSpace(input.Tipo) ? "?" : input.Tipo.Trim();
            if (string.IsNullOrWhiteSpace(input.Tipo))
            {
                warnings.Add($"{label}:invalid_tipo");
                continue;
            }
            if (string.IsNullOrWhiteSpace(input.StoragePath))
            {
                warnings.Add($"{label}:missing_storage_path");
                continue;
            }
            if (string.IsNullOrWhiteSpace(input.Sha256))
            {
                warnings.Add($"{label}:missing_sha256");
                continue;
            }

            var sha = input.Sha256.Trim().ToLowerInvariant();
            if (!seenSha.Add(Clave(input.Tipo, sha, dedupPorTipo)))
                continue; // ya registrado (dentro del lote o en un intento previo) — idempotente.

            var tipo = input.Tipo.Trim().ToLowerInvariant();
            if (AttachmentRules.BloqueadoPorSuperAdmin(instance.Attachments, tipo))
            {
                warnings.Add($"{label}:{AttachmentRules.ProtegidoSuperAdmin}");
                continue;
            }

            var attachment = new ProcedureInstanceAttachment
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProcedureInstanceId = id,
                Tipo = tipo,
                Filename = string.IsNullOrWhiteSpace(input.Filename) ? "file" : input.Filename.Trim(),
                Mimetype = string.IsNullOrWhiteSpace(input.Mimetype)
                    ? "application/pdf"
                    : input.Mimetype.Trim().ToLowerInvariant(),
                SizeBytes = input.SizeBytes,
                Sha256 = sha,
                StoragePath = input.StoragePath.Trim(),
                // Por defecto «ict» (único llamador hasta HU #14050); el portal de persona natural registra «portal».
                Source = string.IsNullOrWhiteSpace(source) ? "ict" : source.Trim().ToLowerInvariant(),
                UploadedAt = now,
                UploadedBy = uploadedBy,
            };
            instance.Attachments.Add(attachment);
            // PK store-generated con Id ya seteado: Added explícito para forzar INSERT (igual que la subida).
            repo.Add(attachment);
            // Auto-marca el ítem de checklist cuyo docTipo == tipo (los tipos loose/sufijo sin ítem no marcan nada).
            ChecklistEstadoJson.AutoMark(instance, tipo);
            registered.Add(UploadAttachmentHandler.ToDto(attachment));
            added++;
        }

        if (added > 0)
            await repo.SaveChangesAsync(ct);

        return (registered, warnings);
    }
}

/// <summary>Lista los adjuntos de una instancia.</summary>
public sealed class ListAttachmentsHandler(
    IProcedureInstanceRepository repo,
    IVehicleSignatureImprintRepository? imprintAudit = null,
    IAccesoVersionesAnteriores? acceso = null)
{
    public async Task<(AttachmentsResponse? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        CancellationToken ct = default)
    {
        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");

        IReadOnlySet<Guid> signedIds = imprintAudit is null
            ? new HashSet<Guid>()
            : await imprintAudit
                .ListSignedAttachmentIdsForInstanceAsync(id, ct)
                .ConfigureAwait(false);

        // HU #15252 — las versiones anteriores que siguen en la tabla solo las ve el Super Admin.
        var ocultacion = acceso?.Permitido != true && instance.Attachments.Any(a => a.IsHistorico)
            ? await OcultacionDocumentos.CargarAsync(repo, id, tenantId, puedeVer: false, ct).ConfigureAwait(false)
            : null;

        var dtos = instance.Attachments
            .Where(a => ocultacion?.Oculta(a.Id) != true)
            .OrderBy(a => a.UploadedAt)
            // HU #14736 — documentos generados por FLIT: nombre calculado con la placa actual (no se toca la base).
            .Select(a => UploadAttachmentHandler.ToDto(a, signedIds.Contains(a.Id))
                with { Filename = Flit.Tramites.Application.UseCases.ConsolidadoLotes.NombreDocumentoEntrega.ParaAdjunto(a, instance) })
            .ToList();
        return (new AttachmentsResponse(dtos), null);
    }
}

/// <summary>Contenido binario de un adjunto, listo para streamear en la respuesta.</summary>
public sealed record AttachmentDownload(Stream Content, string Mimetype, string Filename);

/// <summary>
/// Resuelve un adjunto de la instancia/tenant y abre su binario para descarga (DF-1). Sirve docs
/// subidos por el usuario y los generados por el sistema (FUR, certificado de identidad). No exige
/// <c>draft</c> (descargable en cualquier estado). Errores: instancia o adjunto inexistente → not_found;
/// binario perdido en disco → file_missing.
/// </summary>
public sealed class DownloadAttachmentHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    IAccesoVersionesAnteriores? acceso = null)
{
    public async Task<(AttachmentDownload? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid attachmentId,
        CancellationToken ct = default)
    {
        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");

        var attachment = instance.Attachments.FirstOrDefault(a => a.Id == attachmentId);
        if (attachment is null)
            return (null, "not_found");
        if (attachment.IsHistorico && acceso?.Permitido != true
            && (await OcultacionDocumentos.CargarAsync(repo, id, tenantId, puedeVer: false, ct).ConfigureAwait(false))
                .Oculta(attachment.Id))
            return (null, "not_found");

        var stream = await storage.OpenReadAsync(attachment.StoragePath, ct);
        if (stream is null)
            return (null, "file_missing");

        // HU #14736 — generado por FLIT: {tipo}_{radicado}_{placa}.pdf con la placa actual; el resto, su nombre.
        var filename = Flit.Tramites.Application.UseCases.ConsolidadoLotes.NombreDocumentoEntrega.ParaAdjunto(attachment, instance);
        if (string.IsNullOrWhiteSpace(filename))
            filename = attachment.Tipo;
        var mime = string.IsNullOrWhiteSpace(attachment.Mimetype) ? "application/octet-stream" : attachment.Mimetype;
        return (new AttachmentDownload(stream, mime, filename), null);
    }
}

/// <summary>HU #15250 — retiro pedido por un Super Admin, con el motivo escrito (obligatorio).</summary>
public sealed record RetiroSuperAdmin(string? Motivo, string? ClientIp = null);

/// <summary>
/// Borra un adjunto (FS + fila). Solo en <c>draft</c> o con subsanación activa.
/// <para>Re-review #12760 (M-N1) — los consolidados (<c>consolidado</c>, <c>consolidado_maestro</c>) son
/// documentos del sistema y no se borran por esta vía (<see cref="AdjuntoProtegido"/>): en subsanación el
/// gestor podía eliminar el maestro radicado ante Quipux. Defensa adicional: tampoco se borra ningún adjunto
/// referenciado por una radicación (<see cref="IMaestroRadicadoLookup.AttachmentsProtegidosAsync"/>). El
/// SuperAdmin usa la variante con <see cref="RetiroSuperAdmin"/> (HU #15250): motivo obligatorio y versión conservada.</para>
/// </summary>
public sealed class DeleteAttachmentHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    IVehicleSignatureImprintRepository? imprintAudit = null,
    IMaestroRadicadoLookup? maestroRadicado = null,
    IRegistroCambioDocumento? registro = null)
{
    /// <summary>Código de error: el adjunto lo genera el sistema (o lo referencia Quipux) y no se borra.</summary>
    public const string AdjuntoProtegido = "adjunto_protegido";

    private readonly IMaestroRadicadoLookup _maestroRadicado = maestroRadicado ?? NullMaestroRadicadoLookup.Instance;

    /// <summary>Elimina el adjunto; <paramref name="actorUserId"/> se registra en la bitácora (HU #14174).</summary>
    public Task<string?> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid attachmentId,
        Guid? actorUserId,
        CancellationToken ct) =>
        HandleAsync(id, tenantId, attachmentId, actorUserId, porSuperAdmin: null, ct);

    /// <summary>
    /// HU #15250 — con <paramref name="porSuperAdmin"/> el retiro exige motivo y no elimina nada: el adjunto pasa al
    /// almacén de versiones y el binario se conserva. Sin él, el comportamiento del gestor no cambia.
    /// </summary>
    public async Task<string?> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid attachmentId,
        Guid? actorUserId,
        RetiroSuperAdmin? porSuperAdmin,
        CancellationToken ct)
    {
        var motivo = porSuperAdmin?.Motivo?.Trim();
        if (porSuperAdmin is not null)
        {
            if (string.IsNullOrEmpty(motivo))
                return AttachmentRules.MotivoRequerido;
            if (motivo.Length > AdminCargarDocumentoHandler.MaxObservacion)
                return AdminCargarDocumentoHandler.ObservacionDemasiadoLarga;
        }

        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct);
        if (instance is null)
            return "not_found";
        if (!TramiteEstado.PermiteEdicionDatos(instance.Status, instance.SubsanacionActiva))
            return "not_draft";

        var attachment = instance.Attachments.FirstOrDefault(a => a.Id == attachmentId);
        if (attachment is null)
            return "attachment_not_found";

        if (AttachmentRetiro.EsDelSistema(attachment.Tipo))
            return AdjuntoProtegido;
        // HU #13265 — lo cargado por FLITO solo lo corrige FLITO reenviando.
        if (ExternalAttachmentRules.IsFromProvider(attachment.Provider))
            return AdjuntoProtegido;
        // HU #15252 — una versión anterior reservada no existe para quien no es Super Admin.
        if (attachment.IsHistorico && porSuperAdmin is null
            && (await OcultacionDocumentos.CargarAsync(repo, id, tenantId, puedeVer: false, ct).ConfigureAwait(false))
                .Oculta(attachment.Id))
            return "not_found";
        // HU #15251 — lo del Super Admin solo lo retira un Super Admin, con motivo y hacia el almacén de versiones.
        if (attachment.IsSuperAdminUpload && porSuperAdmin is null)
            return AdjuntoProtegido;
        var protegidos = await _maestroRadicado.AttachmentsProtegidosAsync(tenantId, id, ct).ConfigureAwait(false);
        if (protegidos.Contains(attachment.Id))
            return AdjuntoProtegido;

        // HU #14174 — captura tipo/nombre ANTES de que Retirar los quite de instance.Attachments.
        var tipoRetiro = attachment.Tipo;
        var filenameRetiro = attachment.Filename;

        var tipo = attachment.Tipo;
        var now = DateTimeOffset.UtcNow;
        if (porSuperAdmin is not null)
        {
            // HU #15253 — sin dónde auditar, el Super Admin no retira nada.
            if (registro is null)
                throw new InvalidOperationException("No hay registro de auditoría para el retiro del Super Admin.");

            // El soporte de una revocatoria no puede salir de los adjuntos (FK RESTRICT, DDL 115).
            var deRevocatoria = await repo
                .ListAttachmentIdsReferencedByRevocationAsync(id, tenantId, ct)
                .ConfigureAwait(false);
            if (deRevocatoria.Contains(attachment.Id))
                return AdjuntoProtegido;

            repo.Add(ProcedureInstanceAttachmentVersion.From(
                attachment, replacementAttachmentId: null, motivo!, now, actorUserId));
        }

        // Para el Super Admin el binario se conserva: la versión apunta a la misma ruta. Sus escrituras inmediatas
        // (impronta) van dentro de la transacción del guardado, por eso se difiere.
        void Retirar() => AttachmentRetiro.Retirar(
            instance, [attachment], repo, porSuperAdmin is null ? storage : null, imprintAudit);
        if (porSuperAdmin is null)
            Retirar();

        // HU #12776 — la fecha de expedición que el OCR leyó del certificado de Cámara de Comercio se
        // va con el certificado. Si se quedara, el siguiente certificado cuyo OCR no lea la fecha
        // heredaría la del borrado y la alerta de vigencia hablaría de un documento que ya no existe.
        // Se marca ANTES del SaveChanges para que adjunto y fecha se borren en la misma transacción.
        if (CamaraComercioAttachmentTipo.RoleOf(tipo) is { } rol
            && !instance.Attachments.Any(a => a.Id != attachmentId
                && string.Equals(a.Tipo, tipo, StringComparison.OrdinalIgnoreCase)))
        {
            await repo.RemoveOcrFieldValueAsync(id, tenantId, CamaraComercioFieldKeys.Expedicion(rol), ct);
        }

        // HU #14174 — bitácora de retiro: una fila dato_modificado por baja del documento.
        var retiroEvt = AttachmentDocumentEventBuilder.BuildRetiroEvent(
            tenantId, id, tipoRetiro, filenameRetiro, actorUserId, DateTimeOffset.UtcNow,
            porSuperAdmin is null ? null : motivo);
        if (retiroEvt is not null)
            await repo.AddEventAsync(retiroEvt, ct);

        try
        {
            if (porSuperAdmin is null)
            {
                await repo.SaveChangesAsync(ct);
            }
            else
            {
                var consolidados = AttachmentRetiro.ArchivarConsolidados(instance, repo, motivo!, now, actorUserId);
                await registro!.AnotarAsync(new CambioDocumentoAuditado(
                    tenantId, id, instance.ReferenceNumber, tipoRetiro, CambioDocumentoAuditado.Retiro, actorUserId,
                    motivo!, now, porSuperAdmin.ClientIp, AttachmentId: null, Archivo: null,
                    [attachmentId], [filenameRetiro], consolidados), ct);
                await registro.GuardarAtomicoAsync(Retirar, ct);
            }
        }
        catch (Exception ex) when (porSuperAdmin is not null && repo.IsConcurrentWriteConflict(ex))
        {
            return AdminCargarDocumentoHandler.CambioSimultaneo;
        }

        return null;
    }

    /// <summary>
    /// Overload sin <c>actorUserId</c> para compatibilidad con llamadores existentes
    /// (registra la baja sin usuario en la bitácora).
    /// </summary>
    public Task<string?> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid attachmentId,
        CancellationToken ct = default)
        => HandleAsync(id, tenantId, attachmentId, null, ct);
}

/// <summary>
/// Retiro de adjuntos del gestor con las reglas de <see cref="DeleteAttachmentHandler"/>, compartido con
/// quien retira de rebote un documento que dejó de exigirse (Bug #13240: <see cref="RegistrarPrendaHandler"/>
/// al cambiar la decisión de prenda). No valida el estado del trámite ni llama a <c>SaveChanges</c>: eso
/// es de cada caso de uso. La invalidación del consolidado no se hace aquí: el
/// <c>ConsolidadoVigenciaTracker</c> la deriva del adjunto borrado al guardar.
/// </summary>
internal static class AttachmentRetiro
{
    /// <summary>Tipos que genera el sistema (consolidados) y nunca se retiran por estas vías.</summary>
    private static readonly HashSet<string> TiposDelSistema = new(StringComparer.OrdinalIgnoreCase)
    {
        RegenerarConsolidadoAnticipadoHandler.TipoAdjuntoWizard,
        RegenerarConsolidadoAnticipadoHandler.TipoAdjuntoMaestro,
    };

    public static bool EsDelSistema(string? tipo) => tipo is not null && TiposDelSistema.Contains(tipo);

    /// <summary>
    /// De <paramref name="candidatos"/>, los que se pueden retirar: ni del sistema ni referenciados por
    /// una radicación (<see cref="IMaestroRadicadoLookup.AttachmentsProtegidosAsync"/>).
    /// </summary>
    public static async Task<IReadOnlyList<ProcedureInstanceAttachment>> FiltrarRetirablesAsync(
        IReadOnlyList<ProcedureInstanceAttachment> candidatos,
        IMaestroRadicadoLookup maestroRadicado,
        Guid tenantId,
        Guid instanceId,
        CancellationToken ct)
    {
        var sinSistema = candidatos
            .Where(a => !EsDelSistema(a.Tipo) && !ExternalAttachmentRules.IsFromProvider(a.Provider))
            .ToList();
        if (sinSistema.Count == 0)
            return sinSistema;
        var protegidos = await maestroRadicado.AttachmentsProtegidosAsync(tenantId, instanceId, ct).ConfigureAwait(false);
        return sinSistema.Where(a => !protegidos.Contains(a.Id)).ToList();
    }

    /// <summary>
    /// HU #15251 — de lo que el gestor acaba de reemplazar al subsanar, deja en el almacén de versiones lo que era del
    /// Super Admin. La fila ya la retiró el llamador y va en su mismo <c>SaveChanges</c>.
    /// </summary>
    public static void VersionarDelSuperAdmin(
        IReadOnlyList<ProcedureInstanceAttachment> reemplazados,
        Guid nuevoId,
        IProcedureInstanceRepository repo,
        DateTimeOffset now,
        Guid? userId)
    {
        foreach (var anterior in reemplazados.Where(a => a.IsSuperAdminUpload))
        {
            repo.Add(ProcedureInstanceAttachmentVersion.From(
                anterior, nuevoId, AttachmentRules.MotivoReemplazoEnSubsanacion, now, userId));
        }
    }

    /// <summary>
    /// HU #15253 — los consolidados ya armados contienen lo que el Super Admin acaba de cambiar: pasan al almacén
    /// reservado (sin borrar el binario) para que ninguna vía los entregue a otro rol. No llama a <c>SaveChanges</c>.
    /// </summary>
    public static IReadOnlyList<Guid> ArchivarConsolidados(
        ProcedureInstance instance,
        IProcedureInstanceRepository repo,
        string motivo,
        DateTimeOffset now,
        Guid? userId)
    {
        var consolidados = instance.Attachments.Where(a => EsDelSistema(a.Tipo)).ToList();
        foreach (var consolidado in consolidados)
        {
            repo.Add(ProcedureInstanceAttachmentVersion.From(
                consolidado, replacementAttachmentId: null, motivo, now, userId));
            instance.Attachments.Remove(consolidado);
            repo.RemoveAttachment(consolidado);
        }

        return consolidados.Select(c => c.Id).ToList();
    }

    /// <summary>
    /// HU #15251 — retiro de rebote de un documento del Super Admin: pasa al almacén de versiones (sin reemplazo) y el
    /// binario se conserva. No llama a <c>SaveChanges</c>.
    /// </summary>
    public static void Archivar(
        ProcedureInstance instance,
        IReadOnlyList<ProcedureInstanceAttachment> adjuntos,
        IProcedureInstanceRepository repo,
        string motivo,
        Guid? userId,
        IVehicleSignatureImprintRepository? imprintAudit)
    {
        if (adjuntos.Count == 0)
            return;

        var now = DateTimeOffset.UtcNow;
        foreach (var attachment in adjuntos)
        {
            repo.Add(ProcedureInstanceAttachmentVersion.From(
                attachment, replacementAttachmentId: null, motivo, now, userId));
        }

        Retirar(instance, adjuntos, repo, storage: null, imprintAudit);
    }

    /// <summary>
    /// Retira los adjuntos: soft-delete de la auditoría de impronta (conserva el blob firmado), borra el
    /// blob, quita la fila y des-marca el checklist (simétrico al AutoMark de la subida: sin esto el ítem
    /// seguía "satisfecho" y el gate pasaba sin el documento).
    /// </summary>
    public static void Retirar(
        ProcedureInstance instance,
        IReadOnlyList<ProcedureInstanceAttachment> adjuntos,
        IProcedureInstanceRepository repo,
        IAttachmentStorage? storage,
        IVehicleSignatureImprintRepository? imprintAudit)
    {
        if (adjuntos.Count == 0)
            return;

        var preservePaths = UploadAttachmentHandler.SoftDeleteImprintAudits(adjuntos, imprintAudit);
        foreach (var attachment in adjuntos)
        {
            if (!preservePaths.Contains(attachment.StoragePath))
                storage?.Delete(attachment.StoragePath);
            instance.Attachments.Remove(attachment);
            repo.RemoveAttachment(attachment);
        }

        foreach (var tipo in adjuntos.Select(a => a.Tipo).Distinct(StringComparer.OrdinalIgnoreCase))
            ChecklistEstadoJson.AutoUnmark(instance, tipo);
    }
}

/// <summary>Helpers para leer/escribir el jsonb <c>checklist_estado</c> (Dictionary&lt;string,bool&gt;).</summary>
internal static class ChecklistEstadoJson
{
    public static Dictionary<string, bool> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, bool>();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, bool>>(json) ?? new Dictionary<string, bool>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, bool>();
        }
    }

    /// <summary>
    /// Marca en <c>checklist_estado</c> todos los ítems de la tipología cuyo <c>DocTipo</c>
    /// coincida con el tipo de documento recién subido. Resuelve la tipología por
    /// <c>tipologia_codigo</c> o, en su defecto, por <c>modalidad_entrada</c>.
    /// </summary>
    public static void AutoMark(ProcedureInstance instance, string docTipo)
    {
        var codigo = instance.TypeCode;
        var tip = TramiteTipologiaCatalog.Get(codigo);
        if (tip is null)
            return;

        var estado = Parse(instance.ChecklistEstado);
        var changed = false;
        foreach (var item in tip.Checklist)
        {
            if (string.Equals(item.DocTipo, docTipo, StringComparison.OrdinalIgnoreCase)
                && (!estado.TryGetValue(item.Id, out var v) || !v))
            {
                estado[item.Id] = true;
                changed = true;
            }
        }

        if (changed)
            instance.ChecklistEstado = JsonSerializer.Serialize(estado);
    }

    /// <summary>
    /// Inverso de <see cref="AutoMark"/>: al borrar un adjunto, des-marca en <c>checklist_estado</c>
    /// los ítems cuyo <c>DocTipo</c> coincida con el tipo borrado, SIEMPRE que no quede ningún otro
    /// adjunto de ese tipo. Debe llamarse DESPUÉS de quitar el adjunto de <c>instance.Attachments</c>.
    /// </summary>
    public static void AutoUnmark(ProcedureInstance instance, string docTipo)
    {
        var codigo = instance.TypeCode;
        var tip = TramiteTipologiaCatalog.Get(codigo);
        if (tip is null)
            return;

        // Si todavía queda otro adjunto del mismo tipo, el ítem sigue satisfecho por documento.
        if (instance.Attachments.Any(a => string.Equals(a.Tipo, docTipo, StringComparison.OrdinalIgnoreCase)))
            return;

        var estado = Parse(instance.ChecklistEstado);
        var changed = false;
        foreach (var item in tip.Checklist)
        {
            if (string.Equals(item.DocTipo, docTipo, StringComparison.OrdinalIgnoreCase)
                && estado.Remove(item.Id))
            {
                changed = true;
            }
        }

        if (changed)
            instance.ChecklistEstado = JsonSerializer.Serialize(estado);
    }
}

/// <summary>
/// HU #14174 — Construye eventos <see cref="ProcedureInstanceEvent"/> de tipo
/// <see cref="ProcedureFieldChangeRecorder.EventType"/> para cambios en documentos adjuntos.
///
/// <para>Shape del payload: <c>{"etiqueta":"Documento","campo":"documento","anterior":"...","nuevo":"..."}</c>.</para>
/// <para>Si anterior normalizado y nuevo normalizado son iguales (Ordinal), no genera evento.</para>
/// <para>No guarda bytes, ruta de storage, hash ni base64: solo tipo, nombre y acción.</para>
/// </summary>
internal static class AttachmentDocumentEventBuilder
{
    private static readonly JsonSerializerOptions _jsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>HU #15253 — rol que la línea de tiempo muestra cuando el cambio lo hizo un Super Admin.</summary>
    internal const string RolSuperAdmin = "Super Admin";

    /// <summary>
    /// Evento para una subida (multipart) o registro (presign→register): Cargado si no había
    /// adjunto anterior del mismo tipo, Reemplazado si lo había.
    /// </summary>
    internal static ProcedureInstanceEvent? BuildUploadEvent(
        Guid tenantId,
        Guid instanceId,
        string tipo,
        string filename,
        ProcedureInstanceAttachment? previo,
        Guid? actorUserId,
        DateTimeOffset atUtc)
    {
        var accion = previo is null ? "Cargado" : "Reemplazado";
        var anteriorText = previo is null
            ? string.Empty
            : $"Cargado · {previo.Tipo} · {previo.Filename}";
        var nuevoText = $"{accion} · {tipo} · {filename}";
        return Build(tenantId, instanceId, anteriorText, nuevoText, actorUserId, atUtc);
    }

    /// <summary>
    /// Evento para un retiro explícito (DELETE): anterior = texto del archivo que se borra,
    /// nuevo = "Retirado · tipo · filename".
    /// </summary>
    internal static ProcedureInstanceEvent? BuildRetiroEvent(
        Guid tenantId,
        Guid instanceId,
        string tipo,
        string filename,
        Guid? actorUserId,
        DateTimeOffset atUtc,
        string? motivo = null)
    {
        var anteriorText = $"Cargado · {tipo} · {filename}";
        var nuevoText = $"Retirado · {tipo} · {filename}";
        return Build(tenantId, instanceId, anteriorText, nuevoText, actorUserId, atUtc, motivo);
    }

    private static ProcedureInstanceEvent? Build(
        Guid tenantId,
        Guid instanceId,
        string anterior,
        string nuevo,
        Guid? actorUserId,
        DateTimeOffset atUtc,
        string? motivo = null)
    {
        var ant = Normalize(anterior);
        var nvo = Normalize(nuevo);

        // Omitir si nada cambió (misma regla que ProcedureFieldChangeRecorder).
        if (string.Equals(ant, nvo, StringComparison.Ordinal))
            return null;

        // HU #15252 — el retiro del Super Admin lleva su motivo: el historial lo muestra sin nombrar el archivo.
        var payload = motivo is null
            ? JsonSerializer.Serialize(new { etiqueta = "Documento", campo = "documento", anterior = ant, nuevo = nvo }, _jsonOpts)
            : JsonSerializer.Serialize(
                new { etiqueta = "Documento", campo = "documento", anterior = ant, nuevo = nvo, motivo, actorRol = RolSuperAdmin },
                _jsonOpts);

        return new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = instanceId,
            Tipo = ProcedureFieldChangeRecorder.EventType,
            Payload = payload,
            CreatedAt = atUtc,
            CreatedBy = actorUserId,
        };
    }

    private static string Normalize(string? v) =>
        string.IsNullOrWhiteSpace(v) ? string.Empty : v.Trim();
}

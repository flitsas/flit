using System.Text.Json;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ExternalSync;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Tipo de documento que el admin puede cargar a un trámite (habilitado para su tipo de trámite).</summary>
public sealed record AdminDocumentoTipoDto(string Tipo, string Nombre);

/// <summary>Archivo y datos de la carga administrativa de un documento (Bug #14604).</summary>
public sealed record AdminCargarDocumentoInput(
    string Tipo,
    string? Observacion,
    string Filename,
    string Mimetype,
    long SizeBytes,
    Stream Content,
    /// <summary>
    /// HU #15250 — adjunto que se reemplaza. Sin él salen todos los vigentes del tipo; con él solo ese (tipos con varios
    /// adjuntos, p. ej. «Otros documentos»).
    /// </summary>
    Guid? AttachmentId = null,
    /// <summary>HU #15253 — IP confiable de la petición (la resuelve el endpoint).</summary>
    string? ClientIp = null);

/// <summary>Resultado de la carga: el adjunto nuevo y los que quedaron como versión anterior.</summary>
public sealed record AdminCargarDocumentoResult(
    Guid AttachmentId,
    string Tipo,
    string Filename,
    IReadOnlyList<Guid> PreviousAttachmentIds);

/// <summary>
/// «Tipos de documento que el Super Admin puede cargar»: los de la matriz documental del tipo de trámite (misma fuente
/// que el checklist del wizard, <see cref="GetChecklistHandler"/>) y, además (HU #15250), los de todo adjunto que el
/// trámite ya tiene: generados por el sistema, personalizados por la compañía, otros adjuntos y los de FLITO. Los
/// consolidados quedan fuera: tienen su propia carga. No depende del estado del trámite.
/// </summary>
public sealed class AdminDocumentoTiposHandler(
    GetChecklistHandler checklist,
    IProcedureInstanceRepository repo,
    IDocumentTypeCatalog? documentTypes = null)
{
    public async Task<(IReadOnlyList<AdminDocumentoTipoDto>? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        CancellationToken ct = default)
    {
        var (response, error) = await checklist.HandleAsync(id, tenantId, ct).ConfigureAwait(false);
        if (error is not null || response is null)
            return (null, error ?? "not_found");

        var tipos = response.Items
            .Where(i => !string.IsNullOrWhiteSpace(i.DocTipo) && !AttachmentRetiro.EsDelSistema(i.DocTipo.Trim()))
            .GroupBy(i => i.DocTipo!.Trim().ToLowerInvariant())
            .Select(g => new AdminDocumentoTipoDto(
                g.Key,
                string.IsNullOrWhiteSpace(g.First().Label) ? g.Key : g.First().Label))
            .ToList();

        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct).ConfigureAwait(false);
        var otros = (instance?.Attachments ?? [])
            .Select(a => a.Tipo.Trim().ToLowerInvariant())
            .Where(t => t.Length > 0 && !AttachmentRetiro.EsDelSistema(t))
            .Distinct()
            .Except(tipos.Select(t => t.Tipo))
            .ToList();
        if (otros.Count > 0)
        {
            var nombres = documentTypes is null
                ? null
                : await documentTypes.ListNamesAsync(ct).ConfigureAwait(false);
            tipos.AddRange(otros.Select(t => new AdminDocumentoTipoDto(t, Nombre(t, nombres))));
        }

        return (tipos, null);
    }

    /// <summary>Nombre del catálogo; los códigos fuera de él (p. ej. con sufijo de parte) se muestran legibles.</summary>
    private static string Nombre(string tipo, IReadOnlyDictionary<string, string>? nombres)
    {
        if (nombres is not null && nombres.TryGetValue(tipo, out var nombre) && !string.IsNullOrWhiteSpace(nombre))
            return nombre;
        var legible = tipo.Replace('_', ' ');
        return char.ToUpperInvariant(legible[0]) + legible[1..];
    }
}

/// <summary>
/// Bug #14604 / HU #15250 — cambio de documento por el Super Admin sobre un trámite en CUALQUIER estado (incluidos
/// aprobado, anulado y revocado). NO reutiliza ni relaja <see cref="AttachmentRules.AllowsUploadInState"/>, que sigue
/// siendo el gate del gestor. El rol lo exige el endpoint.
///
/// <para>Reglas:
/// (1) cualquier documento del trámite (<see cref="AdminDocumentoTiposHandler"/>), menos los consolidados;
/// (2) motivo obligatorio (viaja como <c>observacion</c>);
/// (3) queda un solo vigente: sale todo vigente del mismo tipo, sea cual sea su origen (usuario, sistema, compañía,
/// FLITO), al almacén reservado (<see cref="ProcedureInstanceAttachmentVersion"/>, HU #15249) con motivo, autor, fecha y
/// hash, en el mismo guardado; el binario no se borra. Con <see cref="AdminCargarDocumentoInput.AttachmentId"/> sale solo
/// ese. Excepción: el que una solicitud de revocatoria referencia se queda en el trámite como
/// <see cref="ProcedureInstanceAttachment.IsHistorico"/>;
/// (4) el contenido debe corresponder al formato declarado; el hash lo calcula el almacenamiento en el servidor;
/// (5) trazabilidad: evento propio <c>documento_cargado_admin</c> en la bitácora, con el estado del trámite al cargar.</para>
///
/// <para>HU #15253 — la línea de auditoría va en la misma transacción: si no se puede escribir, el documento no cambia.
/// Cuando algo sale del trámite, los consolidados ya armados salen con él al almacén reservado, porque lo contienen
/// (incluidos el cargado a mano y el maestro radicado); la próxima entrega reconstruye el expediente.</para>
///
/// <para>Guardado: un solo <c>SaveChanges</c>. EF envía los borrados y actualizaciones de adjuntos antes que las altas,
/// requisito del trigger «gana quien carga primero» (DDL 131) al reemplazar un documento de FLITO; lo fija la prueba
/// contra PostgreSQL real.</para>
///
/// <para>El consolidado no se regenera aquí: al guardar el adjunto, <c>ConsolidadoVigenciaTracker</c> baja las marcas de
/// vigencia (en cualquier estado) y la próxima entrega lo reconstruye.</para>
/// </summary>
public sealed class AdminCargarDocumentoHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    AdminDocumentoTiposHandler tiposHabilitados,
    IRegistroCambioDocumento registro,
    AttachmentValidator? validator = null,
    IVehicleSignatureImprintRepository? imprintAudit = null)
{
    /// <summary>Tipo del evento PROPIO de bitácora.</summary>
    public const string EventoTipo = "documento_cargado_admin";

    public const string ObservacionRequerida = "observacion_requerida";
    public const string ObservacionDemasiadoLarga = "observacion_demasiado_larga";
    public const string TipoNoHabilitado = "tipo_no_habilitado";
    /// <summary>HU #15249 — otro cambió el documento mientras se guardaba: no se aplicó nada.</summary>
    public const string CambioSimultaneo = "documento_modificado_simultaneamente";
    /// <summary>HU #15250 — el <c>attachmentId</c> indicado no es un adjunto vigente de ese tipo en el trámite.</summary>
    public const string AdjuntoNoEncontrado = "adjunto_no_encontrado";
    /// <summary>HU #15250 — el contenido del archivo no corresponde al formato declarado.</summary>
    public const string ContenidoInvalido = "contenido_invalido";

    /// <summary>Máximo de la observación (caracteres, ya recortada).</summary>
    public const int MaxObservacion = 1000;

    public async Task<(AdminCargarDocumentoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        AdminCargarDocumentoInput input,
        Guid? userId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Content is null || input.SizeBytes <= 0)
            return (null, "missing_file");

        var observacion = input.Observacion?.Trim();
        if (string.IsNullOrEmpty(observacion))
            return (null, ObservacionRequerida);
        if (observacion.Length > MaxObservacion)
            return (null, ObservacionDemasiadoLarga);

        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct).ConfigureAwait(false);
        if (instance is null)
            return (null, "not_found");

        var tipo = input.Tipo.Trim().ToLowerInvariant();
        if (AttachmentRetiro.EsDelSistema(tipo))
            return (null, TipoNoHabilitado);

        var (habilitados, tiposError) = await tiposHabilitados.HandleAsync(id, tenantId, ct).ConfigureAwait(false);
        if (tiposError is not null || habilitados is null)
            return (null, tiposError ?? "not_found");
        var habilitado = habilitados.Any(t => string.Equals(t.Tipo, tipo, StringComparison.OrdinalIgnoreCase));

        var validationError = validator is not null
            ? await validator.ValidateAsync(tipo, input.Mimetype, input.SizeBytes, ct).ConfigureAwait(false)
            : AttachmentRules.Validate(tipo, input.Mimetype, input.SizeBytes);
        // Un documento que el trámite ya tiene puede no estar en el catálogo (p. ej. con sufijo de parte): se le aplican
        // los límites generales.
        if (validationError == "invalid_tipo" && habilitado)
            validationError = AttachmentRules.Validate("otro", input.Mimetype, input.SizeBytes);
        if (validationError is not null)
            return (null, validationError);
        if (!habilitado)
            return (null, TipoNoHabilitado);

        using var contenido = new MemoryStream();
        await input.Content.CopyToAsync(contenido, ct).ConfigureAwait(false);
        var formato = CargaDocumentosFormato.Detectar(
            contenido.GetBuffer().AsSpan(0, (int)Math.Min(contenido.Length, CargaDocumentosFormato.BytesCabecera)));
        if (!string.Equals(formato, input.Mimetype.Trim(), StringComparison.OrdinalIgnoreCase))
            return (null, ContenidoInvalido);
        contenido.Position = 0;

        // Salen los vigentes del mismo tipo, sea cual sea su origen (o solo el indicado).
        var previos = instance.Attachments
            .Where(a => !a.IsHistorico
                        && string.Equals(a.Tipo, tipo, StringComparison.OrdinalIgnoreCase)
                        && (input.AttachmentId is null || a.Id == input.AttachmentId))
            .ToList();
        if (input.AttachmentId is not null && previos.Count == 0)
            return (null, AdjuntoNoEncontrado);

        // Trazabilidad: lo que estaba en la casilla antes de la carga (el documento efectivo de ese tipo; en un
        // trámite revocado puede ser uno ya histórico), para que el historial diga qué archivo se reemplazó.
        var reemplazados = instance.Attachments
            .Efectivos()
            .Where(a => string.Equals(a.Tipo, tipo, StringComparison.OrdinalIgnoreCase)
                        && (input.AttachmentId is null || a.Id == input.AttachmentId))
            .ToList();

        var filename = string.IsNullOrWhiteSpace(input.Filename) ? "file" : input.Filename.Trim();
        var stored = await storage.SaveAsync(id, tipo, filename, contenido, ct).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var attachment = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = tipo,
            Filename = filename,
            Mimetype = input.Mimetype.Trim().ToLowerInvariant(),
            SizeBytes = stored.SizeBytes,
            Sha256 = stored.Sha256,
            StoragePath = stored.StoragePath,
            Source = "user",
            // HU #15251 — desde aquí ningún proceso posterior lo pisa, duplica ni borra.
            IsSuperAdminUpload = true,
            UploadedAt = now,
            UploadedBy = userId,
        };
        instance.Attachments.Add(attachment);
        // PK store-generated con Id ya seteado: Added explícito para forzar INSERT (mismo patrón que la subida del gestor).
        repo.Add(attachment);

        ChecklistEstadoJson.AutoMark(instance, tipo);

        // HU #15249 — copiar al almacén reservado y retirar del trámite: entra en el mismo SaveChanges que el adjunto
        // nuevo y el evento. El binario NO se borra: la versión apunta a la misma ruta.
        IReadOnlyList<ProcedureInstanceAttachment> movidos = [];
        IReadOnlyList<Guid> consolidados = [];
        if (previos.Count > 0)
        {
            var deRevocatoria = await repo
                .ListAttachmentIdsReferencedByRevocationAsync(id, tenantId, ct)
                .ConfigureAwait(false);
            movidos = previos.Where(p => !deRevocatoria.Contains(p.Id)).ToList();
            foreach (var soporte in previos.Except(movidos))
                soporte.IsHistorico = true;

            foreach (var prev in movidos)
            {
                repo.Add(ProcedureInstanceAttachmentVersion.From(prev, attachment.Id, observacion, now, userId));
                instance.Attachments.Remove(prev);
                repo.RemoveAttachment(prev);
            }

            consolidados = AttachmentRetiro.ArchivarConsolidados(instance, repo, observacion, now, userId);
        }

        var previousIds = previos.Select(p => p.Id).ToList();
        await repo.AddEventAsync(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = EventoTipo,
            Payload = JsonSerializer.Serialize(new
            {
                tipo,
                filename,
                attachmentId = attachment.Id,
                previousAttachmentIds = previousIds,
                // Lo que se veía en la casilla antes de la carga: se abre desde la línea de tiempo.
                replacedAttachmentIds = reemplazados.Select(r => r.Id).ToList(),
                previousFilenames = reemplazados.Select(r => r.Filename).ToList(),
                estado = instance.Status,
                observacion,
                actorRol = AttachmentDocumentEventBuilder.RolSuperAdmin,
            }),
            CreatedAt = now,
            CreatedBy = userId,
        }, ct).ConfigureAwait(false);

        await registro.AnotarAsync(new CambioDocumentoAuditado(
            tenantId,
            id,
            instance.ReferenceNumber,
            tipo,
            reemplazados.Count > 0 || previos.Count > 0 ? CambioDocumentoAuditado.Reemplazo : CambioDocumentoAuditado.Alta,
            userId,
            observacion,
            now,
            input.ClientIp,
            attachment.Id,
            filename,
            previousIds,
            reemplazados.Select(r => r.Filename).ToList(),
            consolidados), ct).ConfigureAwait(false);

        try
        {
            // La impronta firmada del que sale no puede quedar activa sin adjunto: mismo soft-delete que la subida del
            // gestor (el snapshot firmado se conserva; aquí no se borra ningún binario). Escribe de inmediato: por eso
            // va dentro de la transacción del guardado.
            await registro.GuardarAtomicoAsync(
                () => UploadAttachmentHandler.SoftDeleteImprintAudits(movidos, imprintAudit), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (repo.IsConcurrentWriteConflict(ex))
        {
            // Incluye a FLITO cargando ese tipo entre la lectura y el guardado (DDL 131, 23505).
            storage.Delete(stored.StoragePath);
            return (null, CambioSimultaneo);
        }

        return (new AdminCargarDocumentoResult(attachment.Id, tipo, filename, previousIds), null);
    }
}

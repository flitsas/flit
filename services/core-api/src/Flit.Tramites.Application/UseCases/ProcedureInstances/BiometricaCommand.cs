using System.Security.Cryptography;
using System.Text.Json;
using Flit.Tramites.Application.Biometrics;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Rounds;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

// ── DTOs (contrato congelado, Slice 6) ──────────────────────────────────────

/// <summary>
/// Vista interna (gestor autenticado) de una validación biométrica. No es <c>sealed</c> solo para que el
/// detalle por persona (<see cref="Flit.Tramites.Application.UseCases.Persons.PersonBiometricValidationDto"/>)
/// la extienda con campos propios sin tocar el contrato de los demás endpoints.
/// </summary>
public record BiometricValidationDto(
    Guid Id,
    string? PartyRole,
    string Name,
    string DocumentType,
    string DocumentNumber,
    string Email,
    string Status,
    int Intentos,
    int MaxIntentos,
    int? Score,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ValidatedAt,
    bool Expired,
    // HU #10233 (AC9): proveedor de la validación y URL de captura (solo kyverum + en_proceso).
    string Provider = BiometricProviders.Mock,
    string? CaptureUrl = null,
    // HU #10234 (AC4): motivo de rechazo SANITIZADO. Solo se expone en estado rechazado; null en otros.
    string? RejectionReason = null,
    // Motivo del ÚLTIMO intento fallido MIENTRAS la validación sigue abierta (en_proceso): Kyverum permite
    // reintentar (p.ej. "El rostro no es completamente visible…"). Null si no hubo intento fallido o no aplica.
    string? UltimoIntentoMotivo = null,
    // HU #11069 — trámite primario + otros trámites del tenant con la misma identidad (detalle VID).
    Guid? ProcedureInstanceId = null,
    string? ReferenceNumber = null,
    string? Modalidad = null,
    IReadOnlyList<LinkedProcedureDto>? LinkedProcedures = null,
    // AB#15144 — estado del trámite propio (ProcedureInstanceId); solo lo llena el historial por persona.
    string? ProcedureStatus = null,
    /// <summary>Fecha de registro de la validación (para ordenar historial más reciente → más antigua).</summary>
    DateTimeOffset? CreatedAt = null,
    /// <summary>
    /// ADR-0053 (Múltiple Propietario) — posición (1..4) del actor al que pertenece esta validación
    /// dentro de su <see cref="PartyRole"/> (1 = principal/solidario). Permite al frontend emparejar la
    /// fila con la pestaña del actor correspondiente sin depender de comparar documentos. <c>null</c>
    /// cuando no se pudo atribuir a un actor concreto (validación histórica/huérfana sin fila de actor
    /// vigente en el rol) — el caso mayoritario (1 actor por lado) siempre trae <c>1</c>.
    /// </summary>
    int? Ordinal = null,
    /// <summary>
    /// Bug #12376, defecto 3 — correo CON EL QUE SE CREÓ el registro (inmutable), para que el tracking
    /// del trámite pueda seguir mostrando el correo original aunque <see cref="Email"/> haya cambiado
    /// por un reenvío administrativo. Null en filas anteriores a la migración de este campo (fallback:
    /// el frontend usa <see cref="Email"/>).
    /// </summary>
    string? RegisteredEmail = null,
    /// <summary>
    /// Épica #13202 (HU #13303) — cómo se aprobó: <c>automatica</c> (Kyverum/mock) o <c>manual</c> (revisión del Super Admin).
    /// Solo con estado <c>aprobado</c>; <c>null</c> en cualquier otro estado y en aprobaciones anteriores al campo. Nunca trae
    /// el nombre del revisor.
    /// </summary>
    string? ApprovalOrigin = null,
    /// <summary>
    /// Épica #13202 — código homologado (lista cerrada, sin texto libre ni PII) del motivo que eligió el Super Admin al rechazar
    /// una validación MANUAL. Solo con status=rechazado y provider=manual; <c>null</c> en cualquier otro caso (Kyverum/mock
    /// rechazados siguen con <see cref="RejectionReason"/>).
    /// </summary>
    string? RejectionReasonCode = null,
    /// <summary>
    /// HU #14302 (Épica #14271) — <c>true</c> solo si la validación es MANUAL, está aprobada y su carta de identidad ya existe
    /// (<c>CartaPath</c> presente). El detalle ofrece entonces descargarla por la misma ruta del certificado. Nunca expone la ruta,
    /// la serie ni el hash.
    /// </summary>
    bool CartaDisponible = false,
    /// <summary>
    /// HU #14951 (Feature #14943) — estado de las 4 imágenes de la validación (rostro, anverso, reverso, firma), uniforme para
    /// Kyverum y manual: <c>disponible</c> | <c>no_devuelta</c>. Sin rutas ni URLs; los bytes salen solo por el endpoint del Super
    /// Admin (<c>provider-images</c>). Solo es significativo con la validación aprobada (Kyverum) o con captura recibida
    /// (manual); antes todas vienen <c>no_devuelta</c>.
    /// </summary>
    IdentityImagesStatusDto? Imagenes = null,
    /// <summary>Bug #15279 — la identidad de esta persona venció en este trámite y se puede iniciar una validación nueva.</summary>
    bool IdentidadVencida = false,
    /// <summary>Bug #15279 — fin de vigencia de una aprobación que ya venció por tiempo; null en cualquier otro caso.</summary>
    DateTimeOffset? VencidaPorTiempoAt = null);

/// <summary>Bug #15279 — actor cuya identidad aprobada en este trámite venció.</summary>
public sealed record IdentidadVencidaActorDto(string Parte, string Documento, int Ordinal);

/// <summary>HU #14951 — <c>BiometricValidationDto.imagenes</c>: un estado por imagen (<see cref="IdentityImageStates"/>).</summary>
public sealed record IdentityImagesStatusDto(string Rostro, string Anverso, string Reverso, string Firma)
{
    internal static IdentityImagesStatusDto From(ProcedureInstanceBiometricValidation v)
    {
        // Manual: las rutas solo cuentan con captura del ciclo actual (mismo criterio que ManualDetail.images).
        var current = !string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.Ordinal)
            || v.Status is BiometricEstados.PendienteRevisionManual or BiometricEstados.Aprobado or BiometricEstados.Rechazado;
        string State(string? path) =>
            current && !string.IsNullOrWhiteSpace(path) ? IdentityImageStates.Disponible : IdentityImageStates.NoDevuelta;
        return new(State(v.FacePhotoPath), State(v.IdFrontPhotoPath), State(v.IdBackPhotoPath), State(v.SignatureImagePath));
    }
}

/// <summary>HU #14951 — valores de <see cref="IdentityImagesStatusDto"/>.</summary>
public static class IdentityImageStates
{
    public const string Disponible = "disponible";
    public const string NoDevuelta = "no_devuelta";
}

/// <summary>Resultado de iniciar: incluye el token CRUDO (solo aquí) para construir el magic-link.</summary>
public sealed record IniciarBiometriaResult(
    BiometricValidationDto Validation,
    string Token,
    string MagicLinkPath);

/// <summary>
/// Lista de validaciones + el proveedor biométrico CONFIGURADO (no por-validación): el frontend lo usa
/// para que el botón "Validar identidad" sea provider-aware (kyverum → validación real Kyverum; mock →
/// simular). Default mock por compatibilidad.
/// </summary>
public sealed record BiometricValidationsResponse(
    IReadOnlyList<BiometricValidationDto> Validations,
    string Provider = BiometricProviders.Mock,
    // HU #11014 (ADR-0025 §4) — partes cuya identidad queda cubierta por la FIRMA DEL BAÚL en vez de por
    // una validación biométrica (misma regla que el outcome `firma_baul` de EnsureIdentity, HU #10646).
    // La UI las rotula como "firmado desde el baúl" y no ofrece el certificado de identidad, que no existe.
    IReadOnlyList<string>? FirmaBaulPartes = null,
    // Bug #11615 — intentos de una parte que YA tiene identidad aprobada y vigente (propia o
    // referenciada de otro trámite): rechazados, expirados o en vuelo. Salen de `validations` para no
    // suplantar al estado vigente según la posición en que quedaran, pero siguen viajando aquí para
    // que el histórico esté disponible sin volver a consultar. Null cuando no hay ninguno.
    IReadOnlyList<BiometricValidationDto>? SupersededValidations = null,
    // HU #11665 — por qué NO se envió la validación de identidad a una parte jurídica. Derivado al
    // vuelo con la MISMA regla que usa el disparador (EnvioValidacionBloqueoRules), nunca persistido:
    // en cuanto el gestor corrige el dato, el motivo desaparece. Null cuando no hay ninguno.
    IReadOnlyList<EnvioValidacionMotivoDto>? MotivosNoEnvio = null,
    // ADR-0053 (Múltiple Propietario) — cobertura del baúl POR ACTOR, aditivo. `FirmaBaulPartes` queda
    // sin cambios (rol cubierto si AL MENOS un actor de ese rol lo está — impreciso con 2+ actores
    // jurídicos del mismo lado, pero se conserva para no romper a quien ya lo consume). Este campo nuevo
    // permite al frontend saber CUÁL actor específico (documento/ordinal) está cubierto, para no pintar
    // "firmado desde el baúl" a un copropietario que en realidad todavía necesita validar. Null cuando
    // ningún actor está cubierto por el baúl.
    IReadOnlyList<FirmaBaulActorCoberturaDto>? FirmaBaulActores = null,
    // Bug #15279 — actores con la identidad vencida (incluye copropietarios). Null cuando no hay ninguno.
    IReadOnlyList<IdentidadVencidaActorDto>? IdentidadVencidaActores = null);

/// <summary>
/// ADR-0053 (Múltiple Propietario) — cobertura del baúl de UN actor específico dentro de su rol.
/// <paramref name="DocumentNumber"/> es el documento del SUJETO de identidad (el del representante
/// legal en persona jurídica, que es el único caso donde el baúl aplica — ver
/// <see cref="FirmaBaulCobertura.Aplica"/>). <paramref name="Ordinal"/> permite emparejar
/// directamente con la pestaña del actor en el formulario, sin comparar documentos.
/// </summary>
public sealed record FirmaBaulActorCoberturaDto(string Parte, string DocumentNumber, int Ordinal);

/// <summary>
/// HU #11665 — motivo tipificado de no envío de la validación de identidad, por parte.
/// <c>informativo = true</c> no es un fallo: explica una ausencia legítima (la parte ya está cubierta)
/// y la UI no debe pintarlo como bloqueo. Es un derivado calculado del estado, igual que
/// <c>firmaBaulPartes</c>; no existe ninguna columna que lo guarde.
/// </summary>
public sealed record EnvioValidacionMotivoDto(string Parte, string Codigo, bool Informativo);

// NOTA: estos DOS contratos quedan en ESPAÑOL a propósito (request de iniciar + vista pública de
// captura). El renombrado a inglés (HU10350) cubre SOLO la tabla y sus respuestas (grilla/wizard/stuck);
// el front de iniciar/captura pública sigue enviando/leyendo estos campos en español.
/// <summary>Entrada para iniciar una biométrica de una parte.</summary>
public sealed record IniciarBiometriaInput(
    string? Parte,
    string Nombre,
    string TipoDoc,
    string Documento,
    string Email);

/// <summary>Vista PÚBLICA (participante vía magic-link): sin enumeración de PII sensible.</summary>
public sealed record BiometriaPublicViewDto(
    string Estado,
    string? Parte,
    string Nombre,
    int Intentos,
    int MaxIntentos,
    bool Expired);

/// <summary>Las 3 fotos como streams (igual que UploadAttachment).</summary>
public sealed record CompletarBiometriaInput(
    Stream? Rostro,
    Stream? CedulaFrontal,
    Stream? CedulaReverso);

public sealed record CompletarBiometriaResult(string Estado, int Score, string Motivo);

/// <summary>Helpers de token: genera token crudo (base64url 32 bytes) y su hash SHA-256.</summary>
public static class BiometricToken
{
    public static string Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public static string Hash(string token)
    {
        var bytes = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
        return Convert.ToHexStringLower(bytes);
    }
}

// ── Handler 1: Iniciar (autenticado) ────────────────────────────────────────

/// <summary>
/// Crea una validación biométrica para una parte de la instancia y devuelve el token CRUDO
/// (para construir el magic-link). Idempotente por parte: si ya existe una validación activa
/// (enviado/en_proceso) o aprobada para la misma parte, devuelve <c>biometria_activa</c> (409)
/// — el gestor debe reusar la existente en vez de duplicar. Requiere instancia en <c>draft</c>.
/// La parte se normaliza vía <c>NormalizeParte</c>: matrícula usa 'comprador' (la FE/iniciar lo
/// pasa explícito; vacío → null por compatibilidad legado); traspaso usa 'comprador'|'vendedor'.
/// HU #11265: capa PREVIA de precedencia de envío (persona/tenant) antes del guard por parte.
/// </summary>
public sealed class IniciarBiometriaHandler(
    IProcedureInstanceRepository repo,
    ISignatureVaultPolicy? vaultPolicy = null,
    IIdentityRoundsPolicy? rondas = null)
{
    private readonly ISignatureVaultPolicy _vaultPolicy = vaultPolicy ?? NullSignatureVaultPolicy.Instance;

    public Task<(IniciarBiometriaResult? Result, string? Error, IdentitySendDecision? Conflict)> HandleAsync(
        Guid id,
        Guid tenantId,
        IniciarBiometriaInput input,
        CancellationToken ct = default) =>
        HandleAsync(id, tenantId, input, requestedBy: null, ct);

    /// <summary>
    /// Épica #14777 — igual que el anterior, pero deja en el tracking del trámite quién (usuario, rol y compañía) pidió la validación
    /// (<c>identidad_solicitada</c>).
    /// </summary>
    public async Task<(IniciarBiometriaResult? Result, string? Error, IdentitySendDecision? Conflict)> HandleAsync(
        Guid id,
        Guid tenantId,
        IniciarBiometriaInput input,
        IdentityRequestedBy? requestedBy,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Nombre)
            || string.IsNullOrWhiteSpace(input.TipoDoc)
            || string.IsNullOrWhiteSpace(input.Documento)
            || string.IsNullOrWhiteSpace(input.Email))
            return (null, "datos_incompletos", null);

        var parte = NormalizeParte(input.Parte);
        if (parte is "invalid")
            return (null, "parte_invalida", null);

        var instance = await repo.GetByIdWithBiometricsAndActorsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found", null);
        if (!TramiteEstado.PermiteEdicionDatos(instance.Status, instance.SubsanacionActiva))
            return (null, "not_draft", null);

        var tipoDoc = input.TipoDoc.Trim();
        var documento = input.Documento.Trim();
        // ADR-0053 (Múltiple Propietario) — el actor se resuelve por el documento DECLARADO en la
        // solicitud (el body ya lo trae, obligatorio), no por "el primero del rol": con 2+ actores del
        // mismo rol, FirstOrDefault siempre habría resuelto al principal, ignorando a cuál copropietario
        // se refería en realidad la llamada.
        var actoresDelRol = instance.Actors
            .Count(a => string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase));
        var actor = IdentitySubjectResolver.ActorPorDocumento(instance, parte, documento);
        var now = DateTimeOffset.UtcNow;

        // HU #11265 — precedencia de envío (capa PREVIA a idempotencia por parte). Ya es por documento
        // (persona), no por rol: correcta sin cambios para Múltiple Propietario.
        var decision = await IdentitySendDecisionForTramite.EvaluateAsync(
            repo, _vaultPolicy, tenantId, actor, tipoDoc, documento,
            instance.BiometricValidations.ToList(), now, ct);
        var (sendError, sendConflict, continueStart) = IdentitySendDecisionForTramite.ToStartOutcome(
            decision, id, parte, instance.BiometricValidations.ToList());
        if (!continueStart)
            return (null, sendError, sendConflict);

        // Idempotencia por parte. Con 2+ actores del mismo rol se exige ADEMÁS el documento: antes de
        // ADR-0053 un rol tenía un solo actor, así que "parte" alcanzaba. Con 2+ actores, indexar solo
        // por parte bloqueaba con `biometria_activa` al segundo actor aunque nunca hubiera tenido su
        // propia validación — `ProcedureInstanceBiometricValidation` ya correlaciona por
        // PartyRole+DocumentNumber (el modelo ya lo soportaba); lo que faltaba era esta guarda. Con 1
        // solo actor por rol (caso mayoritario) NO se exige documento: cero regresión, mismo criterio
        // que <see cref="SimularBiometriaHandler"/>.
        // Bug #15279 — una aprobada vencida por tiempo que el trámite no conserva ya no bloquea la validación nueva.
        var salida = IdentityApprovalResolver.TieneVencidaLocal(instance, now)
            ? await IdentityApprovalResolver.SalidaDeBorradorAsync(repo, instance, ct)
            : null;
        var existing = instance.BiometricValidations.FirstOrDefault(v =>
            string.Equals(v.PartyRole, parte, StringComparison.OrdinalIgnoreCase)
            && (actoresDelRol <= 1 || BiometricRules.DocumentoCoincide(v, tipoDoc, documento))
            && !BiometricRules.EsAprobadaDeOtraPersona(v, tipoDoc, documento)
            && v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso or BiometricEstados.Aprobado
            // HU #13824 — una aprobada que un Super Admin venció a mano ya no bloquea: es justo lo que se revalida.
            && !(v.ExpiredManuallyAt != null && !BiometricRules.EsAprobadaVigente(v, now))
            && !IdentidadVencidaRevalidacion.YaNoBloquea(v, instance, now, salida));
        if (existing is not null)
            return (null, "biometria_activa", null);

        // Bug #13885 — misma liberación que el camino Kyverum: cierra las validaciones en vuelo de trámites inactivos del
        // documento (índice único) o responde 409 con la que siga viva.
        var bloqueo = await IdentityInFlightRelease.LiberarAsync(repo, null, tenantId, tipoDoc, documento, now, ct);
        if (bloqueo is not null)
            return (null, "biometria_activa", IdentityInFlightRelease.Conflicto(bloqueo));

        var token = BiometricToken.Generate();
        var validation = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            PartyRole = parte,
            Name = input.Nombre.Trim(),
            DocumentType = tipoDoc,
            DocumentNumber = documento,
            Email = input.Email.Trim(),
            RegisteredEmail = input.Email.Trim(),
            Status = BiometricEstados.Enviado,
            TokenHash = BiometricToken.Hash(token),
            ExpiresAt = now.AddHours(BiometricRules.TokenTtlHoras),
            Attempts = 0,
            MaxAttempts = BiometricRules.MaxIntentos,
            CreatedAt = now,
        };
        await IdentityRoundsCupo.AplicarAlCrearAsync(rondas, validation, ct);

        instance.BiometricValidations.Add(validation);
        // PK store-generated con Id ya seteado: marcar Added explícito para forzar INSERT
        // (mismo bug/convención que UploadAttachmentHandler).
        repo.Add(validation);
        // Épica #14777 — quién pidió la validación, en el mismo guardado.
        await IdentidadSolicitadaEvento.RegistrarAsync(repo, tenantId, id, parte, requestedBy, now, ct);
        try
        {
            await repo.SaveChangesAsync(ct);
        }
        catch (Domain.Identity.IdentityInFlightConflictException)
        {
            // HU #11266 — carrera: otra petición ya creó la fila en vuelo.
            return (null, "biometria_activa",
                IdentitySendDecisionForTramite.InFlightRaceConflict(IdentitySendOrigen.Tramite));
        }

        var dto = ToDto(validation, now, actor?.Ordinal);
        var result = new IniciarBiometriaResult(dto, token, $"/biometric/{token}");
        return (result, null, null);
    }

    private static string? NormalizeParte(string? parte)
    {
        if (string.IsNullOrWhiteSpace(parte))
            return null;
        var p = parte.Trim().ToLowerInvariant();
        return p is BiometricRules.ParteComprador or BiometricRules.ParteVendedor ? p : "invalid";
    }

    internal static BiometricValidationDto ToDto(
        ProcedureInstanceBiometricValidation v, DateTimeOffset now, int? ordinal = null) =>
        new(v.Id, v.PartyRole, v.Name, v.DocumentType, v.DocumentNumber, v.Email, v.Status,
            v.Attempts, v.MaxAttempts, v.Score, v.ExpiresAt, v.ValidatedAt,
            v.Status != BiometricEstados.Aprobado && now > v.ExpiresAt,
            v.Provider,
            // AC9: la URL de captura solo se expone para Kyverum mientras la validación está en proceso.
            string.Equals(v.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
                && v.Status == BiometricEstados.EnProceso
                    ? v.CaptureUrl
                    : null,
            ExtractMotivoRechazo(v),
            ExtractUltimoIntentoMotivo(v),
            CreatedAt: v.CreatedAt,
            Ordinal: ordinal,
            RegisteredEmail: string.IsNullOrWhiteSpace(v.RegisteredEmail) ? null : v.RegisteredEmail,
            ApprovalOrigin: v.Status == BiometricEstados.Aprobado ? v.ApprovalOrigin : null,
            RejectionReasonCode: v.Status == BiometricEstados.Rechazado
                && string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.Ordinal)
                    ? v.RejectionReasonCode
                    : null,
            CartaDisponible: v.CorrespondeCartaIdentidad && v.TieneCartaIdentidad,
            Imagenes: IdentityImagesStatusDto.From(v),
            VencidaPorTiempoAt: IdentidadVencidaHitos.VencidaPorTiempoAt(v, now));

    /// <summary>
    /// Motivo de rechazo SANITIZADO para mostrar al gestor (HU #10234 AC4). Solo se expone en estado
    /// rechazado; en cualquier otro estado es null. NUNCA incluye PII cruda: los JSON de origen
    /// (Detalle del scorer mock, ProviderPayload de Kyverum) ya están sanitizados. Para mock se toma
    /// `motivo`; para Kyverum se deriva un texto amigable de las coincidencias reportadas.
    /// <para>
    /// Bug #14634 — para <c>manual</c> se homologa PRIMERO con <see cref="ManualRejectionReasons"/> (lista
    /// cerrada, HU #13299): sin esto, caía siempre al texto genérico del final (ni <c>Detail.motivo</c> ni
    /// <c>ProviderPayload.subject_motivo</c> existen en el flujo manual), en TODAS las pantallas que leen este
    /// campo (wizard del trámite, listado de Validaciones, panel de identidad), no solo en el tracking. La
    /// etiqueta ya es texto seguro (no delata el mecanismo), así que se expone igual que el resto.
    /// </para>
    /// </summary>
    internal static string? ExtractMotivoRechazo(ProcedureInstanceBiometricValidation v)
    {
        if (v.Status != BiometricEstados.Rechazado)
            return null;

        if (string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.Ordinal))
        {
            var etiquetaManual = ManualRejectionReasons.LabelFor(v.RejectionReasonCode);
            if (etiquetaManual is not null)
                return etiquetaManual;
        }

        // Mock: Detail = { score, aprobado, motivo, ... } — el scorer ya produce texto sin PII.
        var motivo = TryReadString(v.Detail, "motivo");
        if (!string.IsNullOrWhiteSpace(motivo))
            return motivo;

        // Kyverum: mensaje REAL del proveedor (subject_motivo), capturado en la consulta de estado. Es una guía
        // amigable sin PII (p.ej. "coincidencia facial insuficiente"), mejor que el texto genérico de abajo.
        var kyverumMotivo = TryReadString(v.ProviderPayload, "subject_motivo");
        if (!string.IsNullOrWhiteSpace(kyverumMotivo))
            return kyverumMotivo;

        // Kyverum: deriva el motivo de las coincidencias sanitizadas del payload del proveedor.
        if (TryParseJson(v.ProviderPayload, out var payload)
            && payload.TryGetProperty("coincidencias", out var coincidencias)
            && coincidencias.ValueKind == JsonValueKind.Object)
        {
            if (coincidencias.TryGetProperty("documento", out var doc) && doc.ValueKind == JsonValueKind.False)
                return "La verificación del documento no fue exitosa.";
            if (coincidencias.TryGetProperty("nombre", out var nombre) && nombre.ValueKind == JsonValueKind.False)
                return "Los datos personales no coinciden con el documento.";
        }

        // Sin nombrar al proveedor: este texto lo lee el gestor en el listado y en el expediente, y
        // para él la validación la hace Flit (decisión de producto del Feature #12180). Que por
        // dentro la resuelva un tercero es un detalle de integración que vive en la bitácora
        // técnica, no en la explicación de por qué un trámite está detenido.
        return "No se pudo verificar la identidad con las imágenes recibidas.";
    }

    /// <summary>
    /// Motivo del ÚLTIMO intento fallido mientras la validación sigue ABIERTA (en_proceso/enviado): Kyverum
    /// permite reintentar (hasta agotar sus intentos). Se lee del provider_payload sanitizado (subject_motivo,
    /// estampado por la consulta de estado) SOLO si el último intento fue rechazado. Null si no aplica. Permite
    /// al front mostrar "el cliente está reintentando: &lt;motivo&gt;" sin terminalizar la validación.
    /// </summary>
    internal static string? ExtractUltimoIntentoMotivo(ProcedureInstanceBiometricValidation v)
    {
        if (v.Status is not BiometricEstados.EnProceso and not BiometricEstados.Enviado)
            return null;
        if (!TryParseJson(v.ProviderPayload, out var payload))
            return null;
        if (!(payload.TryGetProperty("subject_status", out var st)
              && st.ValueKind == JsonValueKind.String
              && string.Equals(st.GetString(), BiometricEstados.Rechazado, StringComparison.OrdinalIgnoreCase)))
            return null;
        return payload.TryGetProperty("subject_motivo", out var m) && m.ValueKind == JsonValueKind.String
            ? m.GetString()
            : null;
    }

    private static string? TryReadString(string? json, string property)
    {
        if (!TryParseJson(json, out var root))
            return null;
        return root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static bool TryParseJson(string? json, out JsonElement root)
    {
        root = default;
        if (string.IsNullOrWhiteSpace(json))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            root = doc.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

// ── Handler: listar (autenticado) ───────────────────────────────────────────

/// <summary>Lista las validaciones biométricas de una instancia (vista del gestor).</summary>
public sealed class ListBiometriaHandler(
    IProcedureInstanceRepository repo,
    BiometricsProviderOptions providerOptions,
    ISignatureVaultPolicy? vaultPolicy = null)
{
    // ADR-0025 §4 — sin baúl inyectado (tests que no lo ejercitan) NUNCA hay cobertura de firma.
    private readonly ISignatureVaultPolicy _vaultPolicy = vaultPolicy ?? NullSignatureVaultPolicy.Instance;


    public async Task<(BiometricValidationsResponse? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        CancellationToken ct = default)
    {
        var instance = await repo.GetByIdWithBiometricsAndActorsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");

        var now = DateTimeOffset.UtcNow;
        var dtos = instance.BiometricValidations
            .OrderBy(v => v.CreatedAt)
            .Select(v => IniciarBiometriaHandler.ToDto(v, now))
            .ToList();

        // Identidad REFERENCIADA (HU #10350): si el trámite no tiene validación PROPIA vigente-aprobada de una
        // parte pero la PERSONA (documento del actor) sí tiene una en otro trámite, se expone ESA (sin clonar)
        // para que la UI muestre "identidad verificada". La validación referenciada se rotula con la parte
        // actual (su PartyRole de origen puede diferir, p.ej. matrícula→traspaso).
        //
        // ADR-0051 Decisión 3 — las partes que participan del listado (y de la prevalencia de abajo) las
        // decide `biometricActors` del perfil, no `instance.Family == Traspaso`. El traductor
        // catálogo→rol interno es el ÚNICO del sistema (`PartesDeclaradas`), compartido con el FUR:
        // este archivo tenía su propia copia vía `RolesQueValidanIdentidad` + `ActorTypeDeParteRol`.
        // `EnOrden` conserva el orden de presentación de este listado (comprador, vendedor, locatario),
        // que no tiene por qué coincidir con el orden en que el perfil declara los roles.
        var partes = PartesDeclaradas.EnOrden(PartesDeclaradas.Identidad(instance));
        // Legacy (matrícula/OTROS): filas sin rol se atribuyen a "comprador" por documento
        // (BiometricListPrevalence.Pertenece). Cualquier otra combinación de partes — incluido
        // TRASPASO_UNILATERAL con solo "vendedor" — exige coincidencia exacta de rol, igual que traspaso.
        var esTraspaso = !(partes.Length == 1 && partes[0] == BiometricRules.ParteComprador);
        var firmaBaulPartes = new List<string>(partes.Length);
        // ADR-0053 (Múltiple Propietario) — cobertura del baúl POR ACTOR (documento + ordinal), aditivo
        // a `firmaBaulPartes` (que se conserva imprecisa a propósito, para no romper a quien ya la
        // consume a nivel de rol).
        var firmaBaulActores = new List<FirmaBaulActorCoberturaDto>();
        // Bug #11615 — identidad que PREVALECE por CLAVE (aprobada + vigente, propia o referenciada) y
        // resto de entradas aprobadas+vigentes de esa clave. Con esto el listado deja de depender de en
        // qué posición cayó cada intento. Ver BiometricListPrevalence.
        //
        // ADR-0053 — la CLAVE de agrupación es el rol cuando ese rol tiene UN SOLO actor (comportamiento
        // previo a esta versión, byte a byte: la clave siempre fue el rol) y `"{rol}#{ordinal}"` cuando
        // el rol tiene 2+ actores — así la prevalencia/cobertura de un copropietario no se mezcla con la
        // de otro del MISMO rol. `BiometricListPrevalence.Pertenece` sabe interpretar ambas formas.
        var prevalecientePorClave = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var vigentesPorClave = new Dictionary<string, IReadOnlySet<Guid>>(StringComparer.OrdinalIgnoreCase);
        // Documento del sujeto de identidad de cada clave: sin él, el emparejamiento de las filas SIN
        // ROL (matrícula) le atribuiría a la parte intentos de otra persona y los sacaría de la vista.
        var documentoPorClave = new Dictionary<string, ParteDocumento>(StringComparer.OrdinalIgnoreCase);
        // HU #11665 — motivo tipificado de no envío por ROL (se conserva a nivel de rol, no de actor: un
        // solo motivo representativo por rol, igual que antes de ADR-0053 — ver comentario más abajo).
        var motivosNoEnvio = new List<EnvioValidacionMotivoDto>(partes.Length);
        var rolesJuridicos = new List<string>(partes.Length);
        // Ordinal de cada actor, por (rol, documento del sujeto): permite, al final, estampar `Ordinal`
        // en TODAS las entradas de `dtos` (incluidas las que ya existían antes de este bucle) sin
        // duplicar la resolución de sujeto por cada dto.
        var ordinalPorClaveDocumento = new Dictionary<(string Rol, string Documento), int>(
            new RolDocumentoComparer());

        foreach (var parte in partes)
        {
            // ADR-0053 (Múltiple Propietario) — TODOS los actores del rol (1..4, orden de ordinal), no
            // solo el primero: con 1 solo actor (caso mayoritario) este bucle itera una vez y el
            // comportamiento es idéntico al anterior a esta versión.
            var actoresDelRol = instance.Actors
                .Where(a => string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.Ordinal)
                .ToList();
            if (actoresDelRol.Count == 0)
                continue;

            var multiActor = actoresDelRol.Count > 1;
            var motivoDelRolYaRegistrado = false;

            foreach (var actor in actoresDelRol)
            {
                var clave = multiActor ? $"{parte}#{actor.Ordinal}" : parte;

                // Documento del SUJETO de identidad (HU #10688): el RL en PJ, el actor en PN.
                var subject = IdentitySubjectResolver.For(actor);

                // HU #11665 — el motivo lo calcula la MISMA regla que usa el disparador al escribir
                // (EnvioValidacionBloqueoRules): una sola fuente, así el listado no puede explicar el no
                // envío de una forma distinta a como se decidió. Se registra ANTES de los `continue` de
                // abajo, porque el caso «RL sin documento» es justamente uno de los que cortan aquí.
                //
                // ADR-0053 — se sigue publicando UN motivo por ROL (no por actor): el contrato de
                // `motivosNoEnvio` es `{parte, codigo, informativo}` sin discriminador de actor, y
                // ampliarlo no lo pidió el encargo (a diferencia de la biometría y el baúl). Se toma el
                // motivo del PRIMER actor jurídico del rol con un motivo de datos — mismo criterio
                // conservador que "cae al principal" del resto de este ADR.
                var estadoEnvio = EnvioValidacionBloqueoRules.EstadoDe(actor, subject, providerOptions.IsKyverum);
                if (estadoEnvio.ActorEsJuridico)
                {
                    if (!rolesJuridicos.Contains(parte, StringComparer.OrdinalIgnoreCase))
                        rolesJuridicos.Add(parte);
                    if (!motivoDelRolYaRegistrado)
                    {
                        var motivoDatos = EnvioValidacionBloqueoRules.Evaluar(estadoEnvio);
                        if (motivoDatos is not null)
                        {
                            motivosNoEnvio.Add(new EnvioValidacionMotivoDto(
                                parte, motivoDatos.Codigo, motivoDatos.Informativo));
                            motivoDelRolYaRegistrado = true;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(subject.TipoDocumento) || string.IsNullOrWhiteSpace(subject.NumeroDocumento))
                    continue;

                var documentoSujeto = subject.NumeroDocumento.Trim();
                documentoPorClave[clave] = new ParteDocumento(subject.TipoDocumento, documentoSujeto);
                ordinalPorClaveDocumento[(parte, documentoSujeto)] = actor.Ordinal;

                // HU #11014 — cobertura por FIRMA DEL BAÚL: la identidad del sujeto queda satisfecha por su
                // firma vigente y NO hay validación biométrica ni certificado que mostrar.
                //
                // Bug #11141 — antes bastaba con que EXISTIERA una firma vigente, sin mirar el mecanismo
                // elegido por el gestor ni si el actor era jurídico. Con "validación de identidad"
                // seleccionada, el documento se firmaba con el sello de identidad (correcto) pero esta
                // lista rotulaba a la parte como firmada desde el baúl, y de ahí salían el resumen del paso
                // FUR y las pestañas de comprador/vendedor del expediente. Ahora la condición es el mismo
                // predicado que usa el generador, así que la vista no puede contradecir al documento.
                if (FirmaBaulCobertura.Aplica(actor))
                {
                    var firmaBaul = await _vaultPolicy
                        .ResolveAsync(instance.TenantId, subject.TipoDocumento.Trim(), documentoSujeto, ct)
                        .ConfigureAwait(false);
                    if (firmaBaul is not null)
                    {
                        if (!firmaBaulPartes.Contains(parte, StringComparer.OrdinalIgnoreCase))
                            firmaBaulPartes.Add(parte);
                        // ADR-0053 — cobertura precisa por actor (documento + ordinal), para que el
                        // frontend no pinte "firmado desde el baúl" a un copropietario que no lo está.
                        firmaBaulActores.Add(new FirmaBaulActorCoberturaDto(parte, documentoSujeto, actor.Ordinal));
                    }
                }

                // Salida de borrador: una identidad ya vencida solo vale si el tramite salio ANTES del vencimiento.
                var hitos = IdentityApprovalResolver.TieneVencidaLocal(instance, now)
                    ? await IdentityApprovalResolver.HitosAsync(repo, instance, ct)
                    : default;

                // Filas PROPIAS de la parte que ya están aprobadas y vigentes para el documento del sujeto:
                // son las únicas que pueden representar el estado de la parte sin referenciar otro trámite.
                var vigentesLocales = instance.BiometricValidations
                    .Where(v => string.Equals(v.PartyRole, parte, StringComparison.OrdinalIgnoreCase)
                                && BiometricRules.EsAprobadaVigenteParaTramite(v, instance.Status, now, hitos.Salida, hitos.Aprobacion)
                                && BiometricRules.DocumentoCoincide(v, subject.TipoDocumento, documentoSujeto))
                    .ToList();
                if (vigentesLocales.Count > 0)
                {
                    vigentesPorClave[clave] = vigentesLocales.Select(v => v.Id).ToHashSet();
                    // La más reciente manda: si hubo varias aprobaciones vigentes, la última aprobación es la
                    // que el gestor considera actual.
                    prevalecientePorClave[clave] = vigentesLocales
                        .OrderByDescending(v => v.ValidatedAt ?? v.CreatedAt)
                        .First().Id;
                    continue;
                }

                // Fuera de borrador se sigue mostrando la identidad con la que salió o se aprobó, aunque haya vencido.
                var source = await IdentityApprovalResolver.ReferenciadaParaTramiteAsync(
                    repo, instance, subject.TipoDocumento.Trim(), documentoSujeto, now, ct);
                if (source is null)
                    continue;

                // La identidad referenciada solo se agrega si no está ya en el listado: la consulta busca por
                // documento en TODO el tenant y puede devolver una fila de este mismo trámite (p.ej. rotulada
                // con otro rol o sin rol).
                //
                // Cuando ya está, NO basta con marcarla como prevaleciente: los consumidores emparejan POR
                // ROL, así que una fila de este trámite rotulada con el otro rol subía a la primera posición
                // pero seguía sin representar a esta parte, y la parte se veía sin identidad vigente. Se
                // re-rotula con la parte actual (mismo criterio que la fila que se agrega desde otro
                // trámite), salvo que la etiqueta que trae sea LEGÍTIMA: si OTRO actor —de este rol o de
                // otro— tiene ese mismo documento, la fila es suya y robársela lo dejaría sin identidad.
                var indiceExistente = dtos.FindIndex(d => d.Id == source.Id);
                if (indiceExistente < 0)
                {
                    dtos.Add(IniciarBiometriaHandler.ToDto(source, now, actor.Ordinal) with { PartyRole = parte });
                }
                else if (!string.Equals(dtos[indiceExistente].PartyRole, parte, StringComparison.OrdinalIgnoreCase)
                         && !EsDeOtroActor(dtos[indiceExistente], actor, instance))
                {
                    dtos[indiceExistente] = dtos[indiceExistente] with { PartyRole = parte, Ordinal = actor.Ordinal };
                }

                prevalecientePorClave[clave] = source.Id;
                vigentesPorClave[clave] = new HashSet<Guid> { source.Id };
            }
        }

        // HU #11665 — motivos INFORMATIVOS: el rol jurídico está completo, pero no se le envía nada
        // porque ya está cubierta (algún actor). Se derivan de lo que este handler YA resolvió —la
        // cobertura del baúl y la identidad aprobada vigente (propia o referenciada)—, que son los
        // pasos 1 y 2 de la precedencia que evalúa el disparador río abajo. Cero consultas nuevas.
        foreach (var parte in rolesJuridicos)
        {
            if (motivosNoEnvio.Exists(m => string.Equals(m.Parte, parte, StringComparison.OrdinalIgnoreCase)))
                continue; // Ya hay un motivo de datos: ese manda, es el que el gestor debe corregir.

            var informativo = EnvioValidacionBloqueoRules.DesdeCobertura(
                firmaBaulPartes.Contains(parte, StringComparer.OrdinalIgnoreCase),
                prevalecientePorClave.Keys.Any(k => EsClaveDelRol(k, parte)));
            if (informativo is not null)
                motivosNoEnvio.Add(new EnvioValidacionMotivoDto(parte, informativo.Codigo, informativo.Informativo));
        }

        // ADR-0053 — estampa `Ordinal` en TODAS las entradas (incluidas las que ya existían en
        // `instance.BiometricValidations` antes del bucle, que se construyeron sin saber a qué actor
        // pertenecían): empareja por (PartyRole, DocumentNumber) contra el mapa resuelto arriba. Con un
        // solo actor por rol, cada entrada recibe `Ordinal = 1` — idéntico en efecto a antes de ADR-0053
        // (el campo simplemente no existía).
        dtos = dtos
            .Select(dto => dto.PartyRole is not null && dto.DocumentNumber is not null
                && ordinalPorClaveDocumento.TryGetValue((dto.PartyRole, dto.DocumentNumber.Trim()), out var ordinal)
                    ? dto with { Ordinal = ordinal }
                    : dto)
            .ToList();

        // Bug #15279 — vencidos: quien firma, sin cobertura (ni fila vigente, referenciada o baúl) y con la aprobada propia vencida.
        var vencidos = new List<IdentidadVencidaActorDto>();
        foreach (var actor in instance.Actors.OrderBy(a => a.ActorType, StringComparer.Ordinal).ThenBy(a => a.Ordinal))
        {
            var parte = actor.ActorType.ToLowerInvariant();
            var subject = IdentitySubjectResolver.For(actor);
            if (!PartesDeclaradas.Incluye(Estados.FirmaGate.PartesQueFirman(instance), parte)
                || string.IsNullOrWhiteSpace(subject.TipoDocumento) || string.IsNullOrWhiteSpace(subject.NumeroDocumento))
                continue;

            var documento = subject.NumeroDocumento.Trim();
            if (prevalecientePorClave.ContainsKey(parte) || prevalecientePorClave.ContainsKey($"{parte}#{actor.Ordinal}")
                || firmaBaulActores.Exists(f => f.Ordinal == actor.Ordinal
                    && string.Equals(f.Parte, parte, StringComparison.OrdinalIgnoreCase))
                || !await IdentidadVencidaRevalidacion.VencioAsync(
                    repo, instance, parte, subject.TipoDocumento.Trim(), documento, now, ct))
                continue;

            vencidos.Add(new IdentidadVencidaActorDto(parte, documento, actor.Ordinal));
        }

        if (vencidos.Count > 0)
        {
            dtos = dtos
                .Select(dto => vencidos.Exists(v =>
                    (dto.PartyRole is null || string.Equals(dto.PartyRole, v.Parte, StringComparison.OrdinalIgnoreCase))
                    && string.Equals(dto.DocumentNumber?.Trim(), v.Documento, StringComparison.OrdinalIgnoreCase))
                        ? dto with { IdentidadVencida = true }
                        : dto)
                .ToList();
        }

        // Bug #15224 (A-02) — la aprobación de quien ya no ocupa el rol sigue intacta en BD (la conservan sus otros trámites),
        // pero en ESTE trámite se muestra como expirada: no representa a la persona actual.
        dtos = dtos
            .Select(dto => EsAprobadaDeQuienYaNoOcupaElRol(dto, instance)
                ? dto with { Status = BiometricEstados.Expirado }
                : dto)
            .ToList();

        // Bug #11615 — la entrada aprobada y vigente de cada clave prevalece sobre sus intentos
        // rechazados / expirados / en vuelo, que pasan a `supersededValidations`.
        var (validations, superseded) = BiometricListPrevalence.Apply(
            dtos, prevalecientePorClave, vigentesPorClave, documentoPorClave, esTraspaso);

        return (new BiometricValidationsResponse(
            validations,
            providerOptions.Provider,
            firmaBaulPartes,
            superseded.Count > 0 ? superseded : null,
            motivosNoEnvio.Count > 0 ? motivosNoEnvio : null,
            firmaBaulActores.Count > 0 ? firmaBaulActores : null,
            vencidos.Count > 0 ? vencidos : null), null);
    }

    private static bool EsAprobadaDeQuienYaNoOcupaElRol(BiometricValidationDto dto, ProcedureInstance instance)
    {
        if (dto.Status != BiometricEstados.Aprobado || dto.PartyRole is null
            || TramiteEstado.CongelaValidacionIdentidad(instance.Status) || instance.Status == TramiteEstado.Aprobado)
            return false;

        var sujetos = instance.Actors
            .Where(a => string.Equals(a.ActorType, dto.PartyRole, StringComparison.OrdinalIgnoreCase))
            .Select(IdentitySubjectResolver.For)
            .Where(s => !string.IsNullOrWhiteSpace(s.NumeroDocumento))
            .ToList();
        return sujetos.Count > 0 && !sujetos.Exists(s =>
            string.Equals(s.NumeroDocumento!.Trim(), dto.DocumentNumber?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>¿La clave (rol, o "rol#ordinal") pertenece al rol dado?</summary>
    private static bool EsClaveDelRol(string clave, string rol) =>
        string.Equals(clave, rol, StringComparison.OrdinalIgnoreCase)
        || clave.StartsWith(rol + "#", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ¿La etiqueta de rol que ya trae la entrada pertenece legítimamente a OTRO actor del trámite
    /// (de este mismo rol o de otro)? Lo es cuando el sujeto de identidad de ese otro actor tiene el
    /// mismo documento que la entrada. En ese caso la fila no se re-rotula/reasigna: hacerlo dejaría sin
    /// identidad vigente al actor que sí la tenía.
    ///
    /// <para>ADR-0053 (Múltiple Propietario) — generaliza la comprobación anterior ("¿pertenece a OTRA
    /// PARTE?", solo entre roles distintos) a "¿pertenece a OTRO ACTOR?" (cualquier rol, incluido el
    /// mismo): con 2+ actores por rol, un copropietario del MISMO rol que <paramref name="actorActual"/>
    /// también puede ser el dueño legítimo de la fila.</para>
    /// </summary>
    private static bool EsDeOtroActor(
        BiometricValidationDto dto, ProcedureInstanceActor actorActual, ProcedureInstance instance)
    {
        if (dto.PartyRole is null || string.IsNullOrWhiteSpace(dto.DocumentNumber))
            return false;

        foreach (var otro in instance.Actors)
        {
            if (otro.Id == actorActual.Id)
                continue;
            if (!string.Equals(otro.ActorType, dto.PartyRole, StringComparison.OrdinalIgnoreCase))
                continue;

            var subject = IdentitySubjectResolver.For(otro);
            if (!string.IsNullOrWhiteSpace(subject.NumeroDocumento)
                && string.Equals(subject.NumeroDocumento.Trim(), dto.DocumentNumber.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>Comparador de (rol, documento) case-insensitive para <c>ordinalPorClaveDocumento</c>.</summary>
    private sealed class RolDocumentoComparer : IEqualityComparer<(string Rol, string Documento)>
    {
        public bool Equals((string Rol, string Documento) x, (string Rol, string Documento) y) =>
            string.Equals(x.Rol, y.Rol, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Documento, y.Documento, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Rol, string Documento) obj) =>
            HashCode.Combine(
                obj.Rol.ToUpperInvariant(),
                obj.Documento.ToUpperInvariant());
    }

    /// <summary>
    /// ADR-0051 — orden de exposición cuando <c>biometricActors</c> sí trae roles: mismo orden que el
    /// arreglo previo a esta llave (<c>["comprador","vendedor"]</c>), con <c>locatario</c> al final por
    /// si algún día valida identidad (hoy ninguna llave lo declara).
    /// </summary>
}

// ── Handler 2: info por token (público) ─────────────────────────────────────

/// <summary>
/// Vista pública por token (magic-link). No filtra existencia: token desconocido → not_found
/// genérico. Marca y persiste <c>expirado</c> si pasó <c>expires_at</c> y aún no estaba resuelta.
/// </summary>
public sealed class GetBiometriaByTokenHandler(IProcedureInstanceRepository repo)
{
    public async Task<(BiometriaPublicViewDto? Result, string? Error)> HandleAsync(
        string token,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return (null, "not_found");

        var v = await repo.GetBiometricByTokenHashAsync(BiometricToken.Hash(token), ct);
        if (v is null)
            return (null, "not_found");

        var now = DateTimeOffset.UtcNow;
        // Bug #13055 — abrir el enlace de un trámite anulado o revocado no cambia la validación.
        if (IsExpirable(v) && now > v.ExpiresAt && !v.CongeladaPorTramite)
        {
            v.Status = BiometricEstados.Expirado;
            v.UpdatedAt = now;
            await repo.SaveChangesAsync(ct);
        }

        var expired = v.Status == BiometricEstados.Expirado
            || (IsExpirable(v) && now > v.ExpiresAt);
        return (new BiometriaPublicViewDto(v.Status, v.PartyRole, v.Name, v.Attempts, v.MaxAttempts, expired), null);
    }

    internal static bool IsExpirable(ProcedureInstanceBiometricValidation v) =>
        v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso;
}

// ── Handler 3: completar (público) ──────────────────────────────────────────

/// <summary>
/// Completa la biométrica con las 3 fotos (público vía magic-link). Guard atómico: rechaza si
/// la validación está expirada, agotó intentos (>= max) o no está en estado (enviado|rechazado|en_proceso).
/// Pasa a en_proceso, almacena las fotos, corre el scorer MOCK y resuelve a aprobado/rechazado
/// con score/detalle/validado_at. Incrementa intentos en CADA intento.
/// </summary>
public sealed class CompletarBiometriaHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    IBiometricScorer scorer,
    BiometricsProviderOptions? proveedor = null)
{
    public async Task<(CompletarBiometriaResult? Result, string? Error)> HandleAsync(
        string token,
        CompletarBiometriaInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return (null, "not_found");

        var v = await repo.GetBiometricByTokenHashAsync(BiometricToken.Hash(token), ct);
        if (v is null)
            return (null, "not_found");

        // Bug #13055 — trámite anulado o revocado: el enlace ya no admite intentos y la validación
        // conserva su estado.
        if (v.CongeladaPorTramite)
            return (null, "tramite_inactivo");

        // HU #13284 — el token del flujo manual se busca por el mismo hash que el magic-link mock: este flujo
        // (3 fotos + scorer mock) NO puede completar ni aprobar una validación manual; la captura manual y su
        // revisión humana son otro flujo (Feature B/C).
        if (string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.Ordinal))
            return (null, "estado_invalido");

        // Bug #15224 — con un proveedor real, el scorer de pruebas no puede aprobar un enlace antiguo.
        if (proveedor is not null && !string.Equals(proveedor.Provider, BiometricProviders.Mock, StringComparison.OrdinalIgnoreCase))
            return (null, "estado_invalido");

        var now = DateTimeOffset.UtcNow;

        // Expiración: marca expirado y rechaza el intento.
        if (GetBiometriaByTokenHandler.IsExpirable(v) && now > v.ExpiresAt)
        {
            v.Status = BiometricEstados.Expirado;
            v.UpdatedAt = now;
            await repo.SaveChangesAsync(ct);
            return (null, "expirada");
        }

        // Solo se puede (re)intentar desde enviado/rechazado/en_proceso; aprobado/expirado son terminales.
        if (v.Status is BiometricEstados.Aprobado or BiometricEstados.Expirado)
            return (null, "estado_invalido");

        if (v.Attempts >= v.MaxAttempts)
            return (null, "intentos_agotados");

        // Lee las 3 fotos a memoria (el scorer es mock; el almacenamiento persiste el binario).
        var rostro = await ReadAsync(input.Rostro, ct);
        var frontal = await ReadAsync(input.CedulaFrontal, ct);
        var reverso = await ReadAsync(input.CedulaReverso, ct);

        v.Status = BiometricEstados.EnProceso;
        v.Attempts += 1;
        v.UpdatedAt = now;

        // Persiste las fotos presentes (reusa IAttachmentStorage con tipos biometric_*).
        // El scorer mock solo se usa en validaciones ligadas a una instancia de trámite (HU #10865).
        var instanceIdForStorage = v.ProcedureInstanceId.GetValueOrDefault();
        if (rostro is { Length: > 0 })
            v.FacePhotoPath = (await storage.SaveAsync(instanceIdForStorage, "biometric_rostro", "rostro", new MemoryStream(rostro), ct)).StoragePath;
        if (frontal is { Length: > 0 })
            v.IdFrontPhotoPath = (await storage.SaveAsync(instanceIdForStorage, "biometric_cedula_frontal", "cedula_frontal", new MemoryStream(frontal), ct)).StoragePath;
        if (reverso is { Length: > 0 })
            v.IdBackPhotoPath = (await storage.SaveAsync(instanceIdForStorage, "biometric_cedula_reverso", "cedula_reverso", new MemoryStream(reverso), ct)).StoragePath;

        var score = scorer.Score(new BiometricPhotos(rostro, frontal, reverso));

        v.Score = score.Score;
        v.Detail = JsonSerializer.Serialize(new
        {
            score = score.Score,
            aprobado = score.Aprobado,
            motivo = score.Motivo,
            scorer = "mock",
            evaluado_at = now,
        });

        if (score.Aprobado)
        {
            v.Approve(now); // estado + validated_at + estampa valid_until
        }
        else
        {
            v.Status = BiometricEstados.Rechazado;
        }

        await repo.SaveChangesAsync(ct);
        return (new CompletarBiometriaResult(v.Status, score.Score, score.Motivo), null);
    }

    private static async Task<byte[]?> ReadAsync(Stream? stream, CancellationToken ct)
    {
        if (stream is null)
            return null;
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        return ms.ToArray();
    }
}

// ── Handler: simular biométrica (autenticado, mock — sin fotos) ───────────────

/// <summary>
/// Aprueba directamente la biométrica de una parte (acción MOCK que sustituye el flujo de captura de
/// 3 fotos por un botón "Simular validación"). Mismo patrón que <see cref="SimularFirmaHandler"/>.
/// <para><paramref name="parte"/> vacía → <c>"comprador"</c> (matrícula, única parte); debe ser
/// <c>"comprador"</c>|<c>"vendedor"</c> (else <c>parte_invalida</c>). Resuelve el actor de esa parte
/// (comprador→BUYER/"comprador", vendedor→OWNER/"vendedor"); si falta → <c>actor_requerido</c>.</para>
/// Idempotente: si ya hay una validación <c>aprobado</c> para la parte, la devuelve sin cambios. Si no,
/// crea/actualiza la validación con estado <c>aprobado</c>, score 95, proveedor/scorer "mock" y los
/// datos del actor. Devuelve el mismo <see cref="BiometricValidationDto"/> que la lista.
/// </summary>
public sealed class SimularBiometriaHandler(
    IProcedureInstanceRepository repo,
    IdentityValidationResultApplier? bitacora = null,
    IIdentityRoundsPolicy? rondas = null,
    BiometricsProviderOptions? proveedor = null)
{
    private const int MockScore = 95;

    /// <summary>Bug #15224 — con un proveedor real no se puede aprobar por simulación.</summary>
    public const string ProveedorNoPermiteSimular = "proveedor_no_permite_simular";

    public async Task<(BiometricValidationDto? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        string? parte,
        string? documento = null,
        CancellationToken ct = default)
    {
        var normalized = string.IsNullOrWhiteSpace(parte)
            ? BiometricRules.ParteComprador
            : parte.Trim().ToLowerInvariant();
        if (normalized is not (BiometricRules.ParteComprador or BiometricRules.ParteVendedor))
            return (null, "parte_invalida");

        // Bug #15224 (K-10) — aprobar sin verificar solo existe para el proveedor de pruebas; con uno real se rechaza en servidor.
        if (proveedor is not null && !string.Equals(proveedor.Provider, BiometricProviders.Mock, StringComparison.OrdinalIgnoreCase))
            return (null, ProveedorNoPermiteSimular);

        var instance = await repo.GetByIdWithBiometricsAndActorsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "instance_not_found");

        // Bug #13055 — sobre un trámite anulado o revocado no se aprueba ninguna identidad.
        if (TramiteEstado.CongelaValidacionIdentidad(instance.Status))
            return (null, "tramite_inactivo");

        var now = DateTimeOffset.UtcNow;

        // ADR-0053 (Múltiple Propietario) — actor por el documento DECLARADO (con 1 solo actor en el rol,
        // caso mayoritario, el documento es irrelevante y cae siempre a ese único actor: cero regresión).
        var actoresDelRol = instance.Actors
            .Count(a => string.Equals(a.ActorType, normalized, StringComparison.OrdinalIgnoreCase));
        var actor = IdentitySubjectResolver.ActorPorDocumento(instance, normalized, documento);
        if (actor is null)
            return (null, "actor_requerido");

        // Sujeto de identidad (HU #10688): natural → actor; jurídica → representante legal. La validación se
        // ancla al documento/correo del sujeto para que la PJ quede firmada por el RL, no por el NIT.
        var subject = IdentitySubjectResolver.For(actor);

        // Idempotencia por parte. Con 2+ actores del mismo rol, se exige ADEMÁS el documento del sujeto
        // ya resuelto: sin esta guarda, "simular" reusaba (¡y sobrescribía nombre/documento!) la fila del
        // OTRO copropietario en vez de crear la suya. Con 1 solo actor en el rol (caso mayoritario) NO se
        // exige documento — mismo comportamiento de siempre: la fila existente de la parte se reutiliza y
        // se refresca con los datos del actor aunque su documento haya cambiado (p.ej. una corrección),
        // que es justo lo que este flujo mock ya hacía.
        var salida = IdentityApprovalResolver.TieneVencidaLocal(instance, now)
            ? await IdentityApprovalResolver.SalidaDeBorradorAsync(repo, instance, ct)
            : null;
        var existing = instance.BiometricValidations.FirstOrDefault(v =>
            string.Equals(v.PartyRole, normalized, StringComparison.OrdinalIgnoreCase)
            && (actoresDelRol <= 1
                || BiometricRules.DocumentoCoincide(v, subject.TipoDocumento, subject.NumeroDocumento))
            && !BiometricRules.EsAprobadaDeOtraPersona(v, subject.TipoDocumento, subject.NumeroDocumento)
            // Bug #15279 — la aprobada vencida queda como historial; se crea una fila nueva.
            && !IdentidadVencidaRevalidacion.YaNoBloquea(v, instance, now, salida));
        if (existing is { Status: BiometricEstados.Aprobado })
            return (IniciarBiometriaHandler.ToDto(existing, now, actor.Ordinal), null);

        // La aprobación manual solo la decide un revisor humano (Super Admin FLIT) desde la revisión manual. Este
        // flujo mock NO puede aprobar una validación de proveedor manual: ni la pendiente de revisión ni ninguna
        // otra que aún no esté aprobada. Sin esta guarda, el paso de identidad del wizard la aprobaba sola.
        if (existing is not null
            && string.Equals(existing.Provider, BiometricProviders.Manual, StringComparison.Ordinal))
            return (null, "validacion_manual");

        var detalle = JsonSerializer.Serialize(new
        {
            score = MockScore,
            aprobado = true,
            motivo = "simulada",
            scorer = "mock",
            proveedor = "mock",
            evaluado_at = now,
        });

        ProcedureInstanceBiometricValidation validation;
        if (existing is not null)
        {
            // Reusa la validación existente (p.ej. enviado/rechazado): pásala a aprobado.
            validation = existing;
            validation.Score = MockScore;
            validation.Detail = detalle;
            validation.Name = subject.Nombre ?? actor.FullName;
            validation.DocumentType = subject.TipoDocumento ?? actor.DocumentType;
            validation.DocumentNumber = subject.NumeroDocumento ?? actor.DocumentNumber;
            validation.Email = subject.Email ?? string.Empty;
            validation.RegisteredEmail = subject.Email ?? string.Empty;
            validation.Approve(now); // estado + validated_at + estampa valid_until + updated_at
        }
        else
        {
            validation = new ProcedureInstanceBiometricValidation
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProcedureInstanceId = id,
                PartyRole = normalized,
                Name = subject.Nombre ?? actor.FullName,
                DocumentType = subject.TipoDocumento ?? actor.DocumentType,
                DocumentNumber = subject.NumeroDocumento ?? actor.DocumentNumber,
                Email = subject.Email ?? string.Empty,
                RegisteredEmail = subject.Email ?? string.Empty,
                Status = BiometricEstados.Aprobado,
                ApprovalOrigin = BiometricApprovalOrigins.Automatica,
                TokenHash = BiometricToken.Hash(BiometricToken.Generate()),
                ExpiresAt = now.AddHours(BiometricRules.TokenTtlHoras),
                Attempts = 0,
                MaxAttempts = BiometricRules.MaxIntentos,
                Score = MockScore,
                Detail = detalle,
                ValidatedAt = now,
                ValidUntil = BiometricRules.FechaFinVigencia(now), // estampa el fin de vigencia
                CreatedAt = now,
            };
            await IdentityRoundsCupo.AplicarAlCrearAsync(rondas, validation, ct);
            instance.BiometricValidations.Add(validation);
            // PK store-generated (uuidv7) con Id ya seteado: marcar Added explícito para forzar INSERT.
            repo.Add(validation);
        }

        // La frase va en el mismo guardado. ApplyAsync no sirve aquí: la fila ya quedó Aprobado
        // y esa ruta sale sin escribir. CreatedBy sigue null → «Sistema · Validación de identidad».
        if (bitacora is not null)
            await bitacora.EncolarFraseDeParteAsync(validation, approved: true, now, ct);

        await repo.SaveChangesAsync(ct);
        return (IniciarBiometriaHandler.ToDto(validation, now, actor.Ordinal), null);
    }
}

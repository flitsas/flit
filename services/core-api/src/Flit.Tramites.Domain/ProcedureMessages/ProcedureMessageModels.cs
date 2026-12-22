using Flit.Queries.Domain.Tenancy;

namespace Flit.Tramites.Domain.ProcedureMessages;

/// <summary>
/// Lado del autor de un mensaje del muro (Épica #14775, HU 2.1, ADR-0091).
/// El servidor siempre deriva este valor desde los claims JWT; nunca se acepta del cuerpo HTTP.
/// </summary>
public static class ProcedureMessageAuthorSide
{
    public const string SuperAdmin = "SUPER_ADMIN";
    public const string Ot = "OT";
    public const string Gestor = "GESTOR";
}

/// <summary>
/// Estados del registro outbox de despacho de correo por mensaje publicado.
/// </summary>
public static class ProcedureMessageDispatchStatus
{
    public const string Pendiente = "pendiente";
    public const string Encolado = "encolado";
    public const string Enviado = "enviado";
    public const string Fallido = "fallido";
    public const string Omitido = "omitido";
}

/// <summary>
/// Motivos normalizados (sin PII) de fallo u omisión de despacho de correo.
/// </summary>
public static class ProcedureMessageFailureReasons
{
    public const string SinDestinatarioConfigurado = "sin_destinatario_configurado";
    public const string ErrorEnvioSmtp = "error_envio_smtp";

    /// <summary>
    /// HU #15075/#15080 (CR-1): fallo al componer el correo o al resolver canal, tema o dominio de la empresa,
    /// antes de llegar al proveedor. Sin sufijo ni detalle de la excepción (sin PII, SP-17).
    /// </summary>
    public const string ErrorComposicion = "error_composicion";

    /// <summary>Bug #15095: el trámite quedó en estado final antes de encolar el aviso del muro.</summary>
    public const string TramiteAnulado = "tramite_anulado";

    public const string TramiteAprobado = "tramite_aprobado";

    public const string TramiteRevocado = "tramite_revocado";
}

/// <summary>
/// Códigos de error de negocio devueltos por las operaciones del muro de mensajes.
/// </summary>
public static class ProcedureMessageErrorCodes
{
    public const string NotFound = "tramite_o_mensaje_no_encontrado";
    public const string Forbidden = "acceso_denegado";
    public const string NotAuthor = "no_es_autor_del_mensaje";
    public const string OrganismoNoAsignado = "organismo_no_asignado";
    public const string EmptyBody = "mensaje_vacio";
    public const string MaxCharactersExceeded = "limite_caracteres_excedido";
    public const string NoChanges = "sin_cambios";
    public const string HiloSoloLectura = "hilo_solo_lectura";

    /// <summary>SP-19 (decisión del usuario 2026-12-15): el mensaje ya tiene <see cref="ProcedureMessageLimits.MaxRevisionsPerMessage"/> revisiones ⇒ 422.</summary>
    public const string LimiteRevisionesExcedido = "limite_revisiones_excedido";
}

/// <summary>
/// Topes fijos del muro de mensajes (no configurables).
/// </summary>
public static class ProcedureMessageLimits
{
    /// <summary>SP-19: máximo de revisiones por mensaje; la edición número 21 se rechaza sin crear revisión.</summary>
    public const int MaxRevisionsPerMessage = 20;

    /// <summary>Literal mostrado al usuario cuando se alcanza <see cref="MaxRevisionsPerMessage"/> (contrato §4).</summary>
    public const string MaxRevisionsMessage = "Este mensaje alcanzó el límite de ediciones; publica uno nuevo.";
}

/// <summary>
/// Identidad del llamador derivada exclusivamente del contexto autenticado (JWT) y de la ruta (SP-8).
/// <see cref="Viewer"/> lo fija el endpoint; el lado del autor sale de él, nunca del cuerpo ni de la query.
/// </summary>
/// <param name="TenantId">Empresa gestora del token (viewer <see cref="ProcedureMessageViewer.Gestor"/>).</param>
/// <param name="NetworkScope">Alcance de la cabeza de red (viewer <see cref="ProcedureMessageViewer.Red"/>).</param>
public sealed record ProcedureMessageCaller(
    Guid UserId,
    string DisplayName,
    ProcedureMessageViewer Viewer,
    Guid? OtTenantId = null,
    Guid? TransitOfficeIdOverride = null,
    Guid? TenantId = null,
    TenantScope? NetworkScope = null)
{
    /// <summary>Lado del autor que publica este viewer; <c>null</c> para la cabeza de red (no publica ni edita).</summary>
    public string? Side => Viewer switch
    {
        ProcedureMessageViewer.Gestor => ProcedureMessageAuthorSide.Gestor,
        ProcedureMessageViewer.Ot => ProcedureMessageAuthorSide.Ot,
        ProcedureMessageViewer.SuperAdmin => ProcedureMessageAuthorSide.SuperAdmin,
        _ => null,
    };

    public bool IsSuperAdmin => Viewer == ProcedureMessageViewer.SuperAdmin;

    /// <summary>Usuario del organismo de tránsito (ruta OT).</summary>
    public static ProcedureMessageCaller ForOt(Guid userId, string displayName, Guid? otTenantId) =>
        new(userId, displayName, ProcedureMessageViewer.Ot, OtTenantId: otTenantId);

    /// <summary>Super Admin por la ruta SA o, con <paramref name="transitOfficeIdOverride"/>, por el hub OT.</summary>
    public static ProcedureMessageCaller ForSuperAdmin(Guid userId, string displayName, Guid? transitOfficeIdOverride = null) =>
        new(userId, displayName, ProcedureMessageViewer.SuperAdmin, TransitOfficeIdOverride: transitOfficeIdOverride);

    /// <summary>Usuario de la empresa gestora del trámite (ruta <c>/api/v1/tramites/instances/{id}/messages</c>).</summary>
    public static ProcedureMessageCaller ForGestor(Guid userId, string displayName, Guid tenantId) =>
        new(userId, displayName, ProcedureMessageViewer.Gestor, TenantId: tenantId);

    /// <summary>Cabeza de red en solo lectura (ruta <c>/api/v1/tramites/network/instances/{id}/messages</c>).</summary>
    public static ProcedureMessageCaller ForRed(Guid userId, TenantScope scope) =>
        new(userId, string.Empty, ProcedureMessageViewer.Red, NetworkScope: scope);
}

/// <summary>
/// Revisión histórica inmutable de un mensaje editado (para el desplegable "ver original").
/// </summary>
public sealed record ProcedureMessageRevisionItem(
    Guid Id,
    int RevisionNumber,
    string PreviousBody,
    DateTimeOffset PreviousRecordedAt,
    DateTimeOffset EditedAt);

/// <summary>
/// Mensaje publicado en un hilo del muro con su historial completo de revisiones.
/// Sin <c>AuthorUserId</c> ni <c>EditedBy</c> (SP-11): la autoría propia se expone solo como <see cref="IsOwnMessage"/>.
/// <see cref="DispatchStatus"/> solo viaja en la respuesta 201 del POST (<c>pendiente</c> | <c>omitido</c>).
/// </summary>
public sealed record ProcedureMessageItem(
    Guid Id,
    Guid ProcedureInstanceId,
    string Thread,
    string AuthorSide,
    string AuthorDisplayName,
    string? AuthorEntityName,
    string Body,
    bool IsEdited,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt,
    bool IsOwnMessage,
    IReadOnlyList<ProcedureMessageRevisionItem> Revisions,
    string? DispatchStatus = null);

/// <summary>
/// Pestaña que puede ver quien llama (contrato §3.1): hilo, si es de solo lectura y si hoy puede publicar en él.
/// </summary>
public sealed record ProcedureMessageThreadCapability(
    string Thread,
    bool ReadOnly,
    bool CanPublish,
    string? CannotPublishCode);

/// <summary>
/// Vista de UN hilo del muro de un trámite con metadatos de configuración y pestañas disponibles.
/// DTO por audiencia (SP-11): <see cref="TransitOfficeId"/> solo a OT y SA; <see cref="CounterpartRecipientsCount"/>
/// solo al Super Admin; <see cref="CounterpartHasRecipients"/> solo es <c>true</c> en hilos donde se puede publicar.
/// </summary>
public sealed record ProcedureMessageThreadResult(
    Guid ProcedureInstanceId,
    string ReferenceNumber,
    string Thread,
    Guid? TransitOfficeId,
    string? TransitOfficeName,
    string? CompanyName,
    int MaxCharacters,
    bool CanPublish,
    bool ReadOnly,
    string? CannotPublishCode,
    string? CannotPublishReason,
    bool CounterpartHasRecipients,
    int? CounterpartRecipientsCount,
    IReadOnlyList<ProcedureMessageThreadCapability> AvailableThreads,
    IReadOnlyList<ProcedureMessageItem> Messages);

public enum ProcedureMessageOperationStatus
{
    Ok,
    NotFound,
    Forbidden,
    OrganismoNoAsignado,
    ValidationError,
    ReadOnly,
}

public sealed record ProcedureMessageOperationResult<T>(
    ProcedureMessageOperationStatus Status,
    T? Value = default,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    int? MaxCharacters = null)
{
    public static ProcedureMessageOperationResult<T> Ok(T value) =>
        new(ProcedureMessageOperationStatus.Ok, value);

    public static ProcedureMessageOperationResult<T> NotFound(string message = "Recurso no encontrado.") =>
        new(ProcedureMessageOperationStatus.NotFound, default, ProcedureMessageErrorCodes.NotFound, message);

    public static ProcedureMessageOperationResult<T> Forbidden(string code, string message) =>
        new(ProcedureMessageOperationStatus.Forbidden, default, code, message);

    public static ProcedureMessageOperationResult<T> ReadOnly(string message = "Este hilo es de solo lectura para tu perfil.") =>
        new(ProcedureMessageOperationStatus.ReadOnly, default, ProcedureMessageErrorCodes.HiloSoloLectura, message);

    public static ProcedureMessageOperationResult<T> OrganismoNoAsignado(string message) =>
        new(ProcedureMessageOperationStatus.OrganismoNoAsignado, default, ProcedureMessageErrorCodes.OrganismoNoAsignado, message);

    public static ProcedureMessageOperationResult<T> ValidationError(
        string code,
        string message,
        int? maxCharacters = null) =>
        new(ProcedureMessageOperationStatus.ValidationError, default, code, message, maxCharacters);
}

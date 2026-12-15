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

    public static string Counterpart(string authorSide) =>
        string.Equals(authorSide, SuperAdmin, StringComparison.Ordinal) ? Ot : SuperAdmin;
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
}

/// <summary>
/// Identidad del llamador derivada exclusivamente del contexto autenticado (JWT).
/// </summary>
public sealed record ProcedureMessageCaller(
    Guid UserId,
    string DisplayName,
    string Side,
    bool IsSuperAdmin,
    Guid? OtTenantId = null,
    Guid? TransitOfficeIdOverride = null);

/// <summary>
/// Revisión histórica inmutable de un mensaje editado (para el desplegable "ver original").
/// </summary>
public sealed record ProcedureMessageRevisionItem(
    Guid Id,
    int RevisionNumber,
    string PreviousBody,
    DateTimeOffset PreviousRecordedAt,
    DateTimeOffset EditedAt,
    Guid EditedBy);

/// <summary>
/// Mensaje publicado en el muro de un trámite con su historial completo de revisiones.
/// </summary>
public sealed record ProcedureMessageItem(
    Guid Id,
    Guid ProcedureInstanceId,
    string AuthorSide,
    Guid AuthorUserId,
    string AuthorDisplayName,
    string Body,
    bool IsEdited,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt,
    bool IsOwnMessage,
    IReadOnlyList<ProcedureMessageRevisionItem> Revisions);

/// <summary>
/// Vista completa del muro de mensajes de un trámite junto con metadatos de configuración.
/// </summary>
public sealed record ProcedureMessageThreadResult(
    Guid ProcedureInstanceId,
    string ReferenceNumber,
    Guid? TransitOfficeId,
    string? TransitOfficeName,
    int MaxCharacters,
    bool CanPublish,
    string? CannotPublishReason,
    bool CounterpartHasRecipients,
    int CounterpartRecipientsCount,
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

    public static ProcedureMessageOperationResult<T> OrganismoNoAsignado(string message) =>
        new(ProcedureMessageOperationStatus.OrganismoNoAsignado, default, ProcedureMessageErrorCodes.OrganismoNoAsignado, message);

    public static ProcedureMessageOperationResult<T> ValidationError(
        string code,
        string message,
        int? maxCharacters = null) =>
        new(ProcedureMessageOperationStatus.ValidationError, default, code, message, maxCharacters);
}

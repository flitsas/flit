namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>HU #15253 — un cambio de documento hecho por el Super Admin, tal como queda en Auditoría.</summary>
public sealed record CambioDocumentoAuditado(
    Guid TenantId,
    Guid TramiteId,
    string Radicado,
    string Documento,
    string Operacion,
    Guid? UsuarioId,
    string Motivo,
    DateTimeOffset Fecha,
    string? ClientIp,
    Guid? AttachmentId,
    string? Archivo,
    IReadOnlyList<Guid> AnterioresIds,
    IReadOnlyList<string> AnterioresArchivos,
    IReadOnlyList<Guid> ConsolidadosRetiradosIds)
{
    /// <summary>
    /// Entidad de la línea en <c>admin.tenant_config_audit_logs</c>. La usan el trigger que la hace inalterable (DDL 228)
    /// y la auditoría por compañía, que la excluye.
    /// </summary>
    public const string EntityName = "tramite_documento";

    public const string Alta = "create";
    public const string Reemplazo = "update";
    public const string Retiro = "delete";
}

/// <summary>HU #15253 — línea de auditoría del cambio, en la misma transacción que el documento.</summary>
public interface IRegistroCambioDocumento
{
    /// <summary>Deja la línea pendiente de guardar. Si no se puede armar, lanza y el cambio no se aplica.</summary>
    Task AnotarAsync(CambioDocumentoAuditado cambio, CancellationToken ct = default);

    /// <summary>
    /// Ejecuta <paramref name="antesDeGuardar"/> (lo que escribe de inmediato, p. ej. el soft-delete de la impronta) y
    /// guarda todo lo pendiente en UNA transacción.
    /// </summary>
    Task GuardarAtomicoAsync(Action antesDeGuardar, CancellationToken ct = default);
}

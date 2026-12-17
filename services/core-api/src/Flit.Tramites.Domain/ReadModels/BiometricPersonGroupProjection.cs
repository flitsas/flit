namespace Flit.Tramites.Domain.ReadModels;

/// <summary>
/// Proyección SQL/EF de una fila agrupada por persona (HU #11270): la validación más reciente
/// del documento normalizado + contador de validaciones del grupo.
/// </summary>
public sealed class BiometricPersonGroupProjection
{
    /// <summary>
    /// Compañía dueña de la persona (HU #12706). La persona se agrupa por compañía + documento: la
    /// misma cédula en dos compañías son dos filas, cada una con su historial.
    /// </summary>
    public Guid TenantId { get; init; }
    public Guid LatestValidationId { get; init; }
    public string DocumentType { get; init; } = string.Empty;
    public string DocumentNumber { get; init; } = string.Empty;
    public string DocumentTypeNorm { get; init; } = string.Empty;
    public string DocumentNumberNorm { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ValidatedAt { get; init; }
    public DateTimeOffset? ValidUntil { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public Guid? ProcedureInstanceId { get; init; }
    public string? ReferenceNumber { get; init; }
    public string? Modalidad { get; init; }
    public string? PartyRole { get; init; }
    public string Email { get; init; } = string.Empty;
    public string Provider { get; init; } = string.Empty;
    public int? Score { get; init; }
    /// <summary>URL de captura de la validación más reciente (null si aún no hay enlace).</summary>
    public string? CaptureUrl { get; init; }
    public int ValidationCount { get; init; }
    /// <summary>Intentos consumidos y máximo permitido de la validación MÁS RECIENTE (HU #11505 AC3).</summary>
    public int Attempts { get; init; }
    public int MaxAttempts { get; init; }
    /// <summary>Reenvíos de la fila: rondas usadas = 1 + ResendCount (el reenvío NO reinicia la ronda).</summary>
    public int ResendCount { get; init; }

    /// <summary>Épica #14777 — tope de rondas congelado en la validación más reciente de la persona.</summary>
    public int RondasMaximasAplicables { get; init; } = 3;

    /// <summary>Épica #14777 — si ese tope estaba activo al crear la validación más reciente.</summary>
    public bool LimiteRondasActivo { get; init; } = true;

    /// <summary>
    /// Es la validación PROPIA de un mandatario (persona aparte en la vista: no se mezcla con el trámite ni la
    /// prevalidación del mismo documento, porque no se apalancan entre sí).
    /// </summary>
    public bool EsMandatario { get; init; }
}

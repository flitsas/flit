namespace Flit.Tramites.Domain.Entities;

/// <summary>HU #14310 — estados de la validación en el dispositivo de una foto de la captura manual (lista cerrada).</summary>
public static class ManualPhotoCheckStates
{
    public const string Verificada = "verificada";
    public const string NoVerificada = "no_verificada";

    public static bool IsValid(string? value) => value is Verificada or NoVerificada;
}

/// <summary>HU #14310 — motivos de una foto no verificada (lista cerrada; nunca texto libre del cliente).</summary>
public static class ManualPhotoCheckReasons
{
    public const string SinRostro = "sin_rostro";
    public const string VariosRostros = "varios_rostros";
    public const string SinDocumento = "sin_documento";
    public const string LadoIncorrecto = "lado_incorrecto";
    public const string SinSoporte = "sin_soporte";
    public const string SinResultado = "sin_resultado";

    /// <summary>Épica #14777 — solo de la prueba de vida: no se detectó el giro de cabeza pedido.</summary>
    public const string GiroNoDetectado = "giro_no_detectado";

    public static readonly IReadOnlyList<string> Todos =
        [SinRostro, VariosRostros, SinDocumento, LadoIncorrecto, SinSoporte, SinResultado];

    /// <summary>Épica #14777 — lista cerrada de la prueba de vida (el CHECK de <c>life_check_reason</c> es esta misma).</summary>
    public static readonly IReadOnlyList<string> Vida = [GiroNoDetectado, SinSoporte, SinResultado];

    public static bool IsValid(string? value) => value is not null && Todos.Contains(value);
}

/// <summary>
/// HU #14310 — resultado informativo de la validación de UNA foto (no es un control de seguridad). Invariante: <c>verificada</c>
/// sin motivo; <c>no_verificada</c> siempre con motivo de la lista cerrada.
/// </summary>
public sealed record ManualPhotoCheck
{
    private ManualPhotoCheck(string state, string? reason)
    {
        State = state;
        Reason = reason;
    }

    public string State { get; }

    public string? Reason { get; }

    public static ManualPhotoCheck Verified { get; } = new(ManualPhotoCheckStates.Verificada, null);

    /// <summary>Foto sin resultado utilizable (campo ausente, JSON inválido, valor desconocido).</summary>
    public static ManualPhotoCheck Unknown { get; } = NotVerified(ManualPhotoCheckReasons.SinResultado);

    public static ManualPhotoCheck NotVerified(string reason) => NotVerified(reason, ManualPhotoCheckReasons.Todos);

    /// <summary>No verificada con un motivo de la lista cerrada <paramref name="allowed"/> (p. ej. la de la prueba de vida).</summary>
    public static ManualPhotoCheck NotVerified(string reason, IReadOnlyList<string> allowed)
    {
        if (reason is null || !allowed.Contains(reason))
            throw new ArgumentException("El motivo no está en la lista cerrada.", nameof(reason));
        return new ManualPhotoCheck(ManualPhotoCheckStates.NoVerificada, reason);
    }

    /// <summary>Reconstruye desde columnas; cualquier combinación fuera de la lista cerrada se lee como «sin resultado».</summary>
    public static ManualPhotoCheck? FromColumns(string? state, string? reason) =>
        FromColumns(state, reason, ManualPhotoCheckReasons.Todos);

    /// <summary>Igual que la sobrecarga sin lista, con una lista cerrada de motivos propia.</summary>
    public static ManualPhotoCheck? FromColumns(string? state, string? reason, IReadOnlyList<string> allowed)
    {
        if (state is null)
            return null;
        if (state == ManualPhotoCheckStates.Verificada)
            return Verified;
        return state == ManualPhotoCheckStates.NoVerificada && reason is not null && allowed.Contains(reason)
            ? NotVerified(reason, allowed)
            : Unknown;
    }
}

/// <summary>
/// HU #14310 — resultado de las tres fotos de una captura; Épica #14777 — más la prueba de vida (<see cref="Life"/>, por defecto
/// «no verificada / sin resultado»).
/// </summary>
public sealed record ManualPhotoChecks(
    ManualPhotoCheck Face, ManualPhotoCheck IdFront, ManualPhotoCheck IdBack, ManualPhotoCheck Life = null!)
{
    /// <summary>Resultado de la prueba de vida; sin dato es «no verificada / sin resultado» (así la igualdad es estable).</summary>
    public ManualPhotoCheck Life { get; init; } = Life ?? ManualPhotoCheck.Unknown;

    /// <summary>Envío sin el campo: todas quedan «no verificada / sin resultado».</summary>
    public static ManualPhotoChecks AllUnknown { get; } =
        new(ManualPhotoCheck.Unknown, ManualPhotoCheck.Unknown, ManualPhotoCheck.Unknown);
}

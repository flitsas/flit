namespace Flit.Admin.Application.Plataforma.DrFlit;

/// <summary>
/// Épica #14791 · HU #14924 — productos de la suite donde DR. FLIT puede montarse. Mismos códigos que
/// <c>ProductCodes</c> y que el <c>aud</c> del token. Caja y Persona Natural quedan fuera (ADR-0103).
/// </summary>
public static class DrFlitProducts
{
    public const string Tramites = "tramites";

    /// <summary>Orden en que los lista la pantalla de SuperAdmin.</summary>
    public static IReadOnlyList<string> All { get; } =
        [Tramites, "comparendos", "diagnostico", "flotas", "impuestos", "iruc", "plataforma"];

    /// <summary>Comparación exacta (minúsculas): el <c>aud</c> del token viaja así.</summary>
    public static bool IsKnown(string? product) =>
        product is not null && All.Contains(product, StringComparer.Ordinal);
}

/// <summary>Estado del interruptor de un producto. Sin fila: apagado y <c>RowVersion</c>, <c>UpdatedAt</c> y <c>UpdatedBy</c> null.</summary>
public sealed record DrFlitProductSettingsView(
    string Producto,
    bool UiEnabled,
    long? RowVersion,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy);

public enum DrFlitProductSettingsWriteStatus
{
    Ok,
    Conflict,
    UnknownProduct,
}

/// <summary>
/// Interruptor de DR. FLIT por producto (<c>admin.dr_flit_settings_productos</c>, DDL 223).
/// <para>
/// Las lecturas NUNCA escriben: sin fila el producto está apagado. Solo <see cref="UpdateAsync"/> crea la
/// fila, y lo hace con <c>ON CONFLICT</c> para que dos SuperAdmin no la dupliquen.
/// </para>
/// </summary>
public interface IDrFlitProductSettingsService
{
    /// <summary>Si DR. FLIT está encendido para el producto. Desconocido o sin fila = <c>false</c>.</summary>
    Task<bool> IsUiEnabledAsync(string product, CancellationToken ct = default);

    /// <summary>Un ítem por cada producto de <see cref="DrFlitProducts.All"/>, en ese orden.</summary>
    Task<IReadOnlyList<DrFlitProductSettingsView>> ListAsync(CancellationToken ct = default);

    /// <summary>
    /// Cambia el interruptor (contrato §8). <paramref name="rowVersion"/> es la versión leída: <c>null</c> = «no había
    /// fila» y solo crea si sigue sin existir; con valor, solo actualiza si coincide. En otro caso
    /// <see cref="DrFlitProductSettingsWriteStatus.Conflict"/> y nada cambia.
    /// </summary>
    Task<(DrFlitProductSettingsWriteStatus Status, DrFlitProductSettingsView? View)> UpdateAsync(
        string product,
        bool uiEnabled,
        long? rowVersion,
        Guid userId,
        CancellationToken ct = default);
}

namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>De dónde sale una fila o un cobro vigente.</summary>
public static class OtTariffOrigins
{
    public const string Import = "import";
    public const string Manual = "manual";
    public const string ImportEdited = "import_edited";

    /// <summary>Lo creado a mano sigue siendo manual; lo importado queda como editado.</summary>
    public static string AfterEdit(string origin) => origin == Manual ? Manual : ImportEdited;

    /// <summary>
    /// Cuándo se editó a mano; null si nadie lo hizo. Confirmar un archivo también mueve la fecha guardada,
    /// pero lo recién importado no está editado.
    /// </summary>
    public static DateTimeOffset? EditedAt(string origin, DateTimeOffset? updatedAt) => origin == Import ? null : updatedAt;
}

namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>De dónde sale una fila o un cobro vigente.</summary>
public static class OtTariffOrigins
{
    public const string Import = "import";
    public const string Manual = "manual";
    public const string ImportEdited = "import_edited";

    /// <summary>Lo creado a mano sigue siendo manual; lo importado queda como editado.</summary>
    public static string AfterEdit(string origin) => origin == Manual ? Manual : ImportEdited;
}

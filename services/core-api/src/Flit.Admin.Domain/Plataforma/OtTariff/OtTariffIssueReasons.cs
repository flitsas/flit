namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Motivos cerrados de rechazo de una celda (<c>details[].reason</c>).</summary>
public static class OtTariffIssueReasons
{
    public const string NoNumerico = "no_numerico";
    public const string ConCentavos = "con_centavos";
    public const string Negativo = "negativo";
    public const string FueraDeRango = "fuera_de_rango";
    public const string ErrorExcel = "error_excel";
    public const string FormulaSinValor = "formula_sin_valor";
    public const string Obligatorio = "obligatorio";
    public const string FueraDeLista = "fuera_de_lista";
    public const string Duplicado = "duplicado";
    public const string Desconocido = "desconocido";
}

namespace Flit.Impuestos.Domain.Liquidaciones;

/// <summary>Capa del fallo de una ejecución: el RUNT o el scraper de impuesto.</summary>
public enum CapaFallo
{
    Runt,
    Impuesto,
}

/// <summary>
/// Regla única de la capa del fallo (HU #14959 C3): <see cref="CapaFallo.Runt"/> para <c>DATOS_INCOMPLETOS</c> (falta un dato del
/// RUNT o no hay homologación) y para los errores <c>RUNT_*</c> (placa no encontrada, RUNT transitorio agotado);
/// <see cref="CapaFallo.Impuesto"/> para cualquier otro <c>ERROR</c> (scraper, rechazo del API, credencial),
/// <c>DEPARTAMENTO_NO_HABILITADO</c> e <c>INCIERTO_REQUIERE_DECISION</c>. El parcial (<c>partial</c>) es éxito con aviso: sin capa.
/// Una ejecución exitosa, omitida, que no aplica o en curso no tiene capa.
/// </summary>
/// <example>
/// <code>
/// CapasDeFallo.De(EstadoItem.Error, "captcha_blocked");          // CapaFallo.Impuesto
/// CapasDeFallo.De(EstadoItem.Error, "RUNT_PLACA_NO_ENCONTRADA"); // CapaFallo.Runt
/// CapasDeFallo.De(EstadoItem.Exitoso, "pdf_download_failed");    // null
/// </code>
/// </example>
public static class CapasDeFallo
{
    /// <summary>Prefijo de los códigos de error que pone FLIT cuando falla el RUNT.</summary>
    public const string PrefijoRunt = "RUNT_";

    public static CapaFallo? De(EstadoItem estado, string? errorCodigo) => estado switch
    {
        EstadoItem.DatosIncompletos => CapaFallo.Runt,
        EstadoItem.Error when errorCodigo is not null && errorCodigo.StartsWith(PrefijoRunt, StringComparison.Ordinal) => CapaFallo.Runt,
        EstadoItem.Error or EstadoItem.DepartamentoNoHabilitado or EstadoItem.InciertoRequiereDecision => CapaFallo.Impuesto,
        _ => null,
    };
}

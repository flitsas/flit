namespace Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;

/// <summary>Un evento de la línea de tiempo ya listo para imprimir (texto saneado, personas enmascaradas).</summary>
public sealed record TarjetaEvento(string Titulo, string Actor, string Fecha, string? Narracion, string Quien, string? Detalle);

/// <summary>Un cambio de dato de la fuente.</summary>
public sealed record FilaCambio(string Fecha, string Fuente, string Campo, string Antes, string Ahora, bool NoEsFuentePrincipal);

/// <summary>Una asignación o reemplazo de conductor (el documento va enmascarado).</summary>
public sealed record TarjetaConductor(string Fecha, string Origen, string? Quien, string Cambio, string? Motivo);

/// <summary>Un intento de cambio de contraventor.</summary>
public sealed record TarjetaIntento(string Titulo, string Estado, string Solicitado, string? RespuestaDelOt, string? Causal);

/// <summary>Todo lo que imprime el PDF de seguimiento del comparendo. Los eventos van del más antiguo al más reciente.</summary>
public sealed record SeguimientoContenido(
    string Numero,
    IReadOnlyList<(string Etiqueta, string Valor)> Ficha,
    IReadOnlyList<TarjetaEvento> Eventos,
    IReadOnlyList<FilaCambio> Cambios,
    IReadOnlyList<TarjetaConductor> Conductores,
    IReadOnlyList<TarjetaIntento> Intentos)
{
    /// <summary>DP 2.0: el membrete propio de la empresa. Vacío = el de FLIT.</summary>
    public MembretePdf? Membrete { get; init; }
}

/// <summary>Textos exactos del contrato (ProblemDetails.detail).</summary>
public static class SeguimientoMensajes
{
    public const string FalloGeneracion = "No se pudo generar el PDF del seguimiento: fallo al armar el archivo.";
    public const string FueraDeAlcance = "No puedes descargar el seguimiento de este comparendo: está fuera de tu alcance.";
}

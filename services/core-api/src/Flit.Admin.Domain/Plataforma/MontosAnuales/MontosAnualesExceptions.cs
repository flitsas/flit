namespace Flit.Admin.Domain.Plataforma.MontosAnuales;

/// <summary>
/// Otra persona cambió, creó o retiró un monto del lote, o falta su <c>rowVersion</c>. El API responde 409.
/// </summary>
public sealed class MontoAnualConcurrencyException(int? itemIndex)
    : Exception("El monto fue modificado por otra operación.")
{
    /// <summary>Posición (base 0) del elemento que chocó; null si no se puede atribuir a uno.</summary>
    public int? ItemIndex { get; } = itemIndex;
}

/// <summary>Lo que un monto referencia y dejó de existir mientras se guardaba (PostgreSQL 23503).</summary>
public enum MontoAnualReferencia
{
    Anio,
    Compania,
    TipoTramite,
    Clase,
    Tramo,
}

public sealed class MontoAnualReferenceException(MontoAnualReferencia referencia, int? itemIndex)
    : Exception("El monto referencia un registro que no existe.")
{
    public MontoAnualReferencia Referencia { get; } = referencia;

    public int? ItemIndex { get; } = itemIndex;
}

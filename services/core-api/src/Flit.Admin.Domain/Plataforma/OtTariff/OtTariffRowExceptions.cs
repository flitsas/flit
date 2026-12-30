namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>La fila vigente no existe para el organismo × año. El API responde 404.</summary>
public sealed class OtTariffRowNotFoundException : Exception
{
    public OtTariffRowNotFoundException()
        : base("La fila de tarifario no existe o ya no está vigente.")
    {
    }
}

/// <summary>La fila cambió, o algo de lo que depende dejó de existir, mientras se guardaba. El API responde 409.</summary>
public sealed class OtTariffRowConcurrencyException : Exception
{
    public OtTariffRowConcurrencyException()
        : base("La fila de tarifario fue modificada por otra operación.")
    {
    }
}

/// <summary>Ya hay una fila vigente con ese código, variante y clase. El API responde 409.</summary>
public sealed class OtTariffRowDuplicateException : Exception
{
    public OtTariffRowDuplicateException()
        : base("Ya existe una fila vigente con el mismo grano de tarifario.")
    {
    }
}

/// <summary>Otra fila base vigente ya usa ese tipo FLIT con esa clase. El API responde 409.</summary>
public sealed class OtTariffRowTypeDuplicateException : Exception
{
    public OtTariffRowTypeDuplicateException()
        : base("Ya existe una fila base vigente con el mismo tipo FLIT y la misma clase.")
    {
    }
}

/// <summary>El organismo × año ya tiene el máximo de filas. El API responde 422.</summary>
public sealed class OtTariffRowLimitException : Exception
{
    public OtTariffRowLimitException()
        : base("El organismo ya tiene el máximo de filas de tarifario.")
    {
    }
}

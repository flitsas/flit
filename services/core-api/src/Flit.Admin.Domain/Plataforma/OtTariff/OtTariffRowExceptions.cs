namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>La fila vigente no existe para el organismo × año. El API responde 404.</summary>
public sealed class OtTariffRowNotFoundException : Exception
{
    public OtTariffRowNotFoundException()
        : base("La fila de tarifario no existe o ya no está vigente.")
    {
    }
}

/// <summary>Conflicto de <c>row_version</c> al corregir TOTAL. El API responde 409.</summary>
public sealed class OtTariffRowConcurrencyException : Exception
{
    public OtTariffRowConcurrencyException()
        : base("La fila de tarifario fue modificada por otra operación.")
    {
    }
}

/// <summary>Carrera unique del grano vigente (PostgreSQL 23505). El API responde 409.</summary>
public sealed class OtTariffRowDuplicateException : Exception
{
    public OtTariffRowDuplicateException()
        : base("Ya existe una fila vigente con el mismo grano de tarifario.")
    {
    }
}

/// <summary>FK rota al corregir TOTAL (PostgreSQL 23503). El API responde 404.</summary>
public sealed class OtTariffRowReferenceException : Exception
{
    public OtTariffRowReferenceException()
        : base("El año, el organismo o la fila referenciada no existe.")
    {
    }
}

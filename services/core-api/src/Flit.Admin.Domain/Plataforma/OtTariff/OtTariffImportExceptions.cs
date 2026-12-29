namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Carrera o unique del grano vigente (PostgreSQL 23505). El API responde 409.</summary>
public sealed class OtTariffImportDuplicateException : Exception
{
    public OtTariffImportDuplicateException()
        : base("Ya existe una fila vigente con el mismo grano de tarifario.")
    {
    }
}

/// <summary>FK rota al persistir el lote o las filas (PostgreSQL 23503). El API responde 404.</summary>
public sealed class OtTariffImportReferenceException : Exception
{
    public OtTariffImportReferenceException()
        : base("El año, el organismo, la clase o el código de trámite referenciado no existe.")
    {
    }
}

/// <summary>Conflicto de <c>row_version</c> al confirmar el lote. El API responde 409.</summary>
public sealed class OtTariffImportConcurrencyException : Exception
{
    public OtTariffImportConcurrencyException()
        : base("El lote de tarifario fue modificado por otra operación.")
    {
    }
}

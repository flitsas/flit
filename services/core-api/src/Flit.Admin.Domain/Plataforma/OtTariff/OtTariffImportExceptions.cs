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

/// <summary>El lote no está en <c>preview</c> (p. ej. rechazado). El API responde 422.</summary>
public sealed class OtTariffImportNotPendingException : Exception
{
    public OtTariffImportNotPendingException()
        : base("El lote de tarifario no está pendiente de confirmación.")
    {
    }
}

/// <summary>El lote no tiene filas: confirmarlo retiraría todo el tarifario. El API responde 422.</summary>
public sealed class OtTariffImportEmptyException : Exception
{
    public OtTariffImportEmptyException()
        : base("El lote de tarifario no tiene filas.")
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

/// <summary>El tarifario cambió desde que se hizo la vista previa. El API responde 409.</summary>
public sealed class OtTariffImportStaleException : Exception
{
    public OtTariffImportStaleException()
        : base("El tarifario cambió después de la vista previa.")
    {
    }
}

/// <summary>El lote se confirmó, pero otro posterior lo reemplazó. El API responde 409.</summary>
public sealed class OtTariffImportSupersededException : Exception
{
    public OtTariffImportSupersededException()
        : base("Otro lote confirmado después reemplazó a este.")
    {
    }
}

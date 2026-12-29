namespace Flit.Admin.Domain.Plataforma.CompanyTariff;

/// <summary>Carrera o unique de año o settings (PostgreSQL 23505). El API responde 409.</summary>
public sealed class CompanyTariffYearDuplicateException : Exception
{
    public CompanyTariffYearDuplicateException()
        : base("El año tarifario o el flag de impuesto ya existe.")
    {
    }
}

/// <summary>Otra persona cambió la marca entre la lectura y el guardado. El API responde 409.</summary>
public sealed class CompanyTariffYearConcurrencyException : Exception
{
    public CompanyTariffYearConcurrencyException()
        : base("La marca de impuesto fue modificada por otra operación.")
    {
    }
}

/// <summary>FK rota al persistir settings (PostgreSQL 23503). El API responde 404.</summary>
public sealed class CompanyTariffYearReferenceException : Exception
{
    public CompanyTariffYearReferenceException()
        : base("El año tarifario o el organismo referenciado no existe.")
    {
    }
}

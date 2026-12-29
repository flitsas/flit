namespace Flit.Admin.Domain.Plataforma.VehicleTariff;

/// <summary>Carrera o unique de catálogo/mapa (PostgreSQL 23505). El API responde 409.</summary>
public sealed class VehicleTariffDuplicateException : Exception
{
    public VehicleTariffDuplicateException()
        : base("El código o el mapeo ya existe.")
    {
    }
}

/// <summary>FK rota al persistir clase o mapa (PostgreSQL 23503). El API responde 404.</summary>
public sealed class VehicleTariffReferenceException : Exception
{
    public VehicleTariffReferenceException()
        : base("La clase canónica o el organismo referenciado no existe.")
    {
    }
}

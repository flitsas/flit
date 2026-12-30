namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>El cobro vigente no existe para el organismo × año. El API responde 404.</summary>
public sealed class OtAdditionalChargeNotFoundException : Exception
{
    public OtAdditionalChargeNotFoundException()
        : base("El cobro adicional no existe o ya no está vigente.")
    {
    }
}

/// <summary>Ya hay un cobro vigente con el mismo concepto, trámites y clase. El API responde 409.</summary>
public sealed class OtAdditionalChargeDuplicateException : Exception
{
    public OtAdditionalChargeDuplicateException()
        : base("Ya existe un cobro adicional con el mismo concepto, trámites y clase.")
    {
    }
}

/// <summary>Conflicto de <c>row_version</c>. El API responde 409.</summary>
public sealed class OtAdditionalChargeConcurrencyException : Exception
{
    public OtAdditionalChargeConcurrencyException()
        : base("El cobro adicional fue modificado por otra operación.")
    {
    }
}

/// <summary>El organismo × año ya tiene el máximo de cobros. El API responde 422.</summary>
public sealed class OtAdditionalChargeLimitException : Exception
{
    public OtAdditionalChargeLimitException()
        : base("El organismo ya tiene el máximo de cobros adicionales.")
    {
    }
}

/// <summary>Referencia rota al guardar (PostgreSQL 23503). El API responde 404.</summary>
public sealed class OtAdditionalChargeReferenceException : Exception
{
    public OtAdditionalChargeReferenceException()
        : base("El año o el organismo referenciado no existe.")
    {
    }
}

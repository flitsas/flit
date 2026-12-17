using Flit.Flotas.Api.Modulos.Comun;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Flotas.Api.Plataforma;

/// <summary>
/// Regla de negocio incumplida: la API responde <c>{ code, error }</c> con el estado indicado. El código es estable (el front y
/// las pruebas lo leen); el mensaje es para el usuario y no repite valores de la petición.
/// </summary>
public sealed class ReglaException : Exception
{
    public ReglaException()
    {
        Codigo = "REGLA";
    }

    public ReglaException(string message)
        : base(message)
    {
        Codigo = "REGLA";
    }

    public ReglaException(string message, Exception innerException)
        : base(message, innerException)
    {
        Codigo = "REGLA";
    }

    public ReglaException(string codigo, string mensaje, int status = StatusCodes.Status422UnprocessableEntity)
        : base(mensaje)
    {
        Codigo = codigo;
        Status = status;
    }

    public string Codigo { get; }

    public int Status { get; } = StatusCodes.Status422UnprocessableEntity;

    /// <summary>Campo de la petición que incumple la regla; null si no es de un campo.</summary>
    public string? Campo { get; init; }

    public static ReglaException NoEncontrado(string que) => new("NO_ENCONTRADO", $"{que} no existe o no es de tu empresa.", StatusCodes.Status404NotFound);

    public static ReglaException Prohibido(string codigo, string mensaje) => new(codigo, mensaje, StatusCodes.Status403Forbidden);
}

/// <summary>
/// Convierte las excepciones de negocio en <c>{ code, error }</c>: <see cref="ReglaException"/> con su estado, una escritura entre
/// empresas como 403 y un CHECK de la base como 422 <c>VALOR_INVALIDO</c> (sin el detalle de la base). Lo demás sigue su curso.
/// </summary>
internal sealed class ManejadorReglas : IExceptionHandler
{
    public const string CodigoValorInvalido = "VALOR_INVALIDO";
    public const string CodigoEntreEmpresas = "ESCRITURA_ENTRE_EMPRESAS";
    public const string LiteralValorInvalido = "Un valor enviado no es válido. Revisa los datos e inténtalo de nuevo.";
    public const string LiteralEntreEmpresas = "No puedes modificar datos de otra compañía.";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var regla = exception switch
        {
            ReglaException r => r,
            EscrituraEntreEmpresasException => ReglaException.Prohibido(CodigoEntreEmpresas, LiteralEntreEmpresas),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.CheckViolation } } =>
                new ReglaException(CodigoValorInvalido, LiteralValorInvalido),
            _ => null,
        };
        if (regla is null)
            return false;

        httpContext.Response.StatusCode = regla.Status;
        var cuerpo = new Dictionary<string, object> { ["code"] = regla.Codigo, ["error"] = regla.Message };
        if (regla.Campo is not null)
            cuerpo["campo"] = regla.Campo;
        await httpContext.Response.WriteAsJsonAsync(cuerpo, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

using Microsoft.AspNetCore.Diagnostics;

namespace Flit.Comparendos.Api.Plataforma;

/// <summary>
/// Regla de negocio incumplida: la API responde <c>{ code, error }</c> con el estado indicado. El código es estable
/// (la app y las pruebas lo leen); el mensaje es para el usuario.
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

    /// <summary>Cuando hay varias cosas por corregir, una por una. Vacío = lo dice todo el mensaje.</summary>
    public IReadOnlyList<string>? Problemas { get; init; }

    public static ReglaException NoEncontrado(string que) => new("NO_ENCONTRADO", $"{que} no existe o no es de tu empresa.", StatusCodes.Status404NotFound);

    public static ReglaException Conflicto(string codigo, string mensaje) => new(codigo, mensaje, StatusCodes.Status409Conflict);

    /// <summary>DP 2.0: ruta acordada cuya pieza todavía no se integra. Responde 501 y no hace nada; no debe quedar ninguna al cerrar el sprint.</summary>
    public static ReglaException EnConstruccion(string pieza) => new("EN_CONSTRUCCION", $"Esta función todavía no está disponible (pieza {pieza}).", StatusCodes.Status501NotImplemented);

    public static ReglaException Prohibido(string codigo, string mensaje) => new(codigo, mensaje, StatusCodes.Status403Forbidden);
}

/// <summary>Convierte <see cref="ReglaException"/> en la respuesta JSON <c>{ code, error }</c>, con <c>problemas</c> si los trae.</summary>
internal sealed class ManejadorReglas : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not ReglaException regla)
            return false;

        httpContext.Response.StatusCode = regla.Status;
        object cuerpo = regla.Problemas is { } problemas ? new { code = regla.Codigo, error = regla.Message, problemas } : new { code = regla.Codigo, error = regla.Message };
        await httpContext.Response.WriteAsJsonAsync(cuerpo, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

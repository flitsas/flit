using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Domain.Dp.Cartas;

/// <summary>
/// Los argumentos de un derecho de petición, en el orden y con la letra con que salen en el documento. Se guardan por su letra en
/// <c>derecho_peticion.argumentos</c>.
/// </summary>
public enum LetraArgumento
{
    /// <summary>Prescripción de la sanción.</summary>
    A,

    /// <summary>Prescripción de la acción de cobro.</summary>
    B,

    /// <summary>Caducidad de la acción contravencional.</summary>
    C,

    /// <summary>La multa se impuso al propietario y no a quien conducía.</summary>
    D,

    /// <summary>No se probó la culpa del propietario.</summary>
    E,

    /// <summary>Falta de validación, envío o notificación.</summary>
    F,

    /// <summary>Autorización, operación y señalización del equipo.</summary>
    G,

    /// <summary>Calibración del medidor de velocidad.</summary>
    H,

    /// <summary>La cámara no figura autorizada en el registro de la ANSV. Necesita <see cref="DatosArgumentos.Camara"/>.</summary>
    I,

    /// <summary>Competencia del organismo de tránsito. Necesita <see cref="DatosArgumentos.Camara"/>.</summary>
    J,
}

/// <summary>Los hechos de un comparendo que deciden qué argumentos aplican. Ninguno se supone: lo que falta va vacío.</summary>
/// <param name="Fecha">Día de la infracción.</param>
/// <param name="Codigo">Código de infracción (<c>C29</c>).</param>
/// <param name="Electronico">Detectado por cámara. Vacío = no se sabe, y entonces no aplica ningún argumento de cámara.</param>
/// <param name="Camara">El cruce con el registro de la ANSV. Vacío = no hay registro vigente o no se pudo cruzar: I y J no aplican.</param>
public sealed record DatosArgumentos(
    DateOnly? Fecha,
    string? Codigo,
    bool? Electronico,
    string? Resolucion,
    DateOnly? FechaResolucion,
    string? Coactivo,
    DateOnly? FechaCoactivo,
    VeredictoCamara? Camara = null);

/// <param name="Razon">Por qué aplica a ESTE comparendo, en una frase para la pantalla (no va en el documento).</param>
public sealed record ArgumentoAplicable(LetraArgumento Letra, string Razon);

/// <summary>
/// DP 2.0 (épica #15229): qué argumentos aplican a un comparendo. Función pura: mismos datos y mismo día, mismas letras. El examen es
/// <c>tests/Flit.Comparendos.Tests/Dp/Dorados/argumentos.json</c>, sacado de las reglas de referencia; debe dar igual en todos los casos.
/// </summary>
public static class EvaluadorArgumentos
{
    /// <returns>Las letras que aplican, de la A a la J. Vacío = ninguno: el comparendo no entra a una carta con argumentos.</returns>
    /// <remarks>PROVISIONAL (base del sprint): solo reconoce la cámara. La pieza S2.1 lo reemplaza por las reglas completas.</remarks>
    public static IReadOnlyList<ArgumentoAplicable> Evaluar(DatosArgumentos datos, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(datos);
        return datos.Electronico == true
            ? [new(LetraArgumento.F, "Lo detectó una cámara."), new(LetraArgumento.G, "Lo detectó una cámara.")]
            : [];
    }
}

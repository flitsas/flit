using System.Globalization;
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
/// <remarks>
/// No tiene relación con <see cref="SelectorTipologiaDp"/>: aquel elige UNA tipología y cuenta desde la notificación; este suma argumentos y
/// cuenta desde la infracción. Un plazo está vencido desde el día SIGUIENTE a cumplirse.
/// </remarks>
public static class EvaluadorArgumentos
{
    /// <summary>Desde este día el propietario tiene deberes propios sobre el vehículo (Ley 2161 de 2021, artículo 10).</summary>
    private static readonly DateOnly Ley2161 = new(2021, 11, 26);

    /// <summary>Desde este día la caducidad es de un año; antes era de seis meses (Ley 1843 de 2017, artículo 11).</summary>
    private static readonly DateOnly Ley1843 = new(2017, 7, 14);

    /// <summary>Una fecha anterior es relleno de la fuente.</summary>
    private static readonly DateOnly PrimeraFechaCreible = new(1990, 1, 1);

    private const int AniosPrescripcion = 3;
    private const string ExcesoDeVelocidad = "C29";

    /// <summary>El propietario responde aunque no conduzca: seguro obligatorio y revisión técnico-mecánica.</summary>
    private static readonly string[] DeberDeResultado = ["D02", "C35"];

    /// <summary>El propietario responde solo si se prueba su culpa: restricción, velocidad y semáforo.</summary>
    private static readonly string[] ConCulpaProbada = ["C14", ExcesoDeVelocidad, "D04"];

    /// <returns>Las letras que aplican, de la A a la J. Vacío = ninguno: el comparendo no entra a una carta con argumentos.</returns>
    public static IReadOnlyList<ArgumentoAplicable> Evaluar(DatosArgumentos datos, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(datos);

        var d = datos with
        {
            // Una infracción imposible (relleno de la fuente o futura) no sirve para contar plazos.
            Fecha = datos.Fecha is { } f && f >= PrimeraFechaCreible && f <= hoy ? f : null,
            // Un mandamiento de antes de 1990 es relleno: con él la carta afirmaría que pasaron tres años desde algo que no ocurrió.
            FechaCoactivo = datos.FechaCoactivo >= PrimeraFechaCreible ? datos.FechaCoactivo : null,
            Codigo = (datos.Codigo ?? string.Empty).Trim().ToUpperInvariant(),
        };

        var aplicables = new List<ArgumentoAplicable>();
        foreach (var letra in Enum.GetValues<LetraArgumento>())
        {
            if (Razon(letra, d, hoy) is { } razon)
                aplicables.Add(new ArgumentoAplicable(letra, razon));
        }

        return aplicables;
    }

    private static string? Razon(LetraArgumento letra, DatosArgumentos d, DateOnly hoy) => letra switch
    {
        LetraArgumento.A => Prescripcion(d, hoy),
        LetraArgumento.B => PrescripcionDelCobro(d, hoy),
        LetraArgumento.C => Caducidad(d, hoy),
        _ when d.Electronico != true => null,
        LetraArgumento.D => PropietarioNoInfractor(d),
        LetraArgumento.E => CulpaNoProbada(d),
        LetraArgumento.F => "Lo detectó una cámara: el organismo debe probar la validación, el envío y la entrega.",
        LetraArgumento.G => "Lo detectó una cámara: el organismo debe probar que estaba autorizada y señalizada.",
        LetraArgumento.H => d.Codigo == ExcesoDeVelocidad ? "Exceso de velocidad medido por una cámara: el organismo debe probar la calibración." : null,
        LetraArgumento.I => SinUbicacionAutorizada(d.Camara),
        LetraArgumento.J => d.Camara == VeredictoCamara.SinRegistro ? "El organismo no tiene ninguna cámara en el registro de la ANSV." : null,
        _ => null,
    };

    private static string? Prescripcion(DatosArgumentos d, DateOnly hoy) =>
        d.Fecha is { } desde && Vencido(MasAnios(desde, AniosPrescripcion), hoy) && !MandamientoEnTermino(d)
            ? $"Pasaron más de tres años desde la infracción ({Dia(desde)}) sin un mandamiento de pago dentro de ese plazo."
            : null;

    private static string? PrescripcionDelCobro(DatosArgumentos d, DateOnly hoy) =>
        MandamientoEnTermino(d) && d.FechaCoactivo is { } mandamiento && Vencido(MasAnios(mandamiento, AniosPrescripcion), hoy)
            ? $"Pasaron más de tres años desde el mandamiento de pago ({Dia(mandamiento)})."
            : null;

    private static string? Caducidad(DatosArgumentos d, DateOnly hoy)
    {
        if (d.Fecha is not { } desde)
            return null;
        var limite = desde < Ley1843 ? MasMeses(desde, 6) : MasAnios(desde, 1);
        if (!Vencido(limite, hoy))
            return null;
        var plazo = desde < Ley1843 ? "seis meses" : "un año";
        if (string.IsNullOrEmpty(d.Resolucion))
            return $"Pasó más de {plazo} desde la infracción ({Dia(desde)}) sin una resolución.";
        // Hay resolución: solo sirve si se sabe que salió tarde. Sin su fecha no se afirma nada.
        return d.FechaResolucion is { } decidida && Vencido(limite, decidida)
            ? $"La resolución ({Dia(decidida)}) salió más de {plazo} después de la infracción ({Dia(desde)})."
            : null;
    }

    private static string? PropietarioNoInfractor(DatosArgumentos d)
    {
        if (d.Fecha < Ley2161)
            return $"Lo detectó una cámara antes del {Dia(Ley2161)}, cuando la ley no hacía responsable al propietario.";
        return DeberDeResultado.Contains(d.Codigo) || ConCulpaProbada.Contains(d.Codigo)
            ? null
            : "Lo detectó una cámara y por esta infracción la ley no hace responsable al propietario.";
    }

    private static string? CulpaNoProbada(DatosArgumentos d) =>
        !(d.Fecha < Ley2161) && ConCulpaProbada.Contains(d.Codigo)
            ? "Restricción, velocidad o semáforo detectados por una cámara: el propietario solo responde si se prueba su culpa."
            : null;

    // Con ubicaciones, anterior al registro o sin cruce, el registro no muestra ninguna falta: no se alega.
    private static string? SinUbicacionAutorizada(VeredictoCamara? camara) => camara switch
    {
        VeredictoCamara.SinRegistro => "El organismo no tiene ninguna cámara en el registro de la ANSV.",
        VeredictoCamara.FueraDeVigencia => "Ninguna cámara del organismo tenía autorización vigente ese día.",
        VeredictoCamara.InfraccionNoAutorizada => "Ninguna cámara vigente del organismo estaba autorizada para esa infracción.",
        _ => null,
    };

    /// <summary>El mandamiento de pago llegó dentro de los tres años siguientes a la infracción. Sin fecha de infracción se tiene por oportuno.</summary>
    private static bool MandamientoEnTermino(DatosArgumentos d) =>
        !string.IsNullOrEmpty(d.Coactivo) && d.FechaCoactivo is { } mandamiento
        && !(d.Fecha is { } desde && Vencido(MasAnios(desde, AniosPrescripcion), mandamiento));

    private static bool Vencido(DateOnly limite, DateOnly en) => en > limite;

    private static DateOnly MasAnios(DateOnly desde, int anios) => Desbordar(new DateOnly(desde.Year, desde.Month, 1).AddYears(anios), desde.Day);

    private static DateOnly MasMeses(DateOnly desde, int meses) => Desbordar(new DateOnly(desde.Year, desde.Month, 1).AddMonths(meses), desde.Day);

    /// <summary>
    /// Si el mes de llegada no tiene ese día, el plazo corre al mes siguiente (29 feb + 1 año = 1 mar; 31 ago + 6 meses = 3 mar).
    /// <c>AddYears</c> y <c>AddMonths</c> recortan al último día del mes y lo darían por vencido antes de tiempo.
    /// </summary>
    private static DateOnly Desbordar(DateOnly primeroDelMes, int dia) => primeroDelMes.AddDays(dia - 1);

    private static string Dia(DateOnly f) => f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}

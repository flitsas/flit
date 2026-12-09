using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Flit.Consultas.Api.Impuesto;

/// <summary>Teléfono, correo y dirección fijos de respaldo (IMPUESTO_CONTACTO_*).</summary>
internal sealed record ContactoImpuesto(
    string Celular,
    string Telefono,
    string Correo,
    string Departamento,
    string Ciudad,
    string TipoVia,
    string Numero1,
    string Letra1,
    bool Bis1,
    string Sufijo1,
    string Cardinalidad1,
    string Numero2,
    string Letra2,
    bool Bis2,
    string Sufijo2,
    string Placa,
    string Cardinalidad2,
    string DireccionCompleta)
{
    public static ContactoImpuesto Vacio { get; } = new("", "", "", "", "", "", "", "", false, "", "", "", "", false, "", "", "", "");
}

/// <summary>
/// Variables <c>IMPUESTO_API_*</c> y <c>Consultas:Identidad:Address</c>.
/// <see cref="TimeoutSegundos"/> es el presupuesto total del sondeo: 120 s por defecto, y la variable sigue &lt; 300.
/// </summary>
internal sealed record OpcionesImpuesto(
    Uri? BaseUrl,
    string Ruta,
    int TimeoutSegundos,
    ContactoImpuesto Contacto,
    Uri? IdentidadAddress,
    int PresupuestoSimuladoSegundos)
{
    public const string VariableBaseUrl = "IMPUESTO_API_BASE_URL";
    public const string VariableRuta = "IMPUESTO_API_PATH";
    public const string VariableTimeout = "IMPUESTO_API_TIMEOUT_SECONDS";
    public const string ClaveIdentidadAddress = "Consultas:Identidad:Address";
    public const string ClavePresupuestoSimulado = "Consultas:Simulacion:ImpuestoPresupuestoSegundos";
    public const int TimeoutPorDefecto = 120;
    public const int TimeoutPeticionSegundos = 30;
    public const int PresupuestoSimuladoPorDefecto = 3;

    public bool TieneRuta => BaseUrl is not null && Ruta.Length > 0;

    public bool TieneIdentidad => IdentidadAddress is not null;

    public static string Unir(string baseUrl, string ruta)
    {
        var izquierda = baseUrl.Trim().TrimEnd('/');
        var derecha = ruta.Trim().TrimStart('/');
        return $"{izquierda}/{derecha}";
    }

    /// <summary>
    /// Ruta de <c>GET /api/v1/files/{id}/download</c>, hermana del recurso <c>consultas</c>.
    /// Con base <c>http://host</c> y ruta <c>api/v1/consultas</c> queda <c>api/v1/files/{id}/download</c>;
    /// con base <c>http://host/api/v1</c> y ruta <c>consultas</c> queda <c>files/{id}/download</c>.
    /// </summary>
    public static string RutaArchivo(string rutaConsultas, string archivoId)
    {
        const string recurso = "consultas";
        var consultas = rutaConsultas.Trim().Trim('/');
        var carpeta = consultas.Equals(recurso, StringComparison.Ordinal)
            ? ""
            : consultas.EndsWith("/" + recurso, StringComparison.Ordinal)
                ? consultas[..^(recurso.Length + 1)]
                : "api/v1";
        var archivo = "files/" + Uri.EscapeDataString(archivoId) + "/download";
        return carpeta.Length == 0 ? archivo : carpeta + "/" + archivo;
    }

    public static OpcionesImpuesto Desde(IConfiguration configuracion)
    {
        ArgumentNullException.ThrowIfNull(configuracion);
        string Valor(string clave) => configuracion[clave]?.Trim() ?? "";
        var timeout = int.TryParse(Valor(VariableTimeout), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0
            ? n
            : TimeoutPorDefecto;
        if (timeout >= 300)
            throw new InvalidOperationException($"{VariableTimeout} debe quedar por debajo del tope de la fuente (300).");
        var baseUrl = Uri.TryCreate(Valor(VariableBaseUrl), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri
            : null;
        var identidad = Uri.TryCreate(Valor(ClaveIdentidadAddress), UriKind.Absolute, out var idUri)
            && (idUri.Scheme == Uri.UriSchemeHttp || idUri.Scheme == Uri.UriSchemeHttps)
            ? idUri
            : null;
        var presupuestoSimulado = int.TryParse(Valor(ClavePresupuestoSimulado), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ps) && ps > 0
            ? ps
            : PresupuestoSimuladoPorDefecto;
        return new(baseUrl, Valor(VariableRuta).Trim('/'), timeout, LeerContacto(configuracion), identidad, presupuestoSimulado);
    }

    private static ContactoImpuesto LeerContacto(IConfiguration configuracion)
    {
        string C(string sufijo) => configuracion[$"IMPUESTO_CONTACTO_{sufijo}"]?.Trim() ?? "";
        static bool Bis(string texto) => string.Equals(texto, "true", StringComparison.OrdinalIgnoreCase);
        return new(
            C("CELULAR"), C("TELEFONO"), C("CORREO"), C("DIRECCION_DEPARTAMENTO"), C("DIRECCION_CIUDAD"),
            C("TIPO_VIA"), C("NUMERO_1"), C("LETRA_1"), Bis(C("BIS_1")), C("SUFIJO_1"), C("CARDINALIDAD_1"),
            C("NUMERO_2"), C("LETRA_2"), Bis(C("BIS_2")), C("SUFIJO_2"), C("PLACA"), C("CARDINALIDAD_2"),
            C("DIRECCION_COMPLETA"));
    }
}

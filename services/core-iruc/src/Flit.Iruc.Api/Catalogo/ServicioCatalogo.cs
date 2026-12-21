using System.Text.RegularExpressions;

namespace Flit.Iruc.Api.Catalogo;

public enum EstadoServicio
{
    Activo = 1,
    Inactivo = 2,
}

/// <summary>De dónde sale el contrato de respuesta guardado junto al servicio (HU #15195).</summary>
public enum OrigenContrato
{
    /// <summary>Derivado de la configuración del servicio (mapeo y parámetros), sin llamar al proveedor.</summary>
    Teorico = 1,
    /// <summary>Confirmado con una llamada de prueba; solo estructura y valores enmascarados.</summary>
    Probado = 2,
}

/// <summary>Un servicio ofrecido en el catálogo, con código único (HU #14838). Catálogo global: sin tenant.</summary>
public sealed partial class ServicioCatalogo
{
    private ServicioCatalogo() { }

    public Guid Id { get; private set; }

    /// <summary>Código único, normalizado a MAYÚSCULAS (p. ej. <c>CONSULTA-RUNT</c>).</summary>
    public string Codigo { get; private set; } = string.Empty;
    public string Nombre { get; private set; } = string.Empty;
    public string Categoria { get; private set; } = string.Empty;
    public EstadoServicio Estado { get; private set; }
    public Guid ProveedorId { get; private set; }
    public Proveedor? Proveedor { get; private set; }

    public DateTimeOffset CreadoEn { get; private set; }
    public string CreadoPor { get; private set; } = string.Empty;
    /// <summary>Parámetros que se envían a la API externa, en orden. Vacío si el servicio es solo de catálogo.</summary>
    public IReadOnlyList<ParametroServicio> Parametros { get; private set; } = [];
    /// <summary>URL del endpoint de la API externa. <c>null</c> en servicios anteriores: se usa la URL base del proveedor.</summary>
    public string? Url { get; private set; }
    /// <summary>Método HTTP de la consulta: GET o POST.</summary>
    public string? Metodo { get; private set; }
    /// <summary>Campos de la respuesta que IRUC muestra. Vacío: se muestra la respuesta completa.</summary>
    public IReadOnlyList<CampoMapeo> Mapeo { get; private set; } = [];
    public DateTimeOffset? ActualizadoEn { get; private set; }
    public string? ActualizadoPor { get; private set; }

    /// <summary>
    /// Contrato de la respuesta (JSON): solo estructura y valores enmascarados, nunca datos personales. <c>null</c> en servicios
    /// anteriores a la columna: se genera como teórico al leer.
    /// </summary>
    public string? Contrato { get; private set; }
    /// <summary>Origen del contrato guardado; <c>null</c> mientras no haya contrato.</summary>
    public OrigenContrato? ContratoOrigen { get; private set; }
    /// <summary>Cuándo se confirmó con una llamada de prueba; solo con origen probado.</summary>
    public DateTimeOffset? ContratoProbadoEn { get; private set; }

    /// <summary>Guarda el contrato del servicio. El momento de prueba solo aplica al contrato probado.</summary>
    public void RegistrarContrato(string contratoJson, OrigenContrato origen, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(contratoJson))
            throw new ArgumentException("El contrato no puede estar vacío.", nameof(contratoJson));
        if (!Enum.IsDefined(origen))
            throw new ArgumentException("El origen del contrato no es válido.", nameof(origen));
        Contrato = contratoJson;
        ContratoOrigen = origen;
        ContratoProbadoEn = origen == OrigenContrato.Probado ? ahora : null;
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_-]{1,49}$")]
    private static partial Regex CodigoValido();

    public static string NormalizarCodigo(string? codigo) => (codigo ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>Huella de lo que define la consulta: con ella se sabe si un contrato probado sigue valiendo.</summary>
    internal string HuellaContrato() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { Codigo, ProveedorId, Url, Metodo, Parametros, Mapeo })));

    /// <summary>
    /// Cambia todo lo que se da de alta: nombre, categoría, proveedor, endpoint, método, parámetros, mapeo y estado.
    /// El código no cambia (identifica el servicio). Valida igual que el alta; si algo no cumple, no cambia nada.
    /// </summary>
    public void Editar(string nombre, string categoria, EstadoServicio estado, Proveedor proveedor, string? url, string? metodo,
        IReadOnlyList<ParametroServicio> parametros, IReadOnlyList<CampoMapeo> mapeo, string editadoPor, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 200)
            throw new ArgumentException("El nombre es obligatorio (máximo 200 caracteres).", nameof(nombre));
        if (string.IsNullOrWhiteSpace(categoria) || categoria.Trim().Length > 100)
            throw new ArgumentException("La categoría es obligatoria (máximo 100 caracteres).", nameof(categoria));
        if (!Enum.IsDefined(estado))
            throw new ArgumentException("El estado no es válido.", nameof(estado));
        if (string.IsNullOrWhiteSpace(editadoPor))
            throw new ArgumentException("Falta quién edita el registro.", nameof(editadoPor));
        ArgumentNullException.ThrowIfNull(proveedor);
        var motivoParametros = ParametroServicio.Validar(parametros);
        if (motivoParametros is not null)
            throw new ArgumentException(motivoParametros, nameof(parametros));
        var conexion = NormalizarConexion(url, metodo, parametros, mapeo);
        var huellaAnterior = HuellaContrato();

        Nombre = nombre.Trim();
        Categoria = categoria.Trim();
        Estado = estado;
        ProveedorId = proveedor.Id;
        Proveedor = proveedor;
        Url = conexion.Url;
        Metodo = conexion.Metodo;
        Parametros = parametros.ToList();
        Mapeo = conexion.Mapeo;
        ActualizadoEn = ahora;
        ActualizadoPor = editadoPor.Trim();
        // Si cambió la consulta (proveedor, URL, método, parámetros o mapeo), el contrato se regenera como teórico (HU #15196).
        // Un contrato probado sobrevive a cambios que no la tocan (nombre, categoría, estado).
        if (ContratoOrigen != OrigenContrato.Probado || HuellaContrato() != huellaAnterior)
            RegistrarContrato(GeneradorContrato.Teorico(Codigo, Parametros, Mapeo), OrigenContrato.Teorico, ahora);
    }

    /// <summary>
    /// Valida y normaliza la conexión del servicio. Sin método se deduce: GET si todos los parámetros van en la dirección,
    /// POST si alguno va en los datos. Sin URL el servicio usa la URL base de su proveedor (servicios anteriores).
    /// </summary>
    internal static (string? Url, string Metodo, IReadOnlyList<CampoMapeo> Mapeo) NormalizarConexion(
        string? url, string? metodo, IReadOnlyList<ParametroServicio> parametros, IReadOnlyList<CampoMapeo> mapeo)
    {
        var urlLimpia = string.IsNullOrWhiteSpace(url) ? null : url.Trim();
        if (urlLimpia is not null && (!Uri.TryCreate(urlLimpia, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || uri.UserInfo.Length > 0))
            throw new ArgumentException("La URL del endpoint debe ser http(s) absoluta y no llevar usuario ni clave.", nameof(url));

        var metodoFinal = string.IsNullOrWhiteSpace(metodo) ? (parametros.All(p => p.Ubicacion == ParametroServicio.UbicacionUrl) ? "GET" : "POST") : metodo.Trim().ToUpperInvariant();
        if (metodoFinal is not ("GET" or "POST"))
            throw new ArgumentException("El método debe ser GET o POST.", nameof(metodo));
        if (metodoFinal == "GET" && parametros.Any(p => p.Ubicacion == ParametroServicio.UbicacionCuerpo))
            throw new ArgumentException("Con el método GET los parámetros van en la dirección. Cambie el método a POST o mueva los parámetros.", nameof(metodo));

        var motivoMapeo = CampoMapeo.Validar(mapeo);
        if (motivoMapeo is not null)
            throw new ArgumentException(motivoMapeo, nameof(mapeo));

        return (urlLimpia, metodoFinal, mapeo.Select(c => new CampoMapeo(c.CampoProveedor.Trim(), c.CampoIruc.Trim())).ToList());
    }

    public static ServicioCatalogo Crear(string codigo, string nombre, string categoria, Guid proveedorId, string creadoPor, DateTimeOffset ahora,
        IReadOnlyList<ParametroServicio>? parametros = null, string? url = null, string? metodo = null, IReadOnlyList<CampoMapeo>? mapeo = null)
    {
        var cod = NormalizarCodigo(codigo);
        if (!CodigoValido().IsMatch(cod))
            throw new ArgumentException("El código debe tener 2 a 50 caracteres: letras, números, guion o guion bajo.", nameof(codigo));
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 200)
            throw new ArgumentException("El nombre es obligatorio (máximo 200 caracteres).", nameof(nombre));
        if (string.IsNullOrWhiteSpace(categoria) || categoria.Trim().Length > 100)
            throw new ArgumentException("La categoría es obligatoria (máximo 100 caracteres).", nameof(categoria));
        if (proveedorId == Guid.Empty)
            throw new ArgumentException("El proveedor es obligatorio.", nameof(proveedorId));
        if (string.IsNullOrWhiteSpace(creadoPor))
            throw new ArgumentException("Falta quién crea el registro.", nameof(creadoPor));

        var lista = parametros ?? [];
        var conexion = NormalizarConexion(url, metodo, lista, mapeo ?? []);

        var servicio = new ServicioCatalogo
        {
            Id = Guid.CreateVersion7(),
            Codigo = cod,
            Nombre = nombre.Trim(),
            Categoria = categoria.Trim(),
            Estado = EstadoServicio.Activo,
            ProveedorId = proveedorId,
            Parametros = lista,
            Url = conexion.Url,
            Metodo = conexion.Metodo,
            Mapeo = conexion.Mapeo,
            CreadoEn = ahora,
            CreadoPor = creadoPor.Trim(),
        };
        servicio.RegistrarContrato(GeneradorContrato.Teorico(servicio.Codigo, servicio.Parametros, servicio.Mapeo), OrigenContrato.Teorico, ahora);
        return servicio;
    }
}

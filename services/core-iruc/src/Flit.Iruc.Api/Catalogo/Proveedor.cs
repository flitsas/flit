namespace Flit.Iruc.Api.Catalogo;

/// <summary>Cómo se autentica FLIT frente al proveedor (la credencial no vive aquí).</summary>
public enum TipoAutenticacion
{
    Ninguna = 0,
    ApiKey = 1,
    Bearer = 2,
    Basic = 3,
    OAuth2 = 4,
}

/// <summary>
/// Proveedor externo del que sale un servicio del catálogo (HU #14838). NO guarda credenciales: solo
/// <see cref="ReferenciaSecreto"/>, el nombre/clave del secreto que la HU 7.1 resolverá en el almacén de secretos.
/// </summary>
public sealed class Proveedor
{
    private Proveedor() { }

    public Guid Id { get; private set; }
    public string Nombre { get; private set; } = string.Empty;
    public string UrlBase { get; private set; } = string.Empty;
    public TipoAutenticacion TipoAutenticacion { get; private set; }

    /// <summary>Referencia (nombre) a un secreto; nunca el valor del secreto.</summary>
    public string? ReferenciaSecreto { get; private set; }

    /// <summary>Credencial cifrada con AES-GCM (HU #14864); el texto claro nunca se guarda ni sale por la API.</summary>
    public byte[]? CredencialCifrada { get; private set; }

    public DateTimeOffset CreadoEn { get; private set; }
    public string CreadoPor { get; private set; } = string.Empty;
    public DateTimeOffset? ActualizadoEn { get; private set; }
    public string? ActualizadoPor { get; private set; }

    public void AsignarCredencialCifrada(byte[] cifrada)
    {
        ArgumentNullException.ThrowIfNull(cifrada);
        if (cifrada.Length == 0)
            throw new ArgumentException("La credencial cifrada no puede estar vacía.", nameof(cifrada));
        CredencialCifrada = cifrada;
    }

    public static Proveedor Crear(string nombre, string urlBase, TipoAutenticacion tipo, string? referenciaSecreto, string creadoPor, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            throw new ArgumentException("El nombre del proveedor es obligatorio.", nameof(nombre));
        if (nombre.Trim().Length > 200)
            throw new ArgumentException("El nombre del proveedor admite máximo 200 caracteres.", nameof(nombre));
        if (!Uri.TryCreate(urlBase?.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("La URL base debe ser una URL http(s) absoluta.", nameof(urlBase));
        if (urlBase!.Trim().Length > 500)
            throw new ArgumentException("La URL base admite máximo 500 caracteres.", nameof(urlBase));
        if (!string.IsNullOrWhiteSpace(referenciaSecreto) && referenciaSecreto.Trim().Length > 200)
            throw new ArgumentException("La referencia al secreto admite máximo 200 caracteres.", nameof(referenciaSecreto));
        if (string.IsNullOrWhiteSpace(creadoPor))
            throw new ArgumentException("Falta quién crea el registro.", nameof(creadoPor));

        return new Proveedor
        {
            Id = Guid.CreateVersion7(),
            Nombre = nombre.Trim(),
            UrlBase = urlBase.Trim(),
            TipoAutenticacion = tipo,
            ReferenciaSecreto = string.IsNullOrWhiteSpace(referenciaSecreto) ? null : referenciaSecreto.Trim(),
            CreadoEn = ahora,
            CreadoPor = creadoPor.Trim(),
        };
    }
}

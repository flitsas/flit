using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Seguridad;

/// <summary>Cifrado simétrico de las credenciales de proveedor (HU #14864).</summary>
public interface ICifradorCredenciales
{
    /// <summary>Cifra la credencial atada a su contexto (la fila a la que pertenece).</summary>
    byte[] Cifrar(string credencial, string contexto);

    /// <exception cref="CryptographicException">Dato alterado, llave desconocida o contexto distinto.</exception>
    string Descifrar(byte[] cifrado, string contexto);
}

/// <summary>
/// AES-256-GCM. Cada valor sale como <c>[versión de llave][nonce de 12][etiqueta de 16][cifrado]</c>: la versión viaja con
/// el dato, así una llave nueva cifra lo nuevo y las anteriores siguen abriendo lo viejo. El contexto (id del proveedor)
/// entra como dato autenticado: un valor copiado a otra fila no se abre. Las llaves salen de la configuración
/// (<c>Iruc:Credenciales:Llaves:{versión}</c>, base64 de 32 bytes, variable de entorno o secreto del despliegue) y nunca del
/// repositorio ni de un archivo versionado.
/// </summary>
public sealed class CifradorCredenciales : ICifradorCredenciales
{
    public const string SeccionLlaves = "Iruc:Credenciales:Llaves";
    public const string ClaveVersionActiva = "Iruc:Credenciales:VersionActiva";

    private const int Nonce = 12;
    private const int Etiqueta = 16;

    private readonly Dictionary<byte, byte[]> _llaves = [];
    private readonly byte _versionActiva;

    public CifradorCredenciales(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        foreach (var hijo in configuration.GetSection(SeccionLlaves).GetChildren())
        {
            if (!byte.TryParse(hijo.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version == 0)
                throw new InvalidOperationException($"{Variable(SeccionLlaves)}__{hijo.Key}: la versión debe ser un número entre 1 y 255.");
            _llaves[version] = Decodificar(hijo.Key, hijo.Value);
        }

        if (_llaves.Count == 0)
            throw new InvalidOperationException($"Falta {Variable(SeccionLlaves)}__1 (base64 de 32 bytes, desde el secreto del despliegue).");

        var texto = configuration[ClaveVersionActiva];
        _versionActiva = string.IsNullOrWhiteSpace(texto)
            ? _llaves.Keys.Max()
            : byte.TryParse(texto, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : (byte)0;
        if (!_llaves.ContainsKey(_versionActiva))
            throw new InvalidOperationException($"{Variable(ClaveVersionActiva)} apunta a una versión sin llave configurada.");
    }

    public byte[] Cifrar(string credencial, string contexto)
    {
        ArgumentException.ThrowIfNullOrEmpty(credencial);
        ArgumentException.ThrowIfNullOrEmpty(contexto);
        var claro = Encoding.UTF8.GetBytes(credencial);
        var salida = new byte[1 + Nonce + Etiqueta + claro.Length];
        salida[0] = _versionActiva;
        var nonce = salida.AsSpan(1, Nonce);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_llaves[_versionActiva], Etiqueta);
        aes.Encrypt(nonce, claro, salida.AsSpan(1 + Nonce + Etiqueta), salida.AsSpan(1 + Nonce, Etiqueta), Encoding.UTF8.GetBytes(contexto));
        CryptographicOperations.ZeroMemory(claro);
        return salida;
    }

    public string Descifrar(byte[] cifrado, string contexto)
    {
        ArgumentNullException.ThrowIfNull(cifrado);
        ArgumentException.ThrowIfNullOrEmpty(contexto);
        if (cifrado.Length < 1 + Nonce + Etiqueta || !_llaves.TryGetValue(cifrado[0], out var llave))
            throw new CryptographicException("La credencial protegida no se puede abrir: versión de llave desconocida o formato inválido.");

        var claro = new byte[cifrado.Length - 1 - Nonce - Etiqueta];
        using var aes = new AesGcm(llave, Etiqueta);
        aes.Decrypt(cifrado.AsSpan(1, Nonce), cifrado.AsSpan(1 + Nonce + Etiqueta), cifrado.AsSpan(1 + Nonce, Etiqueta), claro, Encoding.UTF8.GetBytes(contexto));
        var texto = Encoding.UTF8.GetString(claro);
        CryptographicOperations.ZeroMemory(claro);
        return texto;
    }

    private static string Variable(string clave) => clave.Replace(":", "__", StringComparison.Ordinal);

    private static byte[] Decodificar(string version, string? valor)
    {
        try
        {
            var bytes = Convert.FromBase64String(valor ?? string.Empty);
            if (bytes.Length == 32)
                return bytes;
        }
        catch (FormatException)
        {
            // cae al error de abajo; el valor de la llave nunca se incluye en el mensaje
        }

        throw new InvalidOperationException($"{Variable(SeccionLlaves)}__{version} debe ser base64 de exactamente 32 bytes.");
    }
}

/// <summary>Guarda y abre la credencial de un <see cref="Proveedor"/>: el texto claro nunca toca la base.</summary>
public interface ICredencialesProveedor
{
    /// <summary>Cifra la credencial y la deja en el proveedor (se persiste cuando el llamador guarda).</summary>
    void Proteger(Proveedor proveedor, CredencialSecreta credencial);

    /// <summary>Abre la credencial guardada; <c>null</c> si el proveedor no tiene.</summary>
    CredencialSecreta? Abrir(Proveedor proveedor);
}

internal sealed class CredencialesProveedor(ICifradorCredenciales cifrador) : ICredencialesProveedor
{
    internal static string Contexto(Proveedor p) => $"iruc.providers.credential|{p.Id:N}";

    public void Proteger(Proveedor proveedor, CredencialSecreta credencial)
    {
        ArgumentNullException.ThrowIfNull(proveedor);
        ArgumentNullException.ThrowIfNull(credencial);
        proveedor.AsignarCredencialCifrada(cifrador.Cifrar(credencial.Revelar(), Contexto(proveedor)));
    }

    public CredencialSecreta? Abrir(Proveedor proveedor)
    {
        ArgumentNullException.ThrowIfNull(proveedor);
        return proveedor.CredencialCifrada is { Length: > 0 } cifrada
            ? new CredencialSecreta(cifrador.Descifrar(cifrada, Contexto(proveedor)))
            : null;
    }
}

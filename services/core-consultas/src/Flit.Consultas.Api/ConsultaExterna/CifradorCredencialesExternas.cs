using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Flit.Consultas.Api.ConsultaExterna;

/// <summary>Cifrado de las credenciales de proveedor por empresa (Épica #14780, opción B).</summary>
public interface ICifradorCredencialesExternas
{
    /// <summary>Cifra la credencial atada a (empresa, proveedor): un valor copiado a otra fila no se abre.</summary>
    byte[] Cifrar(string credencial, Guid tenantId, Guid proveedorId);

    /// <exception cref="CryptographicException">Dato alterado, llave desconocida o contexto distinto.</exception>
    string Descifrar(byte[] cifrado, Guid tenantId, Guid proveedorId);
}

/// <summary>
/// AES-256-GCM, mismo formato que el cifrador de IRUC: <c>[versión de llave][nonce 12][etiqueta 16][cifrado]</c>. Las llaves
/// salen de <c>Consultas:Credenciales:Llaves:{versión}</c> (base64 de 32 bytes, desde el secreto del despliegue).
/// </summary>
public sealed class CifradorCredencialesExternas : ICifradorCredencialesExternas
{
    public const string SeccionLlaves = "Consultas:Credenciales:Llaves";
    public const string ClaveVersionActiva = "Consultas:Credenciales:VersionActiva";

    private const int Nonce = 12;
    private const int Etiqueta = 16;

    private readonly Dictionary<byte, byte[]> _llaves = [];
    private readonly byte _versionActiva;

    public CifradorCredencialesExternas(IConfiguration configuration)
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

    public byte[] Cifrar(string credencial, Guid tenantId, Guid proveedorId)
    {
        ArgumentException.ThrowIfNullOrEmpty(credencial);
        var claro = Encoding.UTF8.GetBytes(credencial);
        var salida = new byte[1 + Nonce + Etiqueta + claro.Length];
        salida[0] = _versionActiva;
        var nonce = salida.AsSpan(1, Nonce);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_llaves[_versionActiva], Etiqueta);
        aes.Encrypt(nonce, claro, salida.AsSpan(1 + Nonce + Etiqueta), salida.AsSpan(1 + Nonce, Etiqueta), Contexto(tenantId, proveedorId));
        CryptographicOperations.ZeroMemory(claro);
        return salida;
    }

    public string Descifrar(byte[] cifrado, Guid tenantId, Guid proveedorId)
    {
        ArgumentNullException.ThrowIfNull(cifrado);
        if (cifrado.Length < 1 + Nonce + Etiqueta || !_llaves.TryGetValue(cifrado[0], out var llave))
            throw new CryptographicException("La credencial protegida no se puede abrir: versión de llave desconocida o formato inválido.");

        var claro = new byte[cifrado.Length - 1 - Nonce - Etiqueta];
        using var aes = new AesGcm(llave, Etiqueta);
        aes.Decrypt(cifrado.AsSpan(1, Nonce), cifrado.AsSpan(1 + Nonce + Etiqueta), cifrado.AsSpan(1 + Nonce, Etiqueta), claro, Contexto(tenantId, proveedorId));
        var texto = Encoding.UTF8.GetString(claro);
        CryptographicOperations.ZeroMemory(claro);
        return texto;
    }

    private static byte[] Contexto(Guid tenantId, Guid proveedorId) =>
        Encoding.UTF8.GetBytes($"consultas.external.credential|{tenantId:N}|{proveedorId:N}");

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
            // Cae al error de abajo: el valor de la llave nunca va en el mensaje.
        }

        throw new InvalidOperationException($"{Variable(SeccionLlaves)}__{version} debe ser base64 de exactamente 32 bytes.");
    }
}

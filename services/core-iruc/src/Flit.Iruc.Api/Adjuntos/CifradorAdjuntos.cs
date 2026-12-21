using System.Security.Cryptography;
using System.Text;

namespace Flit.Iruc.Api.Adjuntos;

/// <summary>
/// AES-256-GCM de los adjuntos en reposo: <c>[nonce de 12][etiqueta de 16][cifrado]</c>. La clave lógica entra como dato
/// autenticado: un archivo copiado bajo otra clave (otra compañía) no se abre.
/// </summary>
internal sealed class CifradorAdjuntos(byte[] llave)
{
    private const int Nonce = 12;
    private const int Etiqueta = 16;

    public static byte[] DecodificarLlave(string? base64, string nombre)
    {
        try
        {
            var bytes = Convert.FromBase64String(base64 ?? string.Empty);
            if (bytes.Length == 32)
                return bytes;
        }
        catch (FormatException)
        {
            // cae al error de abajo; el valor de la llave nunca se incluye en el mensaje
        }

        throw new InvalidOperationException($"{nombre} debe ser base64 de exactamente 32 bytes.");
    }

    public byte[] Cifrar(byte[] claro, string clave)
    {
        var salida = new byte[Nonce + Etiqueta + claro.Length];
        RandomNumberGenerator.Fill(salida.AsSpan(0, Nonce));
        using var aes = new AesGcm(llave, Etiqueta);
        aes.Encrypt(salida.AsSpan(0, Nonce), claro, salida.AsSpan(Nonce + Etiqueta), salida.AsSpan(Nonce, Etiqueta), Encoding.UTF8.GetBytes(clave));
        return salida;
    }

    /// <exception cref="CryptographicException">Dato alterado, llave distinta o clave distinta.</exception>
    public byte[] Descifrar(byte[] cifrado, string clave)
    {
        if (cifrado.Length < Nonce + Etiqueta)
            throw new CryptographicException("El adjunto protegido no se puede abrir: formato inválido.");
        var claro = new byte[cifrado.Length - Nonce - Etiqueta];
        using var aes = new AesGcm(llave, Etiqueta);
        aes.Decrypt(cifrado.AsSpan(0, Nonce), cifrado.AsSpan(Nonce + Etiqueta), cifrado.AsSpan(Nonce, Etiqueta), claro, Encoding.UTF8.GetBytes(clave));
        return claro;
    }
}

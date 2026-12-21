using System.Security.Cryptography;

namespace Flit.Iruc.Api.Adjuntos;

/// <summary>
/// Almacén en disco local (desarrollo y pruebas): nunca toca un bucket real. Los archivos quedan cifrados bajo
/// <c>{raíz}/iruc/{tenant}/econtratos/{id}.enc</c>.
/// </summary>
internal sealed class AlmacenDisco(string raiz, CifradorAdjuntos cifrador) : IAlmacenAdjuntos
{
    private readonly string _raiz = Path.GetFullPath(raiz);

    public async Task<AdjuntoGuardado> GuardarEcontratoAsync(Guid tenantId, Guid id, byte[] contenido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contenido);
        if (tenantId == Guid.Empty)
            throw new ArgumentException("La compañía es obligatoria.", nameof(tenantId));
        ReglasAdjunto.ValidarPdf(contenido);
        var clave = ReglasAdjunto.ClaveEcontrato(tenantId, id);
        var ruta = Ruta(clave);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        await File.WriteAllBytesAsync(ruta, cifrador.Cifrar(contenido, clave), ct).ConfigureAwait(false);
        return new AdjuntoGuardado(clave, ReglasAdjunto.Huella(contenido), contenido.LongLength);
    }

    public async Task<byte[]?> LeerAsync(Guid tenantId, string referencia, CancellationToken ct)
    {
        if (ReglasAdjunto.Interpretar(tenantId, referencia) is not { } r)
            return null;
        var ruta = Ruta(r.Clave);
        if (!File.Exists(ruta))
            return null;
        var cifrado = await File.ReadAllBytesAsync(ruta, ct).ConfigureAwait(false);
        try
        {
            return cifrador.Descifrar(cifrado, r.Clave);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private string Ruta(string clave) => Path.Combine(_raiz, clave.Replace('/', Path.DirectorySeparatorChar) + ".enc");
}

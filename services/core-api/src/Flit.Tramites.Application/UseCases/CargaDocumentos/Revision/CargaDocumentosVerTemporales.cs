namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;

/// <summary>
/// Épica #14676 (ruta «ver archivo») — directorio DEDICADO de los temporales EN CLARO que se crean al descifrar un archivo para
/// servirlo. Está aparte del resto de temporales del sistema para poder restringir su acceso y barrer los residuos (un proceso que
/// murió a mitad deja el archivo sin que <c>DeleteOnClose</c> lo borre). Los archivos se abren con <c>DeleteOnClose</c>.
/// </summary>
public static class CargaDocumentosVerTemporales
{
    public const string NombreDirectorio = "flit-carga-documentos-ver";

    /// <summary>Residuos con más de este tiempo se borran en el barrido de arranque.</summary>
    public static readonly TimeSpan EdadMaximaResiduo = TimeSpan.FromHours(1);

    public static string Directorio { get; } = Path.Combine(Path.GetTempPath(), NombreDirectorio);

    /// <summary>Crea el directorio si falta; en Unix solo el dueño puede entrar (0700). En Windows hereda el ACL privado del temporal del usuario.</summary>
    public static string Asegurar(string? directorio = null)
    {
        var ruta = directorio ?? Directorio;
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(ruta);
        }
        else
        {
            const UnixFileMode soloDueno = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(ruta, soloDueno);
            File.SetUnixFileMode(ruta, soloDueno);
        }

        return ruta;
    }

    /// <summary>Temporal nuevo en el directorio dedicado: lectura/escritura exclusiva y se borra al cerrarlo.</summary>
    public static FileStream Crear(string? directorio = null) =>
        new(
            Path.Combine(Asegurar(directorio), $"ver-{Guid.NewGuid():N}.tmp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose | FileOptions.SequentialScan);

    /// <summary>Borra los archivos del directorio con más de <paramref name="edadMaxima"/>. Devuelve cuántos borró. No lanza por un archivo en uso.</summary>
    public static int LimpiarResiduos(TimeSpan edadMaxima, string? directorio = null, TimeProvider? reloj = null)
    {
        var ruta = directorio ?? Directorio;
        if (!Directory.Exists(ruta))
            return 0;

        var limite = (reloj ?? TimeProvider.System).GetUtcNow().UtcDateTime - edadMaxima;
        var borrados = 0;
        foreach (var archivo in Directory.EnumerateFiles(ruta))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(archivo) >= limite)
                    continue;
                File.Delete(archivo);
                borrados++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // En uso por otra apertura viva: se deja para el próximo barrido.
            }
        }

        return borrados;
    }
}

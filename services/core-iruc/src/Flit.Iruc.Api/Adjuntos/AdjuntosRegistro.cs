using Microsoft.Extensions.Options;

namespace Flit.Iruc.Api.Adjuntos;

public static class AdjuntosRegistro
{
    public const string ClaveProveedor = "Iruc:Adjuntos:Proveedor";
    public const string ClaveRuta = "Iruc:Adjuntos:Ruta";
    public const string ClaveLlave = "Iruc:Adjuntos:Llave";
    public const string Disco = "Disco";
    public const string FileManager = "FileManager";

    /// <summary>
    /// Registra el almacén. <c>Disco</c> (por defecto solo en Development): carpeta local, con llave propia generada en la
    /// carpeta si no se configura. <c>FileManager</c>: exige <c>Iruc:Adjuntos:FileManager:BaseUrl</c> y la llave
    /// <c>Iruc:Adjuntos:Llave</c> (base64 de 32 bytes, secreto del despliegue). Sin proveedor fuera de Development no arranca:
    /// así un despliegue incompleto nunca deja contratos en un disco por descuido ni apunta a un bucket por accidente.
    /// </summary>
    public static IServiceCollection AddAlmacenAdjuntos(this IServiceCollection services, IConfiguration configuration, IHostEnvironment entorno)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(entorno);

        var proveedor = configuration[ClaveProveedor];
        if (string.IsNullOrWhiteSpace(proveedor))
        {
            if (!entorno.IsDevelopment())
                throw new InvalidOperationException(
                    $"core-iruc no tiene almacén de adjuntos: define {Variable(ClaveProveedor)} ({FileManager} o {Disco}).");
            proveedor = Disco;
        }

        if (string.Equals(proveedor, Disco, StringComparison.OrdinalIgnoreCase))
        {
            var raiz = configuration[ClaveRuta];
            if (string.IsNullOrWhiteSpace(raiz))
                raiz = Path.Combine(Path.GetTempPath(), "flit-iruc-adjuntos");
            var cifrador = new CifradorAdjuntos(LlaveLocal(configuration[ClaveLlave], raiz));
            services.AddSingleton<IAlmacenAdjuntos>(new AlmacenDisco(raiz, cifrador));
            return services;
        }

        if (!string.Equals(proveedor, FileManager, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{Variable(ClaveProveedor)} debe ser {Disco} o {FileManager}.");

        var seccion = configuration.GetSection("Iruc:Adjuntos:FileManager");
        var opciones = seccion.Get<FileManagerOptions>() ?? new FileManagerOptions();
        if (string.IsNullOrWhiteSpace(opciones.BaseUrl) || !Uri.TryCreate(opciones.BaseUrl, UriKind.Absolute, out var baseUri))
            throw new InvalidOperationException($"{Variable("Iruc:Adjuntos:FileManager:BaseUrl")} debe ser la URL del file-manager.");
        if (string.IsNullOrWhiteSpace(configuration[ClaveLlave]))
            throw new InvalidOperationException($"Falta {Variable(ClaveLlave)} (base64 de 32 bytes, desde el secreto del despliegue).");

        services.Configure<FileManagerOptions>(seccion);
        services.AddSingleton(new CifradorAdjuntos(CifradorAdjuntos.DecodificarLlave(configuration[ClaveLlave], Variable(ClaveLlave))));
        services.AddHttpClient<IAlmacenAdjuntos, AlmacenFileManager>(c =>
        {
            c.BaseAddress = new Uri(baseUri.AbsoluteUri.EndsWith('/') ? baseUri.AbsoluteUri : baseUri.AbsoluteUri + "/");
            c.Timeout = TimeSpan.FromSeconds(opciones.TimeoutSeconds > 0 ? opciones.TimeoutSeconds : 60);
        });
        return services;
    }

    /// <summary>La llave configurada o, solo para el disco local, una generada y guardada junto a los archivos de desarrollo.</summary>
    private static byte[] LlaveLocal(string? configurada, string raiz)
    {
        if (!string.IsNullOrWhiteSpace(configurada))
            return CifradorAdjuntos.DecodificarLlave(configurada, Variable(ClaveLlave));
        Directory.CreateDirectory(raiz);
        var archivo = Path.Combine(raiz, ".llave-local");
        if (File.Exists(archivo))
            return CifradorAdjuntos.DecodificarLlave(File.ReadAllText(archivo).Trim(), archivo);
        var nueva = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        File.WriteAllText(archivo, Convert.ToBase64String(nueva));
        return nueva;
    }

    private static string Variable(string clave) => clave.Replace(":", "__", StringComparison.Ordinal);
}

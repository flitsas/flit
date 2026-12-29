using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Flit.Comparendos.Api.Modulos.Marca;

/// <summary>Las imágenes de los membretes en memoria, con su propio tope: son de todas las empresas y no pueden crecer sin límite.</summary>
internal sealed class CacheMembretes : IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 32L * 1024 * 1024 });

    public byte[]? Leer(Guid empresa, Guid archivo) => _cache.Get<byte[]>((empresa, archivo));

    public void Guardar(Guid empresa, Guid archivo, byte[] contenido) => _cache.Set((empresa, archivo), contenido, new MemoryCacheEntryOptions { Size = contenido.Length, SlidingExpiration = TimeSpan.FromMinutes(30) });

    /// <summary>Con qué ancho va la imagen en un correo. Un archivo no cambia después de guardado: se mide una sola vez.</summary>
    public bool Medida(Guid empresa, Guid archivo, out int? ancho) => _cache.TryGetValue((empresa, archivo, "ancho"), out ancho);

    public void Medir(Guid empresa, Guid archivo, int? ancho) => _cache.Set((empresa, archivo, "ancho"), ancho, new MemoryCacheEntryOptions { Size = 128 });

    public void Dispose() => _cache.Dispose();
}

/// <summary>
/// DP 2.0 (S3.1): el membrete publicado de la empresa. Manda sobre el conjunto de plantillas, que depende del canal de correo que la
/// empresa eligió en Trámites: cambiar de canal no puede cambiarle el membrete. Sin uno publicado, el de FLIT o lo de Renting, como hoy.
/// </summary>
internal sealed partial class MarcaEmpresa(ComparendosDb db, Capacidades capacidades, RegistroArchivos archivos, CacheMembretes cache, IConfiguration configuration,
    ILogger<MarcaEmpresa> logger) : IMarcaEmpresa
{
    private const string EncabezadoCorreo = "encabezado-correo", PieCorreo = "pie-correo";

    public async Task<MarcaVigente> VigenteAsync(Guid tenantId, CancellationToken ct) =>
        await db.MembretesEmpresa.AsNoTracking().FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Estado == EstadoMembrete.Publicado, ct).ConfigureAwait(false) is { } publicado
            ? await DeAsync(publicado, ct).ConfigureAwait(false)
            : await DelConjuntoAsync(tenantId, ct).ConfigureAwait(false);

    public async Task<MarcaVigente> DeVersionAsync(Guid tenantId, Guid? membreteId, CancellationToken ct) =>
        membreteId is { } id && await db.MembretesEmpresa.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id && m.TenantId == tenantId, ct).ConfigureAwait(false) is { } version
            ? await DeAsync(version, ct).ConfigureAwait(false)
            : await DelConjuntoAsync(tenantId, ct).ConfigureAwait(false);

    /// <summary>Lo de siempre: las bandas de FLIT, o la carta sin membrete de Renting.</summary>
    private async Task<MarcaVigente> DelConjuntoAsync(Guid tenantId, CancellationToken ct) =>
        new(null, ServicioPlantillas.MembreteDeDocumento((await capacidades.DeAsync(tenantId, ct).ConfigureAwait(false)).ConjuntoPlantillas), null);

    /// <summary>Cómo sale una versión, también un borrador en su vista previa.</summary>
    internal async Task<MarcaVigente> DeAsync(MembreteEmpresa m, CancellationToken ct) =>
        new(m.Id, await DocumentoAsync(m, ct).ConfigureAwait(false), Correo(m,
            (m.EncabezadoCorreoArchivoId is null ? null : Url(m, EncabezadoCorreo), await AnchoAsync(m, m.EncabezadoCorreoArchivoId, ct).ConfigureAwait(false)),
            (m.PieCorreoArchivoId is null ? null : Url(m, PieCorreo), await AnchoAsync(m, m.PieCorreoArchivoId, ct).ConfigureAwait(false))));

    /// <summary>La marca de correo con las imágenes dentro del HTML: la vista previa sirve también para un borrador, que no tiene dirección pública.</summary>
    internal async Task<MarcaCorreo?> CorreoIncrustadoAsync(MembreteEmpresa m, CancellationToken ct)
    {
        async Task<(string? Url, int? Ancho)> Incrustar(Guid? archivo) =>
            await ImagenAsync(m, archivo, ct).ConfigureAwait(false) is { } b
                ? ($"data:{ImagenMembrete.TipoDe(b)};base64,{Convert.ToBase64String(b)}", ImagenMembrete.Leer(b)?.AnchoEnCorreo)
                : (null, null);
        return Correo(m, await Incrustar(m.EncabezadoCorreoArchivoId).ConfigureAwait(false), await Incrustar(m.PieCorreoArchivoId).ConfigureAwait(false));
    }

    /// <summary>
    /// La imagen de un correo que ya salió, por la clave de su versión. Solo las dos piezas de correo: con la misma clave no se baja la hoja
    /// membretada, que serviría para falsificar una carta. Un borrador todavía no existe para nadie de afuera.
    /// </summary>
    internal async Task<byte[]?> PublicaAsync(Guid clave, string pieza, CancellationToken ct)
    {
        if (pieza is not (EncabezadoCorreo or PieCorreo)
            || await db.MembretesEmpresa.AsNoTracking().FirstOrDefaultAsync(m => m.ClavePublica == clave && (m.Estado == EstadoMembrete.Publicado || m.Estado == EstadoMembrete.Retirado), ct).ConfigureAwait(false) is not { } version)
            return null;
        return await ImagenAsync(version, pieza == PieCorreo ? version.PieCorreoArchivoId : version.EncabezadoCorreoArchivoId, ct).ConfigureAwait(false);
    }

    private string Url(MembreteEmpresa m, string pieza) => $"{(configuration["Comparendos:AppUrl"] ?? "http://127.0.0.1:4023").TrimEnd('/')}/publico/membrete/{m.ClavePublica:N}/{pieza}";

    /// <summary>Una versión que solo cambia los documentos deja los correos con el marco de siempre.</summary>
    private static MarcaCorreo? Correo(MembreteEmpresa m, (string? Url, int? Ancho) encabezado, (string? Url, int? Ancho) pie) =>
        m.EncabezadoCorreoArchivoId is null && m.PieCorreoArchivoId is null && m.ColorCorreo is null && m.TextoPieCorreo is null
            ? null
            : new MarcaCorreo(encabezado.Url, pie.Url, m.ColorCorreo, m.TextoPieCorreo, encabezado.Ancho, pie.Ancho);

    /// <summary>Con qué ancho va una imagen en el correo. Si no se puede leer, de borde a borde: un correo no se detiene por su membrete.</summary>
    private async Task<int?> AnchoAsync(MembreteEmpresa m, Guid? archivoId, CancellationToken ct)
    {
        if (archivoId is not { } id)
            return null;
        if (cache.Medida(m.TenantId, id, out var medido))
            return medido;
        try
        {
            if (await ImagenAsync(m, id, ct).ConfigureAwait(false) is not { } imagen)
                return null;
            var ancho = ImagenMembrete.Leer(imagen)?.AnchoEnCorreo;
            cache.Medir(m.TenantId, id, ancho);
            return ancho;
        }
#pragma warning disable CA1031 // El almacén falla de muchas formas (red, espera vencida, respuesta rara) y ninguna debe frenar un correo.
        catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogSinMedida(logger, ex, id, m.Id);
            return null;
        }
    }

    private async Task<MembretePdf?> DocumentoAsync(MembreteEmpresa m, CancellationToken ct)
    {
        if (m.FondoArchivoId is not null)
        {
            return new MembretePdf(await ImagenAsync(m, m.FondoArchivoId, ct).ConfigureAwait(false), null, null)
            {
                FondoEnCarta = true, MargenSuperiorCm = m.MargenSuperiorMm / 10f, MargenInferiorCm = m.MargenInferiorMm / 10f, TextoPie = m.TextoPieDocumento,
            };
        }

        // Una versión que solo cambia los correos deja los documentos como estaban: el de FLIT o, en Renting, ninguno.
        if (m.EncabezadoArchivoId is null && m.PieArchivoId is null && m.TextoPieDocumento is null)
            return (await DelConjuntoAsync(m.TenantId, ct).ConfigureAwait(false)).Documento;
        return new MembretePdf(null, null, null)
        {
            BandaSuperior = await ImagenAsync(m, m.EncabezadoArchivoId, ct).ConfigureAwait(false), BandaInferior = await ImagenAsync(m, m.PieArchivoId, ct).ConfigureAwait(false), TextoPie = m.TextoPieDocumento,
        };
    }

    /// <summary>
    /// Los bytes de una imagen. Un archivo no cambia después de guardado, así que se recuerda por su id. Si ya no existe, el documento
    /// sale sin esa imagen: nunca se detiene por eso.
    /// </summary>
    private async Task<byte[]?> ImagenAsync(MembreteEmpresa m, Guid? archivoId, CancellationToken ct)
    {
        if (archivoId is not { } id)
            return null;
        if (cache.Leer(m.TenantId, id) is { } guardada)
            return guardada;
        if (await archivos.LeerAsync(id, ct).ConfigureAwait(false) is not { } leida || leida.Archivo.TenantId != m.TenantId)
        {
            LogSinImagen(logger, id, m.Id);
            return null;
        }

        // Un borrador se prueba muchas veces con imágenes distintas: solo se recuerda lo que ya sale en documentos.
        if (m.Estado != EstadoMembrete.Borrador)
            cache.Guardar(m.TenantId, id, leida.Contenido);
        return leida.Contenido;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "La imagen {Archivo} del membrete {Membrete} ya no está en el almacén: el documento sale sin ella.")]
    private static partial void LogSinImagen(ILogger logger, Guid archivo, Guid membrete);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo medir la imagen {Archivo} del membrete {Membrete}: el correo la muestra de borde a borde.")]
    private static partial void LogSinMedida(ILogger logger, Exception ex, Guid archivo, Guid membrete);
}

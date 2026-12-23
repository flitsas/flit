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

internal static class MarcaVigenteExtensiones
{
    /// <summary>El membrete de documentos solo si la empresa publicó el suyo; para lo que en Renting no sale igual que la carta (informe y autorización).</summary>
    public static MembretePdf? DocumentoPropio(this MarcaVigente marca) => marca.MembreteId is null ? null : marca.Documento;
}

/// <summary>Las imágenes de los membretes en memoria, con su propio tope: son de todas las empresas y no pueden crecer sin límite.</summary>
internal sealed class CacheMembretes : IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 32L * 1024 * 1024 });

    public byte[]? Leer(Guid archivo) => _cache.Get<byte[]>(archivo);

    public void Guardar(Guid archivo, byte[] contenido) => _cache.Set(archivo, contenido, new MemoryCacheEntryOptions { Size = contenido.Length, SlidingExpiration = TimeSpan.FromMinutes(30) });

    public void Dispose() => _cache.Dispose();
}

/// <summary>
/// DP 2.0 (S3.1): el membrete publicado de la empresa. Manda sobre el conjunto de plantillas, que depende del canal de correo que la
/// empresa eligió en Trámites: cambiar de canal no puede cambiarle el membrete. Sin uno publicado, el de FLIT o lo de Renting, como hoy.
/// </summary>
internal sealed partial class MarcaEmpresa(ComparendosDb db, Capacidades capacidades, RegistroArchivos archivos, CacheMembretes cache, ILogger<MarcaEmpresa> logger) : IMarcaEmpresa
{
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
    internal async Task<MarcaVigente> DeAsync(MembreteEmpresa m, CancellationToken ct) => new(m.Id, await DocumentoAsync(m, ct).ConfigureAwait(false), null);

    private async Task<MembretePdf> DocumentoAsync(MembreteEmpresa m, CancellationToken ct)
    {
        if (m.FondoArchivoId is not null)
        {
            return new MembretePdf(await ImagenAsync(m, m.FondoArchivoId, ct).ConfigureAwait(false), null, null)
            {
                FondoEnCarta = true, MargenSuperiorCm = m.MargenSuperiorMm / 10f, MargenInferiorCm = m.MargenInferiorMm / 10f, TextoPie = m.TextoPieDocumento,
            };
        }

        // Una versión que solo cambia los correos deja los documentos con el de FLIT.
        if (m.EncabezadoArchivoId is null && m.PieArchivoId is null && m.TextoPieDocumento is null)
            return MembretePdf.Flit;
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
        if (cache.Leer(id) is { } guardada)
            return guardada;
        if (await archivos.LeerAsync(id, ct).ConfigureAwait(false) is not { } leida)
        {
            LogSinImagen(logger, id, m.Id);
            return null;
        }

        // Un borrador se prueba muchas veces con imágenes distintas: solo se recuerda lo que ya sale en documentos.
        if (m.Estado != EstadoMembrete.Borrador)
            cache.Guardar(id, leida.Contenido);
        return leida.Contenido;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "La imagen {Archivo} del membrete {Membrete} ya no está en el almacén: el documento sale sin ella.")]
    private static partial void LogSinImagen(ILogger logger, Guid archivo, Guid membrete);
}

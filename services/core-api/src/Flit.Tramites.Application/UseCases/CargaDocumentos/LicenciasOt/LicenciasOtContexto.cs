using System.Collections.Concurrent;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;

/// <summary>Los archivos del lote ya evaluados con el estado de AHORA de sus trámites.</summary>
public sealed record LicenciasOtFoto(
    IReadOnlyDictionary<Guid, TramiteLicenciaDatos> Tramites,
    IReadOnlyList<CargaDocumentosFile> Archivos,
    IReadOnlyList<ArchivoLicenciaEvaluado> Evaluados)
{
    public ArchivoLicenciaEvaluado? De(Guid archivoId) => Evaluados.FirstOrDefault(e => e.ArchivoId == archivoId);
}

/// <summary>
/// Épica #14676 (HU #15066) — arma la foto del lote de licencias: los trámites congelados del lote (código, placa, VIN), su ESTADO y su
/// LICENCIA VIGENTE de ahora (una lectura para todo el conjunto, sin N+1) y los archivos con su veredicto. Opera solo sobre el
/// conjunto del lote, acotado por el <c>tenant_id</c> del lote; el OT ve trámites de varias compañías cliente, así que la lectura es
/// cruzada pero siempre por el par (id, tenant) de cada referencia congelada.
/// </summary>
public sealed class LicenciasOtContextoCargador(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosProcesoRepository proceso,
    ICargaDocumentosRevisionRepository revision,
    ICargaLicenciasOtLector lector)
{
    /// <summary>Trámites del lote con su estado y licencia vigente actuales.</summary>
    public async Task<IReadOnlyDictionary<Guid, TramiteLicenciaDatos>> CargarTramitesAsync(
        Guid loteId, Guid tenantId, CancellationToken ct = default)
    {
        var congelados = await lotes.ObtenerTramitesAsync(loteId, tenantId, ct).ConfigureAwait(false);
        if (congelados.Count == 0)
            return new Dictionary<Guid, TramiteLicenciaDatos>();

        var refs = await proceso.ObtenerReferenciasDelLoteAsync(loteId, tenantId, ct).ConfigureAwait(false);
        var lecturas = (await lector.LeerAsync(refs, ct).ConfigureAwait(false)).GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First());
        var tenants = refs.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().TenantId);

        var salida = new Dictionary<Guid, TramiteLicenciaDatos>(congelados.Count);
        foreach (var t in congelados)
        {
            lecturas.TryGetValue(t.ProcedureInstanceId, out var l);
            salida[t.ProcedureInstanceId] = new TramiteLicenciaDatos(
                t.ProcedureInstanceId, tenants.GetValueOrDefault(t.ProcedureInstanceId, t.TenantId),
                t.TramiteCode, t.Plate, t.Vin, l?.Status, l?.Vigente);
        }

        return salida;
    }

    public async Task<LicenciasOtFoto> CargarAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
    {
        var tramites = await CargarTramitesAsync(loteId, tenantId, ct).ConfigureAwait(false);
        var archivos = await revision.ObtenerArchivosAsync(loteId, tenantId, ct).ConfigureAwait(false);
        return new LicenciasOtFoto(tramites, archivos, LicenciasOtRevisionRegla.Evaluar(archivos, tramites));
    }
}

/// <summary>
/// Foto del lote de licencias para la CONFIRMACIÓN: vigencia corta (adjuntar exige el estado actual del trámite). Singleton propio:
/// no comparte memoria con el análisis ni con la carga de documentos.
/// </summary>
public sealed class LicenciasOtContextoFresco(TimeProvider? reloj = null, TimeSpan? vigencia = null)
{
    public static readonly TimeSpan VigenciaPredeterminada = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<Guid, (DateTimeOffset Desde, Lazy<Task<LicenciasOtFoto>> Carga)> _porLote = new();

    private DateTimeOffset Ahora => (reloj ?? TimeProvider.System).GetUtcNow();

    public async Task<LicenciasOtFoto> ObtenerAsync(Guid loteId, Func<Task<LicenciasOtFoto>> cargar)
    {
        ArgumentNullException.ThrowIfNull(cargar);
        var ahora = Ahora;
        var limite = vigencia ?? VigenciaPredeterminada;
        // TTL: se barren las fotos vencidas de cualquier lote para que el singleton no retenga lotes que nadie vuelve a consultar.
        foreach (var kv in _porLote)
            if (ahora - kv.Value.Desde >= limite)
                _porLote.TryRemove(kv);
        var entrada = _porLote.AddOrUpdate(
            loteId,
            _ => (ahora, new Lazy<Task<LicenciasOtFoto>>(cargar)),
            (_, actual) => ahora - actual.Desde >= limite ? (ahora, new Lazy<Task<LicenciasOtFoto>>(cargar)) : actual);
        try
        {
            return await entrada.Carga.Value.ConfigureAwait(false);
        }
        catch
        {
            _porLote.TryRemove(new KeyValuePair<Guid, (DateTimeOffset, Lazy<Task<LicenciasOtFoto>>)>(loteId, entrada));
            throw;
        }
    }

    public void Olvidar(Guid loteId) => _porLote.TryRemove(loteId, out _);
}

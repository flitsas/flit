using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>Puerto de la foto del lote (HU #15003): lo consume la revisión y se sustituye en las pruebas.</summary>
public interface ICargaDocumentosContextoProveedor
{
    Task<CargaDocumentosContextoLote> CargarAsync(Guid loteId, Guid tenantId, CancellationToken ct = default);
}

/// <summary>
/// Épica #14676 (HU #15001) — arma la foto de un lote: UNA lectura de estados y UNA de faltantes para TODO el conjunto congelado
/// (reusa <see cref="GetFaltantesDocumentalesHandler"/> sin modificar su cálculo). Opera sobre el conjunto del lote (ya validado
/// por visibilidad al crearlo) y siempre acotado por el <c>tenant_id</c> del lote; no consulta trámites fuera de él.
/// </summary>
public sealed class CargaDocumentosContextoLoteCargador(
    ICargaDocumentosProcesoRepository proceso,
    ICargaDocumentosEstadoReader estados,
    GetFaltantesDocumentalesHandler faltantes) : ICargaDocumentosContextoProveedor
{
    public async Task<CargaDocumentosContextoLote> CargarAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
    {
        var refs = await proceso.ObtenerReferenciasDelLoteAsync(loteId, tenantId, ct).ConfigureAwait(false);
        if (refs.Count == 0)
            return new CargaDocumentosContextoLote(loteId, new Dictionary<Guid, TramiteContextoLote>());

        // El conjunto del lote cruza compañías solo para el OT; leer siempre «cruzado» es seguro porque está acotado a este conjunto.
        var lecturas = (await estados.LeerEstadosAsync(refs, cruzaTenants: true, ct).ConfigureAwait(false))
            .GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First());

        var elegibles = new List<ProcedureInstanceRef>(refs.Count);
        foreach (var r in refs)
        {
            // Sin lectura de estado falla cerrado como no editable.
            if (lecturas.TryGetValue(r.Id, out var l)
                && CargaDocumentosElegibilidad.Evaluar(l.Status, l.SubsanacionActiva, l.BloqueoCodigo).Elegible)
                elegibles.Add(r);
        }

        var calculo = await faltantes.CalcularParaElegiblesAsync(elegibles, cruzaTenants: true, ct).ConfigureAwait(false);
        var porId = calculo.Items.ToDictionary(i => i.InstanceId);

        var tramites = new Dictionary<Guid, TramiteContextoLote>(refs.Count);
        foreach (var r in refs)
        {
            if (porId.TryGetValue(r.Id, out var item))
                tramites[r.Id] = new TramiteContextoLote(
                    r, true, item.Faltantes, item.YaCargados, calculo.PrendasVigentes.GetValueOrDefault(r.Id), item.Vin);
            else
                tramites[r.Id] = new TramiteContextoLote(r, false, [], [], 0);
        }

        return new CargaDocumentosContextoLote(loteId, tramites);
    }
}

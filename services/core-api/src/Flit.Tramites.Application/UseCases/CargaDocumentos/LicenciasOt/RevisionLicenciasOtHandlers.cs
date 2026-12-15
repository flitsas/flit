using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;

/// <summary>Acceso común a un lote de LICENCIAS del OT: dueño, tipo, estado y vigencia (un lote de otro tipo es «no encontrado»).</summary>
internal static class LicenciasOtAcceso
{
    internal sealed record Acceso(CargaDocumentosBatch? Lote, CargaDocumentosError? Error);

    internal static async Task<Acceso> ResolverAsync(
        ICargaDocumentosLoteRepository lotes, CargaDocumentosPrincipal principal, Guid loteId, bool exigirListoRevision, CancellationToken ct)
    {
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

        var lote = await lotes.ObtenerDelPrincipalAsync(loteId, tenantId, principalKey, ct).ConfigureAwait(false);
        if (lote is null || lote.Kind != CargaDocumentosTipoLote.LicenciasOt)
            return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

        if (!exigirListoRevision)
            return new Acceso(lote, null);

        if (lote.Status == CargaDocumentosLoteEstado.Expirado || lote.Status == CargaDocumentosLoteEstado.ListoRevision && lote.PurgedAt is not null)
            return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);
        if (lote.Status != CargaDocumentosLoteEstado.ListoRevision)
            return Falla(CargaDocumentosErrores.LoteNoListo, CargaDocumentosErrores.MensajeLoteNoListo);

        return new Acceso(lote, null);
    }

    private static Acceso Falla(string codigo, string mensaje) => new(null, new CargaDocumentosError(codigo, mensaje));
}

/// <summary>
/// Épica #14676 (HU #15066) — <c>GET .../lotes/{id}/revision</c> del lote de licencias: cada trámite del lote con su estado y su licencia
/// vigente, y por archivo el trámite asignado (y por qué), el cotejo placa/VIN esperado vs leído, el veredicto «parece LT», el
/// conflicto «ya tiene una» y el motivo si llega desmarcado. Solo el dueño; un lote ajeno o de otro tipo es 404.
/// </summary>
public sealed class ConsultarRevisionLicenciasOtHandler(
    ICargaDocumentosLoteRepository lotes,
    LicenciasOtContextoCargador cargador)
{
    public async Task<ResultadoRevision<RevisionLicenciasLoteDto>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var acceso = await LicenciasOtAcceso.ResolverAsync(lotes, principal, loteId, exigirListoRevision: true, ct).ConfigureAwait(false);
        if (acceso.Error is { } error)
            return new ResultadoRevision<RevisionLicenciasLoteDto>(null, error);

        var lote = acceso.Lote!;
        var foto = await cargador.CargarAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var items = foto.Archivos
            .Select((f, i) => (Archivo: f, Evaluado: foto.Evaluados[i]))
            .Select(x => (x.Evaluado, Item: LicenciasOtRevisionRegla.Item(x.Archivo, x.Evaluado, foto.Tramites)))
            .ToList();

        var porTramite = items.Where(x => x.Evaluado.InstanceId is not null)
            .GroupBy(x => x.Evaluado.InstanceId!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Item).ToList());
        var grupos = foto.Tramites.Values
            .OrderBy(t => t.Codigo, StringComparer.Ordinal)
            .Select(t => new TramiteLicenciaRevisionDto(
                t.InstanceId, t.Codigo, t.Placa, t.Vin, t.Estado,
                t.Vigente is { } v ? new LicenciaVigenteDto(v.Filename, LicenciasOtReglas.OrigenDe(v.Source, v.Provider), true) : null,
                porTramite.GetValueOrDefault(t.InstanceId) ?? []))
            .ToList();

        return ResultadoRevision<RevisionLicenciasLoteDto>.Exito(new RevisionLicenciasLoteDto(
            lote.Id, lote.Status, lote.Kind, lote.OcrApplied,
            LicenciasOtRevisionRegla.Resumir(foto.Evaluados, foto.Tramites), grupos,
            items.Where(x => x.Evaluado.InstanceId is null).Select(x => x.Item).ToList()));
    }
}

/// <summary>
/// Épica #14676 (HU #15066) — <c>PATCH .../lotes/{id}/revision</c>: marcar, desmarcar o elegir el trámite de un archivo (todo o nada).
/// <list type="bullet">
///   <item>El trámite elegido debe ser uno del conjunto del lote (no se puede asignar a un trámite fuera de los marcados).</item>
///   <item><b>Una licencia por trámite</b>: marcar un archivo DESMARCA a los demás del mismo trámite (regla del servidor). Dos archivos
///   marcados a la vez para el mismo trámite en una misma petición es un error (<c>decision_no_marcable</c>).</item>
///   <item>Marcar un «ya tiene una» implica reemplazarla (siempre reemplazable, aunque la haya cargado FLITO o la compañía); pedir
///   <c>reemplazar</c> donde no hay licencia es <c>decision_no_reemplazable</c>.</item>
///   <item>No se marca lo que no es marcable (error de análisis, sin trámite, trámite que dejó de ser Entregado/Aprobado).</item>
/// </list>
/// </summary>
public sealed class GuardarDecisionesLicenciasOtHandler(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosRevisionRepository revision,
    LicenciasOtContextoCargador cargador,
    TimeProvider? reloj = null)
{
    public const int MaxDecisiones = 2000;

    public async Task<ResultadoRevision<DecisionesLicenciasGuardadasDto>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, IReadOnlyList<DecisionLicenciaEntrada>? decisiones, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var acceso = await LicenciasOtAcceso.ResolverAsync(lotes, principal, loteId, exigirListoRevision: true, ct).ConfigureAwait(false);
        if (acceso.Error is { } error)
            return new ResultadoRevision<DecisionesLicenciasGuardadasDto>(null, error);
        if (decisiones is null || decisiones.Count == 0 || decisiones.Count > MaxDecisiones)
            return Falla(CargaDocumentosErrores.DecisionesVacias, CargaDocumentosErrores.MensajeDecisionesVacias);

        var lote = acceso.Lote!;
        var foto = await cargador.CargarAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var actuales = foto.Archivos.ToDictionary(f => f.Id);

        // Estado final de cada archivo tocado (decisión efectiva), empezando por lo que ya había.
        var nuevos = new Dictionary<Guid, CargaDocumentosFile>();
        var pedidosIncluir = new HashSet<Guid>();
        foreach (var d in decisiones)
        {
            if (d is null || nuevos.ContainsKey(d.ArchivoId) || !actuales.TryGetValue(d.ArchivoId, out var actual))
                return Falla(CargaDocumentosErrores.DecisionArchivoInvalido, CargaDocumentosErrores.MensajeDecisionArchivo);

            var antes = foto.De(actual.Id)!;
            if (antes.EsError || actual.AnalysisStatus != CargaDocumentosAnalisisEstado.Analizado)
                return Falla(CargaDocumentosErrores.DecisionNoMarcable, CargaDocumentosErrores.MensajeDecisionNoMarcable);

            var instancia = actual.DecisionInstanceId;
            if (d.InstanceId is { } pedido)
            {
                if (pedido == Guid.Empty || !foto.Tramites.ContainsKey(pedido))
                    return Falla(CargaDocumentosErrores.DecisionTramiteInvalido, CargaDocumentosErrores.MensajeDecisionTramite);
                instancia = pedido;
            }

            bool? incluir;
            if (d.Reemplazar == true)
            {
                if (d.Incluir == false)
                    return Falla(CargaDocumentosErrores.DecisionNoReemplazable, CargaDocumentosErrores.MensajeDecisionNoReemplazable);
                incluir = true;
            }
            else
            {
                // Cambiar de trámite devuelve el archivo al marcado por defecto (el trámite nuevo trae su propio estado y conflicto).
                incluir = d.Incluir ?? (instancia != actual.DecisionInstanceId ? null : actual.DecisionInclude);
            }

            nuevos[d.ArchivoId] = Clonar(actual, incluir, instancia);
            if (incluir == true && (d.Incluir == true || d.Reemplazar == true))
                pedidosIncluir.Add(d.ArchivoId);
        }

        // Una licencia por trámite: lo que la persona acaba de marcar desmarca a los demás archivos de ese trámite.
        var combinados = foto.Archivos.Select(f => nuevos.GetValueOrDefault(f.Id) ?? f).ToList();
        Guid? Efectivo(CargaDocumentosFile f) =>
            (f.DecisionInstanceId ?? f.TargetInstanceId) is { } i && foto.Tramites.ContainsKey(i) ? i : null;
        foreach (var grupo in pedidosIncluir.Select(id => nuevos[id]).Where(f => Efectivo(f) is not null).GroupBy(f => Efectivo(f)!.Value))
        {
            if (grupo.Count() > 1)
                return Falla(CargaDocumentosErrores.DecisionNoMarcable, LicenciasOtReglas.MensajeUnaPorTramite);

            foreach (var otro in combinados.Where(f =>
                         Efectivo(f) == grupo.Key && f.Id != grupo.First().Id && f.AnalysisStatus == CargaDocumentosAnalisisEstado.Analizado
                         && f.DecisionInclude == true && !pedidosIncluir.Contains(f.Id)))
                nuevos[otro.Id] = Clonar(otro, false, otro.DecisionInstanceId);
        }

        combinados = [.. foto.Archivos.Select(f => nuevos.GetValueOrDefault(f.Id) ?? f)];
        var evaluados = LicenciasOtRevisionRegla.Evaluar(combinados, foto.Tramites);
        var porId = evaluados.ToDictionary(e => e.ArchivoId);

        // Validación con lo que quedaría: no se puede marcar lo que no es marcable ni reemplazar donde no hay nada.
        foreach (var d in decisiones)
        {
            var e = porId[d.ArchivoId];
            if (d.Reemplazar == true && e.Vigente is null)
                return Falla(CargaDocumentosErrores.DecisionNoReemplazable, CargaDocumentosErrores.MensajeDecisionNoReemplazable);
            if ((d.Incluir == true || d.Reemplazar == true) && !e.Marcable)
                return Falla(CargaDocumentosErrores.DecisionNoMarcable, CargaDocumentosErrores.MensajeDecisionNoMarcable);
        }

        var aplicar = nuevos.Values
            .Select(f => new DecisionArchivoAplicar(f.Id, f.DecisionInclude, null, f.DecisionInstanceId, porId[f.Id].Reemplazar))
            .ToList();
        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();
        var estado = await revision
            .GuardarDecisionesAsync(lote.Id, lote.TenantId, Guid.Parse(principal.Clave), aplicar, ahora, ct).ConfigureAwait(false);
        switch (estado)
        {
            case GuardarDecisionesEstado.LoteNoEncontrado:
                return Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);
            case GuardarDecisionesEstado.LoteNoListo:
                return Falla(CargaDocumentosErrores.LoteNoListo, CargaDocumentosErrores.MensajeLoteNoListo);
            case GuardarDecisionesEstado.LoteExpirado:
                return Falla(CargaDocumentosErrores.LoteExpirado, CargaDocumentosErrores.MensajeLoteExpirado);
        }

        var actualizados = combinados
            .Where(f => nuevos.ContainsKey(f.Id))
            .Select(f => LicenciasOtRevisionRegla.Item(f, porId[f.Id], foto.Tramites))
            .ToList();
        return ResultadoRevision<DecisionesLicenciasGuardadasDto>.Exito(
            new DecisionesLicenciasGuardadasDto(actualizados, LicenciasOtRevisionRegla.Resumir(evaluados, foto.Tramites)));
    }

    private static CargaDocumentosFile Clonar(CargaDocumentosFile f, bool? incluir, Guid? instancia) => new()
    {
        Id = f.Id,
        TenantId = f.TenantId,
        BatchId = f.BatchId,
        TargetInstanceId = f.TargetInstanceId,
        OriginalName = f.OriginalName,
        Mimetype = f.Mimetype,
        SizeBytes = f.SizeBytes,
        AnalysisStatus = f.AnalysisStatus,
        AssignSource = f.AssignSource,
        ProposedDocTipo = f.ProposedDocTipo,
        OcrState = f.OcrState,
        OcrOk = f.OcrOk,
        OcrMessage = f.OcrMessage,
        OcrData = f.OcrData, // solo el veredicto (lo deja el repositorio): la reevaluación lo conserva
        ErrorCode = f.ErrorCode,
        ConfirmStatus = f.ConfirmStatus,
        CreatedAt = f.CreatedAt,
        DecisionInclude = incluir,
        DecisionInstanceId = instancia,
        DecisionReplace = f.DecisionReplace,
    };

    private static ResultadoRevision<DecisionesLicenciasGuardadasDto> Falla(string codigo, string mensaje) =>
        ResultadoRevision<DecisionesLicenciasGuardadasDto>.Falla(codigo, mensaje);
}

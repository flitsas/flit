using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;

/// <summary>
/// Épica #14676 (HU #15003, ADR-0100 §5.7) — guarda las decisiones de la revisión: marcar o desmarcar, cambiar el tipo y asignar
/// el trámite. TODO O NADA: si una decisión es inválida no se guarda ninguna (400 con el código de la primera que falla).
/// <para>Validación en el SERVIDOR, no en la ventana:</para>
/// <list type="bullet">
///   <item>el archivo debe ser del lote (y no estar repetido) y haberse analizado sin error;</item>
///   <item>el trámite debe estar en el conjunto congelado del lote (<c>decision_tramite_invalido</c>);</item>
///   <item>el tipo debe estar entre las opciones del trámite: sus faltantes cargables en lote más las bolsas, o ser el que
///   el análisis ya propuso (<c>decision_tipo_invalido</c>);</item>
///   <item>no se marca lo que no es marcable (<c>decision_no_marcable</c>) ni se reemplaza lo cargado por FLITO ni lo que no
///   tiene un adjunto previo (<c>decision_no_reemplazable</c>). Marcar un «ya cargado» es reemplazarlo.</item>
/// </list>
/// Cada decisión refresca <c>last_activity_at</c> (sin actividad, el lote se purga a los 7 días, HU #14999). Un lote que no está
/// en <c>listo_revision</c> responde <c>lote_no_listo</c> y uno vencido <c>lote_expirado</c>. Sin datos personales en ningún registro.
/// </summary>
public sealed class GuardarDecisionesRevisionCargaDocumentosHandler(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosRevisionRepository revision,
    ICargaDocumentosContextoProveedor contexto,
    TimeProvider? reloj = null)
{
    public const int MaxDecisiones = 2000;

    public async Task<ResultadoRevision<DecisionesGuardadasDto>> HandleAsync(
        CargaDocumentosPrincipal principal,
        Guid loteId,
        IReadOnlyList<DecisionRevisionEntrada>? decisiones,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var acceso = await RevisionLoteAcceso.ResolverAsync(lotes, principal, loteId, ct).ConfigureAwait(false);
        if (acceso.Error is { } error)
            return new ResultadoRevision<DecisionesGuardadasDto>(null, error);
        if (decisiones is null || decisiones.Count == 0 || decisiones.Count > MaxDecisiones)
            return Falla(CargaDocumentosErrores.DecisionesVacias, CargaDocumentosErrores.MensajeDecisionesVacias);

        var lote = acceso.Lote!;
        var tramites = (await lotes.ObtenerTramitesAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false))
            .Select(t => t.ProcedureInstanceId).ToHashSet();
        var archivos = (await revision.ObtenerArchivosAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false))
            .ToDictionary(f => f.Id);
        var foto = await contexto.CargarAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);

        var aplicar = new List<DecisionArchivoAplicar>(decisiones.Count);
        var nuevos = new Dictionary<Guid, CargaDocumentosFile>(decisiones.Count);
        foreach (var d in decisiones)
        {
            if (d is null || nuevos.ContainsKey(d.ArchivoId) || !archivos.TryGetValue(d.ArchivoId, out var actual))
                return Falla(CargaDocumentosErrores.DecisionArchivoInvalido, CargaDocumentosErrores.MensajeDecisionArchivo);

            var antes = CargaDocumentosRevisionRegla.Evaluar(actual, foto);
            if (antes.EsError || actual.AnalysisStatus != CargaDocumentosAnalisisEstado.Analizado)
                return Falla(CargaDocumentosErrores.DecisionNoMarcable, CargaDocumentosErrores.MensajeDecisionNoMarcable);

            // 1) Trámite: solo el conjunto congelado del lote.
            var instancia = actual.DecisionInstanceId;
            if (d.InstanceId is { } pedido)
            {
                if (pedido == Guid.Empty || !tramites.Contains(pedido))
                    return Falla(CargaDocumentosErrores.DecisionTramiteInvalido, CargaDocumentosErrores.MensajeDecisionTramite);
                instancia = pedido;
            }

            var instanciaEfectiva = instancia ?? actual.TargetInstanceId;

            // 2) Tipo: una opción del trámite destino (o el que el análisis ya propuso).
            var tipo = actual.DecisionDocTipo;
            if (d.DocTipo is not null)
            {
                var canonico = instanciaEfectiva is null ? null : Canonico(d.DocTipo, actual, foto.De(instanciaEfectiva));
                if (canonico is null)
                    return Falla(CargaDocumentosErrores.DecisionTipoInvalido, CargaDocumentosErrores.MensajeDecisionTipo);
                tipo = canonico;
            }
            else if (d.InstanceId is not null && tipo is not null && Canonico(tipo, actual, foto.De(instanciaEfectiva)) is null)
            {
                // Cambió de trámite y el tipo que había elegido ya no es una opción allí: vuelve al que propuso el análisis.
                tipo = null;
            }

            var cambioAsignacion = !string.Equals(tipo, actual.DecisionDocTipo, StringComparison.Ordinal) || instancia != actual.DecisionInstanceId;

            // 3) Casilla y reemplazo.
            bool? incluir;
            if (d.Reemplazar == true)
            {
                if (d.Incluir == false)
                    return Falla(CargaDocumentosErrores.DecisionNoReemplazable, CargaDocumentosErrores.MensajeDecisionNoReemplazable);
                incluir = true;
            }
            else
            {
                incluir = d.Incluir ?? (cambioAsignacion ? null : actual.DecisionInclude);
            }

            var candidato = Clonar(actual, incluir, tipo, instancia);
            var despues = CargaDocumentosRevisionRegla.Evaluar(candidato, foto);
            if (d.Reemplazar == true && despues.MotivoCodigo != CargaDocumentosMotivos.YaCargado)
                return Falla(CargaDocumentosErrores.DecisionNoReemplazable, CargaDocumentosErrores.MensajeDecisionNoReemplazable);
            if (d.Incluir == true || d.Reemplazar == true)
            {
                var ocultaReemplazo = d.Reemplazar == false && despues.MotivoCodigo == CargaDocumentosMotivos.YaCargado;
                if (!despues.Marcable || ocultaReemplazo)
                    return Falla(CargaDocumentosErrores.DecisionNoMarcable, CargaDocumentosErrores.MensajeDecisionNoMarcable);
            }

            nuevos[d.ArchivoId] = candidato;
            aplicar.Add(new DecisionArchivoAplicar(actual.Id, incluir, tipo, instancia, despues.Reemplazar));
        }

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

        var finales = archivos.Values.Select(f => nuevos.GetValueOrDefault(f.Id) ?? f).ToList();
        var evaluados = finales.Select(f => (Archivo: f, Evaluado: CargaDocumentosRevisionRegla.Evaluar(f, foto))).ToList();
        var actualizados = evaluados
            .Where(x => nuevos.ContainsKey(x.Archivo.Id))
            .Select(x => CargaDocumentosRevisionRegla.Item(x.Archivo, x.Evaluado, foto))
            .ToList();
        return ResultadoRevision<DecisionesGuardadasDto>.Exito(
            new DecisionesGuardadasDto(actualizados, CargaDocumentosRevisionRegla.Resumir(evaluados)));
    }

    /// <summary>El tipo tal como figura en las opciones del trámite (o el propuesto por el análisis); <c>null</c> si no es válido.</summary>
    private static string? Canonico(string pedido, CargaDocumentosFile archivo, TramiteContextoLote? tramite)
    {
        var tipo = pedido.Trim();
        if (tipo.Length == 0)
            return null;
        var opcion = CargaDocumentosRevisionRegla.OpcionesTipo(tramite)
            .FirstOrDefault(o => string.Equals(o.DocTipo, tipo, StringComparison.OrdinalIgnoreCase));
        if (opcion is not null)
            return opcion.DocTipo;
        return archivo.ProposedDocTipo is { } propuesto && string.Equals(propuesto, tipo, StringComparison.OrdinalIgnoreCase)
            ? propuesto
            : null;
    }

    private static CargaDocumentosFile Clonar(CargaDocumentosFile f, bool? incluir, string? tipo, Guid? instancia) => new()
    {
        Id = f.Id,
        TenantId = f.TenantId,
        BatchId = f.BatchId,
        TargetInstanceId = f.TargetInstanceId,
        OriginalName = f.OriginalName,
        FolderCode = f.FolderCode,
        Mimetype = f.Mimetype,
        SizeBytes = f.SizeBytes,
        AnalysisStatus = f.AnalysisStatus,
        ProposedDocTipo = f.ProposedDocTipo,
        DocTipoSource = f.DocTipoSource,
        OcrState = f.OcrState,
        OcrOk = f.OcrOk,
        OcrMessage = f.OcrMessage,
        OcrData = f.OcrData, // solo el veredicto (lo deja el repositorio): la reevaluación lo conserva
        ErrorCode = f.ErrorCode,
        ConfirmStatus = f.ConfirmStatus,
        CreatedAt = f.CreatedAt,
        DecisionInclude = incluir,
        DecisionDocTipo = tipo,
        DecisionInstanceId = instancia,
    };

    private static ResultadoRevision<DecisionesGuardadasDto> Falla(string codigo, string mensaje) =>
        ResultadoRevision<DecisionesGuardadasDto>.Falla(codigo, mensaje);
}

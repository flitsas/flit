using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;

/// <summary>Lo que la revisión concluye de un archivo, ya combinando el análisis con las decisiones de la persona.</summary>
public sealed record ArchivoEvaluado(
    Guid? InstanceId,
    string? DocTipo,
    string OrigenTipo,
    string? MotivoCodigo,
    bool EsError,
    bool Marcable,
    bool Marcado,
    bool Reemplazar,
    DocumentoYaCargadoDto? Conflicto);

/// <summary>
/// Épica #14676 (HU #15003, ADR-0100 §5.7) — reglas PURAS de la revisión del lote (sin IO), compartidas por la consulta y por el
/// guardado de decisiones para que ambas digan lo mismo:
/// <list type="bullet">
///   <item>Sin decisión de la persona rige el análisis: marcado por defecto = sin motivo, con tipo y con trámite. Con decisión
///   de tipo o trámite, el archivo se vuelve a clasificar con el mismo clasificador del worker contra la foto del lote.</item>
///   <item>No se pueden marcar: lo cargado por FLITO (gana quien carga primero), el trámite que ya no admite cambios, la prenda
///   sin decisión, el faltante no cargable en lote y lo que no tiene tipo o trámite.</item>
///   <item>Marcar un «ya cargado» (opción C) es reemplazarlo; se retira si el trámite ya no lo tiene.</item>
/// </list>
/// </summary>
public static class CargaDocumentosRevisionRegla
{
    public const string AnalisisPendiente = "analisis_pendiente";
    public const string OrigenManual = "manual";
    public const string OrigenNinguno = "ninguno";

    private static readonly HashSet<string> MotivosNoMarcables = new(StringComparer.Ordinal)
    {
        CargaDocumentosMotivos.YaCargadoFlito,
        CargaDocumentosMotivos.EstadoNoEditable,
        CargaDocumentosMotivos.PrendaSinDecision,
        CargaDocumentosMotivos.TipoNoCargable,
        CargaDocumentosMotivos.TramiteNoDisponible,
        CargaDocumentosMotivos.SinTipo,
        CargaDocumentosMotivos.SinTramite,
        CargaDocumentosMotivos.CarpetaNoSeleccionada,
    };

    private static readonly (string DocTipo, string Label)[] Bolsas =
    [
        ("otro", "Otro documento"),
        ("anexos_generales", "Anexos generales"),
    ];

    public static ArchivoEvaluado Evaluar(CargaDocumentosFile f, CargaDocumentosContextoLote ctx)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(ctx);

        var instancia = f.DecisionInstanceId ?? f.TargetInstanceId;
        var tipo = f.DecisionDocTipo ?? f.ProposedDocTipo;

        if (f.AnalysisStatus == CargaDocumentosAnalisisEstado.Error)
            return new ArchivoEvaluado(
                instancia, tipo, Origen(f, tipo), f.ErrorCode ?? CargaDocumentosMotivos.ErrorTecnico, true, false, false, false, null);
        if (f.AnalysisStatus != CargaDocumentosAnalisisEstado.Analizado)
            return new ArchivoEvaluado(instancia, tipo, Origen(f, tipo), AnalisisPendiente, false, false, false, false, null);

        var conDecision = f.DecisionInstanceId is not null || f.DecisionDocTipo is not null;
        var motivo = conDecision
            ? CargaDocumentosClasificador.Clasificar(instancia, f.FolderCode, tipo, null, ctx.De(instancia)).MotivoCodigo
            : f.ErrorCode;

        DocumentoYaCargadoDto? conflicto = null;
        if (motivo is CargaDocumentosMotivos.YaCargado or CargaDocumentosMotivos.YaCargadoFlito && tipo is not null)
        {
            var cargados = ctx.De(instancia)?.YaCargados
                .Where(c => string.Equals(c.DocTipo, tipo, StringComparison.OrdinalIgnoreCase)).ToList() ?? [];
            conflicto = motivo == CargaDocumentosMotivos.YaCargadoFlito
                ? cargados.FirstOrDefault(c => c.EsFlito) ?? cargados.FirstOrDefault()
                : cargados.FirstOrDefault();
        }

        var marcable = tipo is not null && instancia is not null && (motivo is null || !MotivosNoMarcables.Contains(motivo));
        var marcado = marcable && (f.DecisionInclude ?? motivo is null);
        var reemplazar = marcado && motivo == CargaDocumentosMotivos.YaCargado;
        return new ArchivoEvaluado(instancia, tipo, Origen(f, tipo), motivo, false, marcable, marcado, reemplazar, conflicto);
    }

    private static string Origen(CargaDocumentosFile f, string? tipo) =>
        f.DecisionDocTipo is not null ? OrigenManual
        : tipo is null ? OrigenNinguno
        : f.DocTipoSource ?? "nombre";

    /// <summary>Lo que se puede elegir como tipo en un trámite: sus faltantes cargables en lote más las bolsas. Vacío si ya no se edita.</summary>
    public static IReadOnlyList<OpcionTipoRevisionDto> OpcionesTipo(TramiteContextoLote? tramite)
    {
        if (tramite is not { Editable: true })
            return [];

        var opciones = tramite.Faltantes
            .Where(f => f.CargableEnLote && !AttachmentRules.TiposMultiples.Contains(f.DocTipo))
            .Select(f => new OpcionTipoRevisionDto(f.DocTipo, f.Label, f.Obligatorio, false))
            .ToList();
        opciones.AddRange(Bolsas.Select(b => new OpcionTipoRevisionDto(b.DocTipo, b.Label, false, true)));
        return opciones;
    }

    /// <summary>Texto de negocio del motivo (sin datos personales); <c>null</c> si no hay motivo.</summary>
    public static string? Texto(string? motivo) => motivo switch
    {
        null => null,
        CargaDocumentosMotivos.SinTipo => "No pudimos saber el tipo de este documento.",
        CargaDocumentosMotivos.SinTramite => "Este documento no tiene trámite asignado.",
        CargaDocumentosMotivos.CarpetaNoSeleccionada => "No encontramos este trámite entre los seleccionados.",
        CargaDocumentosMotivos.TramiteNoNecesita => "Este trámite no necesita este documento.",
        CargaDocumentosMotivos.YaCargado => "Ya tiene este documento. Márcalo para reemplazarlo.",
        CargaDocumentosMotivos.YaCargadoFlito => "Ya lo cargó otra persona o proceso primero y no se puede reemplazar.",
        CargaDocumentosMotivos.PrendaSinDecision =>
            "Falta la decisión de prenda en el trámite. Puedes cargar los demás documentos; la prenda se carga después de completar la decisión.",
        CargaDocumentosMotivos.EstadoNoEditable => "El trámite ya no admite cambios.",
        CargaDocumentosMotivos.TipoNoCargable => "Este documento no se puede cargar desde aquí; complétalo en el trámite.",
        CargaDocumentosMotivos.TramiteNoDisponible => "El trámite ya no está disponible.",
        CargaDocumentosMotivos.ArchivoCorrupto => "El archivo está protegido o dañado. Súbelo de nuevo en otra carga.",
        CargaDocumentosMotivos.ArchivoNoEncontrado => "No encontramos el archivo. Súbelo de nuevo en otra carga.",
        CargaDocumentosMotivos.ErrorTecnico => "No pudimos analizar este archivo. Súbelo de nuevo en otra carga.",
        AnalisisPendiente => "Este documento todavía se está analizando.",
        _ => "Revisa este documento.",
    };

    public static ItemRevisionDto Item(CargaDocumentosFile f, ArchivoEvaluado e, CargaDocumentosContextoLote ctx)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(ctx);
        var cambiable = !e.EsError && e.MotivoCodigo != AnalisisPendiente;
        return new ItemRevisionDto(
            f.Id,
            f.OriginalName,
            f.SizeBytes,
            f.Mimetype,
            f.FolderCode,
            e.InstanceId,
            e.DocTipo,
            e.OrigenTipo,
            e.Marcado,
            e.Marcable,
            e.Reemplazar,
            e.MotivoCodigo,
            Texto(e.MotivoCodigo),
            e.EsError,
            e.Conflicto is { } c ? new ConflictoRevisionDto(c.AdjuntoId, c.Filename, c.EsFlito, !c.EsFlito) : null,
            new OcrRevisionDto(f.OcrState, f.OcrOk, f.OcrMessage),
            null,
            null,
            cambiable && ctx.De(e.InstanceId) is { Editable: true },
            cambiable);
    }

    public static ResumenRevisionDto Resumir(IReadOnlyCollection<(CargaDocumentosFile Archivo, ArchivoEvaluado Evaluado)> items)
    {
        var marcados = items.Count(i => i.Evaluado.Marcado);
        return new ResumenRevisionDto(
            items.Count,
            marcados,
            items.Count - marcados,
            items.Count(i => !i.Evaluado.EsError && (i.Evaluado.InstanceId is null || i.Evaluado.DocTipo is null)),
            items.Count(i => i.Evaluado.EsError),
            items.Count(i => !i.Evaluado.EsError
                && i.Evaluado.MotivoCodigo is CargaDocumentosMotivos.YaCargado or CargaDocumentosMotivos.YaCargadoFlito),
            items.Count(i => i.Evaluado.Reemplazar),
            items.Where(i => i.Evaluado.Marcado && i.Evaluado.InstanceId is not null).Select(i => i.Evaluado.InstanceId).Distinct().Count());
    }
}

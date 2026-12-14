using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;

/// <summary>Trámite del lote tal como se ve AHORA: sus datos congelados, su estado actual y su licencia vigente.</summary>
/// <param name="Estado"><c>null</c> = no se pudo leer (falla cerrado: no elegible).</param>
public sealed record TramiteLicenciaDatos(
    Guid InstanceId, Guid TenantId, string Codigo, string? Placa, string? Vin, string? Estado, LicenciaVigenteLectura? Vigente)
{
    public TramiteAsignable Asignable => new(InstanceId, Codigo, Placa, Vin);
}

/// <summary>Lo que la revisión concluye de un archivo del lote de licencias, combinando el análisis con las decisiones de la persona.</summary>
public sealed record ArchivoLicenciaEvaluado(
    Guid ArchivoId,
    Guid? InstanceId,
    string AsignadoPor,
    bool Marcable,
    bool Marcado,
    bool Reemplazar,
    string? MotivoCodigo,
    bool EsError,
    CotejoLicencia? Cotejo,
    LicenciaVigenteLectura? Vigente,
    VeredictoOcrArchivo Veredicto);

/// <summary>
/// Épica #14676 (HU #15066, ADR-0100 adenda) — reglas PURAS de la revisión del lote de licencias del OT, compartidas por la consulta,
/// el guardado de decisiones y la confirmación para que las tres digan lo mismo.
/// <para>Orden del motivo (el primero que aplica; los dos últimos solo desmarcan, el resto además impide marcar o exige elegir):</para>
/// <list type="number">
///   <item>Error de análisis (archivo dañado o ausente): no marcable.</item>
///   <item>Sin trámite (no asignado o fuera del lote): <c>sin_tramite</c>, no marcable hasta elegir uno del lote.</item>
///   <item>Trámite que ya no está Entregado/Aprobado: <c>estado_invalido</c>, no marcable.</item>
///   <item>Dos o más archivos del lote para el mismo trámite: <c>repetida</c> en TODOS, desmarcados; marcar uno desmarca el otro.</item>
///   <item>El OCR dice que no parece una LT: <c>no_es_licencia</c>, desmarcado.</item>
///   <item>El OCR leyó la placa o el VIN de otro vehículo: <c>otro_vehiculo</c>, desmarcado.</item>
///   <item>El trámite ya tiene una LT vigente (la haya cargado el OT, la compañía o FLITO): <c>ya_cargado</c>, desmarcado; marcarlo es
///   reemplazarla.</item>
/// </list>
/// Sin ninguno de esos motivos el archivo llega marcado. El OCR caído o apagado NO es un motivo: el archivo se carga «sin validar».
/// </summary>
public static class LicenciasOtRevisionRegla
{
    /// <summary>Lo que el análisis guardó del OCR dentro de <c>_veredicto.lt</c> (solo placa y VIN leídos y si parece LT; nada más).</summary>
    public const string PropiedadLectura = "lt";

    public sealed record Lectura(bool? Parece, string? PlacaLeida, string? VinLeido)
    {
        public static readonly Lectura Vacia = new(null, null, null);

        public bool HayDatos => Parece is not null || PlacaLeida is not null || VinLeido is not null;
    }

    /// <summary>Lee la lectura del OCR del JSON <c>{"_veredicto":{…,"lt":{…}}}</c> que deja el repositorio de la revisión.</summary>
    public static Lectura LeerLectura(string? ocrData)
    {
        if (string.IsNullOrWhiteSpace(ocrData))
            return Lectura.Vacia;
        try
        {
            if (JsonNode.Parse(ocrData) is not JsonObject raiz
                || raiz[VeredictoOcrArchivo.Propiedad] is not JsonObject v
                || v[PropiedadLectura] is not JsonObject lt)
                return Lectura.Vacia;
            bool? parece = lt["parece"] is JsonValue p && p.TryGetValue<bool>(out var b) ? b : null;
            return new Lectura(parece, Cadena(lt["placaLeida"]), Cadena(lt["vinLeido"]));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return Lectura.Vacia;
        }
    }

    private static string? Cadena(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    public static IReadOnlyList<ArchivoLicenciaEvaluado> Evaluar(
        IReadOnlyList<CargaDocumentosFile> archivos, IReadOnlyDictionary<Guid, TramiteLicenciaDatos> tramites)
    {
        ArgumentNullException.ThrowIfNull(archivos);
        ArgumentNullException.ThrowIfNull(tramites);

        // Trámite efectivo de cada archivo: la decisión de la persona o el del análisis, siempre dentro del conjunto del lote.
        Guid? Efectivo(CargaDocumentosFile f) =>
            (f.DecisionInstanceId ?? f.TargetInstanceId) is { } id && tramites.ContainsKey(id) ? id : null;

        var repetidos = archivos
            .Where(f => f.AnalysisStatus == CargaDocumentosAnalisisEstado.Analizado)
            .Select(Efectivo).Where(i => i is not null).GroupBy(i => i!.Value)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

        return [.. archivos.Select(f => EvaluarArchivo(f, Efectivo(f), tramites, repetidos))];
    }

    private static ArchivoLicenciaEvaluado EvaluarArchivo(
        CargaDocumentosFile f, Guid? instancia, IReadOnlyDictionary<Guid, TramiteLicenciaDatos> tramites, HashSet<Guid> repetidos)
    {
        var veredicto = VeredictoOcrArchivo.Leer(f);

        if (f.AnalysisStatus == CargaDocumentosAnalisisEstado.Error)
            return Sin(f, f.ErrorCode ?? CargaDocumentosMotivos.ErrorTecnico, esError: true, veredicto);
        if (f.AnalysisStatus != CargaDocumentosAnalisisEstado.Analizado)
            return Sin(f, CargaDocumentosRevisionRegla.AnalisisPendiente, esError: false, veredicto);

        var lectura = LeerLectura(f.OcrData);
        if (instancia is not { } id || !tramites.TryGetValue(id, out var tramite))
            return new ArchivoLicenciaEvaluado(
                f.Id, null, CargaDocumentosAsignacion.Ninguno, false, false, false, CargaDocumentosMotivos.SinTramite, false,
                lectura.HayDatos ? LicenciasOtAsignador.Cotejar(lectura.Parece, lectura.PlacaLeida, lectura.VinLeido, null, null) : null,
                null, veredicto);

        var cotejo = lectura.HayDatos
            ? LicenciasOtAsignador.Cotejar(lectura.Parece, lectura.PlacaLeida, lectura.VinLeido, tramite.Placa, tramite.Vin)
            : null;
        var asignadoPor = f.DecisionInstanceId is { } d && d != f.TargetInstanceId
            ? CargaDocumentosAsignacion.Manual
            : f.AssignSource ?? (f.TargetInstanceId is not null ? CargaDocumentosAsignacion.Fila : CargaDocumentosAsignacion.Ninguno);

        string? motivo;
        var marcable = true;
        if (!LicenciasOtReglas.EstadoElegible(tramite.Estado))
        {
            motivo = CargaDocumentosMotivos.EstadoInvalido;
            marcable = false;
        }
        else if (repetidos.Contains(id))
        {
            motivo = CargaDocumentosMotivos.Repetida;
        }
        else if (cotejo?.Parece == false)
        {
            motivo = CargaDocumentosMotivos.NoEsLicencia;
        }
        else if (cotejo?.OtroVehiculo == true)
        {
            motivo = CargaDocumentosMotivos.OtroVehiculo;
        }
        else if (tramite.Vigente is not null)
        {
            motivo = CargaDocumentosMotivos.YaCargado;
        }
        else
        {
            motivo = null;
        }

        var marcado = marcable && (f.DecisionInclude ?? motivo is null);
        return new ArchivoLicenciaEvaluado(
            f.Id, id, asignadoPor, marcable, marcado, marcado && tramite.Vigente is not null, motivo, false, cotejo, tramite.Vigente, veredicto);
    }

    private static ArchivoLicenciaEvaluado Sin(CargaDocumentosFile f, string motivo, bool esError, VeredictoOcrArchivo veredicto) =>
        new(f.Id, null, CargaDocumentosAsignacion.Ninguno, false, false, false, motivo, esError, null, null, veredicto);

    /// <summary>Estado del trámite para quien lo pinta: tal cual lo leyó el sistema (o <c>null</c>).</summary>
    public static ItemLicenciaDto Item(
        CargaDocumentosFile f, ArchivoLicenciaEvaluado e, IReadOnlyDictionary<Guid, TramiteLicenciaDatos> tramites)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(tramites);
        CotejoLicenciaDto? cotejo = null;
        if (e.Cotejo is { } c)
        {
            var t = e.InstanceId is { } id && tramites.TryGetValue(id, out var d) ? d : null;
            cotejo = new CotejoLicenciaDto(
                c.Parece,
                new CotejoCampoDto(t?.Placa, c.PlacaLeida, c.PlacaCoincide),
                new CotejoCampoDto(t?.Vin, c.VinLeido, c.VinCoincide));
        }

        var conflicto = e.Vigente is { } v
            ? new ConflictoLicenciaDto(
                CargaDocumentosMotivos.YaCargado, v.Filename, LicenciasOtReglas.OrigenDe(v.Source, v.Provider), true)
            : null;
        var cambiable = !e.EsError && e.MotivoCodigo != CargaDocumentosRevisionRegla.AnalisisPendiente;
        return new ItemLicenciaDto(
            f.Id, f.OriginalName, f.SizeBytes, e.InstanceId, e.AsignadoPor, e.Marcado, e.Marcable, e.Reemplazar,
            e.MotivoCodigo, LicenciasOtReglas.Texto(e.MotivoCodigo), e.EsError, cotejo, conflicto,
            new OcrRevisionDto(f.OcrState, f.OcrOk, e.Veredicto.Mensaje), cambiable);
    }

    public static ResumenLicenciasDto Resumir(
        IReadOnlyList<ArchivoLicenciaEvaluado> evaluados, IReadOnlyDictionary<Guid, TramiteLicenciaDatos> tramites)
    {
        var conArchivo = evaluados.Where(e => e.InstanceId is not null).Select(e => e.InstanceId!.Value).ToHashSet();
        return new ResumenLicenciasDto(
            evaluados.Count,
            evaluados.Count(e => e.Marcado),
            evaluados.Count(e => !e.Marcado),
            evaluados.Count(e => e.InstanceId is null && !e.EsError),
            evaluados.Count(e => e.EsError),
            evaluados.Count(e => e.Vigente is not null),
            evaluados.Count(e => e.MotivoCodigo == CargaDocumentosMotivos.Repetida),
            evaluados.Count(e => e.Reemplazar),
            tramites.Keys.Count(k => !conArchivo.Contains(k)));
    }
}

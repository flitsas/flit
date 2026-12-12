namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>De dónde sale una exigencia documental (ADR-0100 §5.1).</summary>
public static class FaltanteOrigen
{
    public const string Checklist = "checklist";
    public const string Prenda = "prenda";

    /// <summary>El RUNT reporta gravamen y el trámite aún no tiene decisión de prenda.</summary>
    public const string Gravamen = "gravamen";

    public const string Transformacion = "transformacion";
    public const string CamaraComercio = "camara_comercio";
    public const string Escritura = "escritura";
}

/// <summary>Un documento que le falta al trámite.</summary>
/// <param name="DocTipo">Tipo de adjunto (<c>AttachmentRules.ValidTipos</c>).</param>
/// <param name="Obligatorio">Si bloquea el avance del trámite; las transformaciones de color y combustible son opcionales (UI).</param>
/// <param name="Origen"><see cref="FaltanteOrigen"/>.</param>
/// <param name="CargableEnLote"><c>false</c> cuando hay que resolver algo en el trámite antes (ver <paramref name="MotivoNoCargable"/>).</param>
/// <param name="SugerenciaNombreArchivo">Nombre con el que el usuario puede nombrar el archivo para que se asigne solo; incluye el rol del actor en Cámara/escritura.</param>
/// <param name="TieneOcr"><c>false</c> ⇒ el tipo no tiene prompt de OCR y se carga sin validación automática.</param>
public sealed record FaltanteDocumentalDto(
    string DocTipo,
    string Label,
    bool Obligatorio,
    string Origen,
    bool CargableEnLote,
    string? MotivoNoCargable,
    string SugerenciaNombreArchivo,
    bool TieneOcr);

/// <summary>Documento que el trámite ya tiene (para detectar reemplazos). <c>EsFlito</c>: lo cargó el cliente externo y gana quien carga primero.</summary>
public sealed record DocumentoYaCargadoDto(string DocTipo, Guid AdjuntoId, string Filename, string Source, bool EsFlito);

public sealed record TramiteFaltantesDto(
    Guid InstanceId,
    string ProcedureId,
    string Id,
    string? Placa,
    string? Vin,
    string Estado,
    IReadOnlyList<FaltanteDocumentalDto> Faltantes,
    IReadOnlyList<DocumentoYaCargadoDto> YaCargados);

public sealed record FaltantesDocumentalesResponse(
    IReadOnlyList<TramiteFaltantesDto> Items,
    IReadOnlyList<TramiteNoDisponible> NoDisponibles);

/// <summary>Faltantes de trámites ya resueltos como elegibles (worker del lote, HU #15001), con las prendas vigentes de cada uno.</summary>
public sealed record FaltantesLoteCalculo(
    IReadOnlyList<TramiteFaltantesDto> Items,
    IReadOnlyList<TramiteNoDisponible> NoEncontrados,
    IReadOnlyDictionary<Guid, int> PrendasVigentes);

/// <summary>La consulta pidió más trámites que el tope del lote (<see cref="GetFaltantesDocumentalesHandler.MaxTramites"/>). Nada se calculó.</summary>
public sealed class ExcedeTopeTramitesException(int pedidos, int maximo)
    : InvalidOperationException($"La consulta trae {pedidos} trámites y el máximo es {maximo}.")
{
    public int Pedidos { get; } = pedidos;
    public int Maximo { get; } = maximo;
}

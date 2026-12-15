using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>Lo que el clasificador decide de un archivo.</summary>
/// <param name="TargetInstanceId">Trámite destino; <c>null</c> = sin asignar.</param>
/// <param name="DocTipo">Tipo propuesto; <c>null</c> = sin tipo.</param>
/// <param name="Source"><c>nombre</c> u <c>ocr</c>; <c>null</c> sin tipo.</param>
/// <param name="MotivoCodigo"><see cref="CargaDocumentosMotivos"/> o <c>null</c> = sin reparos (marcado por defecto).</param>
public sealed record ClasificacionArchivo(Guid? TargetInstanceId, string? DocTipo, string? Source, string? MotivoCodigo)
{
    /// <summary>
    /// «Marcado por defecto» de la revisión: llena un faltante (o es bolsa) y no tiene motivo. El veredicto OCR (HU 3.2) puede
    /// desmarcarlo después; aquí solo se decide lo que sale de la clasificación.
    /// </summary>
    public bool MarcadoPorDefecto => MotivoCodigo is null && DocTipo is not null && TargetInstanceId is not null;
}

/// <summary>
/// Épica #14676 (HU #15001) — clasifica un archivo del lote: trámite destino, tipo propuesto y conflictos con lo ya cargado.
/// Regla PURA (sin IO) sobre la foto del lote. Orden de decisión, de la más fuerte a la más débil:
/// <list type="number">
///   <item>Sin trámite (carpeta no seleccionada o sin carpeta): «sin asignar»; solo se asigna a un trámite seleccionado.</item>
///   <item>El trámite ya no admite cambios: <c>estado_no_editable</c>.</item>
///   <item>Sin tipo: <c>sin_tipo</c>; la revisión ofrece solo los faltantes del trámite.</item>
///   <item>Bolsas (<c>otro</c>, <c>anexos_generales</c>): se agregan, nunca hay conflicto.</item>
///   <item>Tipo ya cargado (opción C): <c>ya_cargado</c>, o <c>ya_cargado_flito</c> si lo cargó el cliente externo («gana quien
///   carga primero», HU #13265: nunca se reemplaza). Lo cargado por FLITO jamás se reemplaza.</item>
///   <item>Documento de prenda sin decisión vigente: <c>prenda_sin_decision</c>.</item>
///   <item>El tipo es un faltante cargable: sin reparos. Faltante no cargable: <c>tipo_no_cargable</c>. No figura: <c>tramite_no_necesita</c>.</item>
/// </list>
/// </summary>
public static class CargaDocumentosClasificador
{
    public static ClasificacionArchivo Clasificar(
        Guid? targetInstanceId, string? folderCode, string? tipoPorNombre, string? tipoPorOcr, TramiteContextoLote? tramite)
    {
        var (tipo, fuente) = tipoPorNombre is not null
            ? (tipoPorNombre, "nombre")
            : tipoPorOcr is not null ? (tipoPorOcr, "ocr") : ((string?)null, (string?)null);

        if (targetInstanceId is null)
        {
            // Nada que cruzar contra un trámite. Con carpeta es «carpeta no seleccionada»; sin ella, «sin trámite».
            var motivo = string.IsNullOrWhiteSpace(folderCode) ? CargaDocumentosMotivos.SinTramite : CargaDocumentosMotivos.CarpetaNoSeleccionada;
            return new ClasificacionArchivo(null, tipo, fuente, motivo);
        }

        if (tramite is null)
            return new ClasificacionArchivo(targetInstanceId, tipo, fuente, CargaDocumentosMotivos.TramiteNoDisponible);

        if (!tramite.Editable)
            return new ClasificacionArchivo(targetInstanceId, tipo, fuente, CargaDocumentosMotivos.EstadoNoEditable);

        if (tipo is null)
            return new ClasificacionArchivo(targetInstanceId, null, null, CargaDocumentosMotivos.SinTipo);

        if (AttachmentRules.TiposMultiples.Contains(tipo))
            return new ClasificacionArchivo(targetInstanceId, tipo, fuente, null);

        var cargados = tramite.YaCargados.Where(c => string.Equals(c.DocTipo, tipo, StringComparison.OrdinalIgnoreCase)).ToList();
        if (cargados.Count > 0)
        {
            var motivo = cargados.Any(c => c.EsFlito) ? CargaDocumentosMotivos.YaCargadoFlito : CargaDocumentosMotivos.YaCargado;
            return new ClasificacionArchivo(targetInstanceId, tipo, fuente, motivo);
        }

        var faltante = tramite.Faltantes.FirstOrDefault(f => string.Equals(f.DocTipo, tipo, StringComparison.OrdinalIgnoreCase));
        if (faltante is { CargableEnLote: true })
            return new ClasificacionArchivo(targetInstanceId, tipo, fuente, null);

        // Prenda sin decisión: no se adjunta ni aunque el tipo coincida con el faltante «gravamen» (Bug #13240).
        if (PrendaDocTipos.All.Contains(tipo) && tramite.PrendasVigentes == 0)
            return new ClasificacionArchivo(targetInstanceId, tipo, fuente, CargaDocumentosMotivos.PrendaSinDecision);

        return new ClasificacionArchivo(
            targetInstanceId, tipo, fuente,
            faltante is null ? CargaDocumentosMotivos.TramiteNoNecesita : CargaDocumentosMotivos.TipoNoCargable);
    }

    /// <summary>Códigos de tipo que conviene reconocer en el nombre de un archivo de este trámite (base + faltantes + ya cargados).</summary>
    public static IEnumerable<string> TiposConocidos(TramiteContextoLote? tramite) =>
        tramite is null
            ? CargaDocumentosNombreTipo.Base
            : CargaDocumentosNombreTipo.Base
                .Concat(tramite.Faltantes.Select(f => f.DocTipo))
                .Concat(tramite.YaCargados.Select(c => c.DocTipo));
}

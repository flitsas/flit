using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Resultado;

/// <summary>
/// Épica #14676 (HU #15006) — textos de negocio del resultado (sin datos personales). Cubren el catálogo cerrado del AC: no coincide,
/// ya estaba cargado, sin tipo, trámite no seleccionado, estado no editable, falta decisión de prenda, bloqueo FLITO, error de
/// almacenamiento y desmarcado por el usuario; el resto de códigos de <see cref="CargaDocumentosMotivos"/> tienen su propio texto.
/// </summary>
public static class CargaDocumentosResultadoTextos
{
    public const string SeCompletaEnElTramite = "Se completa en el trámite.";
    public const string NoEditable = "El trámite ya no admite cambios.";

    public static string Motivo(string? codigo) => codigo switch
    {
        CargaDocumentosMotivos.DesmarcadoPorUsuario => "Lo desmarcaste antes de confirmar.",
        CargaDocumentosMotivos.YaCargado => "El trámite ya tenía este documento.",
        CargaDocumentosMotivos.YaCargadoFlito => "Ya lo cargó otra persona o proceso primero y no se puede reemplazar.",
        CargaDocumentosMotivos.SinTipo => "No pudimos saber el tipo de este documento.",
        CargaDocumentosMotivos.SinTramite or CargaDocumentosMotivos.CarpetaNoSeleccionada =>
            "No corresponde a un trámite seleccionado.",
        CargaDocumentosMotivos.TramiteNoNecesita => "Este trámite no necesita este documento.",
        CargaDocumentosMotivos.EstadoNoEditable => "El trámite ya no admite cambios.",
        CargaDocumentosMotivos.PrendaSinDecision => "Falta la decisión de prenda en el trámite; se carga después de completarla.",
        CargaDocumentosMotivos.TipoNoCargable => "Este documento no se puede cargar desde aquí; complétalo en el trámite.",
        CargaDocumentosMotivos.TramiteNoDisponible => "El trámite ya no está disponible.",
        CargaDocumentosMotivos.OcrNoCoincide => "La placa o el VIN del documento no coincide con el trámite.",
        CargaDocumentosMotivos.OcrTipoInvalido => "El documento no parece ser del tipo esperado.",
        CargaDocumentosMotivos.OcrVariosDocumentos => "El archivo parece traer varios documentos.",
        CargaDocumentosMotivos.ErrorAlmacenamiento => "No pudimos guardarlo por un fallo del almacenamiento. Puedes reintentarlo.",
        CargaDocumentosMotivos.ArchivoCorrupto => "El archivo está protegido o dañado.",
        CargaDocumentosMotivos.ArchivoNoEncontrado => "No encontramos el archivo.",
        CargaDocumentosMotivos.ErrorTecnico => "No pudimos procesar este archivo.",
        _ => "No se cargó.",
    };

    /// <summary>Etiqueta legible de un tipo cuando el trámite ya no lo lista como faltante: <c>soat</c> → «Soat».</summary>
    public static string EtiquetaTipo(string docTipo, IReadOnlyDictionary<string, string>? conocidas = null)
    {
        if (conocidas is not null && conocidas.TryGetValue(docTipo, out var etiqueta))
            return etiqueta;
        var texto = docTipo.Replace('_', ' ').Trim();
        return texto.Length == 0 ? docTipo : char.ToUpperInvariant(texto[0]) + texto[1..];
    }
}

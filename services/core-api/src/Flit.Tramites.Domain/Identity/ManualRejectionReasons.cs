using System.Diagnostics.CodeAnalysis;

namespace Flit.Tramites.Domain.Identity;

/// <summary>
/// Motivo homologado de rechazo de una revisión manual: código estable, etiqueta en español para personas y la acción sugerida
/// para quien hace seguimiento (HU #14938: qué pedirle a la persona antes de enviar un enlace nuevo).
/// </summary>
public sealed record ManualRejectionReason(string Code, string Label, string Action);

/// <summary>
/// HU #13299 (Feature #13282 C, Épica #13202) — LISTA CERRADA de motivos de rechazo de una validación manual (contrato
/// <c>EPICA-13202-contrato-api.md</c> §3). Es el ÚNICO lugar del backend con los códigos y sus etiquetas: el endpoint de catálogo
/// (<c>GET .../manual-rejection-reasons</c>), la validación del rechazo y el correo al cliente leen de aquí. Las etiquetas son las
/// mismas del front (<c>frontend/lib/identidad/motivos-rechazo-manual.ts</c>). Agregar un motivo = una línea aquí.
/// </summary>
public static class ManualRejectionReasons
{
    public const string ImagenBorrosa = "imagen_borrosa";
    public const string RostroNoCoincide = "rostro_no_coincide";
    public const string DocumentoIlegibleOIncompleto = "documento_ilegible_o_incompleto";
    public const string DocumentoNoCorresponde = "documento_no_corresponde";
    public const string FirmaIlegibleONoCorresponde = "firma_ilegible_o_no_corresponde";
    public const string CapturaFueraDeEncuadre = "captura_fuera_de_encuadre";

    public static readonly IReadOnlyList<ManualRejectionReason> Todos =
    [
        new(ImagenBorrosa, "Imagen borrosa", "Pide tomar la foto con buena luz y la cámara quieta."),
        new(RostroNoCoincide, "El rostro no coincide con el documento",
            "Confirma que quien hace la validación sea el titular del documento y reenvía el enlace."),
        new(DocumentoIlegibleOIncompleto, "Documento ilegible o incompleto",
            "Pide fotografiar el documento completo, sin reflejos ni bordes cortados."),
        new(DocumentoNoCorresponde, "El documento no corresponde",
            "Verifica que la persona use su propio documento, el mismo del trámite."),
        new(FirmaIlegibleONoCorresponde, "Firma ilegible o no corresponde",
            "Pide firmar de nuevo con trazo claro, igual a la firma del documento."),
        new(CapturaFueraDeEncuadre, "Captura fuera de encuadre",
            "Pide alejar la cámara y encuadrar el rostro completo."),
    ];

    /// <summary>¿El código está en la lista cerrada? Comparación exacta (ordinal): no se normaliza mayúsculas ni espacios.</summary>
    public static bool IsValid([NotNullWhen(true)] string? code) =>
        code is not null && Todos.Any(r => string.Equals(r.Code, code, StringComparison.Ordinal));

    /// <summary>Acción genérica cuando el motivo no es de la lista (rechazo de Kyverum o sin código).</summary>
    public const string AccionGenerica = "Revisa el motivo con la persona y envía un enlace nuevo.";

    /// <summary>Cuando el cupo de rondas de la persona ya se usó: no se puede pedir otro enlace.</summary>
    public const string AccionSinRondas = "No quedan rondas. El rechazo queda como final.";

    /// <summary>El rechazo ya abrió la ronda siguiente: no pedir otro enlace.</summary>
    public const string AccionEnlaceYaEnviado = "El enlace nuevo ya se envió.";

    /// <summary>Acción sugerida del código, o <c>null</c> si no está en la lista.</summary>
    public static string? ActionFor(string? code) =>
        code is null ? null : Todos.FirstOrDefault(r => string.Equals(r.Code, code, StringComparison.Ordinal))?.Action;

    /// <summary>Etiqueta en español del código, o <c>null</c> si no está en la lista.</summary>
    public static string? LabelFor(string? code) =>
        code is null ? null : Todos.FirstOrDefault(r => string.Equals(r.Code, code, StringComparison.Ordinal))?.Label;
}

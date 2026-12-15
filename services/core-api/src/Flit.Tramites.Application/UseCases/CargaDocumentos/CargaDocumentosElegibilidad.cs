using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Códigos estables de «no disponible» de la carga masiva de documentos (ADR-0100 §5.1).</summary>
public static class CargaDocumentosNoDisponible
{
    /// <summary>No existe, es de otra compañía o está fuera del alcance. Mismo código y texto en los tres casos.</summary>
    public const string NoEncontrado = "no_encontrado";

    /// <summary>El trámite se ve pero su estado ya no admite cambios (<see cref="TramiteEstado.PermiteEdicionDatos"/>).</summary>
    public const string NoEditable = "no_editable";

    public const string MotivoNoEncontrado = "No encontramos este trámite entre los seleccionados.";
    public const string MotivoNoEditable = "Este trámite ya no admite cambios.";
}

/// <summary>Resultado de evaluar la elegibilidad de un trámite visible.</summary>
public sealed record ElegibilidadResultado(bool Elegible, string? Codigo = null, string? Motivo = null)
{
    public static readonly ElegibilidadResultado Si = new(true);
}

/// <summary>
/// Épica #14676 (HU #14994) — qué trámites VISIBLES admiten carga de documentos. Regla pura, sin IO.
/// <para>Reusa <see cref="TramiteEstado.PermiteEdicionDatos"/> sin modificarla: borrador, rechazado con subsanación activa o
/// el legado <c>subsanacion</c>. Cualquier otro estado (radicado, asignado, aprobado…) no es elegible.</para>
/// <para>Un bloqueo a nivel de trámite (p. ej. el gate del cliente externo FLITO, <c>adjunto_bloqueado_flito</c>) lo trae el
/// lector con su código y vuelve el trámite no elegible con ESE código.</para>
/// </summary>
public static class CargaDocumentosElegibilidad
{
    public static ElegibilidadResultado Evaluar(string? estado, bool subsanacionActiva, string? bloqueoCodigo = null)
    {
        if (!TramiteEstado.PermiteEdicionDatos(estado, subsanacionActiva))
            return new ElegibilidadResultado(false, CargaDocumentosNoDisponible.NoEditable, CargaDocumentosNoDisponible.MotivoNoEditable);

        if (!string.IsNullOrWhiteSpace(bloqueoCodigo))
            return new ElegibilidadResultado(false, bloqueoCodigo.Trim(), CargaDocumentosNoDisponible.MotivoNoEditable);

        return ElegibilidadResultado.Si;
    }
}

using System.Text.Json;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// HU #15252 — ¿quien pide puede ver las versiones anteriores de un documento? Solo el rol Super Admin. Sin
/// implementación registrada (trabajos en segundo plano, pruebas que arman el caso de uso a mano) la respuesta es no.
/// </summary>
public interface IAccesoVersionesAnteriores
{
    bool Permitido { get; }
}

/// <summary>
/// HU #15252 (ADR-0105) — qué se le oculta de las versiones anteriores a quien lee un trámite. El filtrado es en el
/// servidor: ni el id ni el nombre del documento reemplazado salen para quien no es Super Admin.
/// </summary>
public sealed class OcultacionDocumentos
{
    private const string Generico = "documento";

    private readonly HashSet<Guid> _versiones;
    private readonly List<string> _nombres;

    public OcultacionDocumentos(bool puedeVer, VersionesAnterioresDelTramite? datos)
    {
        PuedeVer = puedeVer;
        _versiones = datos is null ? [] : datos.Versiones.Select(v => v.Id).ToHashSet();
        // Un nombre que también lleva un documento a la vista no revela nada: no se borra.
        _nombres = datos is null
            ? []
            : datos.Versiones
                .Select(v => v.Filename.Trim())
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Except(datos.NombresVigentes.Select(n => n.Trim()), StringComparer.Ordinal)
                .OrderByDescending(n => n.Length)
                .ToList();
    }

    public bool PuedeVer { get; }

    public static async Task<OcultacionDocumentos> CargarAsync(
        IProcedureInstanceRepository repo, Guid id, Guid tenantId, bool puedeVer, CancellationToken ct) =>
        new(puedeVer, await repo.GetVersionesAnterioresAsync(id, tenantId, ct).ConfigureAwait(false));

    /// <summary>El id es de una versión anterior (se abre por los endpoints de versiones).</summary>
    public bool EsVersion(Guid id) => _versiones.Contains(id);

    /// <summary>El id es de una versión anterior y quien pide no la puede ver.</summary>
    public bool Oculta(Guid id) => !PuedeVer && _versiones.Contains(id);

    /// <summary>El nombre, o null si es el de una versión que quien pide no puede ver.</summary>
    public string? Nombre(string? nombre) =>
        !PuedeVer && nombre is not null && _nombres.Contains(nombre.Trim(), StringComparer.Ordinal) ? null : nombre;

    /// <summary>Quita de un texto de bitácora («Cargado · soat · archivo.pdf») los nombres que no se pueden ver.</summary>
    public string Texto(string texto)
    {
        if (PuedeVer || string.IsNullOrEmpty(texto))
            return texto;

        foreach (var nombre in _nombres)
        {
            texto = texto
                .Replace(" · " + nombre, string.Empty, StringComparison.Ordinal)
                .Replace(nombre, Generico, StringComparison.Ordinal);
        }

        return texto;
    }
}

/// <summary>
/// HU #15252 — versiones que siguen en la tabla de adjuntos como históricas: las que «Actualizar documento» reemplazó y
/// no se pudieron mover al almacén (soporte de una revocatoria, o anteriores a la migración). Se reconocen por el evento
/// <c>documento_cargado_admin</c> que las nombra. Los históricos por revocatoria no figuran en ningún evento y siguen
/// visibles; un histórico sin reemplazo ni vigente de su tipo es hoy el documento efectivo y tampoco se oculta.
/// </summary>
public static class VersionesDeHistoricos
{
    private const string MotivoNoRegistrado = "Sin motivo registrado";

    public static IReadOnlyList<ProcedureInstanceAttachmentVersion> Derivar(
        IReadOnlyList<ProcedureInstanceAttachment> adjuntos,
        IReadOnlyList<ProcedureInstanceAttachmentVersion> enAlmacen,
        IEnumerable<(string? Payload, DateTimeOffset CreatedAt, Guid? CreatedBy)> eventos)
    {
        var historicos = adjuntos.Where(a => a.IsHistorico).ToDictionary(a => a.Id);
        if (historicos.Count == 0)
            return [];

        var existentes = adjuntos.Select(a => a.Id).Concat(enAlmacen.Select(v => v.Id)).ToHashSet();
        var tiposConVigente = adjuntos
            .Where(a => !a.IsHistorico)
            .Select(a => a.Tipo)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var versiones = new List<ProcedureInstanceAttachmentVersion>();
        foreach (var (payload, createdAt, createdBy) in eventos.OrderBy(e => e.CreatedAt))
        {
            if (string.IsNullOrWhiteSpace(payload))
                continue;

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("previousAttachmentIds", out var previos)
                || previos.ValueKind != JsonValueKind.Array)
                continue;

            Guid? reemplazo = root.TryGetProperty("attachmentId", out var nuevo)
                && nuevo.ValueKind == JsonValueKind.String && nuevo.TryGetGuid(out var g) ? g : null;
            var motivo = root.TryGetProperty("observacion", out var obs) && obs.ValueKind == JsonValueKind.String
                ? obs.GetString()?.Trim() : null;

            foreach (var el in previos.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String || !el.TryGetGuid(out var id)
                    || !historicos.TryGetValue(id, out var anterior))
                    continue;
                if (!(reemplazo is { } r && existentes.Contains(r)) && !tiposConVigente.Contains(anterior.Tipo))
                    continue;

                historicos.Remove(id);
                versiones.Add(ProcedureInstanceAttachmentVersion.From(
                    anterior, reemplazo, string.IsNullOrEmpty(motivo) ? MotivoNoRegistrado : motivo, createdAt, createdBy));
            }
        }

        return versiones;
    }
}

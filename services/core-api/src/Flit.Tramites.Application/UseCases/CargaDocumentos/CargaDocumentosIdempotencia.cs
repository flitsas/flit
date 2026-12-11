using System.Security.Cryptography;
using System.Text;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100 §5.3) — huella del CONTENIDO de la petición de crear un lote, para distinguir la repetición
/// de un envío (misma clave y mismo contenido ⇒ el mismo lote) de un conflicto (misma clave, otro contenido ⇒ 409).
/// Es independiente del orden de los trámites y de mayúsculas/minúsculas en ID y placa.
/// </summary>
public static class CargaDocumentosIdempotencia
{
    public const int MaxLongitudClave = 100;

    public static string CalcularHash(
        string origen,
        string confirmacion,
        IEnumerable<Guid> instanceIds,
        IEnumerable<(string? Id, string? Placa)> referencias)
    {
        var ids = instanceIds.Where(i => i != Guid.Empty).Distinct().Select(i => i.ToString("N")).Order(StringComparer.Ordinal);
        var refs = referencias
            .Select(r => $"{CargaDocumentosResolverTramites.NormalizarId(r.Id)}|{CargaDocumentosResolverTramites.NormalizarPlaca(r.Placa)}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        var sb = new StringBuilder()
            .Append("v1;").Append(origen).Append(';').Append(confirmacion)
            .Append(";ids=").AppendJoin(',', ids)
            .Append(";refs=").AppendJoin(',', refs);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}

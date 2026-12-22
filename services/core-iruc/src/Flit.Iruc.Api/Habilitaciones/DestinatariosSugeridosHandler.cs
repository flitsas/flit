using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

public sealed record DestinatarioSugerido(string Correo, bool Marcado);

public sealed record DestinatariosSugeridos(IReadOnlyList<DestinatarioSugerido> Destinatarios);

/// <summary>
/// A quién se propone avisar de una recarga (HU #15186): solo el correo de avisos del cliente de la habilitación, marcado. Los de
/// las plantillas de cupo no se sugieren: son globales, no del cliente. Solo lee. Habeas Data: devuelve únicamente el correo.
/// </summary>
public sealed class DestinatariosSugeridosHandler(IAvisosRepositorio repositorio)
{
    public async Task<ResultadoOperacion<DestinatariosSugeridos>> ObtenerAsync(Guid habilitacionId, CancellationToken ct)
    {
        var h = await repositorio.ObtenerHabilitacionAsync(habilitacionId, ct).ConfigureAwait(false);
        if (h is null)
            return ResultadoOperacion<DestinatariosSugeridos>.Falla(EstadoOperacion.NoEncontrado, "habilitacion", "La habilitación no existe.");

        IReadOnlyList<DestinatarioSugerido> sugeridos = AvisoRecarga.NormalizarCorreo(h.CorreoAvisos) is { } correo
            ? [new DestinatarioSugerido(correo, true)]
            : [];
        return ResultadoOperacion<DestinatariosSugeridos>.Ok(new DestinatariosSugeridos(sugeridos));
    }
}

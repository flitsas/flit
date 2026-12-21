using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

public sealed record DestinatarioSugerido(string Correo, bool Marcado);

public sealed record DestinatariosSugeridos(IReadOnlyList<DestinatarioSugerido> Destinatarios);

/// <summary>
/// A quién se propone avisar de una recarga (HU #15186): los correos que ya reciben los avisos de cupo de esa habilitación, es
/// decir el correo de avisos del cliente y los de la plantilla de avisos (80 % y 100 %), todos marcados. Solo lee. Habeas Data:
/// devuelve únicamente correos.
/// </summary>
public sealed class DestinatariosSugeridosHandler(IAvisosRepositorio repositorio)
{
    public async Task<ResultadoOperacion<DestinatariosSugeridos>> ObtenerAsync(Guid habilitacionId, CancellationToken ct)
    {
        var h = await repositorio.ObtenerHabilitacionAsync(habilitacionId, ct).ConfigureAwait(false);
        if (h is null)
            return ResultadoOperacion<DestinatariosSugeridos>.Falla(EstadoOperacion.NoEncontrado, "habilitacion", "La habilitación no existe.");

        var candidatos = new List<string?> { h.CorreoAvisos };
        foreach (var umbral in (int[])[EstadoDeCupo.UmbralPorAgotarse, EstadoDeCupo.UmbralAgotada])
        {
            var plantilla = await repositorio.ObtenerPlantillaAsync(umbral, ct).ConfigureAwait(false);
            candidatos.AddRange(plantilla?.ListaDestinatarios ?? []);
        }

        // Se recorta al tope que acepta la recarga: así la lista marcada por defecto siempre se puede enviar.
        var correos = candidatos.Select(AvisoRecarga.NormalizarCorreo).OfType<string>().Distinct(StringComparer.Ordinal)
            .Take(DestinatariosRecarga.Maximo);
        return ResultadoOperacion<DestinatariosSugeridos>.Ok(new DestinatariosSugeridos([.. correos.Select(c => new DestinatarioSugerido(c, true))]));
    }
}

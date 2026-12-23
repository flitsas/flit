using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Semillas;

/// <summary>
/// DP 2.0 (épicas #15229 y #15231): la primera versión del texto legal de FLIT (<c>textos-dp-flit.json</c>). Nace como BORRADOR: ninguna
/// carta sale hasta que una persona la apruebe. Solo con el modo simulado (local, DEV y pruebas) nace aprobada.
/// </summary>
/// <remarks>En la base del sprint trae los diez argumentos; la pieza S2.2 le agrega los bloques de la carta, la insistencia y el correo.</remarks>
public static class TextosDpSemilla
{
    public static async Task SembrarAsync(ComparendosDb db, DateTimeOffset ahora, bool simulacion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (await db.TextosDpVersion.AnyAsync(v => v.TenantId == null, ct).ConfigureAwait(false))
            return;
        db.TextosDpVersion.Add(new TextoDpVersion
        {
            Id = Guid.CreateVersion7(),
            NumeroVersion = 1,
            Estado = simulacion ? EstadoTextoDp.Aprobada : EstadoTextoDp.Borrador,
            Contenido = Contenido().AJson(),
            Nota = "Primera versión de FLIT.",
            AprobadaEn = simulacion ? ahora : null,
            AprobadaPorNombre = simulacion ? "Modo simulado" : null,
            CreadoEn = ahora,
        });
    }

    public static ContenidoTextoDp Contenido()
    {
        using var stream = typeof(TextosDpSemilla).Assembly.GetManifestResourceStream("Flit.Comparendos.Api.Semillas.textos-dp-flit.json")
            ?? throw new InvalidOperationException("Falta el recurso textos-dp-flit.json.");
        using var lector = new StreamReader(stream);
        return ContenidoTextoJson.Leer(lector.ReadToEnd());
    }
}

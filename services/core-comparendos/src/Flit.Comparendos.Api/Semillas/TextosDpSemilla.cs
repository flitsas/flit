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
/// <remarks>Si el archivo cambia, la versión 1 se pone al día mientras siga en borrador y nadie la haya tocado: lo aprobado o editado por una
/// persona no se pisa. La que aprobó el modo simulado tampoco la revisó nadie, y también se actualiza.</remarks>
public static class TextosDpSemilla
{
    private const string Simulado = "Modo simulado";

    public static async Task SembrarAsync(ComparendosDb db, DateTimeOffset ahora, bool simulacion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var deFlit = await db.TextosDpVersion.Where(v => v.TenantId == null).OrderBy(v => v.NumeroVersion).Take(2).ToListAsync(ct).ConfigureAwait(false);
        if (deFlit.Count > 0)
        {
            if (deFlit is [{ NumeroVersion: 1, ActualizadoPor: null, AprobadaPor: null } sola] && (sola.Estado == EstadoTextoDp.Borrador || sola.AprobadaPorNombre == Simulado))
                sola.Contenido = Contenido().AJson();
            return;
        }

        db.TextosDpVersion.Add(new TextoDpVersion
        {
            Id = Guid.CreateVersion7(),
            NumeroVersion = 1,
            Estado = simulacion ? EstadoTextoDp.Aprobada : EstadoTextoDp.Borrador,
            Contenido = Contenido().AJson(),
            Nota = "Primera versión de FLIT.",
            AprobadaEn = simulacion ? ahora : null,
            AprobadaPorNombre = simulacion ? Simulado : null,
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

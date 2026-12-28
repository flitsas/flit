using System.Text.Json;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Semillas;

/// <summary>
/// DP 2.0: por dónde recibe peticiones cada organismo (<c>canales-dp.json</c>), por código del catálogo. Solo datos institucionales
/// publicados. Lo que cambió una persona no se pisa; lo que puso la semilla se actualiza cuando la semilla cambia.
/// </summary>
/// <remarks>
/// Quedaron fuera los organismos sin equivalente seguro en el catálogo y los correos que no son de un dominio propio: el SuperAdmin los
/// agrega si hace falta. Un organismo sin fila sale con los correos de radicación del catálogo, como hasta ahora.
/// </remarks>
public static class CanalesDpSemilla
{
    public const string Origen = "SEMILLA";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record Fila(
        string Codigo, string Canal, IReadOnlyList<CorreoOrganismoDto> Correos, string? EnlacePortal, string? Instrucciones, string? SitioOficial, string? NombreOficial, bool Comprobado);

    /// <param name="conCorreos">Los correos son los reales: sin permiso explícito (<see cref="Modulos.Modulos.UsaCorreosReales"/>) no se guardan, y se quitan si ya estaban.</param>
    public static async Task SembrarAsync(ComparendosDb db, DateTimeOffset ahora, bool conCorreos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var filas = Filas().Select(f => conCorreos ? f : SinCorreos(f)).ToList();
        var codigos = filas.Select(f => f.Codigo).ToList();
        var organismos = await db.OrganismosTransito.Where(o => codigos.Contains(o.Codigo)).ToDictionaryAsync(o => o.Codigo, o => o.Id, ct).ConfigureAwait(false);
        var existentes = await db.OrganismosCanalDp.ToDictionaryAsync(x => x.OrganismoTransitoId, ct).ConfigureAwait(false);
        foreach (var f in filas)
        {
            if (!organismos.TryGetValue(f.Codigo, out var id))
                continue;
            if (!existentes.TryGetValue(id, out var canal))
                db.OrganismosCanalDp.Add(canal = new OrganismoCanalDp { OrganismoTransitoId = id, Origen = Origen, CreadoEn = ahora });
            else if (canal.Origen != Origen || Igual(canal, f))
                continue;
            else
                canal.ActualizadoEn = ahora;

            canal.Canal = Enum.Parse<CanalRadicacionDp>(f.Canal);
            canal.Correos = JsonSerializer.Serialize(f.Correos, Json);
            canal.EnlacePortal = f.EnlacePortal;
            canal.Instrucciones = f.Instrucciones;
            canal.SitioOficial = f.SitioOficial;
            canal.NombreOficial = f.NombreOficial;
            canal.Comprobado = f.Comprobado;
        }
    }

    /// <summary>Lo que alguien comprobó de un canal de correo son sus correos: sin ellos deja de estar comprobado, para que la carta lo avise.</summary>
    private static Fila SinCorreos(Fila f) => f with { Correos = [], Comprobado = f.Comprobado && f.Canal != nameof(CanalRadicacionDp.Correo) };

    public static IReadOnlyList<Fila> Filas()
    {
        using var stream = typeof(CanalesDpSemilla).Assembly.GetManifestResourceStream("Flit.Comparendos.Api.Semillas.canales-dp.json")
            ?? throw new InvalidOperationException("Falta el recurso canales-dp.json.");
        return JsonSerializer.Deserialize<List<Fila>>(stream, Json) ?? [];
    }

    private static bool Igual(OrganismoCanalDp c, Fila f) =>
        c.Canal.ToString() == f.Canal && c.EnlacePortal == f.EnlacePortal && c.Instrucciones == f.Instrucciones && c.SitioOficial == f.SitioOficial && c.NombreOficial == f.NombreOficial
        && c.Comprobado == f.Comprobado && CanalesDp.Correos(c.Correos).SequenceEqual(f.Correos);
}

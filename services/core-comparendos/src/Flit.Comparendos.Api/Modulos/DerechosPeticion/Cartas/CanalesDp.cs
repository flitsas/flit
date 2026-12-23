using System.Text.Json;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>Por dónde sale una carta y a quién se le escribe.</summary>
/// <param name="Destino">Con que uno de estos la reciba, la carta queda enviada.</param>
/// <param name="Copia">Otros correos del organismo; que lleguen no cuenta como enviada.</param>
/// <param name="Nombre">Como se escribe en la carta.</param>
public sealed record CanalOrganismo(
    OrganismoTransito Organismo, CanalRadicacionDp Canal, IReadOnlyList<string> Destino, IReadOnlyList<string> Copia, string? EnlacePortal, string? Instrucciones, string Nombre, bool Comprobado, string? Direccion = null);

/// <summary>DP 2.0: el canal de cada organismo. Sin directorio, los correos de radicación del catálogo, como hasta ahora.</summary>
public sealed class CanalesDp(ComparendosDb db)
{
    /// <summary>Hasta seis en copia: más, y algunos servidores lo toman por correo masivo.</summary>
    public const int MaximoCopias = 6;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyDictionary<Guid, CanalOrganismo>> DeAsync(IReadOnlyCollection<Guid> organismos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(organismos);
        var ots = await db.OrganismosTransito.AsNoTracking().Where(o => organismos.Contains(o.Id)).ToListAsync(ct).ConfigureAwait(false);
        var directorio = await db.OrganismosCanalDp.AsNoTracking().Where(x => organismos.Contains(x.OrganismoTransitoId)).ToDictionaryAsync(x => x.OrganismoTransitoId, ct).ConfigureAwait(false);
        return ots.ToDictionary(o => o.Id, o => Resolver(o, directorio.GetValueOrDefault(o.Id)));
    }

    /// <remarks>
    /// Destino: los correos de peticiones; si no hay, los de radicación del catálogo; si tampoco, el primero del directorio. El de
    /// notificaciones judiciales nunca es destino por sí solo: es para demandas y no reciben peticiones ahí.
    /// </remarks>
    public static CanalOrganismo Resolver(OrganismoTransito organismo, OrganismoCanalDp? directorio)
    {
        ArgumentNullException.ThrowIfNull(organismo);
        if (directorio is null)
            return new CanalOrganismo(organismo, CanalRadicacionDp.Correo, organismo.CorreosRadicacion, [], null, null, organismo.Nombre, false);

        var correos = Correos(directorio.Correos);
        var destino = correos.Where(c => c.Uso is nameof(UsoCorreoOrganismo.Peticiones) or nameof(UsoCorreoOrganismo.PeticionesTransito)).Select(c => c.Correo).ToList();
        if (destino.Count == 0)
            destino = [.. organismo.CorreosRadicacion];
        if (destino.Count == 0)
            destino = [.. correos.Where(c => c.Uso != nameof(UsoCorreoOrganismo.NotificacionesJudiciales)).Select(c => c.Correo).Take(1)];
        destino = [.. destino.Distinct(StringComparer.OrdinalIgnoreCase)];
        var copia = correos.Select(c => c.Correo).Except(destino, StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaximoCopias).ToList();
        return new CanalOrganismo(organismo, directorio.Canal, destino, copia, directorio.EnlacePortal, directorio.Instrucciones, directorio.NombreOficial ?? organismo.Nombre, directorio.Comprobado, directorio.Direccion);
    }

    internal static string AJson(IReadOnlyList<CorreoOrganismoDto> correos) => JsonSerializer.Serialize(correos, Json);

    public static IReadOnlyList<CorreoOrganismoDto> Correos(string json) => JsonSerializer.Deserialize<List<CorreoOrganismoDto>>(json, Json) ?? [];
}

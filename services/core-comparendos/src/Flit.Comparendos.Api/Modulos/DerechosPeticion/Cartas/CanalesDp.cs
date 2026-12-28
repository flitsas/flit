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
/// <param name="SoloJudicial">El único correo que se conoce es el de notificaciones judiciales: puede que ahí no reciban peticiones.</param>
public sealed record CanalOrganismo(
    OrganismoTransito Organismo, CanalRadicacionDp Canal, IReadOnlyList<string> Destino, IReadOnlyList<string> Copia, string? EnlacePortal, string? Instrucciones, string Nombre, bool Comprobado, string? Direccion = null,
    bool SoloJudicial = false)
{
    /// <summary>El que se escribe en la carta. Por portal no se escribe el judicial: la carta no va para allá.</summary>
    public string? CorreoEnLaCarta => (SoloJudicial && Canal != CanalRadicacionDp.Correo) || Destino.Count == 0 ? null : Destino[0];
}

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
    /// notificaciones judiciales es para demandas: solo se usa si el catálogo no tiene otro, que es como se ha radicado siempre en
    /// muchos organismos, y se avisa antes de enviar. El que solo está en el directorio nunca es destino.
    /// </remarks>
    public static CanalOrganismo Resolver(OrganismoTransito organismo, OrganismoCanalDp? directorio)
    {
        ArgumentNullException.ThrowIfNull(organismo);
        var correos = directorio is null ? [] : Correos(directorio.Correos);
        var judiciales = correos.Where(c => c.Uso == nameof(UsoCorreoOrganismo.NotificacionesJudiciales)).Select(c => c.Correo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var destino = correos.Where(c => c.Uso is nameof(UsoCorreoOrganismo.Peticiones) or nameof(UsoCorreoOrganismo.PeticionesTransito)).Select(c => c.Correo).ToList();
        if (destino.Count == 0)
            destino = [.. organismo.CorreosRadicacion.Where(c => !judiciales.Contains(c) && !EsJudicial(c))];
        if (destino.Count == 0)
            destino = [.. correos.Where(c => !judiciales.Contains(c.Correo)).Select(c => c.Correo).Take(1)];
        var soloJudicial = destino.Count == 0 && organismo.CorreosRadicacion.Count > 0;
        if (soloJudicial)
            destino = [.. organismo.CorreosRadicacion];
        destino = [.. destino.Distinct(StringComparer.OrdinalIgnoreCase)];
        // Sin directorio, los demás del catálogo: siguen recibiéndola, pero que solo le llegue al judicial no la da por enviada.
        var copia = (directorio is null ? organismo.CorreosRadicacion : correos.Select(c => c.Correo))
            .Except(destino, StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaximoCopias).ToList();
        return new CanalOrganismo(
            organismo, directorio?.Canal ?? CanalRadicacionDp.Correo, destino, copia, directorio?.EnlacePortal, directorio?.Instrucciones, directorio?.NombreOficial ?? organismo.Nombre, directorio?.Comprobado ?? false,
            directorio?.Direccion, soloJudicial);
    }

    /// <summary>El catálogo no dice para qué es cada correo. Los judiciales se reconocen por su nombre: «notificacionesjudiciales@…».</summary>
    internal static bool EsJudicial(string correo)
    {
        ArgumentNullException.ThrowIfNull(correo);
        return correo.Split('@')[0].Contains("judicial", StringComparison.OrdinalIgnoreCase);
    }

    internal static string AJson(IReadOnlyList<CorreoOrganismoDto> correos) => JsonSerializer.Serialize(correos, Json);

    public static IReadOnlyList<CorreoOrganismoDto> Correos(string json) => JsonSerializer.Deserialize<List<CorreoOrganismoDto>>(json, Json) ?? [];
}

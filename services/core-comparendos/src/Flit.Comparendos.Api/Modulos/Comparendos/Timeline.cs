using System.Text.Json;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Comparendos;

/// <summary>Quién hizo algo en el timeline.</summary>
public sealed record Actor(ActorTipo Tipo, Guid? UsuarioId, string Nombre)
{
    public static readonly Actor Sistema = new(ActorTipo.Sistema, null, "Sistema");
    public static readonly Actor Scheduler = new(ActorTipo.Scheduler, null, "Automático");
    public static readonly Actor Conductor = new(ActorTipo.Conductor, null, "Conductor");

    public static Actor De(UsuarioActual usuario)
    {
        ArgumentNullException.ThrowIfNull(usuario);
        return new(ActorTipo.Usuario, usuario.Id, usuario.Nombre);
    }

    public static Actor Api(string nombre) => new(ActorTipo.ApiExterna, null, nombre);
}

/// <summary>Lo que quedó anotado de una respuesta del organismo (<see cref="TipoEventoTimeline.DpRespuestaRegistrada"/>).</summary>
internal sealed record RespuestaAnotada(string Sentido, DateOnly Fecha, string RadicadoOt, Guid ArchivoId);

/// <summary>Una respuesta anotada, con cuándo y quién la registró.</summary>
internal sealed record RespuestaGuardada(RespuestaAnotada Respuesta, DateTimeOffset En, Guid? Por);

/// <summary>
/// Línea de tiempo del comparendo (§3.17): única auditoría transaccional, solo se agregan filas (RN-009). Se escribe
/// en el mismo SaveChanges que el cambio que la origina.
/// </summary>
public sealed class Timeline(ComparendosDb db, Reloj reloj)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public TimelineEvento Agregar(Comparendo c, TipoEventoTimeline tipo, string descripcion, Actor actor, object? datos = null, string? relacionadoTipo = null, Guid? relacionadoId = null, DateTimeOffset? ocurridoEn = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(actor);
        var ahora = reloj.Ahora;
        var evento = new TimelineEvento
        {
            Id = Guid.CreateVersion7(),
            TenantId = c.TenantId,
            ComparendoId = c.Id,
            Tipo = tipo,
            OcurridoEn = ocurridoEn is { } o && o < ahora ? o : ahora,
            ActorTipo = actor.Tipo,
            ActorUsuarioId = actor.UsuarioId,
            ActorNombre = actor.Nombre,
            Descripcion = descripcion,
            Datos = datos is null ? null : JsonSerializer.Serialize(datos, Json),
            RelacionadoTipo = relacionadoTipo,
            RelacionadoId = relacionadoId,
        };
        db.Timeline.Add(evento);
        c.UltimoEventoEn = ahora;
        return evento;
    }

    /// <summary>Lo que anotó el último evento de ese tipo de un derecho de petición. Vacío si no hay ninguno o no anotó nada.</summary>
    internal async Task<T?> UltimosDatosAsync<T>(DerechoPeticion dp, TipoEventoTimeline tipo, CancellationToken ct) where T : class
    {
        var datos = await db.Timeline.AsNoTracking().Where(x => x.TenantId == dp.TenantId && x.ComparendoId == dp.ComparendoId && x.RelacionadoId == dp.Id && x.Tipo == tipo)
            .OrderByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id).Select(x => x.Datos).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return datos is null ? null : JsonSerializer.Deserialize<T>(datos, Json);
    }

    /// <summary>
    /// Las respuestas del organismo que registró una persona y nadie anuló, de la última a la primera. El derecho de petición solo guarda la
    /// vigente; las que otra reemplazó están aquí. Sin espera asíncrona porque se usa al revertir una automática o anular, que es poco frecuente.
    /// </summary>
    internal IReadOnlyList<RespuestaGuardada?> RespuestasSinAnular(DerechoPeticion dp)
    {
        var eventos = db.Timeline.AsNoTracking()
            .Where(x => x.TenantId == dp.TenantId && x.ComparendoId == dp.ComparendoId && x.RelacionadoId == dp.Id
                && (x.Tipo == TipoEventoTimeline.DpRespuestaRegistrada || x.Tipo == TipoEventoTimeline.DpRespuestaAnulada))
            .OrderBy(x => x.OcurridoEn).ThenBy(x => x.Id).Select(x => new { x.Tipo, x.Datos, x.OcurridoEn, x.ActorUsuarioId }).ToList();
        var vigentes = new Stack<RespuestaGuardada?>();
        foreach (var e in eventos)
        {
            if (e.Tipo == TipoEventoTimeline.DpRespuestaAnulada)
                vigentes.TryPop(out _);
            else
                vigentes.Push(e.Datos is { } datos && JsonSerializer.Deserialize<RespuestaAnotada>(datos, Json) is { } r ? new RespuestaGuardada(r, e.OcurridoEn, e.ActorUsuarioId) : null);
        }

        return [.. vigentes];
    }

    /// <summary>Después de ese momento salió una insistencia por este comparendo y el organismo la tiene.</summary>
    internal bool SeInsistioDespues(DerechoPeticion dp, DateTimeOffset momento) => db.CartaDpInsistencias.Any(i => i.TenantId == dp.TenantId && i.CartaId == dp.CartaId
        && i.Estado == EstadoCartaDp.Enviada && i.EnviadaEn > momento && db.CartaDpInsistenciaItems.Any(x => x.InsistenciaId == i.Id && x.DerechoPeticionId == dp.Id));
}

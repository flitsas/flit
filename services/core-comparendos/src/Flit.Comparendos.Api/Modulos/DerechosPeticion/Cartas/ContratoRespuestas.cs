using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <param name="ArchivoId">El PDF de la respuesta, ya guardado y de la misma empresa.</param>
public sealed record RespuestaCarta(DateOnly Fecha, string RadicadoOt, Guid ArchivoId, IReadOnlyList<RespuestaRenglon> Renglones);

/// <summary>
/// DP 2.0: lo que el buzón (S3.6) le pide a las cartas (S1.4). El buzón decide de qué carta es un correo; qué pasa con la carta y con sus
/// comparendos se decide aquí. Ninguno de los dos guarda: guarda el que llama.
/// </summary>
public interface IRespuestasCarta
{
    /// <summary>Registra lo que contestó el organismo para los comparendos indicados; los demás siguen esperando.</summary>
    Task RegistrarAsync(Guid tenantId, Guid cartaId, RespuestaCarta respuesta, Actor actor, CancellationToken ct);

    /// <summary>
    /// Un buzón del organismo rebotó. Nunca lanza porque la carta no esté en un estado que lo admita: devuelve false y no toca nada.
    /// </summary>
    /// <param name="insistenciaId">Vacío = rebotó la carta.</param>
    /// <param name="motivo">Neutro para el cliente: código y explicación, sin nombres de servidores.</param>
    Task<bool> MarcarReboteAsync(Guid tenantId, Guid cartaId, Guid? insistenciaId, string destinatario, string motivo, DateTimeOffset recibidoEn, CancellationToken ct);
}

/// <summary>
/// PROVISIONAL (base del sprint; lo reemplaza S1.4): aplica a cada comparendo la regla de hoy. No conoce «sin respuesta de fondo», y un
/// rebote solo lo resuelve en las cartas de un comparendo.
/// </summary>
internal sealed class RespuestasPorRenglon(ComparendosDb db, ServicioDp servicio) : IRespuestasCarta
{
    public async Task RegistrarAsync(Guid tenantId, Guid cartaId, RespuestaCarta respuesta, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(respuesta);
        var renglones = await RenglonesAsync(tenantId, cartaId, ct).ConfigureAwait(false);
        foreach (var r in respuesta.Renglones)
        {
            if (!renglones.TryGetValue(r.ComparendoId, out var x))
                throw ReglaException.NoEncontrado("Uno de los comparendos de la carta");
            if (!Enum.TryParse<SentidoRespuestaOt>(r.Sentido, out var sentido))
                throw new ReglaException("SENTIDO_INVALIDO", $"«{r.Sentido}» no es un sentido de respuesta.");
            await servicio.RegistrarRespuestaAsync(x.Comparendo, x.Dp, respuesta.RadicadoOt, respuesta.Fecha, sentido, respuesta.ArchivoId, actor, ct).ConfigureAwait(false);
        }
    }

    public async Task<bool> MarcarReboteAsync(Guid tenantId, Guid cartaId, Guid? insistenciaId, string destinatario, string motivo, DateTimeOffset recibidoEn, CancellationToken ct)
    {
        var renglones = await RenglonesAsync(tenantId, cartaId, ct).ConfigureAwait(false);
        return insistenciaId is null && renglones.Count == 1
            && await servicio.MarcarReboteAsync(renglones.Values.Single().Dp, destinatario, motivo, recibidoEn, ct).ConfigureAwait(false);
    }

    private async Task<Dictionary<Guid, (DerechoPeticion Dp, Comparendo Comparendo)>> RenglonesAsync(Guid tenantId, Guid cartaId, CancellationToken ct)
    {
        var filas = await (from d in db.DerechosPeticion
                           join c in db.Comparendos on d.ComparendoId equals c.Id
                           where d.TenantId == tenantId && d.CartaId == cartaId && c.TenantId == tenantId
                           select new { d, c }).ToListAsync(ct).ConfigureAwait(false);
        return filas.ToDictionary(x => x.c.Id, x => (x.d, x.c));
    }
}

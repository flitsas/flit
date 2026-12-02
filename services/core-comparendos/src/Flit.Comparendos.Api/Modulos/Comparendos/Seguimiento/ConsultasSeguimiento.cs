using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;

/// <summary>Un evento de la línea de tiempo tal como lo ve la pantalla (<c>GET …/timeline</c>).</summary>
public sealed record EventoLinea(
    Guid Id, string Tipo, DateTimeOffset OcurridoEn, string ActorTipo, string ActorNombre, string Descripcion, string? Datos, string? RelacionadoTipo, Guid? RelacionadoId);

/// <summary>Un cambio de dato que trajo una fuente (<c>GET …/cambios</c>).</summary>
public sealed record CambioDeDato(string Canal, string Campo, string? ValorAnterior, string? ValorNuevo, bool AplicadoAMaestro, DateTimeOffset RegistradoEn);

/// <summary>Una asignación o reemplazo de conductor (<c>historialContraventor</c> del detalle).</summary>
public sealed record CambioDeConductor(
    Guid Id, string Origen, string? Motivo, string? DatosAnteriores, string DatosNuevos, string? ActorNombre, DateTimeOffset RegistradoEn);

/// <summary>Un intento de cambio de contraventor (<c>solicitudesCambio</c> del detalle).</summary>
public sealed record IntentoCambio(
    Guid Id, short NumeroIntento, string Estado, string? CausalRechazo, DateOnly? FechaRespuestaOt, DateTimeOffset SolicitadoEn, DateTimeOffset? RespondidoEn,
    Guid FormatoArchivoId, Guid? SoporteRespuestaArchivoId);

/// <summary>
/// Las consultas de la línea de tiempo, los cambios y los historiales del comparendo: UNA sola definición para la pantalla del
/// detalle y para el PDF de seguimiento (misma fuente, mismo filtro; solo cambia el orden). Quien las llama ya verificó el
/// acceso al comparendo (<see cref="AccesoComparendo"/>).
/// </summary>
public static class ConsultasSeguimiento
{
    /// <summary>Tope de cambios de dato (el de la pantalla); si el comparendo tiene más, el PDF falla en vez de cortarse.</summary>
    public const int TopeCambios = 500;

    /// <summary>Tope de eventos del PDF; la pantalla no tiene tope pero enseña los más recientes.</summary>
    public const int TopeEventosPdf = 5000;

    /// <param name="incluirDatos">La pantalla usa la columna <c>datos</c> (jsonb); el PDF no la imprime y no la lee (hasta 5 000 jsonb menos).</param>
    public static Task<List<EventoLinea>> EventosAsync(ComparendosDb db, Guid id, string? tipo, bool recientesPrimero, CancellationToken ct, bool incluirDatos = true)
    {
        var q = db.Timeline.AsNoTracking().Where(t => t.ComparendoId == id);
        if (!string.IsNullOrWhiteSpace(tipo))
        {
            var tipos = tipo.Split(',').Select(x => Enum.TryParse<TipoEventoTimeline>(x, true, out var e) ? (TipoEventoTimeline?)e : null).OfType<TipoEventoTimeline>().ToList();
            q = q.Where(t => tipos.Contains(t.Tipo));
        }

        var ordenada = recientesPrimero ? q.OrderByDescending(t => t.OcurridoEn).ThenByDescending(t => t.Id) : q.OrderBy(t => t.OcurridoEn).ThenBy(t => t.Id);
        return ordenada
            .Select(t => new EventoLinea(t.Id, t.Tipo.ToString(), t.OcurridoEn, t.ActorTipo.ToString(), t.ActorNombre, t.Descripcion, incluirDatos ? t.Datos : null, t.RelacionadoTipo, t.RelacionadoId))
            .ToListAsync(ct);
    }

    public static Task<int> ContarEventosAsync(ComparendosDb db, Guid id, CancellationToken ct) =>
        db.Timeline.AsNoTracking().CountAsync(t => t.ComparendoId == id, ct);

    public static Task<List<CambioDeDato>> CambiosAsync(ComparendosDb db, Guid id, bool recientesPrimero, int tope, CancellationToken ct)
    {
        var q = db.ComparendoCambios.AsNoTracking().Where(x => x.ComparendoId == id);
        var ordenada = recientesPrimero ? q.OrderByDescending(x => x.RegistradoEn) : q.OrderBy(x => x.RegistradoEn);
        return ordenada.Take(tope)
            .Select(x => new CambioDeDato(x.Canal.ToString(), x.Campo, x.ValorAnterior, x.ValorNuevo, x.AplicadoAMaestro, x.RegistradoEn))
            .ToListAsync(ct);
    }

    public static Task<int> ContarCambiosAsync(ComparendosDb db, Guid id, CancellationToken ct) =>
        db.ComparendoCambios.AsNoTracking().CountAsync(x => x.ComparendoId == id, ct);

    public static Task<List<CambioDeConductor>> ConductoresAsync(ComparendosDb db, Guid id, bool recientesPrimero, CancellationToken ct)
    {
        var q = db.ContraventorHistorial.AsNoTracking().Where(h => h.ComparendoId == id);
        var ordenada = recientesPrimero ? q.OrderByDescending(h => h.RegistradoEn) : q.OrderBy(h => h.RegistradoEn);
        return ordenada
            .Select(h => new CambioDeConductor(h.Id, h.Origen.ToString(), h.Motivo, h.DatosAnteriores, h.DatosNuevos, h.ActorNombre, h.RegistradoEn))
            .ToListAsync(ct);
    }

    public static Task<List<IntentoCambio>> IntentosAsync(ComparendosDb db, Guid id, bool recientesPrimero, CancellationToken ct)
    {
        var q = db.SolicitudesCambio.AsNoTracking().Where(x => x.ComparendoId == id);
        var ordenada = recientesPrimero ? q.OrderByDescending(x => x.NumeroIntento) : q.OrderBy(x => x.NumeroIntento);
        return ordenada
            .Select(x => new IntentoCambio(x.Id, x.NumeroIntento, x.Estado.ToString(), x.CausalRechazo, x.FechaRespuestaOt, x.SolicitadoEn, x.RespondidoEn, x.FormatoArchivoId, x.SoporteRespuestaArchivoId))
            .ToListAsync(ct);
    }
}

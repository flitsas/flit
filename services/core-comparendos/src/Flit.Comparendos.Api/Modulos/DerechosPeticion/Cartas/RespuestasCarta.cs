using System.Globalization;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>Lo que registra una persona cuando el organismo contesta: un solo PDF y qué dijo de cada comparendo.</summary>
internal sealed record DatosRespuesta(DateOnly Fecha, string RadicadoOt, IReadOnlyList<RespuestaRenglon> Renglones, IFormFile Archivo)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Formulario: <c>fecha</c>, <c>radicadoOt</c>, <c>renglones</c> (JSON de <see cref="RespuestaRenglon"/>[]) y <c>archivo</c> (PDF).</summary>
    public static async Task<DatosRespuesta> DeAsync(HttpRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.HasFormContentType)
            throw new ReglaException("FORMULARIO_REQUERIDO", "Envía la respuesta en un formulario.");
        var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
        if (!DateOnly.TryParseExact(form["fecha"].ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha))
            throw new ReglaException("FECHA_INVALIDA", "Escribe la fecha de la respuesta.");
        var archivo = form.Files.GetFile("archivo") ?? throw new ReglaException("PDF_REQUERIDO", "Adjunta el PDF de la respuesta del organismo.");
        return new DatosRespuesta(fecha, form["radicadoOt"].ToString(), Leer(form["renglones"].ToString()), archivo);
    }

    private static List<RespuestaRenglon> Leer(string texto)
    {
        try
        {
            return [.. (JsonSerializer.Deserialize<List<RespuestaRenglon?>>(texto, Json) ?? []).Select(r => r ?? throw new JsonException())];
        }
        catch (JsonException)
        {
            throw new ReglaException("RENGLONES_INVALIDOS", "No se pudo leer qué respondió el organismo de cada comparendo.");
        }
    }
}

/// <summary>DP 2.0: lo que contestó el organismo a una carta, comparendo por comparendo, y lo que pasa si su correo rebota.</summary>
internal sealed class RespuestasCarta(ComparendosDb db, EstadosCarta estados, EstadosInsistencia insistencias, ServicioDp servicio, RegistroArchivos archivos, Reloj reloj) : IRespuestasCarta
{
    /// <summary>Sube el PDF y registra la respuesta. Todo o nada: si un comparendo no la admite, no queda ninguno.</summary>
    public async Task ResponderAsync(Guid tenantId, Guid cartaId, DatosRespuesta d, Actor actor, CancellationToken ct)
    {
        // Se revisa antes de subir: un PDF subido no se puede borrar.
        var carta = await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cartaId && c.TenantId == tenantId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
        var renglones = await (from dp in db.DerechosPeticion.AsNoTracking()
                               join c in db.Comparendos.AsNoTracking() on dp.ComparendoId equals c.Id
                               where dp.TenantId == tenantId && dp.CartaId == cartaId && c.TenantId == tenantId
                               select new { dp, c }).ToListAsync(ct).ConfigureAwait(false);
        Validar(new CartaAbierta(carta, [.. renglones.Select(x => new RenglonAbierto(x.dp, x.c))]), d.Fecha, d.RadicadoOt, d.Renglones);
        var archivo = await archivos.SubirAsync(tenantId, "respuesta_ot", d.Archivo, ["application/pdf"], ct, actor.UsuarioId).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await estados.CambiarAsync(tenantId, cartaId, x =>
        {
            Aplicar(x, new RespuestaCarta(d.Fecha, d.RadicadoOt, archivo, d.Renglones), actor);
            return Task.CompletedTask;
        }, actor, ct, conSusFilas: true).ConfigureAwait(false);
    }

    public async Task RegistrarAsync(Guid tenantId, Guid cartaId, RespuestaCarta respuesta, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(respuesta);
        ArgumentNullException.ThrowIfNull(actor);
        var x = await estados.AbrirAsync(tenantId, cartaId, ct, conSusFilas: true).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
        await servicio.ExigirPdfAsync(tenantId, respuesta.ArchivoId, ct).ConfigureAwait(false);
        Aplicar(x, respuesta, actor);
        (x.Carta.ActualizadoEn, x.Carta.ActualizadoPor) = (reloj.Ahora, actor.UsuarioId);
    }

    public async Task<bool> MarcarReboteAsync(Guid tenantId, Guid cartaId, Guid? insistenciaId, string destinatario, string motivo, DateTimeOffset recibidoEn, CancellationToken ct) =>
        insistenciaId is { } insistencia
            ? await insistencias.RebotadaAsync(tenantId, cartaId, insistencia, destinatario, motivo, recibidoEn, ct).ConfigureAwait(false)
            : await servicio.MarcarReboteAsync(tenantId, cartaId, destinatario, motivo, recibidoEn, ct).ConfigureAwait(false);

    public async Task<bool> QuitarReboteAsync(Guid tenantId, Guid cartaId, Guid? insistenciaId, IReadOnlyCollection<Guid> correos, CancellationToken ct) =>
        insistenciaId is { } insistencia
            ? await insistencias.NoRebotoAsync(tenantId, cartaId, insistencia, correos, ct).ConfigureAwait(false)
            : await servicio.QuitarReboteAsync(tenantId, cartaId, correos, ct).ConfigureAwait(false);

    private void Aplicar(CartaAbierta x, RespuestaCarta r, Actor actor)
    {
        foreach (var (renglon, sentido) in Validar(x, r.Fecha, r.RadicadoOt, r.Renglones))
            servicio.AplicarRespuesta(renglon.Comparendo, renglon.Dp, r.RadicadoOt, r.Fecha, sentido, r.ArchivoId, actor);
    }

    private List<(RenglonAbierto Renglon, SentidoRespuestaOt Sentido)> Validar(CartaAbierta x, DateOnly fecha, string radicadoOt, IReadOnlyList<RespuestaRenglon> renglones)
    {
        if (x.Carta.Estado != EstadoCartaDp.Enviada)
            throw ReglaException.Conflicto("CARTA_NO_ENVIADA", "Esta carta todavía no le llegó al organismo: no puede tener respuesta.");
        if (renglones.Count == 0)
            throw new ReglaException("RENGLONES_REQUERIDOS", "Marca qué respondió el organismo de al menos un comparendo.");
        if (renglones.DistinctBy(r => r.ComparendoId).Count() != renglones.Count)
            throw new ReglaException("RENGLON_REPETIDO", "Hay un comparendo con dos respuestas. Deja una sola.");
        var suyos = x.Renglones.ToDictionary(r => r.Comparendo.Id);
        List<(RenglonAbierto Renglon, SentidoRespuestaOt Sentido)> pedidos = [.. renglones.Select(r => (
            suyos.GetValueOrDefault(r.ComparendoId) ?? throw ReglaException.NoEncontrado("Uno de los comparendos de la carta"),
            Enum.TryParse<SentidoRespuestaOt>(r.Sentido, out var s) && s.ToString() == r.Sentido ? s : throw ServicioDp.SentidoInvalido()))];
        List<string> cerrados = [.. pedidos.Where(p => p.Renglon.Dp.Estado == EstadoDp.Respondido && !ServicioDp.PuedeRegistrarRespuesta(p.Renglon.Dp)).Select(p => p.Renglon.Comparendo.Numero)];
        if (cerrados.Count > 0)
            throw ReglaException.Conflicto("RESPUESTA_REGISTRADA",
                $"Ya está registrada la respuesta de {string.Join(", ", cerrados.Take(5))}{(cerrados.Count > 5 ? $" y {cerrados.Count - 5} más" : string.Empty)}. No se guardó nada: quítalos y vuelve a intentarlo.");
        foreach (var (renglon, sentido) in pedidos)
            servicio.ValidarRespuesta(renglon.Dp, radicadoOt, fecha, sentido, x.Carta.FechaRadicacion ?? renglon.Dp.FechaRadicacion);
        return pedidos;
    }
}

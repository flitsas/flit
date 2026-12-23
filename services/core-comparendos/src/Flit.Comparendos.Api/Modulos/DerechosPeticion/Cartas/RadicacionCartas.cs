using System.Globalization;
using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>Lo que registra una persona cuando radica por fuera de FLIT: el día, el número que le dieron, por dónde y la constancia.</summary>
internal sealed record DatosRadicacion(DateOnly Fecha, string RadicadoOrganismo, CanalRadicacionDp Medio, IFormFile Soporte)
{
    public const int MaximoRadicado = 60;

    /// <summary>Por dónde se puede radicar a mano. El correo no: ese lo manda FLIT.</summary>
    private static readonly CanalRadicacionDp[] Medios = [CanalRadicacionDp.Portal, CanalRadicacionDp.Presencial, CanalRadicacionDp.CorreoCertificado];

    /// <summary>Formulario: <c>fecha</c>, <c>radicadoOrganismo</c>, <c>medio</c> y <c>soporte</c>.</summary>
    public static async Task<DatosRadicacion> DeAsync(HttpRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.HasFormContentType)
            throw new ReglaException("FORMULARIO_REQUERIDO", "Envía los datos de la radicación en un formulario.");
        var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
        if (!DateOnly.TryParseExact(form["fecha"].ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha))
            throw new ReglaException("FECHA_INVALIDA", "Escribe la fecha en que se radicó.");
        var medio = form["medio"].ToString();
        if (Medios.All(m => m.ToString() != medio))
            throw new ReglaException("MEDIO_INVALIDO", "Indica si se radicó en el portal, en la ventanilla o por correo certificado.");
        var radicado = form["radicadoOrganismo"].ToString().Trim();
        if (radicado.Length is 0 or > MaximoRadicado)
            throw new ReglaException("RADICADO_ORGANISMO_REQUERIDO", $"Escribe el número de radicado que dio el organismo (hasta {MaximoRadicado} caracteres).");
        // Desde ese día corre el plazo del organismo y la insistencia lo afirma: tiene que haber con qué probarlo.
        var soporte = form.Files.GetFile("soporte") ?? throw new ReglaException("SOPORTE_REQUERIDO", "Adjunta la constancia de la radicación (PDF, JPG o PNG).");
        return new DatosRadicacion(fecha, radicado, Enum.Parse<CanalRadicacionDp>(medio), soporte);
    }

    /// <param name="hechaEn">Cuándo se armó: antes de ese día no se pudo radicar.</param>
    /// <param name="que">«carta» o «insistencia».</param>
    public void ExigirFecha(DateTimeOffset hechaEn, DateOnly hoy, string que = "carta")
    {
        if (Fecha > hoy || Fecha < ColombiaTime.DayOf(hechaEn))
            throw new ReglaException("FECHA_INVALIDA", $"La fecha de radicación debe estar entre el día en que se armó la {que} y hoy.");
    }

    /// <summary>
    /// Guarda la constancia. Viaja al organismo con la insistencia, así que se mira cómo empieza el archivo y no solo su extensión. Un PDF
    /// cifrado sí entra: lo sube una persona de la empresa, no llega de afuera como en el buzón.
    /// </summary>
    public async Task<Guid> GuardarSoporteAsync(RegistroArchivos archivos, Guid tenantId, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(archivos);
        var inicio = new byte[1024];
        await using (var archivo = Soporte.OpenReadStream())
            inicio = inicio[..await archivo.ReadAtLeastAsync(inicio, inicio.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false)];
        var esOtraCosa = RegistroArchivos.TipoDe(Soporte) switch
        {
            "application/pdf" => FiltroAdjuntos.MotivoContenido(inicio) == "firma-no-pdf",
            "image/jpeg" or "image/png" => inicio.Length > 0 && !ImagenMembrete.EsImagen(inicio),
            _ => false,
        };
        if (esOtraCosa)
            throw new ReglaException("SOPORTE_INVALIDO", "La constancia no es un PDF, JPG o PNG, aunque su nombre lo diga. Ábrela, guárdala en uno de esos formatos y vuelve a adjuntarla.");
        // La extensión, el archivo vacío y el peso los revisa el registro.
        return await archivos.SubirAsync(tenantId, "radicacion_dp", Soporte, RegistroArchivos.Documentos, ct, actor.UsuarioId).ConfigureAwait(false);
    }

    public string PorDonde => Medio switch
    {
        CanalRadicacionDp.Portal => "en el portal del organismo",
        CanalRadicacionDp.Presencial => "en la ventanilla del organismo",
        _ => "por correo certificado",
    };
}

/// <summary>DP 2.0: lo que hace una persona con una carta que FLIT no pudo entregar: decir que la radicó, o descartarla.</summary>
public sealed class RadicacionCartas(ComparendosDb db, EstadosCarta estados, RegistroArchivos archivos, Auditoria auditoria, Reloj reloj)
{
    public const int MaximoMotivo = 200;

    /// <summary>La carta pasa a «Enviada» con la fecha en que se radicó, y desde ahí corre el plazo de todos sus comparendos.</summary>
    internal async Task RadicarAsync(Guid tenantId, Guid cartaId, DatosRadicacion d, Actor actor, CancellationToken ct)
    {
        var carta = await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cartaId && c.TenantId == tenantId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
        ExigirPorRadicar(carta);
        d.ExigirFecha(carta.CreadoEn, reloj.Hoy);
        var soporte = await d.GuardarSoporteAsync(archivos, tenantId, actor, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await estados.CambiarAsync(tenantId, cartaId, async x =>
        {
            // Con el candado puesto: dos personas no la radican dos veces.
            ExigirPorRadicar(x.Carta);
            // El canal queda con el medio que se usó de verdad: el organismo puede tener portal y recibirla en la ventanilla.
            (x.Carta.Canal, x.Carta.RadicadoOrganismo, x.Carta.SoporteRadicacionArchivoId, x.Carta.RadicadaPor) = (d.Medio, d.RadicadoOrganismo, soporte, actor.UsuarioId);
            foreach (var (dp, _) in x.Renglones)
                dp.RadicadoOrganismo = d.RadicadoOrganismo;
            await estados.EnviadaAsync(x, d.Fecha, TipoEventoTimeline.DpRadicado,
                $"Derecho de petición {x.Carta.Radicado} radicado {d.PorDonde} el {d.Fecha:yyyy-MM-dd} con el número {d.RadicadoOrganismo}{(x.Carta.Total > 1 ? $", en una carta con {x.Carta.Total} comparendos" : string.Empty)}.",
                actor, new { x.Carta.Radicado, d.RadicadoOrganismo, medio = d.Medio.ToString(), d.Fecha }, ct).ConfigureAwait(false);
        }, actor, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Deshace una radicación mal registrada (otra carta, otra fecha u otro número), mientras el organismo no haya contestado. La constancia
    /// anterior queda guardada y en la auditoría.
    /// </summary>
    internal Task AnularRadicacionAsync(Guid tenantId, Guid cartaId, string? motivo, Actor actor, CancellationToken ct)
    {
        motivo = ExigirMotivo(motivo, "Escribe por qué se anula la radicación");
        return estados.CambiarAsync(tenantId, cartaId, async x =>
        {
            if (!EstadosCarta.RadicadaAMano(x.Carta))
                throw ReglaException.Conflicto("RADICACION_NO_ANULABLE", "Solo se anula la radicación que registró una persona, mientras la carta esté enviada.");
            if (x.Renglones.Any(r => EstadosCarta.Contestado(r.Dp)))
                throw ReglaException.Conflicto("CARTA_CON_RESPUESTA", "Esta carta ya tiene una respuesta registrada. Si está mal, anula primero la respuesta.");
            if (await db.CartaDpInsistencias.AnyAsync(i => i.TenantId == tenantId && i.CartaId == cartaId && i.Estado != EstadoCartaDp.Descartada, ct).ConfigureAwait(false))
                throw ReglaException.Conflicto("CARTA_CON_INSISTENCIA", "Ya se insistió sobre esta carta con esa radicación: no se puede anular.");
            await ExigirSinCorreoDelOrganismoAsync(x, ct).ConfigureAwait(false);

            auditoria.Registrar(tenantId, "carta_dp", cartaId, "ANULAR_RADICACION",
                new CambioCampo("radicadoOrganismo", x.Carta.RadicadoOrganismo, null), new CambioCampo("fechaRadicacion", x.Carta.FechaRadicacion, null),
                new CambioCampo("soporteRadicacionArchivoId", x.Carta.SoporteRadicacionArchivoId, null), new CambioCampo("motivo", null, motivo));
            estados.RadicacionAnulada(x, motivo, actor);
        }, actor, ct, conSusFilas: true);
    }

    /// <summary>
    /// Suelta los comparendos de una carta que nunca llegó al organismo. La carta queda para consultarla; sus derechos de petición se
    /// borran, porque un comparendo solo admite uno.
    /// </summary>
    internal Task DescartarAsync(Guid tenantId, Guid cartaId, string? motivo, Actor actor, CancellationToken ct)
    {
        motivo = ExigirMotivo(motivo, "Escribe por qué se descarta");
        return estados.CambiarAsync(tenantId, cartaId, async x =>
        {
            if (x.Carta.Estado is not (EstadoCartaDp.EnvioFallido or EstadoCartaDp.PorRadicar))
                throw ReglaException.Conflicto("CARTA_NO_DESCARTABLE", "Solo se descarta una carta que no llegó al organismo: con el envío fallido o por radicar.");
            await EstadosCarta.ExigirSinCorreoEnColaAsync(db.Comunicaciones.Where(m => m.TenantId == tenantId && m.CartaId == cartaId), ct).ConfigureAwait(false);
            var recibidos = await ExigirSinCorreoDelOrganismoAsync(x, ct).ConfigureAwait(false);

            // Los avisos del servidor de correo (rebotes y acuses) se quedan con la carta: sus derechos de petición se borran.
            foreach (var m in recibidos)
                (m.CartaId, m.DerechoPeticionId, m.ComparendoId) = (cartaId, null, null);

            auditoria.Registrar(tenantId, "carta_dp", cartaId, "DESCARTAR",
                new CambioCampo("estado", x.Carta.Estado.ToString(), nameof(EstadoCartaDp.Descartada)), new CambioCampo("motivo", x.Carta.MotivoFallo, motivo),
                new CambioCampo("comparendos", string.Join(", ", x.Renglones.Select(r => r.Comparendo.Numero)), null));
            await estados.DescartadaAsync(x, motivo, actor, ct).ConfigureAwait(false);
        }, actor, ct);
    }

    /// <summary>Por qué se descarta o se anula, sin espacios de más. Vale para la carta y para la insistencia.</summary>
    internal static string ExigirMotivo(string? motivo, string pregunta) => motivo?.Trim() is { Length: > 0 and <= MaximoMotivo } limpio ? limpio
        : throw new ReglaException("MOTIVO_REQUERIDO", $"{pregunta} (hasta {MaximoMotivo} caracteres).");

    /// <summary>Si el organismo escribió sobre la carta, la recibió. Devuelve los avisos del servidor de correo, que no prueban nada.</summary>
    private async Task<List<CorreoEntrante>> ExigirSinCorreoDelOrganismoAsync(CartaAbierta x, CancellationToken ct)
    {
        var suyos = x.Renglones.Select(r => r.Dp.Id).ToList();
        var recibidos = await db.CorreosEntrantes.Where(m => m.CartaId == x.Carta.Id || (m.DerechoPeticionId != null && suyos.Contains(m.DerechoPeticionId.Value))).ToListAsync(ct).ConfigureAwait(false);
        return recibidos.All(m => m.Clasificacion == ClasificacionCorreo.AcuseEntrega) ? recibidos
            : throw ReglaException.Conflicto("CARTA_CON_RESPUESTA", "Hay un correo del organismo asociado a esta carta: puede que sí la haya recibido. Si no es de esta carta, quítale la asociación y vuelve a intentarlo.");
    }

    private static void ExigirPorRadicar(CartaDp carta)
    {
        if (carta.Estado != EstadoCartaDp.PorRadicar)
            throw ReglaException.Conflicto("CARTA_NO_RADICABLE", carta.Estado == EstadoCartaDp.Enviada ? "Esta carta ya está radicada." : "Solo se registra la radicación de una carta que está por radicar.");
    }
}

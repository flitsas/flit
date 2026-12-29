using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

internal sealed record RenglonAbierto(DerechoPeticion Dp, Comparendo Comparendo);

/// <summary>Una carta con sus renglones y comparendos, para cambiarlos juntos.</summary>
internal sealed record CartaAbierta(CartaDp Carta, IReadOnlyList<RenglonAbierto> Renglones);

/// <summary>Lo que se anota cuando una carta o una insistencia falla por sus correos (y no al armarla), por si el rebote no era suyo.</summary>
/// <param name="Correos">Los de ese intento.</param>
/// <param name="EnviadaEn">Vacío, como las fechas, si nunca alcanzó a estar «Enviada».</param>
internal sealed record FalloDeCorreo(IReadOnlyList<Guid>? Correos, DateTimeOffset? EnviadaEn = null, DateOnly? FechaRadicacion = null, DateOnly? FechaLimite = null);

/// <summary>Desde cuándo la tenía el organismo, al volver a como estaba.</summary>
internal sealed record EnvioAnterior(DateTimeOffset EnviadaEn, DateOnly Fecha, DateOnly? FechaLimite);

/// <summary>
/// DP 2.0: el único sitio donde una carta cambia de estado. Mueve en el mismo guardado la carta, sus derechos de petición y sus
/// comparendos, y escribe en los dos lados lo que está repetido. No guarda: guarda quien llama.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>En preparación o enviando: el derecho de petición va «Enviando». El comparendo ya cuenta como con DP solo si sale por correo.</item>
/// <item>Por radicar: el comparendo todavía no cuenta (sus alertas de vencimiento siguen).</item>
/// <item>Enviada: cuenta, y desde ese día corre el plazo.</item>
/// <item>Envío fallido: queda como estaba; se reintenta o se descarta.</item>
/// <item>Descartada: sus derechos de petición se borran y los comparendos quedan libres.</item>
/// </list>
/// </remarks>
public sealed class EstadosCarta(ComparendosDb db, Timeline timeline, CalendarioService calendario, Reloj reloj)
{
    /// <summary>Días hábiles que tiene el organismo para contestar una carta con argumentos.</summary>
    public const int PlazoHabiles = 15;

    /// <summary>
    /// Cuánto antes del envío puede venir fechado su propio rebote. El envío se anota cuando el servidor termina de contestar, y el buzón
    /// fecha sin fracciones de segundo: un rechazo inmediato queda «antes» de lo que rechaza.
    /// </summary>
    internal static readonly TimeSpan MargenRebote = TimeSpan.FromMinutes(2);

    /// <summary>La carta, bloqueada hasta que termine la transacción de quien llama. Vacío si no es de esa empresa.</summary>
    /// <param name="conSusFilas">También bloquea sus comparendos y derechos de petición: compite con quien confirma o anula respuestas de a una.</param>
    internal async Task<CartaAbierta?> AbrirAsync(Guid tenantId, Guid cartaId, CancellationToken ct, bool conSusFilas = false)
    {
        var carta = (await db.CartasDp.FromSqlInterpolated($"SELECT * FROM comparendos.carta_dp WHERE id = {cartaId} AND tenant_id = {tenantId} FOR UPDATE").ToListAsync(ct).ConfigureAwait(false)).SingleOrDefault();
        if (carta is null)
            return null;
        if (conSusFilas)
        {
            await db.Database.SqlQuery<Guid>($"""
                SELECT c.id AS "Value" FROM comparendos.comparendo c
                JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id
                WHERE d.carta_id = {cartaId} AND d.tenant_id = {tenantId} AND c.tenant_id = {tenantId}
                ORDER BY c.id FOR UPDATE OF c, d
                """).ToListAsync(ct).ConfigureAwait(false);
        }

        var renglones = await (from d in db.DerechosPeticion
                               join c in db.Comparendos on d.ComparendoId equals c.Id
                               where d.TenantId == tenantId && d.CartaId == cartaId && c.TenantId == tenantId
                               orderby d.Orden
                               select new { d, c }).ToListAsync(ct).ConfigureAwait(false);
        return new CartaAbierta(carta, [.. renglones.Select(x => new RenglonAbierto(x.d, x.c))]);
    }

    /// <summary>Abre la carta con candado, hace el cambio y guarda, todo junto.</summary>
    internal Task CambiarAsync(Guid tenantId, Guid cartaId, Func<CartaAbierta, Task> cambio, Actor actor, CancellationToken ct, bool conSusFilas = false) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var x = await AbrirAsync(tenantId, cartaId, ct, conSusFilas).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
            await cambio(x).ConfigureAwait(false);
            (x.Carta.ActualizadoEn, x.Carta.ActualizadoPor) = (reloj.Ahora, actor.UsuarioId);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        });

    /// <summary>
    /// Falló con el organismo, pero puede quedar una copia en cola, o uno que alguien acaba de reintentar en el Centro de Mensajes: si
    /// además se reintenta la carta salen los dos, y si se descarta sale el de una carta que ya no existe. Con la carta bloqueada.
    /// </summary>
    internal static async Task ExigirSinCorreoEnColaAsync(IQueryable<ComunicacionSaliente> suyos, CancellationToken ct, string de = "esta carta")
    {
        if (await suyos.AnyAsync(m => m.Estado == EstadoComunicacion.Pendiente, ct).ConfigureAwait(false))
            throw ReglaException.Conflicto("CORREO_EN_COLA", $"Todavía hay un correo de {de} por salir. Espera unos minutos y vuelve a intentarlo.");
    }

    /// <summary>
    /// Mientras se armaba, alguien la reintentó con otros datos o a otro lado: lo que se armó ya no es lo que hay que enviar. Los buzones se
    /// miran aparte porque el documento solo nombra el primero.
    /// </summary>
    internal static bool Cambio(EnvioCartaDp armada, EnvioCartaDp ahora) =>
        armada.DatosDocumento != ahora.DatosDocumento || armada.Canal != ahora.Canal
        || !armada.CorreosDestino.SequenceEqual(ahora.CorreosDestino) || !armada.CorreosCopia.SequenceEqual(ahora.CorreosCopia);

    /// <summary>Queda en la cola del trabajo de fondo que arma el PDF.</summary>
    /// <param name="tomadaEn">Con valor = la arma ya quien llama: la cola solo la retoma si no termina.</param>
    internal static void EnPreparacion(CartaAbierta x, DateTimeOffset? tomadaEn = null)
    {
        (x.Carta.Intentos, x.Carta.TomadaEn, x.Carta.MotivoFallo) = ((short)(tomadaEn is null ? 0 : 1), tomadaEn, null);
        Mover(x, EstadoCartaDp.EnPreparacion);
    }

    /// <param name="correos">Los de este intento: los de intentos anteriores ya no deciden nada.</param>
    internal static void Enviando(CartaAbierta x, IReadOnlyList<Guid> correos)
    {
        foreach (var (dp, _) in x.Renglones)
            (dp.ComunicacionIds, dp.ComunicacionId) = ([.. correos], correos[0]);
        x.Carta.MotivoFallo = null;
        Mover(x, EstadoCartaDp.Enviando);
    }

    /// <summary>El documento está listo; falta que una persona lo radique por fuera.</summary>
    internal void PorRadicar(CartaAbierta x)
    {
        x.Carta.MotivoFallo = null;
        Mover(x, EstadoCartaDp.PorRadicar);
        Contar(x, TipoEventoTimeline.DpPorRadicar, $"El derecho de petición {x.Carta.Radicado} está listo para radicar en el portal del organismo.", Actor.Sistema, null);
    }

    /// <summary>El organismo la tiene desde <paramref name="fecha"/>. Abrir la carta con sus filas: puede quedar alguno favorable por confirmar.</summary>
    /// <param name="antes">Solo si ya había estado enviada: conserva su hora y su plazo.</param>
    /// <param name="salio">Cuándo le llegó por correo: puede anotarse más tarde, incluso otro día.</param>
    internal async Task EnviadaAsync(CartaAbierta x, DateOnly fecha, TipoEventoTimeline evento, string descripcion, Actor actor, object? datos, CancellationToken ct, EnvioAnterior? antes = null, DateTimeOffset? salio = null)
    {
        var limite = antes?.FechaLimite ?? await LimiteAsync(x.Carta, fecha, ct).ConfigureAwait(false);
        (x.Carta.EnviadaEn, x.Carta.MotivoFallo) = (antes?.EnviadaEn ?? salio ?? reloj.Ahora, null);
        (x.Carta.FechaRadicacion, x.Carta.FechaLimiteRespuestaOt) = (fecha, limite);
        foreach (var (dp, c) in x.Renglones)
        {
            (dp.FechaRadicacion, dp.FechaLimiteRespuestaOt) = (fecha, limite);
            if (c.EstadoGestion == EstadoGestion.SinGestion)
                c.EstadoGestion = EstadoGestion.DpEnviado;
        }

        Mover(x, EstadoCartaDp.Enviada);
        Contar(x, evento, descripcion, actor, datos, salio);
        // La consulta solo marca los que ya están enviados: nadie miró los que dejaron de aparecer antes de que la carta quedara así.
        foreach (var (dp, c) in x.Renglones.Where(r => !r.Comparendo.Activo))
            await RetomarDesaparicionAsync(c, dp, fecha, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Si ya no aparece en ninguna fuente, la regla automática lo habría dejado favorable por confirmar: se retoma desde cero. Si dejó de
    /// aparecer antes de que el organismo recibiera la carta no fue por ella, y queda como está (<see cref="MotivoSinPlazo.DejoDeAparecer"/>).
    /// </summary>
    /// <param name="recibida">Desde cuándo la tiene el organismo.</param>
    internal async Task RetomarDesaparicionAsync(Comparendo c, DerechoPeticion dp, DateOnly? recibida, CancellationToken ct)
    {
        // FOR SHARE (JULES): si la reconciliación lo está marcando presente, se espera a que termine y se lee lo nuevo.
        var fuentes = await db.ComparendoFuentes.FromSqlInterpolated($"SELECT * FROM comparendos.comparendo_fuente WHERE comparendo_id = {c.Id} AND tenant_id = {c.TenantId} FOR SHARE")
            .AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        if (fuentes.Count == 0 || fuentes.Exists(f => f.Presente))
            return;
        // Cuando la última fuente dejó de traerlo, en hora de Colombia.
        var salio = (fuentes.Max(f => f.AusenteDesde) ?? c.InactivadoEn) is { } instante ? ColombiaTime.DayOf(instante) : (DateOnly?)null;
        if (salio < recibida || RespuestaAutomaticaDp.ImpideFavorable(c, await db.Pagos.AnyAsync(p => p.ComparendoId == c.Id, ct).ConfigureAwait(false)))
            return;
        RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, reloj.Hoy, reloj.Ahora, timeline, salio);
    }

    /// <summary>Hasta cuándo tiene el organismo para contestar lo que recibió ese día. Las cartas de una tipología a mano conservan su plazo.</summary>
    internal async Task<DateOnly> LimiteAsync(CartaDp carta, DateOnly fecha, CancellationToken ct)
    {
        var plazo = carta.TipologiaId is { } t
            ? await db.Tipologias.Where(y => y.Id == t).Select(y => y.PlazoRespuestaOtDiasHabiles).FirstAsync(ct).ConfigureAwait(false) : PlazoHabiles;
        return (await calendario.ActualAsync(ct).ConfigureAwait(false)).SumarHabiles(fecha, plazo);
    }

    private const string SinRemedio = " y ármala de nuevo";

    /// <summary>Volver a enviarla puede servir: falló por algo pasajero o que se corrige por fuera, y guarda con qué hacerlo.</summary>
    internal static bool Reintentable(CartaDp carta) => (carta.TipologiaId is not null || carta.DatosDocumento is not null) && ReintentoPuedeServir(carta);

    /// <summary>Lo mismo para una insistencia.</summary>
    internal static bool ReintentoPuedeServir(EnvioCartaDp envio) =>
        envio.Estado == EstadoCartaDp.EnvioFallido && envio.MotivoFallo?.EndsWith(SinRemedio, StringComparison.Ordinal) != true;

    /// <summary>El motivo como se guarda. El final se conserva aunque no quepa todo: es lo que dice si se puede reintentar.</summary>
    /// <param name="que">«carta» o «insistencia»: lo que hay que descartar cuando reintentar no sirve.</param>
    internal static string Motivo(string motivo, bool reintentable, string que)
    {
        var final = reintentable ? string.Empty : $". Descarta esta {que}{SinRemedio}";
        return (motivo.Length + final.Length > 500 ? motivo[..(500 - final.Length)] : motivo) + final;
    }

    /// <param name="motivo">En palabras para el usuario, sin punto final.</param>
    /// <param name="reintentable">Falso = fallaría igual: hay que corregir la causa, descartar la carta y armarla de nuevo.</param>
    /// <param name="fallo">Solo si falló por sus correos.</param>
    internal void EnvioFallido(CartaAbierta x, string motivo, bool reintentable = true, FalloDeCorreo? fallo = null)
    {
        motivo = Motivo(motivo, reintentable, "carta");
        x.Carta.MotivoFallo = motivo;
        Mover(x, EstadoCartaDp.EnvioFallido);
        Contar(x, TipoEventoTimeline.DpEnvioFallido, $"No se pudo enviar el derecho de petición {x.Carta.Radicado}: {motivo}.{(reintentable ? " Se puede reintentar con el mismo radicado." : string.Empty)}", Actor.Sistema, fallo);
    }

    /// <summary>El motivo cuando ningún buzón la recibió y no fue por lo mismo en todos.</summary>
    internal const string RebotoONoSalio = "rebotó o no se pudo enviar";

    /// <summary>Ese correo ya no le va a llegar a su buzón. Uno en cola todavía puede.</summary>
    internal static bool NoLlego(EstadoComunicacion estado) => estado is EstadoComunicacion.Fallido or EstadoComunicacion.Rebotado;

    /// <summary>
    /// El correo con que salió la carta no le llegó al organismo: queda con el envío fallido, para reintentarla o descartarla. Devuelve la
    /// carta, o vacío (y no toca nada) si salió por otro medio, ya no espera respuesta, el organismo contestó o se volvió a enviar después.
    /// </summary>
    internal async Task<CartaAbierta?> RebotadaAsync(Guid tenantId, Guid cartaId, string destinatario, string motivo, DateTimeOffset recibidoEn, CancellationToken ct)
    {
        var x = await AbrirAsync(tenantId, cartaId, ct, conSusFilas: true).ConfigureAwait(false);
        if (x is not { Carta: { Estado: EstadoCartaDp.Enviada, Canal: CanalRadicacionDp.Correo } } || x.Renglones.All(r => r.Dp.RespuestaOrigen is not null)
            // El PDF queda aunque el comparendo haya desaparecido después: el organismo contestó, así que la recibió.
            || x.Renglones.Any(r => Contestado(r.Dp))
            // Se insiste cuando ya venció el plazo: un rebote que llega después no es el de la carta, y la insistencia afirma que se radicó.
            || await db.CartaDpInsistencias.AnyAsync(i => i.TenantId == tenantId && i.CartaId == cartaId && i.Estado != EstadoCartaDp.Descartada, ct).ConfigureAwait(false))
            return null;
        // Todos sus comparendos guardan los correos del último intento.
        if (await SalioDespuesAsync(tenantId, x.Renglones[0].Dp.ComunicacionIds, x.Carta.CorreosDestino, recibidoEn, ct).ConfigureAwait(false))
            return null;

        var fallo = new FalloDeCorreo(x.Renglones[0].Dp.ComunicacionIds, x.Carta.EnviadaEn, x.Carta.FechaRadicacion, x.Carta.FechaLimiteRespuestaOt);
        x.Carta.ActualizadoEn = reloj.Ahora;
        SinFechas(x);
        EnvioFallido(x, $"el correo no le llegó al organismo ({destinatario}): {motivo}. Revisa su correo de radicación", fallo: fallo);
        return x;
    }

    /// <summary>
    /// El rebote que la hizo fallar no era suyo, y uno de sus correos al organismo vuelve a estar «Enviado»: queda enviada desde el día que
    /// tenía. Falso (y no toca nada) si alguien ya la reintentó o la descartó.
    /// </summary>
    /// <param name="correos">Los que volvieron a «Enviado».</param>
    internal async Task<bool> NoRebotoAsync(Guid tenantId, Guid cartaId, IReadOnlyCollection<Guid> correos, CancellationToken ct)
    {
        var x = await AbrirAsync(tenantId, cartaId, ct, conSusFilas: true).ConfigureAwait(false);
        if (x is not { Carta.Estado: EstadoCartaDp.EnvioFallido, Renglones: [var primero, ..] }
            || await AntesDeFallarAsync(primero.Dp, TipoEventoTimeline.DpEnvioFallido, primero.Dp.ComunicacionIds, x.Carta.CorreosDestino, correos, ct).ConfigureAwait(false) is not { } antes)
            return false;
        x.Carta.ActualizadoEn = reloj.Ahora;
        await EnviadaAsync(x, antes.Fecha, TipoEventoTimeline.DpEnviado, $"El rebote no era del derecho de petición {x.Carta.Radicado}: vuelve a estar enviado, desde el {antes.Fecha:yyyy-MM-dd}.",
            Actor.Sistema, new { x.Carta.Radicado }, ct, antes).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Desde cuándo la tenía el organismo cuando falló. Vacío si falló por otra cosa, si desde entonces hubo otro intento o si ninguno de esos
    /// correos era para él.
    /// </summary>
    /// <param name="fallo">El evento con que se cuenta que falló.</param>
    /// <param name="ultimoIntento">Los correos con que salió la última vez.</param>
    internal async Task<EnvioAnterior?> AntesDeFallarAsync(DerechoPeticion dp, TipoEventoTimeline fallo, IReadOnlyCollection<Guid> ultimoIntento, IEnumerable<string> buzones, IReadOnlyCollection<Guid> correos, CancellationToken ct)
    {
        // Un reintento que falla al armarse deja su propio evento, sin correos.
        if (await timeline.UltimosDatosAsync<FalloDeCorreo>(dp, fallo, ct).ConfigureAwait(false) is not { Correos: { } suyos } f || !ultimoIntento.ToHashSet().SetEquals(suyos))
            return null;
        var devueltos = await db.Comunicaciones.AsNoTracking()
            .Where(m => m.TenantId == dp.TenantId && ultimoIntento.Contains(m.Id) && correos.Contains(m.Id) && m.Estado == EstadoComunicacion.Enviado)
            .Select(m => new { m.Destinatarios, Salio = m.EnviadoEn ?? m.CreadoEn }).ToListAsync(ct).ConfigureAwait(false);
        var alOrganismo = devueltos.Where(m => VaA(m.Destinatarios, buzones)).ToList();
        if (alOrganismo.Count == 0)
            return null;
        var salio = alOrganismo.Min(m => m.Salio);
        return new EnvioAnterior(f.EnviadaEn ?? salio, f.FechaRadicacion ?? ColombiaTime.DayOf(salio), f.FechaLimite);
    }

    private static bool VaA(string destinatarios, IEnumerable<string> buzones)
    {
        var suyos = buzones.Select(b => b.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ServicioCorreo.Para(destinatarios).Any(b => suyos.Contains(b.Trim()));
    }

    /// <summary>
    /// Después de ese rebote salió otro correo para un buzón del organismo, y hasta donde se sabe le llegó: el rebote es de un envío anterior.
    /// Las copias no cuentan, ni los buzones que tampoco lo recibieron: cada uno sale a su hora, y alguno sale después del rebote de otro.
    /// </summary>
    /// <param name="correos">Los del último intento.</param>
    /// <param name="buzones">Los del organismo.</param>
    internal async Task<bool> SalioDespuesAsync(Guid tenantId, IReadOnlyCollection<Guid> correos, IEnumerable<string> buzones, DateTimeOffset rebote, CancellationToken ct)
    {
        var desde = rebote + MargenRebote;
        var posteriores = await db.Comunicaciones.AsNoTracking()
            .Where(m => m.TenantId == tenantId && correos.Contains(m.Id) && m.Estado != EstadoComunicacion.Rebotado && m.Estado != EstadoComunicacion.Fallido && (m.EnviadoEn ?? m.CreadoEn) > desde)
            .Select(m => m.Destinatarios).ToListAsync(ct).ConfigureAwait(false);
        return posteriores.Exists(d => VaA(d, buzones));
    }

    /// <summary>Lo que registró una persona no era de esta carta: vuelve a estar por radicar, con el mismo documento.</summary>
    internal void RadicacionAnulada(CartaAbierta x, string motivo, Actor actor)
    {
        var numero = x.Carta.RadicadoOrganismo;
        SinFechas(x);
        (x.Carta.RadicadoOrganismo, x.Carta.SoporteRadicacionArchivoId, x.Carta.RadicadaPor) = (null, null, null);
        foreach (var (dp, _) in x.Renglones)
            dp.RadicadoOrganismo = null;
        Mover(x, EstadoCartaDp.PorRadicar);
        Contar(x, TipoEventoTimeline.DpPorRadicar, $"Se anuló la radicación {numero} del derecho de petición {x.Carta.Radicado}: {motivo}. Vuelve a estar por radicar.", actor, new { x.Carta.Radicado, radicadoAnulado = numero, motivo });
    }

    /// <summary>La radicó una persona por fuera de FLIT, así que pudo equivocarse al registrarla.</summary>
    internal static bool RadicadaAMano(EnvioCartaDp envio) => envio is { Estado: EstadoCartaDp.Enviada, SoporteRadicacionArchivoId: not null };

    /// <summary>Lo registró una persona, o llegó con su documento: el organismo sí contestó.</summary>
    internal static bool Contestado(DerechoPeticion dp) => dp.RespuestaOrigen == OrigenRespuestaOt.Operador || dp.RespuestaArchivoId is not null;

    /// <summary>Todavía no le ha llegado al organismo: no corre ningún plazo ni cuenta lo que haya pasado mientras se creía enviada.</summary>
    private static void SinFechas(CartaAbierta x)
    {
        (x.Carta.EnviadaEn, x.Carta.FechaRadicacion, x.Carta.FechaLimiteRespuestaOt) = (null, null, null);
        foreach (var (dp, c) in x.Renglones)
        {
            // El que dejó de aparecer no fue por esta carta: el organismo nunca la tuvo.
            (dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaFecha, dp.RespuestaRegistradaEn) = (null, null, null, null);
            (dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo) = (null, null, null);
            (dp.FechaRadicacion, dp.FechaLimiteRespuestaOt) = (null, null);
            c.EstadoGestion = EstadoGestion.SinGestion;
        }
    }

    /// <summary>Nunca llegó al organismo: sus comparendos pueden ir en otra carta.</summary>
    internal async Task DescartadaAsync(CartaAbierta x, string motivo, Actor actor, CancellationToken ct)
    {
        (x.Carta.Estado, x.Carta.MotivoFallo) = (EstadoCartaDp.Descartada, motivo);
        // Pudo tener insistencias, ya descartadas. Conservan su total, su PDF y su motivo, pero sus renglones señalan lo que aquí se borra.
        var suyos = x.Renglones.Select(r => r.Dp.Id).ToList();
        db.CartaDpInsistenciaItems.RemoveRange(await db.CartaDpInsistenciaItems.Where(i => suyos.Contains(i.DerechoPeticionId)).ToListAsync(ct).ConfigureAwait(false));
        foreach (var (dp, c) in x.Renglones)
        {
            timeline.Agregar(c, TipoEventoTimeline.DpDescartado, $"Se descartó la carta {x.Carta.Radicado}, que no llegó al organismo: {motivo}. El comparendo puede ir en otra carta.",
                actor, new { x.Carta.Radicado, motivo }, "carta_dp", x.Carta.Id);
            c.TieneDp = false;
            if (c.EstadoGestion == EstadoGestion.DpEnviado)
                c.EstadoGestion = EstadoGestion.SinGestion;
            db.DerechosPeticion.Remove(dp);
        }
    }

    private static void Mover(CartaAbierta x, EstadoCartaDp estado)
    {
        x.Carta.Estado = estado;
        foreach (var (dp, c) in x.Renglones)
        {
            (dp.Estado, c.TieneDp) = estado switch
            {
                EstadoCartaDp.EnPreparacion or EstadoCartaDp.Enviando => (EstadoDp.Enviando, x.Carta.Canal == CanalRadicacionDp.Correo),
                EstadoCartaDp.PorRadicar => (EstadoDp.PorRadicar, false),
                EstadoCartaDp.Enviada => (EstadoDp.Enviado, true),
                EstadoCartaDp.EnvioFallido => (EstadoDp.EnvioFallido, c.TieneDp),
                _ => throw new InvalidOperationException($"Una carta no pasa a {estado} por aquí."),
            };
        }
    }

    private void Contar(CartaAbierta x, TipoEventoTimeline evento, string descripcion, Actor actor, object? datos, DateTimeOffset? cuando = null)
    {
        foreach (var (dp, c) in x.Renglones)
            timeline.Agregar(c, evento, descripcion, actor, datos, "derecho_peticion", dp.Id, cuando);
    }
}

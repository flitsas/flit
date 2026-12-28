using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <param name="Recibida">Cuándo recibió el organismo la carta.</param>
internal sealed record RenglonInsistencia(DerechoPeticion Dp, Comparendo Comparendo, CartaDpInsistenciaItem Item, DateOnly? Recibida)
{
    public bool Espera => LecturaCartas.EsperaRespuesta(Dp);

    /// <summary>Todavía hay por qué insistir.</summary>
    public bool Va => Espera && LecturaCartas.SinPlazo(Comparendo, Recibida) is null;
}

/// <summary>Una insistencia con su carta y los comparendos por los que insiste, con el candado de la carta puesto.</summary>
internal sealed record InsistenciaAbierta(CartaDp Carta, CartaDpInsistencia Insistencia, List<RenglonInsistencia> Renglones)
{
    public DatosInsistencia Datos
    {
        get => DatosCongelados.Leer<DatosInsistencia>(Insistencia.DatosDocumento!);
        set => Insistencia.DatosDocumento = DatosCongelados.AJson(value);
    }
}

/// <summary>
/// DP 2.0 (pieza S1.6): el único sitio donde una insistencia cambia de estado. La carta no cambia: conserva sus fechas y sigue «Enviada».
/// Los comparendos por los que se insistió toman el plazo nuevo cuando la insistencia le llega al organismo, y vuelven al que tenían si
/// rebota. No guarda: guarda quien llama.
/// </summary>
/// <remarks>
/// La respuesta sin fondo se queda en el derecho de petición: ese comparendo ya esperaba otra. Así, si el correo rebota o alguien la anula,
/// no hay nada que devolver.
/// </remarks>
public sealed class EstadosInsistencia(ComparendosDb db, EstadosCarta cartas, LecturaCartas lectura, Timeline timeline, Reloj reloj)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Los correos con que salió la última vez. Los de intentos anteriores ya no deciden nada.</summary>
    internal static IReadOnlyList<Guid> Correos(CartaDpInsistencia insistencia) => insistencia.DatosDocumento is { } datos ? DatosCongelados.Leer<DatosInsistencia>(datos).Correos : [];

    /// <summary>Abre la carta con candado, luego sus comparendos, y hace el cambio en una de sus insistencias.</summary>
    internal Task CambiarAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, Func<InsistenciaAbierta, Task> cambio, Actor actor, CancellationToken ct) =>
        cartas.CambiarAsync(tenantId, cartaId, async carta =>
        {
            var x = await DeAsync(carta, insistenciaId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La insistencia");
            await cambio(x).ConfigureAwait(false);
            (x.Insistencia.ActualizadoEn, x.Insistencia.ActualizadoPor) = (reloj.Ahora, actor.UsuarioId);
        }, actor, ct, conSusFilas: true);

    private async Task<InsistenciaAbierta?> AbrirAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, CancellationToken ct) =>
        await cartas.AbrirAsync(tenantId, cartaId, ct, conSusFilas: true).ConfigureAwait(false) is { } carta ? await DeAsync(carta, insistenciaId, ct).ConfigureAwait(false) : null;

    private async Task<InsistenciaAbierta?> DeAsync(CartaAbierta x, Guid insistenciaId, CancellationToken ct)
    {
        var insistencia = await db.CartaDpInsistencias.FirstOrDefaultAsync(i => i.Id == insistenciaId && i.CartaId == x.Carta.Id && i.TenantId == x.Carta.TenantId, ct).ConfigureAwait(false);
        if (insistencia is null)
            return null;
        var items = await db.CartaDpInsistenciaItems.Where(i => i.InsistenciaId == insistenciaId).ToDictionaryAsync(i => i.DerechoPeticionId, ct).ConfigureAwait(false);
        return new InsistenciaAbierta(x.Carta, insistencia, [.. x.Renglones.Where(r => items.ContainsKey(r.Dp.Id)).Select(r => new RenglonInsistencia(r.Dp, r.Comparendo, items[r.Dp.Id], x.Carta.FechaRadicacion))]);
    }

    /// <summary>Queda en la cola del trabajo de fondo que arma el PDF. Los correos de antes ya no son los suyos: ninguno puede volver a salir.</summary>
    /// <param name="tomadaEn">Con valor = la arma ya quien llama: la cola solo la retoma si no termina.</param>
    internal static void EnPreparacion(InsistenciaAbierta x, DateTimeOffset? tomadaEn = null)
    {
        var i = x.Insistencia;
        x.Datos = x.Datos with { Correos = [] };
        (i.Estado, i.Intentos, i.TomadaEn, i.MotivoFallo) = (EstadoCartaDp.EnPreparacion, 0, tomadaEn, null);
    }

    /// <summary>
    /// Saca los comparendos que el organismo contestó, se pagaron o se inactivaron después de armarla, y revisa cuáles contestó sin resolver y si avisó que está en estudio.
    /// Falso = el documento ya no sirve y hay que hacerlo otra vez. Llamar solo si queda alguno por el que insistir.
    /// </summary>
    internal async Task<bool> PonerAlDiaAsync(InsistenciaAbierta x, CancellationToken ct)
    {
        var dps = x.Renglones.Select(r => r.Dp).ToList();
        var enEstudio = await EnEstudioAsync(db, x.Carta.TenantId, x.Carta.Id, dps, ct).ConfigureAwait(false);
        var cierta = x.Renglones.TrueForAll(r => r.Va) && SigueCierta(x.Insistencia, dps, enEstudio);
        foreach (var r in x.Renglones.Where(r => !r.Va).ToList())
        {
            db.CartaDpInsistenciaItems.Remove(r.Item);
            x.Renglones.Remove(r);
        }

        foreach (var r in x.Renglones)
            r.Item.RespuestaAnterior = RespuestaAnterior(r.Dp);
        if (cierta)
            return true;
        var (datos, siguen) = (x.Datos, x.Renglones.Select(r => r.Comparendo.Id).ToHashSet());
        x.Datos = datos with { Carta = datos.Carta with { Renglones = [.. datos.Carta.Renglones.Where(r => siguen.Contains(r.ComparendoId))] }, SinFondo = SinFondo(x.Renglones.Select(r => r.Dp)), EnEstudio = enEstudio };
        (x.Insistencia.Total, x.Insistencia.DocumentoArchivoId) = (siguen.Count, null);
        return false;
    }

    /// <summary>
    /// Desde que se armó, el organismo no ha contestado por ninguno de sus comparendos, ni resolviendo ni sin resolver, ni avisó por primera
    /// vez que está en estudio: el escrito dice que no informó una prórroga.
    /// </summary>
    /// <param name="enEstudio">El de hoy (<see cref="EnEstudioAsync"/>).</param>
    internal static bool SigueCierta(CartaDpInsistencia i, IReadOnlyCollection<DerechoPeticion> suyos, DateOnly? enEstudio)
    {
        var datos = DatosCongelados.Leer<DatosInsistencia>(i.DatosDocumento!);
        return suyos.All(LecturaCartas.EsperaRespuesta) && SinFondo(suyos).ToHashSet().SetEquals(datos.SinFondo) && (enEstudio is null || datos.EnEstudio is not null);
    }

    /// <summary>
    /// Cuándo escribió por última vez el organismo que la petición está en estudio o que amplió el plazo, sobre toda la carta, una de sus
    /// insistencias o alguno de estos comparendos. Vacío = no lo ha dicho.
    /// </summary>
    internal static async Task<DateOnly?> EnEstudioAsync(ComparendosDb db, Guid tenantId, Guid cartaId, IEnumerable<DerechoPeticion> suyos, CancellationToken ct)
    {
        var dps = suyos.Select(d => d.Id).ToList();
        var recibido = await db.CorreosEntrantes
            .Where(m => m.TenantId == tenantId && m.Clasificacion == ClasificacionCorreo.EnEstudio && (m.DerechoPeticionId == null ? m.CartaId == cartaId : dps.Contains(m.DerechoPeticionId.Value)))
            .MaxAsync(m => (DateTimeOffset?)m.RecibidoEn, ct).ConfigureAwait(false);
        return recibido is { } r ? ColombiaTime.DayOf(r) : null;
    }

    /// <summary>
    /// Por qué un correo suyo ya no puede salir; null = puede. Entre que se arma y sale pasan minutos (los reintentos) o días (el Centro de
    /// Mensajes), y el escrito afirma que el organismo no ha contestado. Deja la carta bloqueada: va dentro de una transacción.
    /// </summary>
    internal async Task<ReglaException?> ImpedimentoAsync(Guid tenantId, Guid insistenciaId, Guid correo, CancellationToken ct)
    {
        var cartaId = await db.CartaDpInsistencias.AsNoTracking().Where(i => i.Id == insistenciaId && i.TenantId == tenantId).Select(i => i.CartaId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (await AbrirAsync(tenantId, cartaId, insistenciaId, ct).ConfigureAwait(false) is not { Insistencia: var i } x)
            return ReglaException.NoEncontrado("La insistencia");
        if (i.Estado == EstadoCartaDp.Descartada)
            return ReglaException.Conflicto("INSISTENCIA_DESCARTADA", "La insistencia de este correo se descartó: ya no se puede enviar al organismo.");
        if (!Correos(i).Contains(correo) || i.Estado == EstadoCartaDp.EnPreparacion || i.Canal != CanalRadicacionDp.Correo)
            return ReglaException.Conflicto("CORREO_REEMPLAZADO", $"La insistencia {i.Radicado} se volvió a enviar después de este correo. Mira en qué va desde la ficha de su carta.");
        if (await HayOtraDespuesAsync(i, ct).ConfigureAwait(false))
            return ReglaException.Conflicto("CORREO_REEMPLAZADO", $"Después de la insistencia {i.Radicado} se armó otra. Mira en qué va desde la ficha de su carta.");
        var dps = x.Renglones.Select(r => r.Dp).ToList();
        if (!SigueCierta(i, dps, enEstudio: null))
            return ReglaException.Conflicto("INSISTENCIA_CAMBIO", $"Después de armar la insistencia {i.Radicado} cambió la situación de alguno de sus comparendos, y lo que dice este correo ya no es cierto. {QueHacer(x)}");
        if (x.Renglones.Where(r => !r.Va).ToList() is { Count: > 0 } fuera)
            return ReglaException.Conflicto("INSISTENCIA_CAMBIO", $"{(fuera.Count == 1 ? $"El comparendo {fuera[0].Comparendo.Numero}" : $"{fuera.Count} comparendos")} de la insistencia {i.Radicado} {PreparadorInsistencia.PorQueNoVan([.. fuera.Select(r => LecturaCartas.SinPlazo(r.Comparendo, r.Recibida)!.Value)])}, y este correo todavía insiste por {(fuera.Count == 1 ? "él" : "ellos")}. {QueHacer(x)}");
        if (!SigueCierta(i, dps, await EnEstudioAsync(db, tenantId, cartaId, dps, ct).ConfigureAwait(false)))
            return ReglaException.Conflicto("INSISTENCIA_CAMBIO", $"Después de armar la insistencia {i.Radicado}, el organismo escribió que está en estudio o que amplió el plazo, y este correo dice que no. {(i.Estado == EstadoCartaDp.EnvioFallido ? "Lee ese correo: si amplió el plazo, descarta la insistencia; si no, reinténtala desde la ficha de su carta." : QueHacer(x))}");
        return await PorRegistrarAsync(tenantId, cartaId, ct).ConfigureAwait(false) ? InsistenciasCarta.PorRegistrar() : null;
    }

    /// <summary>Cómo seguir con una insistencia cuyo correo ya no puede salir.</summary>
    private static string QueHacer(InsistenciaAbierta x) =>
        x.Insistencia.Estado == EstadoCartaDp.Enviada ? "Ya le llegó al organismo por otro de sus buzones: no hace falta reenviarla."
        // Todavía no se sabe si le llega por otro buzón: la ficha dirá si hay que reintentarla.
        : x.Insistencia.Estado == EstadoCartaDp.Enviando ? "Mira en qué va desde la ficha de su carta."
        : x.Renglones.Exists(r => r.Va) ? "Reinténtala desde la ficha de su carta: se arma otra vez con los que siguen pendientes."
        : "Ya no queda ninguno por el que insistir: descártala desde la ficha de su carta.";

    /// <summary>Lo mismo justo antes de que salga, en su propia transacción corta.</summary>
    internal Task<ReglaException?> ImpedimentoAlSalirAsync(Guid tenantId, Guid insistenciaId, Guid correo, CancellationToken ct) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var impedimento = await ImpedimentoAsync(tenantId, insistenciaId, correo, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return impedimento;
    });

    internal static IReadOnlyList<Guid> SinFondo(IEnumerable<DerechoPeticion> dps) => [.. dps.Where(d => d.RespuestaSentido == SentidoRespuestaOt.SinFondo).Select(d => d.ComparendoId)];

    /// <summary>La respuesta sin fondo que tenía al insistir, para saber por qué se insistió aunque después la reemplace otra.</summary>
    internal static string? RespuestaAnterior(DerechoPeticion dp) => dp.RespuestaSentido != SentidoRespuestaOt.SinFondo ? null : JsonSerializer.Serialize(new
    {
        sentido = dp.RespuestaSentido.ToString(), fecha = dp.RespuestaFecha, radicadoOt = dp.RespuestaRadicadoOt, archivoId = dp.RespuestaArchivoId, registradaEn = dp.RespuestaRegistradaEn, registradaPor = dp.RespuestaRegistradaPor,
    }, Json);

    /// <param name="correos">Los de este intento.</param>
    internal static void Enviando(InsistenciaAbierta x, IReadOnlyList<Guid> correos)
    {
        x.Datos = x.Datos with { Correos = correos };
        (x.Insistencia.Estado, x.Insistencia.MotivoFallo) = (EstadoCartaDp.Enviando, null);
    }

    /// <summary>El documento está listo; falta que una persona lo radique por fuera.</summary>
    internal static void PorRadicar(InsistenciaAbierta x) => (x.Insistencia.Estado, x.Insistencia.MotivoFallo) = (EstadoCartaDp.PorRadicar, null);

    /// <summary>El organismo la tiene desde <paramref name="fecha"/>: a los que siguen esperando les corre un plazo nuevo.</summary>
    /// <param name="antes">Solo si ya había estado enviada: conserva su hora y su plazo.</param>
    /// <param name="salio">Cuándo le llegó por correo: puede anotarse más tarde, incluso otro día.</param>
    internal async Task EnviadaAsync(InsistenciaAbierta x, DateOnly fecha, string descripcion, Actor actor, object datos, CancellationToken ct, EnvioAnterior? antes = null, DateTimeOffset? salio = null)
    {
        var i = x.Insistencia;
        var limite = antes?.FechaLimite ?? await cartas.LimiteAsync(x.Carta, fecha, ct).ConfigureAwait(false);
        (i.Estado, i.EnviadaEn, i.MotivoFallo, i.FechaRadicacion, i.FechaLimiteRespuestaOt) = (EstadoCartaDp.Enviada, antes?.EnviadaEn ?? salio ?? reloj.Ahora, null, fecha, limite);
        foreach (var r in x.Renglones.Where(r => r.Espera))
        {
            (r.Dp.FechaRadicacion, r.Dp.FechaLimiteRespuestaOt) = (fecha, limite);
            r.Comparendo.EstadoGestion = EstadoGestion.DpEnviado;
        }

        Contar(x, TipoEventoTimeline.DpInsistenciaEnviada, descripcion, actor, datos, salio);
    }

    /// <param name="motivo">En palabras para el usuario, sin punto final.</param>
    /// <param name="reintentable">Falso = fallaría igual: hay que corregir la causa, descartarla y armar otra.</param>
    /// <param name="fallo">Solo si falló por sus correos.</param>
    internal void EnvioFallido(InsistenciaAbierta x, string motivo, bool reintentable = true, FalloDeCorreo? fallo = null)
    {
        var i = x.Insistencia;
        (i.Estado, i.MotivoFallo) = (EstadoCartaDp.EnvioFallido, EstadosCarta.Motivo(motivo, reintentable, "insistencia"));
        Contar(x, TipoEventoTimeline.DpInsistenciaFallida,
            $"No se pudo enviar la insistencia {i.Radicado} del derecho de petición {x.Carta.Radicado}: {i.MotivoFallo}.{(reintentable ? " Se puede reintentar con el mismo radicado." : string.Empty)}", Actor.Sistema, fallo);
    }

    /// <summary>Los plazos no se tocan: no los había movido, o ya volvieron al que tenían cuando rebotó.</summary>
    /// <param name="escribieron">El organismo escribió sobre ella: no se afirma que no le llegó.</param>
    internal void Descartada(InsistenciaAbierta x, string motivo, Actor actor, bool escribieron = false)
    {
        (x.Insistencia.Estado, x.Insistencia.MotivoFallo) = (EstadoCartaDp.Descartada, motivo);
        Contar(x, TipoEventoTimeline.DpInsistenciaFallida, $"Se descartó la insistencia {x.Insistencia.Radicado} del derecho de petición {x.Carta.Radicado}{(escribieron ? string.Empty : ", que no llegó al organismo")}: {motivo}.",
            actor, new { x.Insistencia.Radicado, motivo });
    }

    /// <summary>
    /// Terminó uno de sus correos. Como en la carta, deciden solo los buzones del organismo y solo los del último intento. Va dentro de la
    /// transacción del despachador.
    /// </summary>
    internal async Task TerminoCorreoAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, ComunicacionSaliente comunicacion, CancellationToken ct)
    {
        // Con el candado de la carta: si dos correos terminan a la vez, el segundo espera y ya ve cómo quedó el primero.
        if (await AbrirAsync(tenantId, cartaId, insistenciaId, ct).ConfigureAwait(false) is not { Insistencia: { Estado: EstadoCartaDp.Enviando or EstadoCartaDp.EnvioFallido or EstadoCartaDp.Enviada } i } x)
            return;
        var deEsteIntento = Correos(i);
        var destino = i.CorreosDestino.Select(c => c.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool DelOrganismo(string destinatarios) => ServicioCorreo.Para(destinatarios).Any(destino.Contains);
        if (!deEsteIntento.Contains(comunicacion.Id))
            return;
        // Fallida, solo la rescata un correo al organismo que alguien volvió a enviar: si rebotó, que salga una copia no dice nada.
        if (i.Estado == EstadoCartaDp.EnvioFallido && !(DelOrganismo(comunicacion.Destinatarios) && Recibido(comunicacion.Estado)))
            return;

        var correos = (await db.Comunicaciones.AsNoTracking().Where(m => m.TenantId == tenantId && deEsteIntento.Contains(m.Id) && m.Id != comunicacion.Id).Select(m => new { m.Destinatarios, m.Estado, m.EnviadoEn }).ToListAsync(ct).ConfigureAwait(false))
            .Append(new { comunicacion.Destinatarios, comunicacion.Estado, comunicacion.EnviadoEn })
            .Where(m => DelOrganismo(m.Destinatarios)).ToList();
        if (i.Estado == EstadoCartaDp.Enviada)
        {
            // Igual que en la carta: rebotó el que la dejó enviada mientras este seguía en cola, y este tampoco salió.
            if (i.RadicadoOrganismo is null && DelOrganismo(comunicacion.Destinatarios) && correos.TrueForAll(m => EstadosCarta.NoLlego(m.Estado)))
                await RebotadaAsync(tenantId, cartaId, insistenciaId, string.Join(", ", i.CorreosDestino), EstadosCarta.RebotoONoSalio, reloj.Ahora, ct).ConfigureAwait(false);
            return;
        }

        // Una fallida no espera a los demás: este ya le llegó. Si los esperara y fallaran, nadie volvería a mirar que llegó y saldría dos veces.
        if (i.Estado == EstadoCartaDp.Enviando && correos.Exists(m => m.Estado == EstadoComunicacion.Pendiente))
            return;
        var recibidos = correos.Count(m => Recibido(m.Estado));
        var fallidos = correos.Count(m => EstadosCarta.NoLlego(m.Estado));
        if (recibidos > 0)
        {
            var salio = correos.Where(m => Recibido(m.Estado)).Min(m => m.EnviadoEn) ?? reloj.Ahora;
            await EnviadaAsync(x, ColombiaTime.DayOf(salio),
                $"Insistencia {i.Radicado} del derecho de petición {x.Carta.Radicado} enviada a {string.Join(", ", i.CorreosDestino)}{(i.Total > 1 ? $", por {i.Total} comparendos" : string.Empty)}."
                + (fallidos > 0 ? $" {fallidos} de {correos.Count} buzones del organismo no la recibieron (ver el Centro de Mensajes)." : string.Empty),
                Actor.Sistema, new { i.Radicado, i.Numero, destinatarios = i.CorreosDestino }, ct, salio: salio).ConfigureAwait(false);
        }
        else
        {
            // El detalle técnico de cada correo queda en el Centro de Mensajes.
            EnvioFallido(x, correos.TrueForAll(m => m.Estado == EstadoComunicacion.Rebotado)
                ? "El correo rebotó: revisa la dirección del organismo" : "El correo no le llegó a ningún buzón del organismo (ver el Centro de Mensajes)",
                fallo: new FalloDeCorreo(deEsteIntento));
        }
    }

    /// <summary>
    /// El correo con que salió no le llegó al organismo: queda con el envío fallido y sus comparendos vuelven al plazo que tenían. Falso (y no
    /// toca nada) si salió por otro medio, ya nadie espera, el organismo contestó después de recibirla, se volvió a enviar o ya hay otra.
    /// </summary>
    internal async Task<bool> RebotadaAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, string destinatario, string motivo, DateTimeOffset recibidoEn, CancellationToken ct)
    {
        if (await AbrirAsync(tenantId, cartaId, insistenciaId, ct).ConfigureAwait(false) is not { Insistencia: { Estado: EstadoCartaDp.Enviada, Canal: CanalRadicacionDp.Correo } i } x
            || !x.Renglones.Exists(r => r.Espera)
            // Una respuesta con fecha anterior a la insistencia es a la carta: no prueba que recibió la insistencia.
            || x.Renglones.Exists(r => r.Dp.RespuestaOrigen == OrigenRespuestaOt.Operador && r.Dp.RespuestaRegistradaEn > i.EnviadaEn && r.Dp.RespuestaFecha >= i.FechaRadicacion)
            || await HayOtraDespuesAsync(i, ct).ConfigureAwait(false)
            || await cartas.SalioDespuesAsync(tenantId, Correos(i), i.CorreosDestino, recibidoEn, ct).ConfigureAwait(false))
            return false;

        var fallo = new FalloDeCorreo(Correos(i), i.EnviadaEn, i.FechaRadicacion, i.FechaLimiteRespuestaOt);
        await VolverAlPlazoAnteriorAsync(x, ct).ConfigureAwait(false);
        EnvioFallido(x, $"el correo no le llegó al organismo ({destinatario}): {motivo}. Revisa su correo de radicación", fallo: fallo);
        return true;
    }

    /// <summary>
    /// El rebote que la hizo fallar no era suyo: queda enviada desde el día que tenía, y a los que siguen esperando les vuelve a correr ese
    /// plazo. Falso (y no toca nada) si alguien ya la reintentó o la descartó. No puede haber otra: con una fallida no se insiste.
    /// </summary>
    /// <param name="correos">Los que volvieron a «Enviado».</param>
    internal async Task<bool> NoRebotoAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, IReadOnlyCollection<Guid> correos, CancellationToken ct)
    {
        if (await AbrirAsync(tenantId, cartaId, insistenciaId, ct).ConfigureAwait(false) is not { Insistencia: { Estado: EstadoCartaDp.EnvioFallido } i, Renglones: [var primero, ..] } x
            || await cartas.AntesDeFallarAsync(primero.Dp, TipoEventoTimeline.DpInsistenciaFallida, Correos(i), i.CorreosDestino, correos, ct).ConfigureAwait(false) is not { } antes)
            return false;
        i.ActualizadoEn = reloj.Ahora;
        await EnviadaAsync(x, antes.Fecha, $"El rebote no era de la insistencia {i.Radicado} del derecho de petición {x.Carta.Radicado}: vuelve a estar enviada, desde el {antes.Fecha:yyyy-MM-dd}.",
            Actor.Sistema, new { i.Radicado, i.Numero }, ct, antes).ConfigureAwait(false);
        return true;
    }

    /// <summary>Lo que registró una persona no era de esta insistencia: vuelve a estar por radicar, con el mismo documento.</summary>
    internal async Task RadicacionAnuladaAsync(InsistenciaAbierta x, string motivo, Actor actor, CancellationToken ct)
    {
        var i = x.Insistencia;
        var numero = i.RadicadoOrganismo;
        await VolverAlPlazoAnteriorAsync(x, ct).ConfigureAwait(false);
        (i.RadicadoOrganismo, i.SoporteRadicacionArchivoId, i.RadicadaPor) = (null, null, null);
        PorRadicar(x);
        Contar(x, TipoEventoTimeline.DpPorRadicar, $"Se anuló la radicación {numero} de la insistencia {i.Radicado} del derecho de petición {x.Carta.Radicado}: {motivo}. Vuelve a estar por radicar.",
            actor, new { i.Radicado, radicadoAnulado = numero, motivo });
    }

    /// <summary>Ya se insistió otra vez: la nueva se apoya en que esta llegó.</summary>
    internal Task<bool> HayOtraDespuesAsync(CartaDpInsistencia i, CancellationToken ct) => HayOtraDespuesAsync(db, i, ct);

    internal static Task<bool> HayOtraDespuesAsync(ComparendosDb db, CartaDpInsistencia i, CancellationToken ct) =>
        db.CartaDpInsistencias.AnyAsync(o => o.TenantId == i.TenantId && o.CartaId == i.CartaId && o.Numero > i.Numero && o.Estado != EstadoCartaDp.Descartada, ct);

    /// <summary>El organismo no la tuvo: cada comparendo vuelve al plazo de la última insistencia que sí le llegó y lo incluyó o, si no hubo, al de la carta.</summary>
    private async Task VolverAlPlazoAnteriorAsync(InsistenciaAbierta x, CancellationToken ct)
    {
        var i = x.Insistencia;
        var dps = x.Renglones.Select(r => r.Dp.Id).ToList();
        var previas = await (from o in db.CartaDpInsistencias.AsNoTracking()
                             join t in db.CartaDpInsistenciaItems.AsNoTracking() on o.Id equals t.InsistenciaId
                             where o.TenantId == i.TenantId && o.CartaId == i.CartaId && o.Numero < i.Numero && o.Estado == EstadoCartaDp.Enviada && dps.Contains(t.DerechoPeticionId)
                             orderby o.Numero
                             select new { t.DerechoPeticionId, o.FechaRadicacion, o.FechaLimiteRespuestaOt }).ToListAsync(ct).ConfigureAwait(false);
        foreach (var r in x.Renglones.Where(r => r.Dp.FechaRadicacion == i.FechaRadicacion && r.Dp.FechaLimiteRespuestaOt == i.FechaLimiteRespuestaOt))
        {
            var previa = previas.LastOrDefault(p => p.DerechoPeticionId == r.Dp.Id);
            (r.Dp.FechaRadicacion, r.Dp.FechaLimiteRespuestaOt) = previa is null ? (x.Carta.FechaRadicacion, x.Carta.FechaLimiteRespuestaOt) : (previa.FechaRadicacion, previa.FechaLimiteRespuestaOt);
            if (r.Dp.RespuestaSentido == SentidoRespuestaOt.SinFondo)
                r.Comparendo.EstadoGestion = EstadoGestion.RespuestaOt;
        }

        (i.EnviadaEn, i.FechaRadicacion, i.FechaLimiteRespuestaOt, i.ActualizadoEn) = (null, null, null, reloj.Ahora);
    }

    /// <summary>Hay una respuesta del organismo que nadie ha registrado: el escrito afirma que no contestó, así que no puede salir.</summary>
    internal Task<bool> PorRegistrarAsync(Guid tenantId, Guid cartaId, CancellationToken ct) => lectura.PorConfirmarAsync(tenantId, cartaId, ct);

    private static bool Recibido(EstadoComunicacion estado) => estado is EstadoComunicacion.Enviado or EstadoComunicacion.Entregado or EstadoComunicacion.Abierto;

    private void Contar(InsistenciaAbierta x, TipoEventoTimeline evento, string descripcion, Actor actor, object? datos, DateTimeOffset? cuando = null)
    {
        foreach (var r in x.Renglones)
            timeline.Agregar(r.Comparendo, evento, descripcion, actor, datos, "derecho_peticion", r.Dp.Id, cuando);
    }
}

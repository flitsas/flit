using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>
/// DP 2.0 (pieza S1.6): crear, armar, reintentar, radicar y descartar una insistencia. Sigue el camino de la carta: crearla es una
/// transacción corta que guarda todo lo que afirma, y el PDF y el correo salen después, en segundo plano, a partir de esa fila.
/// </summary>
public sealed partial class InsistenciasCarta(
    ComparendosDb db, PreparadorInsistencia preparador, EstadosInsistencia estados, AnulacionRadicacion anulacion, EstadosCarta cartas, CanalesDp canales, ServicioDp servicio, ICompositorCarta compositor, IMarcaEmpresa marca,
    Capacidades capacidades, ServicioCorreo correo, DespachadorCorreos despachador, RegistroArchivos archivos, Auditoria auditoria, Reloj reloj, ILogger<InsistenciasCarta> logger)
{
    /// <summary>Crea la insistencia. Repetir la misma clave de solicitud no crea otra.</summary>
    /// <param name="exigirPermiso">Recibe cuántos comparendos lleva: por más de uno hace falta el permiso de envío masivo.</param>
    public async Task EnviarAsync(Guid tenantId, Guid cartaId, PedidoInsistir pedido, Action<int> exigirPermiso, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        ArgumentNullException.ThrowIfNull(exigirPermiso);
        ArgumentNullException.ThrowIfNull(actor);
        if (pedido.ClaveSolicitud == Guid.Empty)
            throw new ReglaException("CLAVE_SOLICITUD_REQUERIDA", "Falta la clave de la solicitud, que evita enviar dos veces.");
        if (await YaCreadaAsync(tenantId, cartaId, pedido.ClaveSolicitud, ct).ConfigureAwait(false))
            return;

        InsistenciaPreparada p;
        try
        {
            p = await preparador.ArmarAsync(tenantId, cartaId, pedido.ComparendoIds, ct).ConfigureAwait(false);
        }
        catch (ReglaException)
        {
            // La primera petición de esta misma solicitud pudo terminar mientras tanto: la que está en curso es la suya.
            if (await YaCreadaAsync(tenantId, cartaId, pedido.ClaveSolicitud, ct).ConfigureAwait(false))
                return;
            throw;
        }

        exigirPermiso(p.Renglones.Count);
        await CrearAsync(p, pedido, actor, null, ct).ConfigureAwait(false);
    }

    /// <summary>La que envía el sistema al vencerse el plazo. Queda tomada: la arma enseguida quien llama, para saber si salió.</summary>
    /// <param name="antes">Se revisa con la transacción abierta. Si lanza, no se crea nada.</param>
    internal async Task<Guid> CrearAutomaticaAsync(InsistenciaPreparada p, Func<Task> antes, CancellationToken ct)
    {
        var clave = Guid.CreateVersion7();
        await CrearAsync(p, new PedidoInsistir(clave, [.. p.Renglones.Select(r => r.Comparendo.Id)]), Actor.Scheduler, antes, ct).ConfigureAwait(false);
        return await db.CartaDpInsistencias.Where(i => i.TenantId == p.Carta.TenantId && i.ClaveSolicitud == clave).Select(i => i.Id).SingleAsync(ct).ConfigureAwait(false);
    }

    private async Task CrearAsync(InsistenciaPreparada p, PedidoInsistir pedido, Actor actor, Func<Task>? antes, CancellationToken ct)
    {
        var (tenantId, cartaId) = (p.Carta.TenantId, p.Carta.Id);
        if (p.Bloqueos.Count > 0)
            throw p.Bloqueos[0] == PreparadorInsistencia.PorRegistrar ? PorRegistrar() : new ReglaException(p.Bloqueos[0].Codigo, p.Bloqueos[0].Mensaje);

        // Como en la carta, el radicado y lo que se congela salen antes de la transacción.
        var membrete = (await marca.VigenteAsync(tenantId, ct).ConfigureAwait(false)).MembreteId;
        var radicado = await servicio.AsignarRadicadoAsync(PreparadorCartas.PrefijoInsistencia, ct).ConfigureAwait(false);
        try
        {
            await CrearConCandadoAsync(tenantId, cartaId, pedido, p, radicado, membrete, actor, antes, ct).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // La misma clave a la vez en dos cartas: cada una esperó el candado de la suya y solo las frena el índice único.
            db.ChangeTracker.Clear();
            if (!await YaCreadaAsync(tenantId, cartaId, pedido.ClaveSolicitud, ct).ConfigureAwait(false))
                throw;
        }
    }

    private Task CrearConCandadoAsync(Guid tenantId, Guid cartaId, PedidoInsistir pedido, InsistenciaPreparada p, string radicado, Guid? membrete, Actor actor, Func<Task>? antes, CancellationToken ct) =>
        cartas.CambiarAsync(tenantId, cartaId, async x =>
        {
            if (antes is not null)
                await antes().ConfigureAwait(false);
            // La misma solicitud a la vez: la segunda esperó el candado y aquí ya ve lo que creó la primera.
            if (await YaCreadaAsync(tenantId, cartaId, pedido.ClaveSolicitud, ct).ConfigureAwait(false))
                return;
            var elegidos = PreparadorInsistencia.Elegir(x.Carta, await preparador.EnCursoAsync(tenantId, cartaId, ct).ConfigureAwait(false), x.Renglones, pedido.ComparendoIds, reloj.Hoy);
            if (await estados.PorRegistrarAsync(tenantId, cartaId, ct).ConfigureAwait(false))
                throw PorRegistrar();
            // Entre que se preparó y se bloqueó, alguien pudo registrar una respuesta.
            if (!elegidos.Select(r => r.Dp.Id).ToHashSet().SetEquals(p.Renglones.Select(r => r.Dp.Id)) || !EstadosInsistencia.SinFondo(elegidos.Select(r => r.Dp)).ToHashSet().SetEquals(p.Datos.SinFondo))
                throw ReglaException.Conflicto("INSISTENCIA_CAMBIO", "Los comparendos de la carta cambiaron mientras se enviaba la insistencia. Vuelve a armarla.");
            if (p.Datos.EnEstudio is null && await EstadosInsistencia.EnEstudioAsync(db, tenantId, cartaId, elegidos.Select(r => r.Dp), ct).ConfigureAwait(false) is not null)
                throw ReglaException.Conflicto("INSISTENCIA_CAMBIO", "El organismo escribió mientras se enviaba la insistencia. Vuelve a armarla.");
            await CrearAsync(p, elegidos, radicado, membrete, pedido.ClaveSolicitud, actor, ct).ConfigureAwait(false);
        }, actor, ct, conSusFilas: true);

    /// <summary>
    /// Vuelve a poner en cola una insistencia cuyo envío falló, con el mismo radicado, texto, membrete y firmante. Los correos del
    /// organismo son los de hoy, y los comparendos que contestó mientras tanto ya no van.
    /// </summary>
    public async Task ReintentarAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, Action<int> exigirPermiso, Actor actor, CancellationToken ct, Func<Task>? antes = null)
    {
        ArgumentNullException.ThrowIfNull(exigirPermiso);
        ArgumentNullException.ThrowIfNull(actor);
        var carta = await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cartaId && c.TenantId == tenantId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
        var canal = (await canales.DeAsync([carta.OrganismoTransitoId], ct).ConfigureAwait(false))[carta.OrganismoTransitoId];
        await estados.CambiarAsync(tenantId, cartaId, insistenciaId, async x =>
        {
            exigirPermiso(x.Insistencia.Total);
            if (antes is not null)
                await antes().ConfigureAwait(false);
            // Con el candado puesto: dos personas (o un doble clic) no la mandan dos veces.
            if (!EstadosCarta.ReintentoPuedeServir(x.Insistencia))
                throw ReglaException.Conflicto("INSISTENCIA_NO_REINTENTABLE", x.Insistencia.Estado == EstadoCartaDp.EnvioFallido ? "Esta insistencia volvería a fallar. Descártala y arma otra." : "Solo se reintenta una insistencia cuyo envío falló.");
            if (canal is { Canal: CanalRadicacionDp.Correo, Destino.Count: 0 })
                throw new ReglaException("OT_SIN_CORREO", "El organismo de tránsito no tiene correo de radicación.");
            await ExigirSinCorreoEnColaAsync(tenantId, insistenciaId, ct).ConfigureAwait(false);
            if (!x.Renglones.Exists(r => r.Va))
                throw ReglaException.Conflicto("SIN_PENDIENTES", "Ya no hay que insistir por ninguno de los comparendos de esta insistencia. Descártala.");
            if (await estados.PorRegistrarAsync(tenantId, cartaId, ct).ConfigureAwait(false))
                throw PorRegistrar();
            PonerCanal(x, canal);
            await estados.PonerAlDiaAsync(x, ct).ConfigureAwait(false);
            // La que reintenta una persona ya la decidió ella: el sistema no la frena ni la vuelve a tomar.
            x.Insistencia.EnvioAutomatico &= EsAutomatico(actor);
            EstadosInsistencia.EnPreparacion(x, Tomada(actor));
        }, actor, ct).ConfigureAwait(false);
    }

    /// <summary>Una persona la radicó por fuera: desde ese día corre el plazo nuevo de sus comparendos.</summary>
    internal async Task RadicarAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, DatosRadicacion d, Actor actor, CancellationToken ct)
    {
        var insistencia = await db.CartaDpInsistencias.AsNoTracking().FirstOrDefaultAsync(i => i.Id == insistenciaId && i.CartaId == cartaId && i.TenantId == tenantId, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La insistencia");
        ExigirPorRadicar(insistencia);
        d.ExigirFecha(insistencia.CreadoEn, reloj.Hoy, "insistencia");
        var soporte = await d.GuardarSoporteAsync(archivos, tenantId, actor, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await estados.CambiarAsync(tenantId, cartaId, insistenciaId, async x =>
        {
            var i = x.Insistencia;
            ExigirPorRadicar(i);
            (i.Canal, i.RadicadoOrganismo, i.SoporteRadicacionArchivoId, i.RadicadaPor) = (d.Medio, d.RadicadoOrganismo, soporte, actor.UsuarioId);
            await estados.EnviadaAsync(x, d.Fecha,
                $"Insistencia {i.Radicado} del derecho de petición {x.Carta.Radicado} radicada {d.PorDonde} el {d.Fecha:yyyy-MM-dd} con el número {d.RadicadoOrganismo}{(i.Total > 1 ? $", por {i.Total} comparendos" : string.Empty)}.",
                actor, new { i.Radicado, i.Numero, d.RadicadoOrganismo, medio = d.Medio.ToString(), d.Fecha }, ct).ConfigureAwait(false);
        }, actor, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Deshace una radicación mal registrada, mientras el organismo no haya contestado: vuelve a estar por radicar. La constancia anterior
    /// queda guardada y en la auditoría.
    /// </summary>
    internal Task AnularRadicacionAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, string? motivo, Actor actor, CancellationToken ct)
    {
        motivo = RadicacionCartas.ExigirMotivo(motivo, "Escribe por qué se anula la radicación");
        return estados.CambiarAsync(tenantId, cartaId, insistenciaId, async x =>
        {
            var i = x.Insistencia;
            if (await anulacion.ImpedimentoAsync(i, [.. x.Renglones.Select(r => r.Dp)], ct).ConfigureAwait(false) is { } impide)
                throw impide;
            auditoria.Registrar(tenantId, "carta_dp_insistencia", insistenciaId, "ANULAR_RADICACION",
                new CambioCampo("radicadoOrganismo", i.RadicadoOrganismo, null), new CambioCampo("fechaRadicacion", i.FechaRadicacion, null),
                new CambioCampo("soporteRadicacionArchivoId", i.SoporteRadicacionArchivoId, null), new CambioCampo("motivo", null, motivo));
            await estados.RadicacionAnuladaAsync(x, motivo, actor, ct).ConfigureAwait(false);
        }, actor, ct);
    }

    /// <summary>
    /// Se abandona una insistencia que no le llegó al organismo. Queda para consultarla, y ya se puede armar otra. Con un correo suyo
    /// asociado puede que sí la tenga: no se descarta mientras se pueda reintentar o radicar, que es la salida. El correo y las respuestas
    /// registradas no se tocan.
    /// </summary>
    internal Task DescartarAsync(Guid tenantId, Guid cartaId, Guid insistenciaId, string? motivo, Actor actor, CancellationToken ct)
    {
        motivo = RadicacionCartas.ExigirMotivo(motivo, "Escribe por qué se descarta");
        return estados.CambiarAsync(tenantId, cartaId, insistenciaId, async x =>
        {
            var i = x.Insistencia;
            if (i.Estado is not (EstadoCartaDp.EnvioFallido or EstadoCartaDp.PorRadicar))
                throw ReglaException.Conflicto("INSISTENCIA_NO_DESCARTABLE", "Solo se descarta una insistencia que no llegó al organismo: con el envío fallido o por radicar.");
            await ExigirSinCorreoEnColaAsync(tenantId, insistenciaId, ct).ConfigureAwait(false);
            var escribieron = await anulacion.EscribieronAsync(i, ct).ConfigureAwait(false);
            var hayOtraSalida = x.Renglones.Exists(r => r.Va) && (i.Estado == EstadoCartaDp.PorRadicar || EstadosCarta.ReintentoPuedeServir(i));
            if (escribieron && hayOtraSalida)
                throw AnulacionRadicacion.InsistenciaConCorreo();
            auditoria.Registrar(tenantId, "carta_dp_insistencia", insistenciaId, "DESCARTAR",
                new CambioCampo("estado", i.Estado.ToString(), nameof(EstadoCartaDp.Descartada)), new CambioCampo("motivo", i.MotivoFallo, motivo));
            estados.Descartada(x, motivo, actor, escribieron);
        }, actor, ct);
    }

    /// <summary>
    /// Toma una insistencia «En preparación», arma su PDF y la despacha, con el mismo turno, espera e intentos de <see cref="ProcesadorCartas"/>.
    /// Falso = no había ninguna.
    /// </summary>
    internal async Task<bool> ProcesarSiguienteAsync(CancellationToken ct)
    {
        var ahora = reloj.Ahora;
        var tomadas = await db.Database.SqlQuery<Guid>($"""
            UPDATE comparendos.carta_dp_insistencia SET tomada_en = {ahora}, intentos = intentos + 1
            WHERE id = (SELECT id FROM comparendos.carta_dp_insistencia
                        WHERE estado = 'EnPreparacion' AND (tomada_en IS NULL OR tomada_en <= {ahora - ProcesadorCartas.Concesion})
                        ORDER BY creado_en LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(ct).ConfigureAwait(false);
        if (tomadas is not [var id])
            return false;
        // La automática llega a la cola solo si se interrumpió, y aquí nadie vuelve a mirar el interruptor, el buzón ni lo que haya por leer.
        if (await db.CartaDpInsistencias.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.EnvioAutomatico, ct).ConfigureAwait(false) is { } automatica)
            await FallarAsync(automatica, "Se interrumpió antes de salir; el sistema la revisa otra vez en la siguiente corrida", reintentable: true, ct).ConfigureAwait(false);
        else
            await ProcesarAsync(id, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Arma y despacha una insistencia que quien llama ya tomó.</summary>
    internal async Task ProcesarAsync(Guid id, CancellationToken ct)
    {
        var i = await db.CartaDpInsistencias.AsNoTracking().FirstAsync(x => x.Id == id, ct).ConfigureAwait(false);
        IReadOnlyList<Guid> correos = [];
        try
        {
            if (i.Intentos > ProcesadorCartas.MaximoIntentos)
                await FallarAsync(i, "No se pudo preparar el documento después de varios intentos", reintentable: true, ct).ConfigureAwait(false);
            else
                correos = await ArmarAsync(i, ct).ConfigureAwait(false);
        }
        catch (ReglaException ex)
        {
            // Ya guardó su texto, sus anexos y su firma: con lo mismo volvería a fallar.
            await FallarAsync(i, ex.Message.TrimEnd('.'), reintentable: false, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Un tiempo agotado del almacén también llega como cancelación: solo se deja pasar la de la API al apagarse.
            LogFallo(logger, ex, id);
            await FallarAsync(i, "No se pudo preparar el documento", reintentable: true, ct).ConfigureAwait(false);
        }

        // Ya están guardados: si uno falla aquí, los retoma el ciclo de correos.
        foreach (var m in correos)
            await despachador.DespacharAsync(m, ct).ConfigureAwait(false);
    }

    /// <summary>Arma el PDF por fuera de la transacción y, en una corta, deja el correo en cola o la insistencia por radicar.</summary>
    private async Task<IReadOnlyList<Guid>> ArmarAsync(CartaDpInsistencia i, CancellationToken ct)
    {
        var carta = await db.CartasDp.AsNoTracking().FirstAsync(c => c.Id == i.CartaId && c.TenantId == i.TenantId, ct).ConfigureAwait(false);
        var solicitud = await preparador.SolicitudAsync(carta, i, ct).ConfigureAwait(false);
        var (documentoId, textoId, membreteId) = (i.DocumentoArchivoId, i.TextoVersionId, i.MembreteId);
        if (documentoId is null)
        {
            var documento = await compositor.InsistenciaAsync(solicitud, ct).ConfigureAwait(false);
            (textoId, membreteId) = (documento.TextoVersionId, documento.MembreteId);
            documentoId = await archivos.GuardarAsync(i.TenantId, "derecho_peticion", $"{i.Radicado}.pdf", "application/pdf", documento.Pdf, ct, i.EnviadoPor).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        CorreoPreparado? porSalir = null;
        if (i.Canal == CanalRadicacionDp.Correo)
        {
            porSalir = await correo.PrepararAsync(await CorreoAsync(carta, i, solicitud, documentoId.Value, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        IReadOnlyList<Guid> correos = [];
        await estados.CambiarAsync(i.TenantId, carta.Id, i.Id, async x =>
        {
            correos = [];
            // Si tardó tanto que otro la tomó y ya la despachó, o la rehízo, aquí no hay nada que hacer: el correo sale una sola vez.
            if (x.Insistencia.Estado != EstadoCartaDp.EnPreparacion || EstadosCarta.Cambio(i, x.Insistencia))
                return;
            if (!x.Renglones.Exists(r => r.Va))
            {
                estados.Descartada(x, "Sus comparendos dejaron de esperar respuesta, se pagaron o se inactivaron antes de que saliera", Actor.Sistema);
                return;
            }

            if (await estados.PorRegistrarAsync(i.TenantId, carta.Id, ct).ConfigureAwait(false))
            {
                estados.EnvioFallido(x, "Llegó una respuesta del organismo y nadie la ha registrado: regístrala antes de insistir");
                return;
            }

            // Una persona insistiría de todos modos después de leerlo; el sistema no lo decide.
            if (x.Insistencia.EnvioAutomatico && await preparador.PorLeerAsync(carta, ct).ConfigureAwait(false) is { } porLeer)
            {
                estados.EnvioFallido(x, porLeer.TrimEnd('.'));
                return;
            }

            // El organismo contestó por alguno, o avisó que está en estudio, mientras se armaba: el documento ya no sirve y se hace otro.
            if (!await estados.PonerAlDiaAsync(x, ct).ConfigureAwait(false))
            {
                EstadosInsistencia.EnPreparacion(x);
                return;
            }

            (x.Insistencia.DocumentoArchivoId, x.Insistencia.TextoVersionId, x.Insistencia.MembreteId) = (documentoId, textoId, membreteId);
            if (porSalir is null)
            {
                EstadosInsistencia.PorRadicar(x);
                return;
            }

            correos = [.. correo.Registrar(porSalir).Select(m => m.Id)];
            EstadosInsistencia.Enviando(x, correos);
        }, Actor.Sistema, ct).ConfigureAwait(false);
        return correos;
    }

    /// <summary>No se pudo armar: queda como envío fallido, con su motivo.</summary>
    private Task FallarAsync(CartaDpInsistencia i, string motivo, bool reintentable, CancellationToken ct) => estados.CambiarAsync(i.TenantId, i.CartaId, i.Id, x =>
    {
        if (x.Insistencia.Estado == EstadoCartaDp.EnPreparacion)
            estados.EnvioFallido(x, motivo, reintentable);
        return Task.CompletedTask;
    }, Actor.Sistema, ct);

    private async Task CrearAsync(InsistenciaPreparada p, List<RenglonAbierto> elegidos, string radicado, Guid? membrete, Guid solicitud, Actor actor, CancellationToken ct)
    {
        var ultima = await db.CartaDpInsistencias.Where(i => i.TenantId == p.Carta.TenantId && i.CartaId == p.Carta.Id).MaxAsync(i => (short?)i.Numero, ct).ConfigureAwait(false) ?? 0;
        var insistencia = new CartaDpInsistencia
        {
            Id = Guid.CreateVersion7(),
            TenantId = p.Carta.TenantId,
            CartaId = p.Carta.Id,
            Numero = (short)(ultima + 1),
            Radicado = radicado,
            Canal = p.Canal.Canal,
            Estado = EstadoCartaDp.EnPreparacion,
            Total = elegidos.Count,
            CorreosDestino = [.. p.Canal.Destino],
            CorreosCopia = [.. p.Canal.Copia],
            TextoVersionId = p.TextoVersionId,
            MembreteId = membrete,
            RepresentanteLegalId = p.Representante?.Id,
            PeticionarioSnapshot = DatosCongelados.AJson(p.Peticionario),
            DatosDocumento = DatosCongelados.AJson(p.Datos),
            Anexos = DatosCongelados.AJson(p.Anexos),
            EnviadoPor = actor.UsuarioId,
            ClaveSolicitud = solicitud,
            EnvioAutomatico = EsAutomatico(actor),
            TomadaEn = Tomada(actor),
            CreadoEn = reloj.Ahora,
            CreadoPor = actor.UsuarioId,
        };
        db.CartaDpInsistencias.Add(insistencia);
        db.CartaDpInsistenciaItems.AddRange(elegidos.Select(r => new CartaDpInsistenciaItem { InsistenciaId = insistencia.Id, DerechoPeticionId = r.Dp.Id, RespuestaAnterior = EstadosInsistencia.RespuestaAnterior(r.Dp) }));
    }

    private static bool EsAutomatico(Actor actor) => actor.Tipo == ActorTipo.Scheduler;

    private DateTimeOffset? Tomada(Actor actor) => EsAutomatico(actor) ? reloj.Ahora : null;

    private static void PonerCanal(InsistenciaAbierta x, CanalOrganismo canal)
    {
        var i = x.Insistencia;
        i.CorreosCopia = [.. canal.Copia];
        if (i.Canal == canal.Canal && i.CorreosDestino.SequenceEqual(canal.Destino))
            return;
        (i.Canal, i.CorreosDestino, i.DocumentoArchivoId) = (canal.Canal, [.. canal.Destino], null);
        var datos = x.Datos;
        x.Datos = datos with { Carta = datos.Carta with { Destinatario = datos.Carta.Destinatario with { Correo = canal.CorreoEnLaCarta } } };
    }

    private async Task<CorreoNuevo> CorreoAsync(CartaDp carta, CartaDpInsistencia i, SolicitudInsistencia solicitud, Guid documentoId, CancellationToken ct)
    {
        var (asunto, html) = await compositor.CorreoInsistenciaAsync(solicitud, ct).ConfigureAwait(false);
        var anexos = DatosCongelados.Leer<List<AnexoDto>>(i.Anexos);
        List<Guid> ids = [documentoId, .. anexos.Select(a => a.ArchivoId)];
        if (carta.DocumentoArchivoId is { } original)
            ids.Add(original);
        var guardados = await db.Archivos.AsNoTracking().Where(a => a.TenantId == i.TenantId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct).ConfigureAwait(false);
        // El escrito dice que la petición va de nuevo: sin ella no sale.
        if (carta.DocumentoArchivoId is not { } laCarta || !guardados.ContainsKey(laCarta))
            throw new ReglaException("SIN_DOCUMENTO_CARTA", "No encontramos el PDF de la carta original, que tiene que ir con la insistencia.");
        var pesa = guardados.Values.Sum(a => a.TamanoBytes) + System.Text.Encoding.UTF8.GetByteCount(html);
        if (pesa > EnvioCartas.TopeCorreoBytes)
            throw new ReglaException("CORREO_MUY_PESADO", $"La insistencia, la carta original y los anexos pesan {Math.Ceiling(pesa / 1_000_000m)} MB y por correo caben {EnvioCartas.TopeCorreoBytes / 1_000_000} MB. Carga anexos más livianos.");

        var organismo = await db.OrganismosTransito.AsNoTracking().Where(o => o.Id == carta.OrganismoTransitoId).Select(o => o.Nombre).FirstAsync(ct).ConfigureAwait(false);
        var config = await capacidades.DeAsync(i.TenantId, ct).ConfigureAwait(false);
        // Quien pidió copia de los derechos de petición también la recibe de sus insistencias.
        IEnumerable<string> Copias(string json) => EmpresasEndpoints.CopiasPara(json, TipoComunicacion.InsistenciaDpOt).Union(EmpresasEndpoints.CopiasPara(json, TipoComunicacion.DpOt), StringComparer.OrdinalIgnoreCase);
        return new CorreoNuevo
        {
            TenantId = i.TenantId,
            CartaId = carta.Id,
            CartaInsistenciaId = i.Id,
            // Con un solo comparendo el correo también se ve en su ficha.
            ComparendoId = solicitud.Original.Renglones is [var unico] ? unico.ComparendoId : null,
            Tipo = TipoComunicacion.InsistenciaDpOt,
            Plantilla = "comparendos.insistencia_dp_ot",
            Para = [.. i.CorreosDestino.Select(d => new Destinatario(d, organismo))],
            Cc = [.. i.CorreosCopia, .. Copias(config.Cc)],
            Bcc = [.. Copias(config.Bcc)],
            Asunto = asunto,
            Html = html,
            // Ya están guardados: solo viaja su referencia.
            Adjuntos = [new AdjuntoCorreo($"{i.Radicado}.pdf", "application/pdf", [], documentoId), new AdjuntoCorreo($"{carta.Radicado}.pdf", "application/pdf", [], laCarta),
                .. anexos.Where(a => guardados.ContainsKey(a.ArchivoId)).Select(a => new AdjuntoCorreo($"{a.Nombre}{Path.GetExtension(guardados[a.ArchivoId].NombreOriginal)}", guardados[a.ArchivoId].ContentType, [], a.ArchivoId))],
            Canal = config.CanalCorreo,
            RemitenteNombre = config.RemitenteNombre ?? config.EmpresaNombre,
            CreadoPor = i.EnviadoPor,
        };
    }

    /// <summary>Si esta solicitud ya creó su insistencia. La clave es de una sola carta.</summary>
    private async Task<bool> YaCreadaAsync(Guid tenantId, Guid cartaId, Guid solicitud, CancellationToken ct)
    {
        var suya = await db.CartaDpInsistencias.AsNoTracking().Where(i => i.TenantId == tenantId && i.ClaveSolicitud == solicitud).Select(i => (Guid?)i.CartaId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return suya is null || suya == cartaId ? suya is not null : throw ReglaException.Conflicto("CLAVE_SOLICITUD_USADA", "Esta solicitud ya se usó para insistir en otra carta. Vuelve a armar la insistencia.");
    }

    private Task ExigirSinCorreoEnColaAsync(Guid tenantId, Guid insistenciaId, CancellationToken ct) =>
        EstadosCarta.ExigirSinCorreoEnColaAsync(db.Comunicaciones.Where(m => m.TenantId == tenantId && m.CartaInsistenciaId == insistenciaId), ct, "esta insistencia");

    private static void ExigirPorRadicar(CartaDpInsistencia i)
    {
        if (i.Estado != EstadoCartaDp.PorRadicar)
            throw ReglaException.Conflicto("INSISTENCIA_NO_RADICABLE", i.Estado == EstadoCartaDp.Enviada ? "Esta insistencia ya está radicada." : "Solo se registra la radicación de una insistencia que está por radicar.");
    }

    internal static ReglaException PorRegistrar() => ReglaException.Conflicto(PreparadorInsistencia.PorRegistrar.Codigo, PreparadorInsistencia.PorRegistrar.Mensaje);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la preparación de una insistencia ({Insistencia}).")]
    private static partial void LogFallo(ILogger logger, Exception ex, Guid insistencia);
}

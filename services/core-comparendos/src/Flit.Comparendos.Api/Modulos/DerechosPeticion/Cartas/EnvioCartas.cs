using Flit.Comparendos.Api.Modulos.Calendario;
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
using Npgsql;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>
/// DP 2.0 (épica #15228): crear, armar y reintentar cartas. Crear es una transacción corta que deja la carta «En preparación» con todo lo
/// que afirma ya guardado; el PDF y el correo los hace después <see cref="ProcesadorCartas"/>, a partir de esa fila y de nada más.
/// </summary>
public sealed class EnvioCartas(
    ComparendosDb db, PreparadorCartas preparador, EscritosAMano escritos, EstadosCarta estados, CanalesDp canales, ServicioDp servicio, ICompositorCarta compositor, IMarcaEmpresa marca,
    CalendarioService calendario, Capacidades capacidades, ServicioCorreo correo, RegistroArchivos archivos, Reloj reloj)
{
    /// <summary>
    /// Lo que puede pesar un correo con la carta y sus anexos. Notificaciones recibe hasta 20 MiB por mensaje; con 20 MB queda casi 1 MiB
    /// para lo demás que viaja.
    /// </summary>
    public const long TopeCorreoBytes = 20_000_000;

    /// <summary>Crea las cartas elegidas. Repetir la misma clave de solicitud devuelve las que ya creó y no envía nada de nuevo.</summary>
    public async Task<EnvioCartasDto> EnviarAsync(Guid tenantId, PedidoEnviarCartas pedido, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        ArgumentNullException.ThrowIfNull(actor);
        if (pedido.ClaveSolicitud == Guid.Empty)
            throw new ReglaException("CLAVE_SOLICITUD_REQUERIDA", "Falta la clave de la solicitud, que evita enviar dos veces.");
        if (await CreadasAsync(tenantId, pedido.ClaveSolicitud, ct).ConfigureAwait(false) is { Count: > 0 } previas)
            return new EnvioCartasDto(previas, []);

        IReadOnlyList<GrupoCarta> grupos, elegidas;
        IReadOnlyList<FueraDto> fuera;
        try
        {
            (grupos, fuera) = await preparador.AgruparAsync(tenantId, new PedidoPreparar(pedido.ComparendoIds, pedido.TipologiaId), ct).ConfigureAwait(false);
            elegidas = await ElegirAsync(tenantId, grupos, fuera, pedido.Claves, actor, ct).ConfigureAwait(false);
        }
        catch (ReglaException)
        {
            // La primera petición de esta misma solicitud pudo terminar mientras tanto: esos comparendos ya tienen carta, y es la suya.
            if (await CreadasAsync(tenantId, pedido.ClaveSolicitud, ct).ConfigureAwait(false) is { Count: > 0 } ya)
                return new EnvioCartasDto(ya, []);
            throw;
        }

        fuera = [.. fuera, .. grupos.Except(elegidas).Where(g => g.Carta.Bloqueos.Count > 0 && pedido.Claves is not { Count: > 0 })
            .SelectMany(g => g.Items.Select(x => new FueraDto(x.Comparendo.Id, x.Comparendo.Numero, x.Comparendo.Placa, g.Carta.Bloqueos[0].Codigo, g.Carta.Bloqueos[0].Mensaje)))];

        return await CrearAsync(tenantId, elegidas, fuera, pedido.ClaveSolicitud, actor, null, ct).ConfigureAwait(false);
    }

    /// <summary>Crea esas cartas, todas o ninguna.</summary>
    /// <param name="antes">Se revisa con la transacción abierta y antes de tomar candados. Si lanza, no se crea nada.</param>
    internal async Task<EnvioCartasDto> CrearAsync(Guid tenantId, IReadOnlyList<GrupoCarta> elegidas, IReadOnlyList<FueraDto> fuera, Guid clave, Actor actor, Func<Task>? antes, CancellationToken ct)
    {
        // Lo que se congela se calcula antes de la transacción; el radicado también se reserva por fuera, como en el envío de a uno.
        var membrete = (await marca.VigenteAsync(tenantId, ct).ConfigureAwait(false)).MembreteId;
        var motor = await calendario.MotorAsync(ct).ConfigureAwait(false);
        var nuevas = new List<CartaNueva>();
        foreach (var g in elegidas)
        {
            var radicado = await servicio.AsignarRadicadoAsync(g.Escrito?.Tipologia.PrefijoRadicado ?? PreparadorCartas.PrefijoCarta, ct).ConfigureAwait(false);
            nuevas.Add(g.Escrito is null ? new CartaNueva(g, radicado, membrete) : await EscritoAsync(tenantId, g, radicado, actor, ct).ConfigureAwait(false));
        }

        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                if (antes is not null)
                    await antes().ConfigureAwait(false);
                var comparendos = await BloquearAsync(tenantId, elegidas, EsAutomatico(actor), ct).ConfigureAwait(false);
                // La misma solicitud a la vez: la segunda esperó el candado y aquí ya ve lo que creó la primera.
                if (await CreadasAsync(tenantId, clave, ct).ConfigureAwait(false) is { Count: > 0 } ya)
                    return new EnvioCartasDto(ya, []);
                await ExigirSinCambiosAsync(tenantId, elegidas, comparendos, ct).ConfigureAwait(false);

                var creadas = new List<CartaCreadaDto>();
                for (var i = 0; i < nuevas.Count; i++)
                {
                    var carta = Crear(tenantId, nuevas[i], clave, (short)(i + 1), actor,
                        comparendos, c => motor.Evaluar(Plazos.Fechas(c), reloj.Hoy).Estado.ToString());
                    creadas.Add(Dto(carta));
                }

                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return new EnvioCartasDto(creadas, fuera);
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (EnvioAutomaticoDp.EsCarreraDeComparendo(ex) || EsMismaSolicitud(ex))
        {
            db.ChangeTracker.Clear();
            if (await CreadasAsync(tenantId, clave, ct).ConfigureAwait(false) is { Count: > 0 } ya)
                return new EnvioCartasDto(ya, []);
            throw ReglaException.Conflicto("YA_TIENE_DP", "Uno de los comparendos acaba de quedar con derecho de petición: solo admite uno. Vuelve a armar la carta.");
        }
    }

    /// <summary>
    /// Vuelve a poner en cola una carta cuyo envío falló: mismo radicado, texto, membrete y firmante. Los correos del organismo son los de
    /// hoy, porque una dirección mala es la causa más común; si cambian, el PDF se arma otra vez con la dirección nueva.
    /// </summary>
    /// <param name="antes">Se revisa con la transacción abierta. Si lanza, la carta queda como estaba.</param>
    public async Task ReintentarAsync(Guid tenantId, Guid cartaId, Actor actor, CancellationToken ct, Func<Task>? antes = null)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var carta = await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cartaId && c.TenantId == tenantId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
        ExigirFallida(carta);
        // Las que ya existían antes de DP 2.0 no guardaron estos datos: se reintentan como siempre, con su tipología.
        var anterior = carta.DatosDocumento is null;
        if (anterior && carta.TipologiaId is null)
            throw ReglaException.Conflicto("CARTA_NO_REINTENTABLE", "Esta carta es anterior y no guarda los datos para volver a enviarla.");
        if (!anterior)
            await ExigirQueApliquenAsync(carta, ct).ConfigureAwait(false);
        var canal = (await canales.DeAsync([carta.OrganismoTransitoId], ct).ConfigureAwait(false))[carta.OrganismoTransitoId];
        if (canal is { Canal: CanalRadicacionDp.Correo, Destino.Count: 0 })
            throw new ReglaException("OT_SIN_CORREO", "El organismo de tránsito no tiene correo de radicación.");

        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var x = await estados.AbrirAsync(tenantId, cartaId, ct, conSusFilas: true).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
            if (antes is not null)
                await antes().ConfigureAwait(false);
            // Con el candado puesto: dos personas (o un doble clic) no la mandan dos veces, y nadie paga un comparendo entre la revisión y el envío.
            ExigirFallida(x.Carta);
            if (!anterior)
                await ExigirQueApliquenAsync(x.Carta, ct).ConfigureAwait(false);
            await EstadosCarta.ExigirSinCorreoEnColaAsync(db.Comunicaciones.Where(m => m.TenantId == tenantId && m.CartaId == cartaId), ct).ConfigureAwait(false);
            (x.Carta.ActualizadoEn, x.Carta.ActualizadoPor) = (reloj.Ahora, actor.UsuarioId);
            PonerCanal(x, canal);
            if (anterior)
            {
                // Su texto sale de una plantilla y su PDF ya existe: es el reintento de a uno, que también deja al día la carta.
                if (canal.Canal == CanalRadicacionDp.Correo)
                    await servicio.ReintentarAsync(x.Renglones[0].Comparendo, x.Renglones[0].Dp, actor, ct).ConfigureAwait(false);
                else
                    await RadicarAnteriorAsync(x, ct).ConfigureAwait(false);
            }
            else
            {
                EstadosCarta.EnPreparacion(x, Tomada(actor));
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Lo que hace el trabajo de fondo con una carta «En preparación»: arma el PDF por fuera de la transacción y, en una corta, deja el
    /// correo en cola o la carta por radicar. Devuelve los correos que quedaron por salir.
    /// </summary>
    internal async Task<IReadOnlyList<Guid>> ArmarAsync(Guid cartaId, CancellationToken ct)
    {
        var carta = await db.CartasDp.AsNoTracking().FirstAsync(c => c.Id == cartaId, ct).ConfigureAwait(false);
        var solicitud = await preparador.SolicitudAsync(carta, ct).ConfigureAwait(false);
        var (documentoId, textoId, membreteId) = (carta.DocumentoArchivoId, carta.TextoVersionId, carta.MembreteId);
        if (documentoId is null)
        {
            var documento = await compositor.CartaAsync(solicitud, ct).ConfigureAwait(false);
            (textoId, membreteId) = (documento.TextoVersionId, documento.MembreteId);
            documentoId = await archivos.GuardarAsync(carta.TenantId, "derecho_peticion", $"{carta.Radicado}.pdf", "application/pdf", documento.Pdf, ct, carta.EnviadoPor).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        CorreoPreparado? porSalir = null;
        if (carta.Canal == CanalRadicacionDp.Correo)
        {
            porSalir = await correo.PrepararAsync(await CorreoAsync(carta, solicitud, documentoId.Value, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return await db.Database.CreateExecutionStrategy().ExecuteAsync<IReadOnlyList<Guid>>(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var x = await estados.AbrirAsync(carta.TenantId, cartaId, ct).ConfigureAwait(false);
            // Si tardó tanto que otro la tomó y ya la despachó, o alguien la reintentó con otra dirección, aquí no hay nada que hacer: el
            // correo sale una sola vez, y a donde va hoy.
            if (x is null || x.Carta.Estado != EstadoCartaDp.EnPreparacion || EstadosCarta.Cambio(carta, x.Carta))
                return [];
            (x.Carta.DocumentoArchivoId, x.Carta.TextoVersionId, x.Carta.MembreteId) = (documentoId, textoId, membreteId);
            foreach (var (dp, _) in x.Renglones)
                dp.DocumentoArchivoId = documentoId;

            List<Guid> ids = [];
            if (porSalir is null)
            {
                estados.PorRadicar(x);
            }
            else
            {
                ids = [.. correo.Registrar(porSalir).Select(m => m.Id)];
                EstadosCarta.Enviando(x, ids);
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return ids;
        }).ConfigureAwait(false);
    }

    /// <summary>No se pudo armar: queda como envío fallido, con su motivo.</summary>
    internal async Task FallarAsync(Guid cartaId, string motivo, bool reintentable, CancellationToken ct)
    {
        var tenantId = await db.CartasDp.AsNoTracking().Where(c => c.Id == cartaId).Select(c => c.TenantId).FirstAsync(ct).ConfigureAwait(false);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            if (await estados.AbrirAsync(tenantId, cartaId, ct).ConfigureAwait(false) is not { Carta.Estado: EstadoCartaDp.EnPreparacion } x)
                return;
            estados.EnvioFallido(x, motivo, reintentable);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>Las que van a salir. Con claves, exactamente esas o ninguna: quien envía aprobó un contenido concreto.</summary>
    private async Task<IReadOnlyList<GrupoCarta>> ElegirAsync(Guid tenantId, IReadOnlyList<GrupoCarta> grupos, IReadOnlyList<FueraDto> fuera, IReadOnlyList<string>? claves, Actor actor, CancellationToken ct)
    {
        var pedidas = grupos;
        if (claves is { Count: > 0 })
        {
            pedidas = [.. grupos.Where(g => claves.Contains(g.Carta.Clave))];
            if (pedidas.Count != claves.Distinct().Count())
                throw ReglaException.Conflicto("CARTA_CAMBIO", $"Los comparendos de una de las cartas cambiaron.{(fuera.Count > 0 ? $" {fuera[0].Numero}: {fuera[0].Motivo}" : string.Empty)} Vuelve a armarla antes de enviar.");
        }

        var sinRepresentante = pedidas.Where(g => g.Carta.Bloqueos.Any(b => b.Codigo == "SIN_REPRESENTANTE_LEGAL")).SelectMany(g => g.Items.Select(x => x.Comparendo.Id)).ToList();
        if (sinRepresentante.Count > 0)
            await servicio.BloqueoSinRepresentanteAsync(await db.Comparendos.Where(c => c.TenantId == tenantId && sinRepresentante.Contains(c.Id)).ToListAsync(ct).ConfigureAwait(false), actor, ct).ConfigureAwait(false);

        var elegidas = pedidas.Where(g => g.Carta.Bloqueos.Count == 0).ToList();
        if (elegidas.Count > 0 && (claves is not { Count: > 0 } || elegidas.Count == pedidas.Count))
            return elegidas;
        if (pedidas.FirstOrDefault(g => g.Carta.Bloqueos.Count > 0) is { } bloqueada)
            throw new ReglaException(bloqueada.Carta.Bloqueos[0].Codigo, bloqueada.Carta.Bloqueos[0].Mensaje);
        // Ninguno entró a una carta: se responde con el motivo del primero, como en el envío de a uno.
        throw fuera[0].Codigo == "YA_TIENE_DP"
            ? ReglaException.Conflicto(fuera[0].Codigo, fuera[0].Motivo)
            : new ReglaException(fuera[0].Codigo, fuera[0].Motivo);
    }

    private static bool EsAutomatico(Actor actor) => actor.Tipo == ActorTipo.Scheduler;

    /// <summary>El envío automático arma su carta enseguida, para saber si salió; las de una persona van a la cola.</summary>
    private DateTimeOffset? Tomada(Actor actor) => EsAutomatico(actor) ? reloj.Ahora : null;

    /// <summary>Los comparendos con el candado puesto, siempre en el mismo orden para que dos envíos no se crucen.</summary>
    /// <param name="sinEsperar">No espera al que otro tiene tomado: queda por fuera y la carta no se crea.</param>
    private async Task<Dictionary<Guid, Comparendo>> BloquearAsync(Guid tenantId, IReadOnlyList<GrupoCarta> cartas, bool sinEsperar, CancellationToken ct)
    {
        var ids = cartas.SelectMany(g => g.Items.Select(x => x.Comparendo.Id)).ToArray();
        var consulta = sinEsperar
            ? db.Comparendos.FromSqlInterpolated($"SELECT * FROM comparendos.comparendo WHERE tenant_id = {tenantId} AND id = ANY({ids}) ORDER BY id FOR UPDATE SKIP LOCKED")
            : db.Comparendos.FromSqlInterpolated($"SELECT * FROM comparendos.comparendo WHERE tenant_id = {tenantId} AND id = ANY({ids}) ORDER BY id FOR UPDATE");
        return (await consulta.ToListAsync(ct).ConfigureAwait(false)).ToDictionary(c => c.Id);
    }

    /// <summary>Entre que se preparó y se bloqueó pasan milisegundos, pero alguien pudo pagarlo o enviarlo por otro lado.</summary>
    private async Task ExigirSinCambiosAsync(Guid tenantId, IReadOnlyList<GrupoCarta> cartas, Dictionary<Guid, Comparendo> ahora, CancellationToken ct)
    {
        var ids = ahora.Keys.ToList();
        var conDp = await db.DerechosPeticion.AsNoTracking().Where(d => d.TenantId == tenantId && ids.Contains(d.ComparendoId)).Select(d => d.ComparendoId).ToListAsync(ct).ConfigureAwait(false);
        if (conDp.Count > 0)
            throw ReglaException.Conflicto("YA_TIENE_DP", $"{ahora[conDp[0]].Numero} ya tiene un derecho de petición: solo admite uno. Vuelve a armar la carta.");
        foreach (var antes in cartas.SelectMany(g => g.Items.Select(x => x.Comparendo)))
        {
            if (!ahora.TryGetValue(antes.Id, out var c) || !c.Activo || c.Pagado || c.OrganismoTransitoId != antes.OrganismoTransitoId)
                throw ReglaException.Conflicto("CARTA_CAMBIO", $"El comparendo {antes.Numero} cambió mientras se enviaba. Vuelve a armar la carta.");
        }
    }

    /// <summary>El PDF de un escrito a mano se arma ya, con las plantillas y los datos de este momento; el trabajo de fondo solo lo envía.</summary>
    private async Task<CartaNueva> EscritoAsync(Guid tenantId, GrupoCarta g, string radicado, Actor actor, CancellationToken ct)
    {
        var documento = await escritos.DocumentoAsync(g, radicado, vistaPrevia: false, ct).ConfigureAwait(false);
        var id = await archivos.GuardarAsync(tenantId, "derecho_peticion", $"{radicado}.pdf", "application/pdf", documento.Pdf, ct, actor.UsuarioId).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new CartaNueva(g, radicado, documento.MembreteId, id, documento.VersionId);
    }

    /// <param name="DocumentoId">Solo en los escritos a mano: el PDF ya está hecho.</param>
    private sealed record CartaNueva(GrupoCarta Grupo, string Radicado, Guid? MembreteId, Guid? DocumentoId = null, Guid? PlantillaVersionId = null);

    private CartaDp Crear(Guid tenantId, CartaNueva nueva, Guid solicitud, short parte, Actor actor, Dictionary<Guid, Comparendo> comparendos, Func<Comparendo, string> estadoLegal)
    {
        var g = nueva.Grupo;
        var (peticionario, datos) = preparador.Congelar(g, reloj.Hoy);
        var carta = new CartaDp
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Radicado = nueva.Radicado,
            TipologiaId = g.Escrito?.Tipologia.Id,
            DocumentoArchivoId = nueva.DocumentoId,
            Canal = g.Canal.Canal,
            Total = g.Items.Count,
            CorreosDestino = [.. g.Canal.Destino],
            CorreosCopia = [.. g.Canal.Copia],
            TextoVersionId = g.TextoVersionId,
            MembreteId = nueva.MembreteId,
            RepresentanteLegalId = g.Representante?.Id,
            PeticionarioSnapshot = DatosCongelados.AJson(peticionario),
            DatosDocumento = DatosCongelados.AJson(datos),
            Anexos = DatosCongelados.AJson(g.Anexos),
            EnviadoPor = actor.UsuarioId,
            ClaveSolicitud = solicitud,
            ParteSolicitud = parte,
            PropietarioDocumento = g.Carta.PropietarioDocumento,
            PropietarioNombre = g.Carta.PropietarioNombre is { Length: > 200 } n ? n[..200] : g.Carta.PropietarioNombre,
            OrganismoTransitoId = g.Canal.Organismo.Id,
            ValorTotal = g.Carta.ValorTotal,
            EnvioAutomatico = EsAutomatico(actor),
            CreadoEn = reloj.Ahora,
            CreadoPor = actor.UsuarioId,
        };
        var renglones = new List<RenglonAbierto>();
        foreach (var r in datos.Renglones)
        {
            var c = comparendos[r.ComparendoId];
            c.Gestionado = true;
            renglones.Add(new RenglonAbierto(new DerechoPeticion
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                ComparendoId = c.Id,
                CartaId = carta.Id,
                Orden = r.Orden,
                Argumentos = [.. r.Letras.Select(l => l.ToString())],
                Radicado = nueva.Radicado,
                TipologiaId = carta.TipologiaId,
                PlantillaVersionId = nueva.PlantillaVersionId,
                DocumentoArchivoId = nueva.DocumentoId,
                OrganismoTransitoId = carta.OrganismoTransitoId,
                CorreosDestino = [.. carta.CorreosDestino],
                RepresentanteLegalId = carta.RepresentanteLegalId,
                PeticionarioSnapshot = carta.PeticionarioSnapshot,
                EstadoLegalAlRadicar = estadoLegal(c),
                ValorAlRadicar = r.Valor,
                EnviadoPor = actor.UsuarioId ?? Guid.Empty,
                EnvioAutomatico = carta.EnvioAutomatico,
                CreadoEn = carta.CreadoEn,
                CreadoPor = actor.UsuarioId,
            }, c));
        }

        EstadosCarta.EnPreparacion(new CartaAbierta(carta, renglones), Tomada(actor));
        db.CartasDp.Add(carta);
        db.DerechosPeticion.AddRange(renglones.Select(r => r.Dp));
        return carta;
    }

    /// <summary>Una carta anterior a DP 2.0 cuyo organismo ya no recibe por correo: el mismo PDF, para que alguien lo radique.</summary>
    private async Task RadicarAnteriorAsync(CartaAbierta x, CancellationToken ct)
    {
        var (dp, comparendo) = x.Renglones[0];
        if (x.Carta.DocumentoArchivoId is null)
            throw ReglaException.Conflicto("CARTA_NO_REINTENTABLE", "Esta carta es anterior y no guarda los datos para volver a enviarla.");
        var p = await servicio.PrepararAsync(comparendo, dp.TipologiaId!.Value, reintento: true, ct).ConfigureAwait(false);
        if (p.Bloqueos.FirstOrDefault(b => b.Codigo != "OT_SIN_CORREO") is { } bloqueo)
            throw new ReglaException(bloqueo.Codigo, bloqueo.Mensaje);
        estados.PorRadicar(x);
    }

    /// <summary>A dónde va hoy, en la carta y en sus renglones.</summary>
    private static void PonerCanal(CartaAbierta x, CanalOrganismo canal)
    {
        var cambio = x.Carta.Canal != canal.Canal || !x.Carta.CorreosDestino.SequenceEqual(canal.Destino);
        (x.Carta.Canal, x.Carta.CorreosDestino, x.Carta.CorreosCopia) = (canal.Canal, [.. canal.Destino], [.. canal.Copia]);
        foreach (var (dp, _) in x.Renglones)
            dp.CorreosDestino = [.. canal.Destino];
        // Las anteriores a DP 2.0 no guardan con qué rehacer su PDF: sale el mismo.
        if (!cambio || x.Carta.DatosDocumento is null)
            return;
        var datos = DatosCongelados.Leer<DatosDocumentoCarta>(x.Carta.DatosDocumento);
        x.Carta.DatosDocumento = DatosCongelados.AJson(datos with { Destinatario = datos.Destinatario with { Correo = canal.CorreoEnLaCarta } });
        // El PDF de un escrito a mano no se rehace: su plantilla y sus datos pudieron cambiar.
        if (x.Carta.TipologiaId is null)
            x.Carta.DocumentoArchivoId = null;
        foreach (var (dp, _) in x.Renglones)
            dp.DocumentoArchivoId = x.Carta.DocumentoArchivoId;
    }

    private async Task<CorreoNuevo> CorreoAsync(CartaDp carta, SolicitudCarta solicitud, Guid documentoId, CancellationToken ct)
    {
        var (asunto, html, plantilla) = carta.TipologiaId is null ? await DelTextoAsync().ConfigureAwait(false) : await DeLaPlantillaAsync().ConfigureAwait(false);
        var anexos = DatosCongelados.Leer<List<AnexoDto>>(carta.Anexos);
        List<Guid> ids = [documentoId, .. anexos.Select(a => a.ArchivoId)];
        var guardados = await db.Archivos.AsNoTracking().Where(a => a.TenantId == carta.TenantId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct).ConfigureAwait(false);
        var pesa = guardados.Values.Sum(a => a.TamanoBytes) + System.Text.Encoding.UTF8.GetByteCount(html);
        if (pesa > TopeCorreoBytes)
            throw new ReglaException("CORREO_MUY_PESADO", $"La carta y sus anexos pesan {Math.Ceiling(pesa / 1_000_000m)} MB y por correo caben {TopeCorreoBytes / 1_000_000} MB. Carga anexos más livianos.");

        var organismo = await db.OrganismosTransito.AsNoTracking().Where(o => o.Id == carta.OrganismoTransitoId).Select(o => o.Nombre).FirstAsync(ct).ConfigureAwait(false);
        var config = await capacidades.DeAsync(carta.TenantId, ct).ConfigureAwait(false);
        return new CorreoNuevo
        {
            TenantId = carta.TenantId,
            CartaId = carta.Id,
            // Con un solo comparendo el correo se sigue viendo en su ficha.
            ComparendoId = solicitud.Renglones is [var unico] ? unico.ComparendoId : null,
            Tipo = TipoComunicacion.DpOt,
            Plantilla = "comparendos.dp_ot",
            PlantillaVersionId = plantilla,
            Para = [.. carta.CorreosDestino.Select(d => new Destinatario(d, organismo))],
            Cc = [.. carta.CorreosCopia, .. EmpresasEndpoints.CopiasPara(config.Cc, TipoComunicacion.DpOt)],
            Bcc = EmpresasEndpoints.CopiasPara(config.Bcc, TipoComunicacion.DpOt),
            Asunto = asunto,
            Html = html,
            // Ya están guardados: solo viaja su referencia.
            Adjuntos = [new AdjuntoCorreo($"{carta.Radicado}.pdf", "application/pdf", [], documentoId),
                .. anexos.Where(a => guardados.ContainsKey(a.ArchivoId)).Select(a => new AdjuntoCorreo($"{a.Nombre}{Path.GetExtension(guardados[a.ArchivoId].NombreOriginal)}", guardados[a.ArchivoId].ContentType, [], a.ArchivoId))],
            Canal = config.CanalCorreo,
            RemitenteNombre = config.RemitenteNombre ?? config.EmpresaNombre,
            CreadoPor = carta.EnviadoPor,
        };

        async Task<(string Asunto, string Html, Guid? Plantilla)> DelTextoAsync()
        {
            var c = await compositor.CorreoCartaAsync(solicitud, ct).ConfigureAwait(false);
            return (c.Asunto, c.Html, null);
        }

        async Task<(string Asunto, string Html, Guid? Plantilla)> DeLaPlantillaAsync()
        {
            var c = await escritos.CorreoAsync(carta, ct).ConfigureAwait(false);
            return (c.Asunto!, c.Html, c.VersionId);
        }
    }

    private Task<List<CartaCreadaDto>> CreadasAsync(Guid tenantId, Guid solicitud, CancellationToken ct) =>
        db.CartasDp.AsNoTracking().Where(c => c.TenantId == tenantId && c.ClaveSolicitud == solicitud).OrderBy(c => c.ParteSolicitud)
            .Select(c => new CartaCreadaDto(c.Id, c.Radicado, c.Estado.ToString(), c.Total)).ToListAsync(ct);

    private static CartaCreadaDto Dto(CartaDp c) => new(c.Id, c.Radicado, c.Estado.ToString(), c.Total);

    /// <summary>Lo que afirma la carta tiene que seguir siendo cierto cada vez que se vuelve a enviar, desde su ficha o desde el Centro de Mensajes.</summary>
    internal async Task ExigirQueApliquenAsync(CartaDp carta, CancellationToken ct)
    {
        var cambiaron = await preparador.YaNoAplicanAsync(carta, ct).ConfigureAwait(false);
        if (cambiaron.Count > 0)
            throw ReglaException.Conflicto("COMPARENDOS_YA_NO_APLICAN",
                $"Esta carta ya no se puede enviar igual. {string.Join(" ", cambiaron.Take(10).Select(f => $"{f.Numero}: {f.Motivo}"))}{(cambiaron.Count > 10 ? $" Y {cambiaron.Count - 10} más." : string.Empty)} Descártala y arma otra.");
    }

    private static void ExigirFallida(CartaDp carta)
    {
        if (carta.Estado != EstadoCartaDp.EnvioFallido)
            throw ReglaException.Conflicto("CARTA_NO_REINTENTABLE", "Solo se reintenta una carta cuyo envío falló.");
    }

    private static bool EsMismaSolicitud(Exception ex) =>
        ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg } && pg.ConstraintName?.Contains("clave_solicitud", StringComparison.Ordinal) == true;
}

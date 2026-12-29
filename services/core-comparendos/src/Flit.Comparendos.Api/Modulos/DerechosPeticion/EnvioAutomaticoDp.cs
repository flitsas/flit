using System.Net;
using Flit.Comparendos.Api.Modulos.Buzon;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plazos;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>
/// Envío automático de derechos de petición (Epic #14606; en cartas desde DP 2.0). Una corrida por día hábil (y «Ejecutar ahora» del
/// SuperAdmin, que SÍ envía correos): en cada empresa que lo tiene encendido y con un texto aprobado, arma las cartas de sus comparendos
/// pendientes con <see cref="PreparadorCartas"/> y las envía por correo. Apagado por defecto: sin <c>DpAutomaticoActivo</c> no toca nada.
/// Con su propio interruptor (<c>DpInsistenciaAutomaticaActiva</c>), también insiste en las cartas vencidas.
/// </summary>
/// <remarks>
/// <para>Es más estricto que una persona: espera mientras una fotomulta tenga el 50 % de descuento (todavía se puede trasladar al
/// conductor), exige representante con firma, y solo escribe a organismos marcados que reciben por correo.</para>
/// <para>No duplica: los comparendos de cada carta se reclaman con <c>FOR UPDATE SKIP LOCKED</c>; si otro tiene alguno, la carta se arma
/// en la siguiente corrida. El tope diario cuenta cartas e insistencias y se mira en la misma transacción, con un candado por empresa: dos corridas a la
/// vez no lo pasan. Lo que no cabe queda para el siguiente día hábil, empezando por los comparendos más antiguos.</para>
/// </remarks>
public sealed partial class EnvioAutomaticoDp(
    ComparendosDb db,
    PreparadorCartas preparador,
    EnvioCartas envio,
    ProcesadorCartas procesador,
    PreparadorInsistencia preparadorInsistencia,
    InsistenciasCarta insistencias,
    IBuzonCorreo buzon,
    IConfiguration configuration,
    CanalesDp canales,
    ITextosDp textos,
    CalendarioService calendario,
    Capacidades capacidades,
    ServicioCorreo correo,
    IUsuariosEmpresa usuarios,
    IProductosHabilitados productos,
    Timeline timeline,
    DespachadorCorreos despachador,
    IMarcaEmpresa marca,
    Reloj reloj,
    ILogger<EnvioAutomaticoDp> logger) : IEjecutorTrabajo
{
    /// <summary>Una carta en «Enviando» más de este tiempo sin que el correo reaccione se marca para revisión.</summary>
    public static readonly TimeSpan EsperaReaccion = TimeSpan.FromHours(2);

    /// <summary>Cartas seguidas sin salir tras las cuales se corta la corrida de la empresa: casi seguro es un servicio caído.</summary>
    public const int MaxErroresConsecutivos = 5;

    private const string SinCupo = "TOPE_DIARIO";
    private const string Apagado = "ENVIO_AUTOMATICO_APAGADO";
    private const string TopeDeHoy = "se llegó al tope de hoy";

    /// <summary>No son para avisar: no hay nada que corregir, o alguien ya se encargó.</summary>
    private static readonly string[] EnSilencio = ["SIN_ARGUMENTOS", "YA_TIENE_DP", "COMPARENDO_PAGADO", "COMPARENDO_INACTIVO"];

    /// <summary>
    /// ¿Es la carrera esperada con otro envío del mismo comparendo? Solo la violación del índice único DEL COMPARENDO, o el aborto
    /// de Postgres al cruzarse candados (40P01) o por serialización (40001). Cualquier otra restricción (p. ej. la del radicado) es
    /// un error real y no se disfraza de «ya tiene DP».
    /// </summary>
    internal static bool EsCarreraDeComparendo(Exception ex) => ex is DbUpdateException { InnerException: PostgresException pg } ? EsCarrera(pg) : ex is PostgresException directa && EsCarrera(directa);

    private static bool EsCarrera(PostgresException pg) =>
        pg.SqlState is PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure
        || (pg.SqlState == PostgresErrorCodes.UniqueViolation && pg.ConstraintName == "ix_derecho_peticion_comparendo_id");

    public bool Atiende(TipoTrabajo tipo) => tipo == TipoTrabajo.EnvioAutomaticoDp;

    public async Task EjecutarAsync(SolicitudTrabajo solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var empresas = await db.ConfiguracionesEmpresa.AsNoTracking()
            .Where(e => (e.DpAutomaticoActivo || e.DpInsistenciaAutomaticaActiva) && e.HasRightPetitionModule && (solicitud.TenantId == null || e.TenantId == solicitud.TenantId))
            .Select(e => new { e.TenantId, Cartas = e.DpAutomaticoActivo, Insistencias = e.DpInsistenciaAutomaticaActiva }).ToListAsync(ct).ConfigureAwait(false);
        int bien = 0, mal = 0;
        foreach (var (tenant, conCartas, conInsistencias) in empresas.Select(e => (e.TenantId, e.Cartas, e.Insistencias)))
        {
            try
            {
                if (!await productos.ComparendosHabilitadoAsync(tenant, ct).ConfigureAwait(false))
                {
                    // Puede ser que la empresa de verdad no tenga el producto o que Identidad no responda (ambas dan «no»). Antes esto
                    // pasaba en silencio y el trabajo parecía no hacer nada.
                    mal++;
                    LogProductoNoHabilitado(logger, tenant);
                    continue;
                }

                var r = await EmpresaAsync(tenant, conCartas, conInsistencias, ct).ConfigureAwait(false);
                LogResumen(logger, tenant, r.Enviadas, r.SinSalir.Count, r.Omitidos.Count, r.Insistidas, r.SinInsistir.Count, r.Rescatadas, r.TopeAlcanzado);
                if (r.Detenida || r.InsistenciasDetenidas)
                    mal++;
                else
                    bien++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Una empresa que falla no frena a las demás.
                mal++;
                db.ChangeTracker.Clear();
                LogFallo(logger, tenant, ex);
            }
        }

        // Observabilidad: la pantalla de Trabajos muestra el último resultado (antes quedaba vacío para este trabajo).
        if (bien + mal > 0)
        {
            var resultado = mal == 0 ? ResultadoCiclo.Exitoso : bien == 0 ? ResultadoCiclo.Fallido : ResultadoCiclo.Parcial;
            await db.TrabajosProgramados.Where(t => t.Tipo == TipoTrabajo.EnvioAutomaticoDp)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.UltimoResultado, resultado), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Un comparendo que no se envió y por qué (queda en su línea de tiempo).</summary>
    private sealed record Omision(Guid ComparendoId, string Numero, string Codigo, string Motivo);

    /// <summary>Comparendos pendientes cuyo organismo no recibe DP por correo (o no tiene correo de radicación), por organismo.</summary>
    private sealed record OrganismoBloqueado(string Nombre, int Comparendos, string Correccion);

    /// <summary>Lo que va pasando en una empresa durante la corrida.</summary>
    private sealed class Corrida(Guid tenant)
    {
        private int _erroresSeguidos;

        public Guid Tenant { get; } = tenant;
        public int Enviadas { get; set; }
        public List<Omision> Omitidos { get; } = [];
        public List<(string Radicado, string Motivo)> SinSalir { get; } = [];
        public List<OrganismoBloqueado> Bloqueados { get; } = [];
        public int Insistidas { get; set; }

        /// <summary>Se llegó al tope de hoy o apagaron la insistencia a mitad de la corrida.</summary>
        public bool SinMasInsistencias { get; set; }

        /// <summary>Un error no dejó revisar todas las cartas vencidas.</summary>
        public bool InsistenciasDetenidas { get; set; }

        /// <summary>Cartas vencidas en las que el sistema no insistió y tiene que decidir una persona.</summary>
        public List<(string Radicado, string Motivo)> SinInsistir { get; } = [];

        /// <summary>Comparendos que esperan porque la empresa no tiene un texto aprobado.</summary>
        public int SinTexto { get; set; }
        public int Rescatadas { get; set; }
        public bool TopeAlcanzado { get; set; }
        public bool Detenida { get; private set; }

        /// <summary>Cómo le fue a una carta nueva. Falso = van demasiadas seguidas sin salir: no se sigue golpeando un servicio caído.</summary>
        public bool Anotar(bool salio) => !(Detenida = (_erroresSeguidos = salio ? 0 : _erroresSeguidos + 1) >= MaxErroresConsecutivos);
    }

    private async Task<Corrida> EmpresaAsync(Guid tenant, bool conCartas, bool conInsistencias, CancellationToken ct)
    {
        var r = new Corrida(tenant) { Rescatadas = await RescatarSinReaccionAsync(tenant, ct).ConfigureAwait(false) };
        // Primero las insistencias: su plazo ya venció y son pocas al lado de lo pendiente.
        if (conInsistencias)
            await InsistirAsync(r, ct).ConfigureAwait(false);
        if (conCartas)
            await CartasAsync(r, ct).ConfigureAwait(false);
        await AvisarAsync(r, ct).ConfigureAwait(false);
        return r;
    }

    private async Task CartasAsync(Corrida r, CancellationToken ct)
    {
        var tenant = r.Tenant;
        // Una carta por radicar o fallida todavía no marca el comparendo; una petición de antes de FLIT lo marca sin tener fila aquí.
        var pendientes = db.Comparendos.AsNoTracking()
            .Where(c => c.TenantId == tenant && c.Activo && !c.Pagado && !c.TieneDp && !db.DerechosPeticion.Any(d => d.ComparendoId == c.Id));
        if (await textos.VigenteAsync(tenant, ct).ConfigureAwait(false) is null)
        {
            r.SinTexto = await pendientes.CountAsync(ct).ConfigureAwait(false);
        }
        else
        {
            var admitidos = await OrganismosAsync(r, pendientes, ct).ConfigureAwait(false);
            await ReintentarAsync(r, ct).ConfigureAwait(false);
            await EnviarAsync(r, pendientes.Where(c => c.OrganismoTransitoId != null && admitidos.Contains(c.OrganismoTransitoId.Value)), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Los organismos a los que se les puede escribir. Los demás quedan en el resumen, con lo que hay que corregir.</summary>
    private async Task<List<Guid>> OrganismosAsync(Corrida r, IQueryable<Comparendo> pendientes, CancellationToken ct)
    {
        var porOrganismo = await pendientes.GroupBy(c => c.OrganismoTransitoId).Select(g => new { Id = g.Key, N = g.Count() }).ToListAsync(ct).ConfigureAwait(false);
        var correcciones = await CorreccionesAsync([.. porOrganismo.Select(x => x.Id).OfType<Guid>()], ct).ConfigureAwait(false);
        var admitidos = new List<Guid>();
        foreach (var x in porOrganismo.OrderByDescending(x => x.N))
        {
            if (x.Id is not { } id)
            {
                r.Bloqueados.Add(new OrganismoBloqueado("Sin organismo identificado", x.N, "identifica el organismo de tránsito de esos comparendos"));
                continue;
            }

            var (nombre, correccion) = correcciones[id];
            if (correccion is null)
                admitidos.Add(id);
            else
                r.Bloqueados.Add(new OrganismoBloqueado(nombre, x.N, correccion));
        }

        return admitidos;
    }

    /// <summary>Lo que hay que corregir para que cada organismo reciba cartas automáticas. Vacío = ya las recibe.</summary>
    private async Task<Dictionary<Guid, (string Nombre, string? Correccion)>> CorreccionesAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var conMarca = await db.OrganismosTransitoDp.AsNoTracking().Where(x => ids.Contains(x.OrganismoTransitoId) && x.AdmiteDpPorCorreo).Select(x => x.OrganismoTransitoId).ToListAsync(ct).ConfigureAwait(false);
        return (await canales.DeAsync(ids, ct).ConfigureAwait(false)).ToDictionary(x => x.Key, x => (x.Value.Organismo.Nombre,
            x.Value.Canal == CanalRadicacionDp.Portal ? "arma la carta desde la bandeja y radícala en el portal del organismo"
            : x.Value.Canal != CanalRadicacionDp.Correo ? "arma la carta desde la bandeja y radícala ante el organismo"
            : !conMarca.Contains(x.Key) ? $"marca el organismo «{x.Value.Organismo.Nombre}» como que admite derechos de petición por correo{(x.Value.Destino.Count == 0 ? " y carga su correo de radicación" : string.Empty)}"
            : x.Value.Destino.Count == 0 ? $"carga el correo de radicación del organismo «{x.Value.Organismo.Nombre}»"
            : null));
    }

    /// <summary>
    /// Las cartas automáticas de otra corrida que no llegaron a tener correo (falló el PDF o el almacén): nadie las recibió. Salen con su
    /// mismo radicado y cuentan en el tope de hoy. Las que no se reintentan solas van en el resumen: su correo pudo fallar cuando ya se
    /// había enviado el de ese día.
    /// </summary>
    /// <remarks>
    /// Con demasiadas seguidas sin salir deja las demás para otro día, pero no detiene las nuevas: pueden fallar por algo suyo y no porque un
    /// servicio esté caído. Empieza por la que lleva más tiempo sin intentarse, para que las que fallan siempre no tapen a las otras.
    /// </remarks>
    private async Task ReintentarAsync(Corrida r, CancellationToken ct)
    {
        var fallidas = await db.CartasDp.AsNoTracking()
            .Where(c => c.TenantId == r.Tenant && c.EnvioAutomatico && c.Estado == EstadoCartaDp.EnvioFallido && c.DatosDocumento != null)
            .OrderBy(c => c.ActualizadoEn ?? c.CreadoEn).ThenBy(c => c.CreadoEn)
            .Select(c => new { Carta = c, TuvoCorreo = db.Comunicaciones.Any(m => m.TenantId == r.Tenant && m.CartaId == c.Id && m.Tipo == TipoComunicacion.DpOt) }).ToListAsync(ct).ConfigureAwait(false);
        // La que tuvo correo pudo llegarle a alguien, y la otra volvería a fallar: las decide una persona.
        r.SinSalir.AddRange(fallidas.Where(x => x.TuvoCorreo || !EstadosCarta.Reintentable(x.Carta)).Select(x => (x.Carta.Radicado, $"{x.Carta.MotivoFallo}.")));
        var seguidas = 0;
        var reintentables = fallidas.Where(x => !x.TuvoCorreo && EstadosCarta.Reintentable(x.Carta)).Select(x => x.Carta).ToList();
        var correcciones = await CorreccionesAsync([.. reintentables.Select(c => c.OrganismoTransitoId).Distinct()], ct).ConfigureAwait(false);
        foreach (var (n, carta) in reintentables.Index())
        {
            var volvio = false;
            if (correcciones[carta.OrganismoTransitoId].Correccion is { } correccion)
            {
                r.SinSalir.Add((carta.Radicado, $"El organismo ya no recibe cartas automáticas: {correccion}."));
                continue;
            }

            try
            {
                await envio.ReintentarAsync(r.Tenant, carta.Id, Actor.Scheduler, ct, () => ExigirCupoAsync(r.Tenant, insistencia: false, ct, carta.Id)).ConfigureAwait(false);
                volvio = true;
            }
            catch (ReglaException ex) when (ex.Codigo is SinCupo or Apagado)
            {
                r.TopeAlcanzado = ex.Codigo == SinCupo;
                if (r.TopeAlcanzado)
                    r.SinSalir.AddRange(reintentables.Skip(n).Select(c => (c.Radicado, $"Quedó para la siguiente corrida: {TopeDeHoy}.")));
                return;
            }
            catch (ReglaException ex)
            {
                // Algo cambió desde que se armó: la revisa una persona, que puede descartarla.
                r.SinSalir.Add((carta.Radicado, ex.Message));
                continue;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Una que falla no frena a las demás, ni a las cartas nuevas, ni al resumen.
                db.ChangeTracker.Clear();
                LogCarta(logger, carta.OrganismoTransitoId, ex);
                r.SinSalir.Add((carta.Radicado, "Ocurrió un error al volver a enviarla; el equipo técnico lo revisará."));
                await PasarAlFinalAsync(carta, ct).ConfigureAwait(false);
            }

            seguidas = volvio && await ProcesarAsync(r, carta.Id, ct).ConfigureAwait(false) ? 0 : seguidas + 1;
            if (seguidas == MaxErroresConsecutivos)
                return;
        }
    }

    /// <summary>El intento se deshizo y la carta quedó con la fecha de antes: sin esto volvería a ir antes que las que no alcanzaron turno.</summary>
    private Task<int> PasarAlFinalAsync(CartaDp carta, CancellationToken ct) =>
        db.CartasDp.Where(c => c.Id == carta.Id && c.TenantId == carta.TenantId && c.Estado == EstadoCartaDp.EnvioFallido)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.ActualizadoEn, reloj.Ahora), ct);

    private async Task EnviarAsync(Corrida r, IQueryable<Comparendo> pendientes, CancellationToken ct)
    {
        var motor = await calendario.MotorAsync(ct).ConfigureAwait(false);
        // «No sé si es fotomulta» se trata como fotomulta, igual que en los plazos.
        bool Espera(Comparendo c) => c.EsFotomulta != false && motor.Evaluar(Plazos.Fechas(c), reloj.Hoy).DescuentoVigente == Descuento.Cincuenta;

        // Los de un mismo propietario y organismo van juntos, para que queden en la misma carta; primero quien tenga el más antiguo.
        var candidatos = (await pendientes.OrderBy(c => c.CreadoEn).ThenBy(c => c.Id).ToListAsync(ct).ConfigureAwait(false)).Where(c => !Espera(c))
            .GroupBy(c => (PropietarioCarta.Documento(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado), c.OrganismoTransitoId)).SelectMany(g => g).Select(c => c.Id).ToList();
        foreach (var bloque in candidatos.Chunk(PreparadorCartas.MaximoSeleccion))
        {
            var (grupos, fuera) = await preparador.AgruparAsync(r.Tenant, new PedidoPreparar(bloque), ct).ConfigureAwait(false);
            var revisados = grupos.Select(g => (Grupo: g, Impedimento: Impedimento(g))).ToList();
            await OmitirAsync(r,
                [.. fuera.Where(f => !EnSilencio.Contains(f.Codigo)).Select(f => new Omision(f.ComparendoId, f.Numero, f.Codigo, f.Motivo)),
                    .. revisados.Where(x => x.Impedimento is not null).SelectMany(x => DeLaCarta(x.Grupo, x.Impedimento!))], ct).ConfigureAwait(false);
            foreach (var (g, _) in revisados.Where(x => x.Impedimento is null).OrderBy(x => x.Grupo.Items.Min(i => i.Comparendo.CreadoEn)))
            {
                if (!await EnviarAsync(r, g, Espera, ct).ConfigureAwait(false))
                    return;
            }
        }
    }

    /// <summary>Una carta. Falso = no hay que seguir: se llegó al tope, lo apagaron o van demasiados errores.</summary>
    private async Task<bool> EnviarAsync(Corrida r, GrupoCarta g, Func<Comparendo, bool> espera, CancellationToken ct)
    {
        Guid carta;
        try
        {
            // El bloque pudo prepararse hace minutos: se mira todo otra vez justo antes. Si algo cambió, va en la siguiente corrida.
            var (ahora, _) = await preparador.AgruparAsync(r.Tenant, new PedidoPreparar([.. g.Items.Select(x => x.Comparendo.Id)]), ct).ConfigureAwait(false);
            if (ahora is not [var actual] || actual.Carta.Clave != g.Carta.Clave || Impedimento(actual) is not null || actual.Items.Any(x => espera(x.Comparendo)))
                return true;
            carta = (await envio.CrearAsync(r.Tenant, [actual], [], Guid.CreateVersion7(), Actor.Scheduler, () => ExigirCupoAsync(r.Tenant, insistencia: false, ct), ct).ConfigureAwait(false)).Cartas[0].Id;
        }
        catch (ReglaException ex) when (ex.Codigo is SinCupo or Apagado)
        {
            r.TopeAlcanzado = ex.Codigo == SinCupo;
            return false;
        }
        catch (ReglaException ex) when (ex.Codigo is "YA_TIENE_DP" or "CARTA_CAMBIO")
        {
            // Otra persona lo está enviando, lo pagaron o lo inactivaron en este momento: no es un error.
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Una carta que falla no frena a las demás ni deja la corrida muda cada día: queda anotado y sigue la siguiente.
            db.ChangeTracker.Clear();
            LogCarta(logger, g.Carta.OrganismoId, ex);
            await OmitirAsync(r, [.. DeLaCarta(g, new Bloqueo("ERROR_ENVIO", "ocurrió un error al preparar la carta; el equipo técnico lo revisará."))], ct).ConfigureAwait(false);
            return r.Anotar(salio: false);
        }

        return r.Anotar(await ProcesarAsync(r, carta, ct).ConfigureAwait(false));
    }

    /// <summary>Arma y despacha una carta que ya está creada. Falso = no salió.</summary>
    private async Task<bool> ProcesarAsync(Corrida r, Guid cartaId, CancellationToken ct)
    {
        var termino = true;
        try
        {
            await procesador.ProcesarAsync(cartaId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Ya está guardada: la retoma la cola de cartas o la de correos.
            termino = false;
            LogProceso(logger, cartaId, ex);
        }

        var x = await db.CartasDp.AsNoTracking().Where(c => c.TenantId == r.Tenant && c.Id == cartaId).Select(c => new { c.Estado, c.Radicado, c.MotivoFallo }).FirstAsync(ct).ConfigureAwait(false);
        if (x.Estado == EstadoCartaDp.EnvioFallido)
        {
            r.SinSalir.Add((x.Radicado, $"{x.MotivoFallo}."));
            return false;
        }

        if (termino)
            r.Enviadas++;
        return termino;
    }

    /// <summary>
    /// Con la transacción de la carta abierta: el candado por empresa hace que el conteo y la carta nueva no se pisen entre corridas, y
    /// apagar el interruptor, el módulo o bajar el tope a mitad de una corrida la corta en la siguiente carta.
    /// </summary>
    /// <remarks>Cuentan las creadas hoy y las de otro día que salieron hoy. La que vuelve a fallar no: no le quita el cupo a las nuevas.</remarks>
    /// <param name="esta">La que se reintenta: no se cuenta a sí misma.</param>
    private async Task ExigirCupoAsync(Guid tenant, bool insistencia, CancellationToken ct, Guid? esta = null)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({tenant.ToString()}, 14606))", ct).ConfigureAwait(false);
        var cfg = await db.ConfiguracionesEmpresa.AsNoTracking().Where(e => e.TenantId == tenant)
            .Select(e => new { Activo = insistencia ? e.DpInsistenciaAutomaticaActiva : e.DpAutomaticoActivo, e.HasRightPetitionModule, e.DpAutomaticoTopeDiario }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (cfg is not { Activo: true, HasRightPetitionModule: true })
            throw ReglaException.Conflicto(Apagado, "El envío automático se apagó.");
        var inicioHoy = InicioDeHoy();
        var deHoy = await db.CartasDp.CountAsync(c => c.TenantId == tenant && c.EnvioAutomatico && c.Id != esta && (c.CreadoEn >= inicioHoy || (c.TomadaEn >= inicioHoy && c.Estado != EstadoCartaDp.EnvioFallido)), ct).ConfigureAwait(false)
            + await db.CartaDpInsistencias.CountAsync(i => i.TenantId == tenant && i.EnvioAutomatico && i.Id != esta && (i.CreadoEn >= inicioHoy || (i.TomadaEn >= inicioHoy && i.Estado != EstadoCartaDp.EnvioFallido)), ct).ConfigureAwait(false);
        if (deHoy >= cfg.DpAutomaticoTopeDiario)
            throw ReglaException.Conflicto(SinCupo, "Se llegó al tope de envíos de hoy.");
    }

    private DateTimeOffset InicioDeHoy() => new DateTimeOffset(reloj.Hoy.ToDateTime(TimeOnly.MinValue), Domain.Tiempo.ColombiaTime.Offset).ToUniversalTime();

    /// <summary>Por qué una carta NO puede salir sola, o vacío si va. HU #14610: solo con un representante que firma.</summary>
    private static Bloqueo? Impedimento(GrupoCarta g) =>
        g.Representante is null ? new Bloqueo("SIN_REPRESENTANTE_LEGAL", "no hay un representante legal activo con permiso para firmar derechos de petición.")
        : g.Representante.FirmaArchivoId is null ? new Bloqueo("SIN_FIRMA_REPRESENTANTE", "el representante legal no tiene su firma cargada.")
        : g.Carta.Bloqueos is [var primero, ..] ? primero : null;

    private static IEnumerable<Omision> DeLaCarta(GrupoCarta g, Bloqueo b) => g.Items.Select(x => new Omision(x.Comparendo.Id, x.Comparendo.Numero, b.Codigo, b.Mensaje));

    /// <summary>Deja el motivo en la línea de tiempo de cada comparendo, una vez por motivo (no repite cada día lo mismo).</summary>
    private async Task OmitirAsync(Corrida r, IReadOnlyList<Omision> omisiones, CancellationToken ct)
    {
        if (omisiones.Count == 0)
            return;
        r.Omitidos.AddRange(omisiones);
        var ids = omisiones.Select(o => o.ComparendoId).ToList();
        var ultimas = (await db.Timeline.AsNoTracking().Where(t => t.TenantId == r.Tenant && ids.Contains(t.ComparendoId) && t.Tipo == TipoEventoTimeline.DpAutomaticoOmitido)
                .Select(t => new { t.ComparendoId, t.OcurridoEn, t.Descripcion }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(t => t.ComparendoId).ToDictionary(g => g.Key, g => g.MaxBy(t => t.OcurridoEn)!.Descripcion);
        var nuevas = omisiones.Select(o => (Omision: o, Descripcion: $"No se envió el derecho de petición automático: {o.Motivo}")).Where(x => ultimas.GetValueOrDefault(x.Omision.ComparendoId) != x.Descripcion).ToList();
        ids = [.. nuevas.Select(x => x.Omision.ComparendoId)];
        var comparendos = await db.Comparendos.Where(c => c.TenantId == r.Tenant && ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct).ConfigureAwait(false);
        foreach (var (o, descripcion) in nuevas)
            timeline.Agregar(comparendos[o.ComparendoId], TipoEventoTimeline.DpAutomaticoOmitido, descripcion, Actor.Scheduler, new { motivo = o.Codigo });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        db.ChangeTracker.Clear();
    }

    /// <summary>
    /// Cartas automáticas que siguen en «Enviando» pasado el plazo sin que el correo reaccione: no se reenvían (podrían haber salido);
    /// se marcan para revisión en la línea de tiempo, una sola vez cada una. Devuelve cuántas cartas son.
    /// </summary>
    private async Task<int> RescatarSinReaccionAsync(Guid tenant, CancellationToken ct)
    {
        var limite = reloj.Ahora - EsperaReaccion;
        // La que sigue «En preparación» no tiene correo todavía: la retoma la cola de cartas.
        var colgados = await (from d in db.DerechosPeticion
                              join c in db.Comparendos on d.ComparendoId equals c.Id
                              where d.TenantId == tenant && c.TenantId == tenant && d.EnvioAutomatico && d.Estado == EstadoDp.Enviando && d.CreadoEn < limite
                                  && (d.CartaId == null || db.CartasDp.Any(k => k.Id == d.CartaId && k.Estado == EstadoCartaDp.Enviando))
                                  && !db.Timeline.Any(t => t.RelacionadoId == d.Id && t.Tipo == TipoEventoTimeline.DpEnviandoSinReaccion)
                              select new { d.Id, d.Radicado, Comparendo = c }).ToListAsync(ct).ConfigureAwait(false);
        foreach (var d in colgados)
        {
            timeline.Agregar(d.Comparendo, TipoEventoTimeline.DpEnviandoSinReaccion,
                $"El derecho de petición {d.Radicado} lleva más de {(int)EsperaReaccion.TotalHours} horas en «Enviando» sin confirmación del correo. No se reenvía solo: revisa en el Centro de Mensajes si salió antes de reintentar.",
                Actor.Scheduler, new { d.Radicado }, "derecho_peticion", d.Id);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        db.ChangeTracker.Clear();
        return colgados.Select(d => d.Radicado).Distinct().Count();
    }

    /// <summary>
    /// Resumen de lo que no salió para los encargados de la empresa: a sus correos de alerta operativa o, si no tiene, a quienes gestionan
    /// representantes. Máximo uno por empresa y día, aunque el trabajo corra varias veces.
    /// </summary>
    private async Task AvisarAsync(Corrida r, CancellationToken ct)
    {
        if (r is { Omitidos.Count: 0, SinSalir.Count: 0, Bloqueados.Count: 0, SinInsistir.Count: 0, Rescatadas: 0, SinTexto: 0, Detenida: false, InsistenciasDetenidas: false })
            return;
        var inicioHoy = InicioDeHoy();
        if (await db.Comunicaciones.AnyAsync(x => x.TenantId == r.Tenant && x.Tipo == TipoComunicacion.ResumenEnvioAutomaticoDp && x.CreadoEn >= inicioHoy, ct).ConfigureAwait(false))
            return;

        var config = await capacidades.DeAsync(r.Tenant, ct).ConfigureAwait(false);
        var para = config.CorreosAlertaOperativa.Count > 0
            ? config.CorreosAlertaOperativa.Select(x => new Destinatario(x)).ToList()
            : (await usuarios.ConPermisoAsync(r.Tenant, Permisos.RepresentantesGestionar, ct).ConfigureAwait(false)).Select(u => new Destinatario(u.Correo, u.Nombre)).ToList();
        if (para.Count == 0)
            return;

        var marcaFlit = config.ConjuntoPlantillas == ConjuntoPlantillas.Flit;
        var propia = (await marca.VigenteAsync(r.Tenant, ct).ConfigureAwait(false)).Correo;
        // Si no quedó ningún comparendo sin carta, lo que hay que revisar está en Cartas.
        var soloCartas = r is { Omitidos.Count: 0, Bloqueados.Count: 0, SinTexto: 0, Detenida: false };
        var (ver, url) = soloCartas ? ("Ver las cartas", $"{correo.AppUrl}/cartas") : ("Ver los comparendos", $"{correo.AppUrl}/comparendos");
        var enlace = marcaFlit || propia is not null ? HtmlCorreo.Boton(ver, url, propia?.Color) : $"<p><a href=\"{url}\">{ver}</a></p>";
        var registrados = await correo.RegistrarAsync(new CorreoNuevo
        {
            TenantId = r.Tenant,
            Tipo = TipoComunicacion.ResumenEnvioAutomaticoDp,
            Plantilla = "comparendos.resumen_envio_automatico_dp",
            Para = para,
            Asunto = soloCartas && r is { SinSalir.Count: 0, Rescatadas: 0 } ? "Derechos de petición automáticos: hay cartas vencidas por revisar"
                : "Derechos de petición automáticos: hay comparendos sin enviar",
            Html = HtmlCorreo.DeEmpresa(config.ConjuntoPlantillas, "Derechos de petición automáticos", $"{Cuerpo(r)}{enlace}", config.EmpresaNombre, $"{correo.AppUrl}/assets/correo", propia),
            Canal = CanalCorreo.FlitSmtp,
            RemitenteNombre = marcaFlit ? "FLIT Comparendos" : config.RemitenteNombre ?? config.EmpresaNombre,
        }, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        foreach (var id in registrados.Select(e => e.Id))
        {
            try
            {
                await despachador.DespacharAsync(id, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // El ciclo del despachador lo reintenta.
                LogDespacho(logger, id, ex);
            }
        }
    }

    private static string Cuerpo(Corrida r)
    {
        static string E(string texto) => WebUtility.HtmlEncode(texto);
        static string Lista(IEnumerable<string> filas, int total) => $"<ul>{string.Concat(filas.Take(5).Select(f => $"<li>{f}</li>"))}{(total > 5 ? "<li>…</li>" : string.Empty)}</ul>";

        static string Segun(int n, string uno, string varios) => n == 1 ? uno : varios;
        static string Comparendos(int n) => $"{n} {Segun(n, "comparendo", "comparendos")}";
        static string Cartas(int n) => $"{n} {Segun(n, "carta", "cartas")}";

        var partes = new List<string>();
        if (r.Detenida)
            partes.Add("<p><b>El envío automático se detuvo por errores repetidos.</b> Revisa que el servicio de archivos y de correo estén funcionando; mañana volverá a intentar con los comparendos que quedaron.</p>");
        if (r.InsistenciasDetenidas)
            partes.Add("<p><b>La insistencia automática se detuvo por errores.</b> Pueden quedar cartas vencidas sin insistir; se vuelve a intentar en la siguiente corrida.</p>");
        if (r.SinTexto > 0)
            partes.Add($"<p>Hay {Comparendos(r.SinTexto)} {Segun(r.SinTexto, "pendiente", "pendientes")} y no salió ninguna carta porque <b>no hay un texto aprobado</b> para los derechos de petición. Cuando se apruebe, {Segun(r.SinTexto, "saldrá", "saldrán")} en la siguiente corrida.</p>");
        if (r.Omitidos.Count > 0)
        {
            var filas = r.Omitidos.GroupBy(o => o.Motivo).OrderByDescending(g => g.Count()).Select(g =>
                $"<li><b>{g.Count()}</b> {Segun(g.Count(), "comparendo", "comparendos")}: {E(g.Key)} <span style=\"color:#5B6B82\">({E(string.Join(", ", g.Take(5).Select(o => o.Numero)))}{(g.Count() > 5 ? ", …" : string.Empty)})</span></li>");
            partes.Add($"<p>El envío automático de derechos de petición de hoy no pudo enviar {Comparendos(r.Omitidos.Count)}:</p><ul>{string.Concat(filas)}</ul><p>{Segun(r.Omitidos.Count, "Quedó anotado en la línea de tiempo del comparendo.", "Cada uno quedó anotado en la línea de tiempo del comparendo.")} Cuando se corrija el motivo, saldrá en la siguiente corrida.</p>");
        }

        if (r.SinSalir.Count > 0)
            partes.Add($"<p>{Cartas(r.SinSalir.Count)} {Segun(r.SinSalir.Count, "no salió. Revísala en Cartas, donde se puede", "no salieron. Revísalas en Cartas, donde se pueden")} reintentar o descartar:</p>{Lista(r.SinSalir.Select(x => $"<b>{E(x.Radicado)}</b>: {E(x.Motivo)}"), r.SinSalir.Count)}");
        if (r.SinInsistir.Count > 0)
        {
            var motivos = r.SinInsistir.GroupBy(x => x.Motivo).OrderByDescending(g => g.Count()).ToList();
            partes.Add($"<p>El plazo para responder venció en {Cartas(r.SinInsistir.Count)} y FLIT no insistió por su cuenta. {Segun(r.SinInsistir.Count, "Revísala", "Revísalas")} en Cartas a organismos:</p>"
                + Lista(motivos.Select(g => $"<b>{g.Count()}</b> {Segun(g.Count(), "carta", "cartas")}: {E(g.Key)} <span style=\"color:#5B6B82\">({E(string.Join(", ", g.Take(5).Select(x => x.Radicado)))}{(g.Count() > 5 ? ", …" : string.Empty)})</span>"), motivos.Count));
        }

        if (r.Bloqueados.Count > 0)
        {
            var pendientes = r.Bloqueados.Sum(b => b.Comparendos);
            partes.Add($"<p>Hay {Comparendos(pendientes)} {Segun(pendientes, "pendiente", "pendientes")} que el envío automático no toca porque su organismo no puede recibir derechos de petición por correo:</p>"
                + Lista(r.Bloqueados.Select(b => $"<b>{b.Comparendos}</b> en {E(b.Nombre)}: para que {Segun(b.Comparendos, "salga", "salgan")}, {E(b.Correccion)}."), r.Bloqueados.Count));
        }

        if (r.Rescatadas > 0)
            partes.Add($"<p>Además, {Cartas(r.Rescatadas)} {Segun(r.Rescatadas, "lleva horas sin confirmación de envío; revísala", "llevan horas sin confirmación de envío; revísalas")} en el Centro de Mensajes antes de reintentar.</p>");
        return string.Concat(partes);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Envío automático de DP, empresa {Empresa}: {Enviadas} cartas enviadas, {SinSalir} sin salir, {Omitidos} comparendos omitidos, {Insistidas} insistencias enviadas, {SinInsistir} cartas vencidas sin insistir, {Rescatadas} sin reacción; tope alcanzado: {Tope}.")]
    private static partial void LogResumen(ILogger logger, Guid empresa, int enviadas, int sinSalir, int omitidos, int insistidas, int sinInsistir, int rescatadas, bool tope);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Envío automático de DP: la empresa {Empresa} se saltó porque su producto Comparendos no está habilitado o Identidad no respondió.")]
    private static partial void LogProductoNoHabilitado(ILogger logger, Guid empresa);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló el envío automático de DP de la empresa {Empresa}.")]
    private static partial void LogFallo(ILogger logger, Guid empresa, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló una carta automática al organismo {Organismo}; se anota y se sigue con la siguiente.")]
    private static partial void LogCarta(ILogger logger, Guid organismo, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se terminó de procesar la carta automática {Carta}; la retoma su cola.")]
    private static partial void LogProceso(ILogger logger, Guid carta, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo despachar el correo {Comunicacion} del resumen automático; lo reintenta el despachador.")]
    private static partial void LogDespacho(ILogger logger, Guid comunicacion, Exception ex);
}

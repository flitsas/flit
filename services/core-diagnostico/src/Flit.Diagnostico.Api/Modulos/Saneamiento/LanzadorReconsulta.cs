using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Dictamen;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Dictamen;
using Flit.Diagnostico.Domain.Saneamiento;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Flit.Diagnostico.Api.Modulos.Saneamiento;

/// <summary>Configuración de la reconsulta (HU #14810): <c>Diagnostico:Saneamiento:ReconsultaVigenciaMinutos</c>, por defecto 15.</summary>
internal sealed class OpcionesReconsulta
{
    public const string Seccion = "Diagnostico:Saneamiento";

    public const int VigenciaPorDefecto = 15;

    public int ReconsultaVigenciaMinutos { get; set; } = VigenciaPorDefecto;

    /// <summary>El plazo de la reconsulta; un valor fuera de 1..1440 toma el por defecto.</summary>
    public TimeSpan Vigencia => TimeSpan.FromMinutes(ReconsultaVigenciaMinutos is >= 1 and <= 1440 ? ReconsultaVigenciaMinutos : VigenciaPorDefecto);
}

/// <summary>
/// Lanza la reconsulta al marcar el saneamiento (HU #14810, ADR-0095), en la transacción del PUT o del masivo y ANTES del INSERT del
/// saneamiento: lee los hallazgos actuales del vehículo (los mismos de la toma del backoffice), arma por cada celda con novedad sus
/// solicitudes sobre una copia desconectada y las encola con un <c>trabajo_id</c> propio, y deja el jsonb en
/// <see cref="Saneamiento.Reconsulta"/>. No inyecta <c>PublicadorCeldas</c> ni <c>ReutilizacionMismoDia</c>: la reutilización del mismo
/// día (D-10) no se aplica por construcción, y la celda, su semáforo, el dictamen y el estado del lote no cambian. Sin límites (Seg D1).
/// Logs sin PII con <c>origen=SANEAMIENTO</c>.
/// </summary>
/// <example>
/// <code>
/// var lanzada = await lanzador.LanzarAsync(saneamientoNuevo, ct); // antes del SaveChanges de la solicitud
/// </code>
/// </example>
internal sealed partial class LanzadorReconsulta(
    DiagnosticoDb db, IPlatformOutbox outbox, IEnumerable<IConstructorSolicitud> constructores, IEnumerable<IEjecutorCelda> ejecutores,
    LecturasVehiculo lecturas, TimeProvider reloj, IOptions<OpcionesReconsulta> opciones, ILogger<LanzadorReconsulta> log)
{
    /// <summary>
    /// Deja la reconsulta en <paramref name="saneamiento"/> (aún no guardado) y sus trabajos en la outbox; devuelve true si encoló al
    /// menos un trabajo. Sin fuentes con novedad, <c>reconsulta</c> queda null.
    /// </summary>
    public async Task<bool> LanzarAsync(Saneamiento saneamiento, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(saneamiento);
        var ahora = reloj.GetUtcNow();
        var (tenant, diagnostico, vehiculo) = (saneamiento.TenantId, saneamiento.DiagnosticoId, saneamiento.VehiculoId);
        var cabecera = await db.Set<CabeceraDiagnostico>().AsNoTracking().Where(c => c.TenantId == tenant && c.Id == diagnostico)
            .Select(c => new { c.TipoTramiteCodigo, c.EsExpress }).SingleAsync(ct).ConfigureAwait(false);
        var celdas = await db.Set<CeldaConsulta>().AsNoTracking()
            .Where(c => c.TenantId == tenant && c.DiagnosticoId == diagnostico && c.VehiculoId == vehiculo)
            .ToListAsync(ct).ConfigureAwait(false);
        var (_, hallazgos) = VeredictoReconsulta.Leer(lecturas, celdas, cabecera.TipoTramiteCodigo, ahora);
        if (hallazgos.Count == 0)
        {
            saneamiento.Reconsulta = null;
            return false;
        }

        var publicacion = new PublicacionReconsulta(db, outbox, constructores, ejecutores, log);
        var consultas = new Dictionary<string, NodoReconsulta>(StringComparer.Ordinal);
        var trabajos = 0;
        foreach (var grupo in hallazgos.Select(h => h.Fuente).Where(f => f != FuenteSaneamiento.Otro).Distinct().GroupBy(MapaReconsulta.CeldaDe))
        {
            var clave = MapaReconsulta.Clave(grupo.Key);
            var celda = celdas.FirstOrDefault(c => c.Fuente == grupo.Key);
            var publicada = celda is null ? null : await publicacion.PublicarAsync(celda, cabecera.EsExpress, ahora, parcial: null, ct).ConfigureAwait(false);
            consultas[clave] = publicada is { } p ? NodoReconsulta.EnCurso(grupo, p.Trabajo, ahora, p.Parcial) : NodoReconsulta.SinConsulta(grupo, ahora);
            trabajos += publicada?.Solicitudes ?? 0;
        }

        saneamiento.Reconsulta = new ReconsultaGuardada(ReconsultaGuardada.Version, ahora, ahora + opciones.Value.Vigencia, consultas).Serializar();
        Lanzada(log, saneamiento.Id, vehiculo, consultas.Count, trabajos, Origen);
        return trabajos > 0;
    }

    internal const string Origen = "SANEAMIENTO";

    [LoggerMessage(EventId = 148101, Level = LogLevel.Information,
        Message = "Reconsulta del saneamiento {SaneamientoId} (vehículo {VehiculoId}) lanzada: {Consultas} consultas, {Trabajos} trabajos encolados (origen={Origen})")]
    private static partial void Lanzada(ILogger logger, Guid saneamientoId, Guid vehiculoId, int consultas, int trabajos, string origen);
}

/// <summary>
/// Publicación de una consulta de la reconsulta (HU #14810): arma las solicitudes con el constructor de la fuente sobre una COPIA
/// desconectada de la celda (sin payload ni respuesta; en las de persona, con el parcial de la reconsulta como payload: así no se vuelve
/// a llamar a quien ya respondió OK en este trabajo) y las encola con un <c>trabajo_id</c> nuevo, igual que el publicador pero sin
/// tocar la celda ni pasar por la reutilización del mismo día.
/// </summary>
internal sealed partial class PublicacionReconsulta(
    DiagnosticoDb db, IPlatformOutbox outbox, IEnumerable<IConstructorSolicitud> constructores, IEnumerable<IEjecutorCelda> ejecutores, ILogger log)
{
    /// <summary>Lo encolado: el trabajo, cuántas solicitudes y el parcial con que queda el nodo (solo en las de persona).</summary>
    public sealed record Publicada(Guid Trabajo, int Solicitudes, string? Parcial);

    /// <summary>Encola las consultas de la celda; null si no hay nada que consultar (o la solicitud no se pudo armar).</summary>
    public async Task<Publicada?> PublicarAsync(CeldaConsulta celda, bool esExpress, DateTimeOffset ahora, string? parcial, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(celda);
        var porPersona = EjecutorPorPersonas.EsPorPersona(celda.Fuente);
        var previo = porPersona ? EjecutorPorPersonas.SoloRespondidas(parcial) : null;
        var copia = Copia(celda, previo);
        IReadOnlyList<SolicitudConsulta> solicitudes;
        try
        {
            solicitudes = constructores.FirstOrDefault(c => c.Fuente == celda.Fuente) is { } constructor
                ? await constructor.ConstruirAsync(db, copia, ct).ConfigureAwait(false)
                : [];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Un documento que no se puede descifrar no tumba la solicitud del saneamiento: esa consulta queda sin confirmar.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            SinSolicitud(log, celda.Id, celda.Fuente, ex.GetType().Name);
            solicitudes = [];
        }

        if (solicitudes.Count == 0)
            return null;

        var trabajo = Guid.CreateVersion7(ahora);
        string? nuevoParcial = null;
        if (porPersona)
        {
            nuevoParcial = ejecutores.FirstOrDefault(e => e.Fuente == celda.Fuente) is EjecutorPorPersonas personas
                ? personas.AlPublicar(previo, await EjecutorPorPersonas.PersonasDelRolAsync(db, copia, ct).ConfigureAwait(false),
                    solicitudes.Select(s => s.PersonaId).OfType<Guid>().ToHashSet())
                : previo;
        }

        foreach (var solicitud in solicitudes)
        {
            outbox.EnqueueJob(TrabajoConsultaDiagnostico.Clave(solicitud.Fuente, esExpress), TrabajoConsultaDiagnostico.VersionContrato,
                celda.TenantId, TrabajoConsultaDiagnostico.Crear(trabajo, celda.Id, solicitud));
        }

        return new Publicada(trabajo, solicitudes.Count, nuevoParcial);
    }

    /// <summary>Copia desconectada (nunca <c>db.Entry</c>): mismo id, empresa, lote, vehículo y fuente; sin respuesta cifrada.</summary>
    internal static CeldaConsulta Copia(CeldaConsulta celda, string? payload) => new()
    {
        Id = celda.Id,
        TenantId = celda.TenantId,
        DiagnosticoId = celda.DiagnosticoId,
        VehiculoId = celda.VehiculoId,
        Fuente = celda.Fuente,
        Estado = celda.Estado,
        Payload = payload,
        RespuestaFuenteCifrada = null,
        DisponibleDesde = celda.DisponibleDesde,
        ActualizadoEn = celda.ActualizadoEn,
        VersionTablero = celda.VersionTablero,
    };

    private static void SinSolicitud(ILogger logger, Guid celdaId, Fuente fuente, string tipoError) =>
        NoArmada(logger, celdaId, fuente, tipoError, LanzadorReconsulta.Origen);

    [LoggerMessage(EventId = 148102, Level = LogLevel.Warning,
        Message = "La reconsulta de la celda {CeldaId} de {Fuente} no pudo armar su solicitud ({TipoError}) (origen={Origen})")]
    private static partial void NoArmada(ILogger logger, Guid celdaId, Fuente fuente, string tipoError, string origen);
}

/// <summary>
/// Hallazgos de un vehículo para la reconsulta (HU #14810): el mismo camino que la toma del backoffice (<see cref="LecturasVehiculo"/> →
/// <see cref="LectorHechosDictamen"/> → <see cref="HallazgosSaneamiento"/>), en memoria y puro. <see cref="Confirmable"/> dice si la
/// fuente se pudo leer: sin lectura no se puede afirmar que la novedad desapareció.
/// </summary>
internal static class VeredictoReconsulta
{
    public static (HechosDictamen Hechos, IReadOnlyList<HallazgoFuente> Hallazgos) Leer(
        LecturasVehiculo lecturas, IReadOnlyList<CeldaConsulta> celdas, string? tipoTramite, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(lecturas);
        var pedido = LecturasVehiculo.Pedido(string.IsNullOrWhiteSpace(tipoTramite) ? ConsultaDeuda.TipoTramitePorDefecto : tipoTramite, ahora, lecturas.Armar(celdas));
        var hechos = LectorHechosDictamen.Leer(pedido);
        return (hechos, HallazgosSaneamiento.Generar(hechos));
    }

    /// <summary>Verdadero si la lectura de la fuente está disponible en los hechos (condición para decir SANEADO).</summary>
    public static bool Confirmable(HechosDictamen hechos, FuenteSaneamiento fuente)
    {
        ArgumentNullException.ThrowIfNull(hechos);
        return fuente switch
        {
            FuenteSaneamiento.SimitVehiculo => hechos.EstadoSimitVehiculo == EstadoFuenteDictamen.Disponible && hechos.SimitVehiculo is not null,
            FuenteSaneamiento.SimitPropietario => hechos.EstadoSimitPropietario == EstadoFuenteDictamen.Disponible && hechos.SimitPropietario is not null,
            FuenteSaneamiento.SimitLocatario => hechos.SimitLocatario is not null,
            FuenteSaneamiento.Impuesto => hechos.EstadoImpuesto == EstadoFuenteDictamen.Disponible,
            FuenteSaneamiento.Soat or FuenteSaneamiento.Rtm => hechos.EstadoRunt == EstadoFuenteDictamen.Disponible && hechos.Runt is not null,
            _ => false,
        };
    }
}

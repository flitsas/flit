using System.Data.Common;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Dictamen;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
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

/// <summary>Lo que la reconsulta lee de un vehículo: el trámite y el Express de su lote y sus celdas (copias sin seguimiento).</summary>
internal sealed record DatosReconsulta(string? TipoTramite, bool EsExpress, IReadOnlyList<CeldaConsulta> Celdas);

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
    LecturasVehiculo lecturas, TimeProvider reloj, IOptions<OpcionesReconsulta> opciones, CupoImpuesto cupo, ILogger<LanzadorReconsulta> log)
{
    /// <summary>
    /// Deja la reconsulta en <paramref name="saneamiento"/> (aún no guardado) y sus trabajos en la outbox; devuelve true si encoló al
    /// menos un trabajo. Sin fuentes con novedad, <c>reconsulta</c> queda null. Lee la cabecera y las celdas del vehículo.
    /// </summary>
    public async Task<bool> LanzarAsync(Saneamiento saneamiento, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(saneamiento);
        var datos = await PrecargarAsync([saneamiento], ct).ConfigureAwait(false);
        return await LanzarAsync(saneamiento, datos[saneamiento.VehiculoId], ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Masivo (HU #14810): la cabecera de cada lote y las celdas de los vehículos de <paramref name="saneamientos"/>, leídas UNA vez por
    /// lote antes del bucle (una consulta de cabeceras y una de celdas por lote), por vehículo. Lanza si un lote no es de la empresa.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, DatosReconsulta>> PrecargarAsync(IReadOnlyList<Saneamiento> saneamientos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(saneamientos);
        var datos = new Dictionary<Guid, DatosReconsulta>();
        if (saneamientos.Count == 0)
            return datos;
        var lotes = saneamientos.Select(s => s.DiagnosticoId).Distinct().ToList();
        var cabeceras = (await db.Set<CabeceraDiagnostico>().AsNoTracking().Where(c => lotes.Contains(c.Id))
                .Select(c => new { c.TenantId, c.Id, c.TipoTramiteCodigo, c.EsExpress })
                .ToListAsync(ct).ConfigureAwait(false))
            .ToDictionary(c => (c.TenantId, c.Id));
        foreach (var lote in saneamientos.GroupBy(s => (s.TenantId, s.DiagnosticoId)))
        {
            var (tenant, diagnostico) = lote.Key;
            var cabecera = cabeceras.GetValueOrDefault((tenant, diagnostico))
                ?? throw new InvalidOperationException("El lote del saneamiento no pertenece a la empresa del contexto.");
            var vehiculos = lote.Select(s => s.VehiculoId).Distinct().ToList();
            var celdas = (await db.Set<CeldaConsulta>().AsNoTracking()
                    .Where(c => c.TenantId == tenant && c.DiagnosticoId == diagnostico && vehiculos.Contains(c.VehiculoId))
                    .ToListAsync(ct).ConfigureAwait(false))
                .ToLookup(c => c.VehiculoId);
            foreach (var vehiculo in vehiculos)
                datos[vehiculo] = new DatosReconsulta(cabecera.TipoTramiteCodigo, cabecera.EsExpress, [.. celdas[vehiculo]]);
        }

        return datos;
    }

    /// <summary>
    /// Lanza la reconsulta de un saneamiento con los <paramref name="datos"/> ya leídos de su vehículo (<see cref="PrecargarAsync"/>).
    /// Una falla al leer los hallazgos o al armar las consultas NO revierte el PUT ni el masivo: ese saneamiento queda con
    /// <c>reconsulta</c> null, sin trabajos en la outbox (se encolan solo al final), y queda un log sin PII. La cancelación y las fallas
    /// de la base sí se propagan: con la transacción abortada no hay nada que guardar.
    /// </summary>
    public async Task<bool> LanzarAsync(Saneamiento saneamiento, DatosReconsulta datos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(saneamiento);
        ArgumentNullException.ThrowIfNull(datos);
        try
        {
            var ahora = reloj.GetUtcNow();
            var (_, hallazgos) = VeredictoReconsulta.Leer(lecturas, datos.Celdas, datos.TipoTramite, ahora);
            return await LanzarConHallazgosAsync(saneamiento, datos, hallazgos, ahora, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // La reconsulta es un extra del saneamiento: si no se puede lanzar, el saneamiento se guarda sin ella.
        catch (Exception ex) when (ex is not (DbException or DbUpdateException or TimeoutException))
#pragma warning restore CA1031
        {
            saneamiento.Reconsulta = null;
            NoLanzada(log, saneamiento.Id, saneamiento.VehiculoId, ex.GetType().Name, Origen);
            return false;
        }
    }

    /// <summary>La reconsulta de las fuentes de <paramref name="hallazgos"/> (separado para probar las ramas sin armar hechos).</summary>
    internal async Task<bool> LanzarConHallazgosAsync(
        Saneamiento saneamiento, DatosReconsulta datos, IReadOnlyList<HallazgoFuente> hallazgos, DateTimeOffset ahora, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(saneamiento);
        ArgumentNullException.ThrowIfNull(datos);
        ArgumentNullException.ThrowIfNull(hallazgos);
        if (hallazgos.Count == 0)
        {
            saneamiento.Reconsulta = null;
            return false;
        }

        var publicacion = new PublicacionReconsulta(db, outbox, constructores, ejecutores, log);
        var consultas = new Dictionary<string, NodoReconsulta>(StringComparer.Ordinal);
        var preparadas = new List<PublicacionReconsulta.Preparada>();
        foreach (var grupo in hallazgos.Select(h => h.Fuente).Where(f => f != FuenteSaneamiento.Otro).Distinct().GroupBy(MapaReconsulta.CeldaDe))
        {
            var clave = MapaReconsulta.Clave(grupo.Key);
            var celda = datos.Celdas.FirstOrDefault(c => c.Fuente == grupo.Key);
            var preparada = celda is null ? null : await publicacion.PrepararAsync(celda, datos.EsExpress, ahora, parcial: null, ct).ConfigureAwait(false);
            if (preparada is not null && grupo.Key == Fuente.ImpuestoDepartamental && !datos.EsExpress)
            {
                var departamento = await db.Set<VehiculoDiagnostico>().AsNoTracking()
                    .Where(v => v.Id == celda!.VehiculoId).Select(v => v.DepartamentoCodigo).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (!await cupo.CabeAsync(departamento, celda!.Id, ct).ConfigureAwait(false))
                    preparada = null;
            }

            consultas[clave] = preparada is { } p ? NodoReconsulta.EnCurso(grupo, p.Trabajo, ahora, p.Parcial) : NodoReconsulta.SinConsulta(grupo, ahora);
            if (preparada is not null)
                preparadas.Add(preparada);
        }

        // Solo hallazgos OTRO: ninguna consulta, así que tampoco reconsulta (igual que sin hallazgos).
        if (consultas.Count == 0)
        {
            saneamiento.Reconsulta = null;
            return false;
        }

        saneamiento.Reconsulta = new ReconsultaGuardada(ReconsultaGuardada.Version, ahora, ahora + opciones.Value.Vigencia, consultas).Serializar();
        // Se encola al final, con todo calculado: una falla antes de este punto no deja trabajos huérfanos en la outbox.
        foreach (var preparada in preparadas)
            publicacion.Encolar(preparada);
        var trabajos = preparadas.Sum(p => p.Solicitudes.Count);
        Lanzada(log, saneamiento.Id, saneamiento.VehiculoId, consultas.Count, trabajos, Origen);
        return trabajos > 0;
    }

    internal const string Origen = "SANEAMIENTO";

    [LoggerMessage(EventId = 148101, Level = LogLevel.Information,
        Message = "Reconsulta del saneamiento {SaneamientoId} (vehículo {VehiculoId}) lanzada: {Consultas} consultas, {Trabajos} trabajos encolados (origen={Origen})")]
    private static partial void Lanzada(ILogger logger, Guid saneamientoId, Guid vehiculoId, int consultas, int trabajos, string origen);

    [LoggerMessage(EventId = 148108, Level = LogLevel.Warning,
        Message = "La reconsulta del saneamiento {SaneamientoId} (vehículo {VehiculoId}) no se pudo lanzar ({TipoError}): el saneamiento queda sin reconsulta (origen={Origen})")]
    private static partial void NoLanzada(ILogger logger, Guid saneamientoId, Guid vehiculoId, string tipoError, string origen);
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

    /// <summary>Lo armado y aún no encolado (<see cref="Encolar"/>): la celda, el trabajo, sus solicitudes y el parcial del nodo.</summary>
    public sealed record Preparada(CeldaConsulta Celda, bool EsExpress, Guid Trabajo, IReadOnlyList<SolicitudConsulta> Solicitudes, string? Parcial);

    /// <summary>Encola las consultas de la celda; null si no hay nada que consultar (o la solicitud no se pudo armar).</summary>
    public async Task<Publicada?> PublicarAsync(CeldaConsulta celda, bool esExpress, DateTimeOffset ahora, string? parcial, CancellationToken ct)
    {
        if (await PrepararAsync(celda, esExpress, ahora, parcial, ct).ConfigureAwait(false) is not { } preparada)
            return null;
        Encolar(preparada);
        return new Publicada(preparada.Trabajo, preparada.Solicitudes.Count, preparada.Parcial);
    }

    /// <summary>Deja en la outbox las solicitudes de <paramref name="preparada"/> con su <c>trabajo_id</c>.</summary>
    public void Encolar(Preparada preparada)
    {
        ArgumentNullException.ThrowIfNull(preparada);
        foreach (var solicitud in preparada.Solicitudes)
        {
            outbox.EnqueueJob(TrabajoConsultaDiagnostico.Clave(solicitud.Fuente, preparada.EsExpress), TrabajoConsultaDiagnostico.VersionContrato,
                preparada.Celda.TenantId, TrabajoConsultaDiagnostico.Crear(preparada.Trabajo, preparada.Celda.Id, solicitud));
        }
    }

    /// <summary>Arma las solicitudes de la celda sin encolarlas; null si no hay nada que consultar (o no se pudo armar).</summary>
    public async Task<Preparada?> PrepararAsync(CeldaConsulta celda, bool esExpress, DateTimeOffset ahora, string? parcial, CancellationToken ct)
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

        return new Preparada(celda, esExpress, trabajo, solicitudes, nuevoParcial);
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

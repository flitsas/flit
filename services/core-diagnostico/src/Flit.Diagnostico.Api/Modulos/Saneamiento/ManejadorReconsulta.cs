using System.Data.Common;
using System.Text.Json;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Dictamen;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Saneamiento;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Flit.Diagnostico.Api.Modulos.Saneamiento;

/// <summary>Cómo terminó el resultado de una reconsulta.</summary>
internal enum DesenlaceReconsulta
{
    /// <summary>No era de una reconsulta vigente o el compare-and-set no escribió: sin efecto.</summary>
    Descartado,

    /// <summary>Una persona respondió y faltan otras: el parcial quedó guardado.</summary>
    Parcial,

    /// <summary>La consulta terminó: SANEADO, NO_SANEADO o NO_CONFIRMADO, y la fila subió de versión.</summary>
    Cerrada,

    /// <summary>Transitorio con reintentos: quedó programado; el resultado vuelve a la cola de espera.</summary>
    Reintento,

    /// <summary>El resultado demorado volvió antes de su espera: otra vuelta por la cola, sin escribir.</summary>
    Esperar,

    /// <summary>El resultado demorado volvió vencida su espera: se publicó el trabajo nuevo.</summary>
    Republicada,

    /// <summary>Llegó con la consulta ya terminada (cancelada o cerrada): solo se registró su consumo.</summary>
    Tardio,
}

/// <summary>A qué reconsulta va un resultado: el saneamiento, la celda consultada y la clave de su nodo (del mapa cerrado).</summary>
internal sealed record DestinoReconsulta(Guid TenantId, Guid SaneamientoId, Guid DiagnosticoId, Guid VehiculoId, Guid CeldaId, Fuente Fuente, string Clave);

/// <summary>
/// Desvío del consumidor de resultados hacia la reconsulta del saneamiento (HU #14810, ADR-0095), ANTES de descartar por
/// <c>TRABAJO_NO_VIGENTE</c>: con la celda ya leída bajo la empresa del sobre, busca (EF, <c>tenant_id</c> explícito) los saneamientos
/// del vehículo cuyo nodo de esa celda lleva el <c>trabajo_id</c> del resultado. Si lo hay, lo procesa
/// <see cref="ManejadorReconsulta"/> en un scope propio con la empresa fijada (<see cref="ProgramadorReintentos.EnScopeDeLaEmpresaAsync"/>)
/// y confirma ahí; el reintento y la espera lanzan <see cref="ReintentoProgramadoException"/> después de confirmar. La celda seguida del
/// consumidor no se toca.
/// </summary>
internal sealed class DesvioReconsulta(DiagnosticoDb db)
{
    /// <summary>True si el resultado era de una reconsulta (ya procesado); false si no (el consumidor lo descarta como hoy).</summary>
    public async Task<bool> IntentarAsync(
        EventEnvelope envelope, ResultadoConsultaDiagnostico data, CeldaConsulta celda, ProgramadorReintentos programador, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(celda);
        ArgumentNullException.ThrowIfNull(programador);
        if (!MapaReconsulta.EsCelda(celda.Fuente))
            return false;

        var clave = MapaReconsulta.Clave(celda.Fuente);
        var (tenant, diagnostico, vehiculo) = (celda.TenantId, celda.DiagnosticoId, celda.VehiculoId);
        var candidatos = await db.Set<Saneamiento>().AsNoTracking()
            .Where(s => s.TenantId == tenant && s.DiagnosticoId == diagnostico && s.VehiculoId == vehiculo && s.Reconsulta != null)
            .Select(s => new { s.Id, s.Reconsulta })
            .ToListAsync(ct).ConfigureAwait(false);
        var saneamiento = candidatos.FirstOrDefault(s => ReconsultaGuardada.Leer(s.Reconsulta)?.NodoDe(clave, data.TrabajoId) is not null);
        if (saneamiento is null)
            return false;

        var destino = new DestinoReconsulta(tenant, saneamiento.Id, diagnostico, vehiculo, celda.Id, celda.Fuente, clave);
        var desenlace = await programador.EnScopeDeLaEmpresaAsync(
            tenant, (sp, _, c) => sp.GetRequiredService<ManejadorReconsulta>().ProcesarAsync(destino, envelope, data, programador, c), ct)
            .ConfigureAwait(false);
        return desenlace switch
        {
            DesenlaceReconsulta.Reintento => throw new ReintentoProgramadoException("Reintento programado de la reconsulta: el resultado espera en la cola de reintentos."),
            DesenlaceReconsulta.Esperar => throw new ReintentoProgramadoException("La espera del reintento de la reconsulta no ha vencido: el resultado da otra vuelta."),
            _ => true,
        };
    }
}

/// <summary>
/// Aplica el resultado de una consulta de la reconsulta (HU #14810, ADR-0095; SP-1, SP-2, SP-9), en el scope propio de
/// <see cref="DesvioReconsulta"/>:
/// <list type="number">
/// <item>Bloquea cabecera → vehículo y DESPUÉS lee el saneamiento (SP-2): nada se calcula con un estado leído antes del bloqueo.</item>
/// <item>Aplica el ejecutor de la fuente sobre una copia (las personas ya respondidas salen de <c>payload_parcial</c>, SP-1). Ignora
/// <c>Efectos</c>, no guarda la respuesta cruda ni muta la celda (SP-9). Cada llamada queda como intento con disparador SANEAMIENTO.</item>
/// <item>Persona parcial: guarda el parcial. Transitorio con reintentos: guarda <c>intentos_auto</c> y <c>disponible_desde</c> (el
/// resultado vuelve por la cola de espera y se republica con <c>trabajo_id</c> nuevo). Lo demás cierra: veredicto en memoria con
/// <see cref="VeredictoReconsulta"/>, o NO_CONFIRMADO con su motivo; sube la versión de la fila.</item>
/// <item>Escribe con compare-and-set (<see cref="EscritorReconsulta"/>); 0 filas = descartar sin lanzar.</item>
/// </list>
/// Logs: ids, celda, estado, motivo y <c>origen=SANEAMIENTO</c>; nunca placa, documentos, la respuesta, el jsonb ni <c>ex.Message</c>.
/// </summary>
internal sealed partial class ManejadorReconsulta(
    DiagnosticoDb db, IPlatformOutbox outbox, IEnumerable<IConstructorSolicitud> constructores, IEnumerable<IEjecutorCelda> ejecutores,
    LecturasVehiculo lecturas, IProtectorRespuestaFuente protector, TimeProvider reloj, ILogger<ManejadorReconsulta> log)
{
    public async Task<(bool Confirmar, DesenlaceReconsulta Desenlace)> ProcesarAsync(
        DestinoReconsulta destino, EventEnvelope envelope, ResultadoConsultaDiagnostico data, ProgramadorReintentos programador, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destino);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(programador);
        var (tenant, diagnostico, vehiculo) = (destino.TenantId, destino.DiagnosticoId, destino.VehiculoId);
        await EscritorReconsulta.BloquearAsync(db, tenant, diagnostico, vehiculo, ct).ConfigureAwait(false);
        var leido = await db.Set<Saneamiento>().AsNoTracking().Where(s => s.TenantId == tenant && s.Id == destino.SaneamientoId)
            .Select(s => s.Reconsulta).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (ReconsultaGuardada.Leer(leido) is not { } guardada || guardada.NodoDe(destino.Clave, data.TrabajoId) is not { } nodo)
            return Descartar(destino, data, "TRABAJO_NO_VIGENTE");

        var ahora = reloj.GetUtcNow();
        var celda = await db.Set<CeldaConsulta>().AsNoTracking().SingleAsync(c => c.TenantId == tenant && c.Id == destino.CeldaId, ct).ConfigureAwait(false);
        var vencida = ahora > guardada.VenceEn;
        if (!nodo.Terminado && nodo.DisponibleDesde is { } desde)
        {
            // El resultado demorado del intento fallido vuelve (su consumo ya quedó al programar el reintento).
            if (vencida)
                return await CerrarAsync(destino, guardada, leido!, nodo, _ => EstadoFuenteReconsulta.NoConfirmado, MotivoReconsulta.Vencida, [], ahora, ct).ConfigureAwait(false);
            if (desde > ahora)
                return (false, DesenlaceReconsulta.Esperar);
            return await RepublicarAsync(destino, guardada, leido!, nodo, celda, ahora, ct).ConfigureAwait(false);
        }

        var enCurso = new CeldaEnCurso(celda.Id, tenant, diagnostico, vehiculo, celda.Fuente, data.TrabajoId, nodo.IntentosAuto);
        var respuesta = data.Leer(envelope.OccurredAt);
        var resultado = await AplicarAsync(enCurso, nodo, respuesta, ct).ConfigureAwait(false);
        var intentos = RegistroIntentos.CrearTodos(enCurso, respuesta.Inicio, respuesta.Fin, resultado, DisparadorIntento.Saneamiento);
        // n.º 7: la persona que respondió deja en el parcial lo que solo trae su respuesta cruda (paz y salvo, acuerdos, multas).
        resultado = resultado with { Payload = ConDatosDeLaRespuesta(celda.Fuente, resultado.Payload, data.PersonaId, RespuestaFuenteCelda.Cruda(data)) };
        if (nodo.Terminado)
        {
            // Cancelada o cerrada: la llamada al proveedor ocurrió y es consumo, pero el resultado no cambia nada.
            db.AddRange(intentos);
            Descartado(log, destino.SaneamientoId, destino.CeldaId, data.TrabajoId, "CONSULTA_TERMINADA", LanzadorReconsulta.Origen);
            return (true, DesenlaceReconsulta.Tardio);
        }

        if (!vencida && resultado.Estado == EstadoCelda.EnCurso)
        {
            var parcial = guardada.Con(destino.Clave, nodo with { PayloadParcial = NodoReconsulta.Parcial(resultado.Payload) });
            if (!await EscribirAsync(destino, leido!, parcial, ct).ConfigureAwait(false))
                return Descartar(destino, data, "CAMBIO_CONCURRENTE");
            db.AddRange(intentos);
            return (true, DesenlaceReconsulta.Parcial);
        }

        if (!vencida && !data.DesdeCache && resultado.Estado == EstadoCelda.Error
            && programador.Decidir(resultado.TipoError, nodo.IntentosAuto, respuesta.Fin) is { Reintentar: true, DisponibleDesde: { } espera } decision)
        {
            var programado = guardada.Con(destino.Clave, nodo with
            {
                IntentosAuto = decision.IntentosAuto,
                DisponibleDesde = espera,
                PayloadParcial = EjecutorPorPersonas.EsPorPersona(celda.Fuente) ? NodoReconsulta.Parcial(resultado.Payload) : null,
            });
            if (!await EscribirAsync(destino, leido!, programado, ct).ConfigureAwait(false))
                return Descartar(destino, data, "CAMBIO_CONCURRENTE");
            db.AddRange(intentos);
            Programado(log, destino.SaneamientoId, destino.CeldaId, resultado.TipoError ?? "-", decision.IntentosAuto, LanzadorReconsulta.Origen);
            return (true, DesenlaceReconsulta.Reintento);
        }

        if (vencida)
            return await CerrarAsync(destino, guardada, leido!, nodo, _ => EstadoFuenteReconsulta.NoConfirmado, MotivoReconsulta.Vencida, intentos, ahora, ct).ConfigureAwait(false);
        if (data.DesdeCache)
            return await CerrarAsync(destino, guardada, leido!, nodo, _ => EstadoFuenteReconsulta.NoConfirmado, MotivoReconsulta.DesdeCache, intentos, ahora, ct).ConfigureAwait(false);
        if (resultado.Estado != EstadoCelda.Completado)
        {
            var motivo = resultado.Estado == EstadoCelda.Error && ClasificadorErrores.Clasificar(resultado.TipoError) == ClaseError.Transitorio
                ? MotivoReconsulta.ReintentosAgotados
                : MotivoReconsulta.ErrorDefinitivo;
            return await CerrarAsync(destino, guardada, leido!, nodo, _ => EstadoFuenteReconsulta.NoConfirmado, motivo, intentos, ahora, ct).ConfigureAwait(false);
        }

        var estados = await VeredictoAsync(celda, resultado, data, ahora, ct).ConfigureAwait(false);
        return await CerrarAsync(destino, guardada, leido!, nodo, f => estados(f), MotivoReconsulta.ErrorDefinitivo, intentos, ahora, ct).ConfigureAwait(false);
    }

    /// <summary>El ejecutor de la fuente sobre la copia; una respuesta que no se puede aplicar es un ERROR definitivo (nunca SANEADO).</summary>
    private async Task<ResultadoCelda> AplicarAsync(CeldaEnCurso enCurso, NodoReconsulta nodo, RespuestaConsulta respuesta, CancellationToken ct)
    {
        if (ejecutores.FirstOrDefault(e => e.Fuente == enCurso.Fuente) is not { } ejecutor)
            return ResultadoCelda.Error();
        try
        {
            return await ejecutor.AplicarAsync(new ContextoCelda(enCurso, db, new PayloadPrevio(nodo.ParcialTexto)), respuesta, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Una respuesta que no se puede aplicar no confirma nada: la consulta queda NO_CONFIRMADO. La base caída sí se reintenta.
        catch (Exception ex) when (ex is not (DbException or DbUpdateException or TimeoutException))
#pragma warning restore CA1031
        {
            NoAplicada(log, enCurso.Id, enCurso.Fuente, ex.GetType().Name, LanzadorReconsulta.Origen);
            return ResultadoCelda.Error() with { Intento = new DatosIntento(null, null, null, $"Falla inesperada al aplicar la respuesta ({ex.GetType().Name}).") };
        }
    }

    /// <summary>
    /// El veredicto en memoria: las celdas del vehículo con la consultada reemplazada por el resultado nuevo (la respuesta cifrada solo en
    /// memoria, para los datos que el lector toma de ella). Fuente que sigue en los hallazgos ⇒ NO_SANEADO; ausente y legible ⇒
    /// SANEADO; ilegible ⇒ NO_CONFIRMADO.
    /// </summary>
    private async Task<Func<string, EstadoFuenteReconsulta>> VeredictoAsync(
        CeldaConsulta celda, ResultadoCelda resultado, ResultadoConsultaDiagnostico data, DateTimeOffset ahora, CancellationToken ct)
    {
        var celdas = await db.Set<CeldaConsulta>().AsNoTracking()
            .Where(c => c.TenantId == celda.TenantId && c.DiagnosticoId == celda.DiagnosticoId && c.VehiculoId == celda.VehiculoId)
            .ToListAsync(ct).ConfigureAwait(false);
        var nueva = PublicacionReconsulta.Copia(celda, resultado.Payload);
        nueva.Estado = EstadoCelda.Completado;
        nueva.RespuestaFuenteCifrada = RespuestaFuenteCelda.AlAplicar(protector, celda.Fuente, null, data.PersonaId, RespuestaFuenteCelda.Cruda(data), resultado.Payload);
        var tipo = await db.Set<CabeceraDiagnostico>().AsNoTracking().Where(c => c.TenantId == celda.TenantId && c.Id == celda.DiagnosticoId)
            .Select(c => c.TipoTramiteCodigo).SingleAsync(ct).ConfigureAwait(false);
        var (hechos, hallazgos) = VeredictoReconsulta.Leer(lecturas, [.. celdas.Where(c => c.Id != celda.Id), nueva], tipo, ahora);
        var conNovedad = hallazgos.Select(h => h.Fuente).ToHashSet();
        return fuente => !Persistence.Configuraciones.CodigosDeEnum.TryLeer<FuenteSaneamiento>(fuente, out var f) ? EstadoFuenteReconsulta.NoConfirmado
            : conNovedad.Contains(f) ? EstadoFuenteReconsulta.NoSaneado
            : VeredictoReconsulta.Confirmable(hechos, f) ? EstadoFuenteReconsulta.Saneado
            : EstadoFuenteReconsulta.NoConfirmado;
    }

    /// <summary>
    /// HU #14810 (n.º 7): en SIMIT de persona, el veredicto lee paz y salvo, acuerdos y multas de la respuesta cruda
    /// (<see cref="SimitVisible.Completar"/>), pero al cerrar solo queda la respuesta de la ÚLTIMA persona. Por eso, al aplicar la de
    /// <paramref name="personaId"/>, su resultado en el payload se guarda ya completado con su respuesta: las personas anteriores llegan
    /// al veredicto con esos campos desde el parcial. Son datos de la deuda, sin nombres ni documentos (la misma clase de dato del detalle
    /// de la celda); el parcial se borra al cerrar. Sin respuesta cruda legible, el payload no cambia.
    /// </summary>
    internal static string? ConDatosDeLaRespuesta(Fuente fuente, string? payload, Guid? personaId, string? cruda)
    {
        if (fuente is not (Fuente.SimitPropietario or Fuente.SimitLocatario) || personaId is not { } id || string.IsNullOrEmpty(cruda)
            || EjecutorPorPersonas.Leer(payload) is not { } leido)
            return payload;
        JsonElement? proveedor;
        try
        {
            using var documento = JsonDocument.Parse(cruda);
            proveedor = Tablero.ProyectorDetalleCelda.RespuestaProveedor(documento.RootElement, out _);
        }
        catch (JsonException)
        {
            return payload;
        }

        if (proveedor is not { } cuerpo)
            return payload;
        var cambio = false;
        var personas = new List<ResultadoPorPersona>(leido.Personas.Count);
        foreach (var persona in leido.Personas)
        {
            if (persona.PersonaId == id && persona.Consulta == EjecutorCeldaSimitPersona.ConsultaSimit && persona.Estado == EjecutorPorPersonas.EstadoOk
                && persona.Resultado is { } json && Detalle(json) is { } detalle)
            {
                personas.Add(persona with { Resultado = JsonSerializer.SerializeToElement(Tablero.SimitVisible.Completar(detalle, cuerpo)) });
                cambio = true;
            }
            else
            {
                personas.Add(persona);
            }
        }

        return cambio ? JsonSerializer.Serialize(new PayloadPersonas(personas), EjecutorPorPersonas.Json) : payload;
    }

    private static Tablero.ResultadoSimitDetalle? Detalle(JsonElement json)
    {
        try
        {
            return json.Deserialize<Tablero.ResultadoSimitDetalle>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Venció la espera del reintento: publica el trabajo nuevo con la misma copia y el parcial (solo las personas OK).</summary>
    private async Task<(bool, DesenlaceReconsulta)> RepublicarAsync(
        DestinoReconsulta destino, ReconsultaGuardada guardada, string leido, NodoReconsulta nodo, CeldaConsulta celda, DateTimeOffset ahora, CancellationToken ct)
    {
        var esExpress = await db.Set<CabeceraDiagnostico>().AsNoTracking().Where(c => c.TenantId == destino.TenantId && c.Id == destino.DiagnosticoId)
            .Select(c => c.EsExpress).SingleAsync(ct).ConfigureAwait(false);
        var publicada = await new PublicacionReconsulta(db, outbox, constructores, ejecutores, log)
            .PublicarAsync(celda, esExpress, ahora, nodo.ParcialTexto, ct).ConfigureAwait(false);
        if (publicada is null)
            return await CerrarAsync(destino, guardada, leido, nodo, _ => EstadoFuenteReconsulta.NoConfirmado, MotivoReconsulta.ErrorDefinitivo, [], ahora, ct).ConfigureAwait(false);

        var nuevo = guardada.Con(destino.Clave, nodo with
        {
            TrabajoId = publicada.Trabajo,
            DisponibleDesde = null,
            LanzadaEn = ahora,
            PayloadParcial = NodoReconsulta.Parcial(publicada.Parcial),
        });
        if (!await EscribirAsync(destino, leido, nuevo, ct).ConfigureAwait(false))
            return (false, DesenlaceReconsulta.Descartado);
        Republicada(log, destino.SaneamientoId, destino.CeldaId, publicada.Trabajo, publicada.Solicitudes, LanzadorReconsulta.Origen);
        return (true, DesenlaceReconsulta.Republicada);
    }

    /// <summary>Cierra el nodo, sube la versión de la fila (cabecera y vehículo ya bloqueados) y escribe con compare-and-set.</summary>
    private async Task<(bool, DesenlaceReconsulta)> CerrarAsync(
        DestinoReconsulta destino, ReconsultaGuardada guardada, string leido, NodoReconsulta nodo, Func<string, EstadoFuenteReconsulta> estado,
        MotivoReconsulta motivo, IReadOnlyList<IntentoConsulta> intentos, DateTimeOffset ahora, CancellationToken ct)
    {
        var cerrado = nodo.Cerrar(estado, motivo, ahora);
        await EscritorCeldas.SubirVersionFilaAsync(db, destino.DiagnosticoId, destino.VehiculoId, ct).ConfigureAwait(false);
        if (!await EscribirAsync(destino, leido, guardada.Con(destino.Clave, cerrado), ct).ConfigureAwait(false))
            return (false, DesenlaceReconsulta.Descartado);
        db.AddRange(intentos);
        foreach (var (fuente, final) in cerrado.Fuentes)
            Cerrada(log, destino.SaneamientoId, destino.CeldaId, fuente, final, cerrado.Motivo ?? "-", LanzadorReconsulta.Origen);
        return (true, DesenlaceReconsulta.Cerrada);
    }

    private async Task<bool> EscribirAsync(DestinoReconsulta destino, string leido, ReconsultaGuardada nueva, CancellationToken ct) =>
        await EscritorReconsulta.EscribirAsync(db, destino.TenantId, destino.SaneamientoId, destino.DiagnosticoId, destino.VehiculoId, leido, nueva.Serializar(), ct)
            .ConfigureAwait(false) == 1;

    private (bool, DesenlaceReconsulta) Descartar(DestinoReconsulta destino, ResultadoConsultaDiagnostico data, string motivo)
    {
        Descartado(log, destino.SaneamientoId, destino.CeldaId, data.TrabajoId, motivo, LanzadorReconsulta.Origen);
        return (false, DesenlaceReconsulta.Descartado);
    }

    [LoggerMessage(EventId = 148103, Level = LogLevel.Information,
        Message = "Reconsulta del saneamiento {SaneamientoId}: la consulta de la celda {CeldaId} cerró {Fuente} en {Estado} ({Motivo}) (origen={Origen})")]
    private static partial void Cerrada(ILogger logger, Guid saneamientoId, Guid celdaId, string fuente, string estado, string motivo, string origen);

    [LoggerMessage(EventId = 148104, Level = LogLevel.Information,
        Message = "Resultado de la reconsulta del saneamiento {SaneamientoId} descartado (celda {CeldaId}, trabajo {TrabajoId}): {Motivo} (origen={Origen})")]
    private static partial void Descartado(ILogger logger, Guid saneamientoId, Guid celdaId, Guid trabajoId, string motivo, string origen);

    [LoggerMessage(EventId = 148105, Level = LogLevel.Information,
        Message = "Reconsulta del saneamiento {SaneamientoId}: la celda {CeldaId} terminó en {TipoError} (transitorio), reintento {Reintento} programado (origen={Origen})")]
    private static partial void Programado(ILogger logger, Guid saneamientoId, Guid celdaId, string tipoError, int reintento, string origen);

    [LoggerMessage(EventId = 148106, Level = LogLevel.Information,
        Message = "Reconsulta del saneamiento {SaneamientoId}: la celda {CeldaId} republicó el trabajo {TrabajoId} con {Consultas} consultas (origen={Origen})")]
    private static partial void Republicada(ILogger logger, Guid saneamientoId, Guid celdaId, Guid trabajoId, int consultas, string origen);

    [LoggerMessage(EventId = 148107, Level = LogLevel.Warning,
        Message = "La reconsulta de la celda {CeldaId} de {Fuente} no pudo aplicar la respuesta ({TipoError}): queda sin confirmar (origen={Origen})")]
    private static partial void NoAplicada(ILogger logger, Guid celdaId, Fuente fuente, string tipoError, string origen);
}

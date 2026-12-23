using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Resultados;

/// <summary>Qué pasó al aplicar un resultado (se guarda en <c>avisos_recibidos.resultado</c> con su código en mayúsculas).</summary>
public enum Aplicacion
{
    /// <summary>El ítem cambió y el lote se recalculó.</summary>
    Aplicado,

    /// <summary><c>attempt</c> menor que el mayor ya recibido: se registra y no se aplica (plan §3.2).</summary>
    AttemptMenor,

    /// <summary>El mismo <c>attempt</c> ya estaba aplicado (por ejemplo, el GET después del webhook).</summary>
    SinCambio,

    /// <summary>El <c>consulta.id</c> no es el del ítem (y el ítem no está en <c>INCIERTO</c>): se descarta.</summary>
    ConsultaDistinta,

    /// <summary>La consulta sigue en curso (<c>queued</c> o <c>running</c>).</summary>
    NoFinal,

    /// <summary>El estado del ítem no admite un resultado (fuera de la tabla del dominio): queda para la conciliación.</summary>
    NoAplicable,

    /// <summary>El ítem no existe en la compañía.</summary>
    NoEncontrado,
}

/// <summary>
/// Aplica un resultado del proveedor (webhook o GET) a su ítem y recalcula el lote (plan §3.2–§3.3, F2b-CF2/CF6/CF7), en una sola
/// transacción con la cabecera del lote bloqueada (<c>FOR UPDATE</c>), así que dos ítems del mismo lote no se pisan los
/// contadores. Reglas:
/// <list type="bullet">
///   <item>El <c>consulta.id</c> debe ser el del ítem; un ítem <c>INCIERTO</c> sin id lo adopta.</item>
///   <item>Manda el mayor <c>attempt</c>: uno menor se descarta; uno mayor reemplaza un resultado ya final (sin reabrir nada).</item>
///   <item>La transición la decide <see cref="TransicionesItem"/>: <c>EXITOSO</c> (con <c>parcial</c>), <c>ERROR</c> con la clase de
///   la tabla §9, <c>REINTENTO_PROGRAMADO</c> por <c>rate_limited</c> (consulta nueva con token nuevo, esperas DA-5) o resultado
///   tardío sobre <c>SIN_RESULTADO_LOTE_CERRADO</c>, que no reabre el lote.</item>
///   <item>Montos sin PII en columnas (null no es 0) y el cuerpo completo de la consulta cifrado (<c>validations</c> puede traer
///   datos del propietario, DA-7); las vigencias se reemplazan.</item>
///   <item>Un éxito con archivos deja <see cref="TipoRecibos"/> en la outbox (lo consume M11).</item>
/// </list>
/// Fija la compañía en el scope (<see cref="EmpresaDelTrabajo"/>): un scope por compañía. No registra montos, placa ni cuerpo. Los
/// contadores, la terminación del lote y su aviso (M12) van por <see cref="EvaluadorTerminacion"/> en la misma transacción.
/// </summary>
/// <example>
/// <code>
/// var r = await aplicador.AplicarAsync(empresa, itemId, LectorResultado.DesdeConsulta(json)!, ct); // Aplicacion.Aplicado
/// </code>
/// </example>
public sealed partial class AplicadorResultado(
    ImpuestosDb db, EmpresaDelTrabajo empresaDelTrabajo, IPlatformOutbox outbox, IProteccionImpuestos proteccion, EvaluadorTerminacion evaluador,
    TimeProvider reloj, Ejecucion.DespachadorEnvio envio, IConfiguration configuracion, ILogger<AplicadorResultado> log)
{
    /// <summary>Evento interno de M11 (asyncapi <c>impuestos-events.v1.yaml</c>): solo el id del ítem.</summary>
    public const string TipoRecibos = "impuestos.recibos.descargar";

    /// <summary>Esperas del reenvío por <c>rate_limited</c> (DA-5): 30 s, 2 min y 10 min.</summary>
    public static IReadOnlyList<TimeSpan> EsperasReenvio { get; } = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private const int IntentosPorConcurrencia = 3;

    public Task<Aplicacion> AplicarAsync(Guid empresa, Guid itemId, ResultadoLeido resultado, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resultado);
        return EnLoteAsync(empresa, itemId, (item, ahora) => AplicarEnItemAsync(empresa, item, resultado, ahora, ct), ct);
    }

    /// <summary>
    /// Aplica <paramref name="paso"/> al ítem dentro de la transacción del lote y, si devuelve <see cref="Aplicacion.Aplicado"/>,
    /// recalcula los contadores y el estado del lote y guarda todo junto; si no, no guarda nada.
    /// </summary>
    internal Task<Aplicacion> TransicionarAsync(Guid empresa, Guid itemId, Func<LiquidacionItem, DateTimeOffset, Aplicacion> paso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(paso);
        return EnLoteAsync(empresa, itemId, (item, ahora) => Task.FromResult(paso(item, ahora)), ct);
    }

    private async Task<Aplicacion> EnLoteAsync(Guid empresa, Guid itemId, Func<LiquidacionItem, DateTimeOffset, Task<Aplicacion>> paso, CancellationToken ct)
    {
        empresaDelTrabajo.Fijar(empresa);
        var loteId = await db.Set<LiquidacionItem>().AsNoTracking().Where(i => i.Id == itemId)
            .Select(i => (Guid?)i.LiquidacionId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (loteId is not { } lote)
            return Aplicacion.NoEncontrado;

        for (var intento = 1; ; intento++)
        {
            try
            {
                return await db.Database.CreateExecutionStrategy().ExecuteAsync(() => EnTransaccionAsync(empresa, itemId, lote, paso, ct)).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException) when (intento < IntentosPorConcurrencia)
            {
                Reintento(log, itemId, intento);
            }
        }
    }

    private async Task<Aplicacion> EnTransaccionAsync(
        Guid empresa, Guid itemId, Guid loteId, Func<LiquidacionItem, DateTimeOffset, Task<Aplicacion>> paso, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        // Un aplicador por lote a la vez: la cabecera queda bloqueada hasta el commit (los contadores se recalculan con lo confirmado).
        // Esta transacción no libera crédito ni espera su candado, así que no hace falta tomarlo antes (orden en DespachadorCredito).
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM impuestos.liquidaciones WHERE id = {loteId} AND tenant_id = {empresa} FOR UPDATE", ct)
            .ConfigureAwait(false);
        var item = await db.Set<LiquidacionItem>().SingleAsync(i => i.Id == itemId, ct).ConfigureAwait(false);
        var ahora = reloj.GetUtcNow();
        var resultado = await paso(item, ahora).ConfigureAwait(false);
        if (resultado != Aplicacion.Aplicado)
            return resultado;

        var lote = await db.Set<Liquidacion>().SingleAsync(l => l.Id == loteId, ct).ConfigureAwait(false);
        var estados = await db.Set<LiquidacionItem>().AsNoTracking()
            .Where(i => i.LiquidacionId == loteId && i.Id != itemId)
            .Select(i => new EstadoParaContar(i.Estado, i.ResultadoStatus))
            .ToListAsync(ct).ConfigureAwait(false);
        estados.Add(new EstadoParaContar(item.Estado, item.ResultadoStatus));
        var anterior = await evaluador.EvaluarAsync(lote, estados, ahora, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        Aplicado(log, item.Id, item.Estado, lote.Id, anterior, lote.Estado);
        if (resultado == Aplicacion.Aplicado)
            await envio.LlenarAsync(ct).ConfigureAwait(false);
        return resultado;
    }

    private async Task<Aplicacion> AplicarEnItemAsync(Guid empresa, LiquidacionItem item, ResultadoLeido r, DateTimeOffset ahora, CancellationToken ct)
    {
        if (!string.Equals(item.ConsultaApiId, r.ConsultaId, StringComparison.Ordinal))
        {
            if (item.ConsultaApiId is not null)
                return Aplicacion.ConsultaDistinta;
            if (item.Estado != EstadoItem.Incierto)
                return Aplicacion.NoAplicable;
        }

        if (!r.EsFinal)
            return Aplicacion.NoFinal;
        if (!TransicionesItem.AplicaAviso(r.Attempt, item.AttemptApiMax))
            return Aplicacion.AttemptMenor;

        // Un attempt mayor sobre un resultado ya final lo reemplaza como uno tardío: termina en EXITOSO o ERROR, nunca reenvía.
        var reemplaza = item.Estado is EstadoItem.Exitoso or EstadoItem.Error;
        if (reemplaza && r.Attempt <= item.AttemptApiMax)
            return Aplicacion.SinCambio;
        var desde = reemplaza ? EstadoItem.SinResultadoLoteCerrado : item.Estado;

        ResultadoItem t;
        try
        {
            t = TransicionesItem.Aplicar(
                new SituacionItem(desde, item.IntentosRunt, item.IntentosReenvio, item.ErrorClase), new EventoItem.Final(r.Status, r.ErrorCodigo));
        }
        catch (TransicionInvalida)
        {
            return Aplicacion.NoAplicable;
        }

        item.Estado = t.Nueva.Estado;
        item.IntentosReenvio = t.Nueva.IntentosReenvio;
        item.ConsultaStatus = Recortar(r.Status, 12);
        item.ActualizadoEn = ahora;
        item.ProximoPollEn = null;
        if (t.TokenNuevo)
        {
            // rate_limited: la consulta nueva lleva token nuevo (lo genera M09 al reenviar); esta queda descartada.
            item.TokenHash = null;
            item.ConsultaApiId = null;
            item.ConCallback = false;
            item.AttemptApiMax = 0;
            item.ProximoIntentoEn = ahora + EsperasReenvio[Math.Clamp(item.IntentosReenvio - 1, 0, EsperasReenvio.Count - 1)];
            return Aplicacion.Aplicado;
        }

        var exitoso = item.Estado == EstadoItem.Exitoso;
        item.ConsultaApiId = r.ConsultaId;
        item.AttemptApiMax = r.Attempt;
        item.ProximoIntentoEn = null;
        item.ErrorClase = exitoso ? null : t.Nueva.ClaseError;
        item.ErrorCodigo = exitoso ? null : Recortar(t.ErrorCodigo, 48);
        item.CapaFallo = CapasDeFallo.De(item.Estado, item.ErrorCodigo);
        if (!exitoso && ClasificacionErrores.FueraDeContrato(item.ErrorCodigo))
            FueraDeContrato(log, item.ErrorCodigo!);
        item.ErrorMensaje = exitoso ? null : Recortar(r.ErrorMensaje, 500);
        item.ErrorHttpStatus = exitoso ? null : r.ErrorHttpStatus;
        item.ErrorDetalle = exitoso ? null : Recortar(r.ErrorDetalle, 500);
        item.Parcial = t.Parcial;
        if (!reemplaza)
            item.ResultadoTardio |= t.ResultadoTardio;
        item.ResultadoStatus = Recortar(r.ResultadoStatus, 16);
        item.TotalAPagar = exitoso ? r.TotalAPagar : null;
        item.Warnings = [.. r.Warnings];
        item.ResultadoCifrado = proteccion.ProtegerResultado(r.ConsultaJson);
        item.DepartamentoCodigo ??= Recortar(r.DepartamentoCodigo, 2);
        item.DepartamentoNombre ??= Recortar(r.DepartamentoNombre, 80);

        // C.0 y B.2.9: solo un éxito (succeeded o partial) reemplaza vigencias, y solo las del intento en curso; un failed no las toca.
        if (exitoso)
        {
            var anteriores = await db.Set<LiquidacionPeriodo>().Where(p => p.ItemId == item.Id && p.IntentoNumero == item.NumeroIntento)
                .ToListAsync(ct).ConfigureAwait(false);
            db.RemoveRange(anteriores);
            foreach (var p in r.Periodos)
            {
                db.Add(new LiquidacionPeriodo
                {
                    ItemId = item.Id,
                    TenantId = item.TenantId,
                    IntentoNumero = item.NumeroIntento,
                    Periodo = Recortar(p.Periodo, 9) ?? string.Empty,
                    Avaluo = p.Avaluo,
                    Impuesto = p.Impuesto,
                    Sancion = p.Sancion,
                    Intereses = p.Intereses,
                    Descuentos = p.Descuentos,
                    PagosPrevios = p.PagosPrevios,
                    TotalAPagar = p.TotalAPagar,
                    OtrosCargos = p.OtrosCargosJson,
                    Vencimiento = p.Vencimiento,
                    ReferenciaPago = Recortar(p.ReferenciaPago, 80),
                    FileIdApi = Recortar(p.FileId, 64),
                    NoLiquidable = p.NoLiquidable,
                });
            }

            if (r.TieneArchivos)
                outbox.Enqueue(TipoRecibos, 1, empresa, new { itemId = item.Id });
            if (item.PlacaCompaniaId is { } placaId
                && await db.Set<PlacaCompania>().SingleOrDefaultAsync(p => p.Id == placaId, ct).ConfigureAwait(false) is { } placa)
                Libro.ProyectorAtributosFlota.DesdeResultado(placa, r, ahora);
        }

        var intento = await IntentoAbiertoAsync(item, ct).ConfigureAwait(false);
        RegistrarEnIntento(intento, item, r, ahora);
        // E3: el libro mayor se proyecta en la misma transacción (un failed no toca obligaciones).
        if (Libro.ProyectorLibro.Observacion(item, intento, r, ahora) is { } observacion)
            await Libro.ProyectorLibro.ProyectarAsync(db, observacion, ct).ConfigureAwait(false);
        await ContadorRacha.AplicarAsync(db, outbox, configuracion, item, r.Status, ahora, ct).ConfigureAwait(false);
        return Aplicacion.Aplicado;
    }

    /// <summary>El intento abierto del ítem; si el ítem es anterior a M2 y no lo tiene, lo abre con la foto actual.</summary>
    private async Task<LiquidacionItemIntento> IntentoAbiertoAsync(LiquidacionItem item, CancellationToken ct)
    {
        var abierto = await db.Set<LiquidacionItemIntento>().SingleOrDefaultAsync(t => t.ItemId == item.Id && t.Abierto, ct).ConfigureAwait(false);
        if (abierto is not null)
            return abierto;
        var tipo = await db.Set<Liquidacion>().AsNoTracking().Where(l => l.Id == item.LiquidacionId).Select(l => l.Tipo)
            .SingleAsync(ct).ConfigureAwait(false);
        abierto = LiquidacionItemIntento.Abrir(item, tipo == TipoLiquidacion.Individual ? Disparo.Express : Disparo.Carga,
            item.CreadoEn ?? item.ActualizadoEn, null);
        db.Add(abierto);
        return abierto;
    }

    /// <summary>El resultado aplicado queda también en el registro de la ejecución (C.0), sin el <c>message</c> de los avisos.</summary>
    private static void RegistrarEnIntento(LiquidacionItemIntento intento, LiquidacionItem item, ResultadoLeido r, DateTimeOffset ahora)
    {
        intento.Estado = item.Estado;
        intento.ErrorCodigo = item.ErrorCodigo;
        intento.ErrorClase = item.ErrorClase;
        intento.ErrorMensaje = item.ErrorMensaje;
        intento.ErrorHttpStatus = item.ErrorHttpStatus;
        intento.ErrorDetalle = item.ErrorDetalle;
        intento.CapaFallo = item.CapaFallo;
        intento.ResultadoStatus = Recortar(r.ResultadoStatus, 16);
        intento.StatusMotivo = Recortar(r.StatusMotivo, 32);
        intento.Parcial = item.Parcial;
        intento.Warnings = r.WarningsJson;
        intento.ConsultaApiId = r.ConsultaId;
        intento.AttemptApi = r.Attempt;
        intento.TotalAPagar = item.TotalAPagar;
        intento.ResultadoCifrado = item.ResultadoCifrado;
        intento.ConsultadoEn = r.ConsultadoEn;
        intento.UltimoPagoVigencia = r.UltimoPago?.Vigencia;
        intento.UltimoPagoFecha = r.UltimoPago?.Fecha;
        intento.UltimoPagoMonto = r.UltimoPago?.Monto;
        intento.PazYSalvoArchivoId = Recortar(r.PazYSalvoArchivoId, 64);
        intento.TerminadoEn = ahora;
        intento.CopiarDatosDelItem(item);
    }

    private static string? Recortar(string? valor, int largo) => valor is null || valor.Length <= largo ? valor : valor[..largo];

    [LoggerMessage(Level = LogLevel.Information, Message = "Resultado aplicado al ítem {Item}: {Estado}; lote {Lote} de {Antes} a {Despues}.")]
    private static partial void Aplicado(ILogger logger, Guid item, EstadoItem estado, Guid lote, EstadoLote antes, EstadoLote despues);

    /// <summary>C5: el scraper mandó un código que su contrato no declara (p. ej. job_not_retryable). Solo el código, sin datos.</summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Evento codigo_scraper_fuera_de_contrato: código {Codigo}; queda en DEPENDE.")]
    private static partial void FueraDeContrato(ILogger logger, string codigo);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Conflicto de concurrencia al aplicar el resultado del ítem {Item} (intento {Intento}); se reintenta.")]
    private static partial void Reintento(ILogger logger, Guid item, int intento);
}

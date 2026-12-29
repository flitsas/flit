using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>
/// Épica #14915: el trabajo <see cref="TipoTrabajo.LecturaBuzonDp"/>. En cada corrida:
/// <list type="number">
/// <item>Purga lo que no se asoció (sin asociar, descartado o pendiente) con más de 90 días, con sus adjuntos sin empresa.</item>
/// <item>Toma la fila única <c>buzon_estado</c> con <c>FOR UPDATE SKIP LOCKED</c>: si otra réplica está leyendo, termina.</item>
/// <item>Lee desde el cursor, descarta lo ya guardado (Message-ID) y el ruido, guarda cada correo como Pendiente sin empresa
/// con sus PDF verificados (archivo sin empresa + <c>correo_entrante_adjunto</c>) y avanza el cursor y la hora de lectura, todo
/// en la misma transacción: si algo falla no se avanza y la próxima corrida lo repite.</item>
/// <item>Pide la asociación de lo nuevo y de lo pendiente con menos de 3 intentos (<see cref="IAsociadorRespuesta"/>, s5).</item>
/// </list>
/// El cuerpo y el asunto nunca se escriben en logs.
/// </summary>
public sealed partial class LecturaBuzonDp(
    ComparendosDb db,
    IBuzonCorreo buzon,
    IClasificadorCorreo clasificador,
    IAsociadorRespuesta asociador,
    RegistroArchivos archivos,
    Reloj reloj,
    ILogger<LecturaBuzonDp> logger) : IEjecutorTrabajo
{
    public const string Dominio = "buzon";
    public const int MaximoCuerpo = 20_000;
    public const int MaximoIntentos = 3;
    public static readonly TimeSpan Retencion = TimeSpan.FromDays(90);

    private static readonly string SinMasIntentos = AsociadorRespuesta.Datos([], null, null, $"No se pudo revisar tras {MaximoIntentos} intentos.", []);

    public bool Atiende(TipoTrabajo tipo) => tipo == TipoTrabajo.LecturaBuzonDp;

    public async Task EjecutarAsync(SolicitudTrabajo solicitud, CancellationToken ct)
    {
        var purgados = await PurgarAsync(ct).ConfigureAwait(false);
        if (purgados > 0)
            LogPurga(logger, purgados);
        if (!buzon.Conectado)
        {
            LogNoConectado(logger);
            return;
        }

        var lectura = await LeerAsync(ct).ConfigureAwait(false);
        if (lectura is null)
            return;
        LogLectura(logger, lectura.Value.Guardados, lectura.Value.Ruido, lectura.Value.Repetidos, lectura.Value.AdjuntosDescartados);
        await AsociarPendientesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Una lectura bajo candado. Null si otra réplica la tenía o si falló (queda el error en buzon_estado).</summary>
    internal async Task<(int Guardados, int Ruido, int Repetidos, int AdjuntosDescartados)?> LeerAsync(CancellationToken ct)
    {
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                // La fila se crea fuera de la transacción: si la primera lectura falla, igual queda dónde anotar el error.
                await db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO comparendos.buzon_estado (id) VALUES (1) ON CONFLICT (id) DO NOTHING", ct).ConfigureAwait(false);
                await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                var tomada = await db.Database.SqlQueryRaw<short>(
                    "SELECT id AS \"Value\" FROM comparendos.buzon_estado WHERE id = 1 FOR UPDATE SKIP LOCKED").ToListAsync(ct).ConfigureAwait(false);
                if (tomada.Count == 0)
                {
                    LogOcupado(logger);
                    return ((int, int, int, int)?)null;
                }

                var estado = await EstadoBuzon.FilaAsync(db, ct).ConfigureAwait(false);
                var resultado = await GuardarNuevosAsync(estado.Cursor, ct).ConfigureAwait(false);
                estado.Cursor = resultado.Cursor;
                estado.UltimaLecturaEn = reloj.Ahora;
                // Ronda 5: si alguna carpeta falló a mitad, lo leído se guarda, la marca no pasa de esa carpeta y queda dicho.
                estado.UltimoError = resultado.CarpetasSaltadas > 0 ? "Una carpeta del buzón falla de forma repetida; las demás siguen, pero correos de esa carpeta pueden no haberse leído. Revise el buzón."
                    : resultado.Fallas.Count > 0 ? "Algunas carpetas del buzón no se pudieron leer completas; se reintentará."
                    // No es una falla, pero quien pregunte si ya llegó una respuesta tiene que saberlo.
                    : resultado.QuedanPorLeer ? "Llegaron más correos de los que caben en una lectura; se sigue en la próxima." : null;
                foreach (var falla in resultado.Fallas)
                    LogCarpetaFallida(logger, falla);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return (resultado.Guardados, resultado.Ruido, resultado.Repetidos, resultado.AdjuntosDescartados);
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // En el log solo el tipo (los mensajes de la API o de la base pueden traer datos del correo); en la base, un texto
            // neutro que puede ver el superadmin, sin nombres de tecnología.
            LogFallo(logger, DetalleSeguro(ex));
            db.ChangeTracker.Clear();
            var error = MotivoFalla(ex);
            await db.BuzonEstado.Where(e => e.Id == 1)
                .ExecuteUpdateAsync(u => u.SetProperty(e => e.UltimoError, error), ct).ConfigureAwait(false);
            return null;
        }
    }

    private async Task<(string? Cursor, int Guardados, int Ruido, int Repetidos, int AdjuntosDescartados, IReadOnlyList<string> Fallas, int CarpetasSaltadas, bool QuedanPorLeer)> GuardarNuevosAsync(string? cursor, CancellationToken ct)
    {
        var lectura = await buzon.LeerNuevosAsync(cursor, ct).ConfigureAwait(false);
        var mensajes = lectura.Mensajes
            .Where(m => !string.IsNullOrWhiteSpace(m.MessageId))
            .GroupBy(m => Recortar(m.MessageId.Trim(), 998), StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();
        var ids = mensajes.Select(m => Recortar(m.MessageId.Trim(), 998)).ToList();
        var existentes = (await db.CorreosEntrantes.AsNoTracking().Where(c => ids.Contains(c.MessageId)).Select(c => c.MessageId)
            .ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

        int guardados = 0, ruido = 0, descartados = 0;
        foreach (var mensaje in mensajes)
        {
            var messageId = Recortar(mensaje.MessageId.Trim(), 998);
            if (existentes.Contains(messageId))
                continue;
            var clasificacion = await clasificador.ClasificarAsync(mensaje, ct).ConfigureAwait(false);
            if (clasificacion == ClasificacionCorreo.Ruido)
            {
                // Tráfico ajeno a los DP (V1 de trámites): ni el correo ni sus adjuntos se guardan.
                ruido++;
                continue;
            }

            var correo = new CorreoEntrante
            {
                Id = Guid.CreateVersion7(),
                MessageId = messageId,
                Remitente = Recortar(mensaje.Remitente ?? string.Empty, 254),
                Asunto = Recortar(mensaje.Asunto ?? string.Empty, 300),
                // La fecha del correo trae la zona del remitente (p. ej. -05:00); Postgres timestamptz solo acepta UTC.
                RecibidoEn = mensaje.RecibidoEn.ToUniversalTime(),
                Cuerpo = mensaje.Cuerpo is null ? null : Recortar(mensaje.Cuerpo, MaximoCuerpo),
                Clasificacion = clasificacion,
                // F0e: lo que dijo el servidor receptor sobre el remitente (s5 exige dmarc=pass). Nunca va a logs.
                AutenticacionRemitente = mensaje.AutenticacionRemitente is { } a ? Recortar(a, 1000) : null,
                Estado = EstadoCorreoEntrante.Pendiente,
                TenantId = null,
                CreadoEn = reloj.Ahora,
            };
            db.CorreosEntrantes.Add(correo);
            descartados += await GuardarAdjuntosAsync(correo, mensaje, ct).ConfigureAwait(false);
            guardados++;
        }

        return (lectura.Cursor, guardados, ruido, mensajes.Count - guardados - ruido, descartados, lectura.Fallas, lectura.CarpetasSaltadas, lectura.Pendiente);
    }

    /// <summary>Solo PDF verificado (ver <see cref="FiltroAdjuntos"/>), sin repetir contenido dentro del mismo correo. Devuelve cuántos descartó.</summary>
    private async Task<int> GuardarAdjuntosAsync(CorreoEntrante correo, MensajeBuzon mensaje, CancellationToken ct)
    {
        var descartados = 0;
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var adjunto in mensaje.Adjuntos ?? [])
        {
            if (FiltroAdjuntos.MotivoPrevio(adjunto) is not null)
            {
                descartados++;
                continue;
            }

            byte[] bytes;
            try
            {
                bytes = await buzon.DescargarAdjuntoAsync(mensaje.MessageId, adjunto.IdEnBuzon, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (EsDescartePermanente(ex))
            {
                // Lo que no cambia al reintentar (muy grande, ya no existe, id inválido) se descarta para no frenar la lectura.
                // Lo transitorio (saturación, caída, token, tiempo) sube: la lectura entera se repite desde el mismo cursor y
                // el adjunto no se pierde.
                LogAdjuntoDescartado(logger, ex.GetType().Name);
                descartados++;
                continue;
            }

            if (FiltroAdjuntos.MotivoContenido(bytes) is not null)
            {
                descartados++;
                continue;
            }

            var sha = FiltroAdjuntos.Sha256(bytes);
            if (!vistos.Add(sha))
                continue;
            var nombre = FiltroAdjuntos.NombreSeguro(adjunto.Nombre);
            var archivoId = await archivos.GuardarAsync(null, Dominio, nombre, "application/pdf", bytes, ct).ConfigureAwait(false);
            db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto
            {
                Id = Guid.CreateVersion7(),
                CorreoId = correo.Id,
                ArchivoId = archivoId,
                Nombre = nombre,
                ContentType = "application/pdf",
                TamanoBytes = bytes.LongLength,
                Sha256 = sha,
            });
        }

        return descartados;
    }

    /// <summary>
    /// Pide la asociación (s5) de cada correo pendiente con menos de <see cref="MaximoIntentos"/> intentos. Cada intento suma
    /// uno; si la asociación falla queda el tipo de error. La asociación fija el estado y la empresa del correo. El que agota los intentos
    /// pasa a la bandeja de los que asigna una persona.
    /// </summary>
    internal async Task AsociarPendientesAsync(CancellationToken ct)
    {
        var pendientes = await db.CorreosEntrantes.AsNoTracking()
            .Where(c => c.Estado == EstadoCorreoEntrante.Pendiente && c.Intentos < MaximoIntentos)
            .OrderBy(c => c.RecibidoEn).Select(c => new { c.Id, c.Intentos }).Take(100).ToListAsync(ct).ConfigureAwait(false);
        foreach (var p in pendientes)
        {
            db.ChangeTracker.Clear();
            string? error = null;
            try
            {
                await asociador.AsociarAsync(p.Id, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                error = "La asociación automática falló; se reintentará.";
                LogAsociacionFallida(logger, p.Id, ex.GetType().Name);
            }

            // La asociación (s5) lleva sus propios intentos ante fallas técnicas. Aquí solo se suma uno si lanzó una excepción
            // o si dejó el correo pendiente sin contarlo (p. ej. el marcador de F0): así nunca se reintenta sin fin.
            db.ChangeTracker.Clear();
            await db.CorreosEntrantes
                .Where(c => c.Id == p.Id && (error != null || (c.Estado == EstadoCorreoEntrante.Pendiente && c.Intentos == p.Intentos)))
                .ExecuteUpdateAsync(u => u
                    .SetProperty(c => c.Intentos, c => c.Intentos + 1)
                    .SetProperty(c => c.UltimoError, c => error ?? c.UltimoError), ct).ConfigureAwait(false);
        }

        // También los que se agotaron antes de que existiera esta regla.
        await db.CorreosEntrantes.Where(c => c.Estado == EstadoCorreoEntrante.Pendiente && c.Intentos >= MaximoIntentos)
            .ExecuteUpdateAsync(u => u
                .SetProperty(c => c.Estado, EstadoCorreoEntrante.SinAsociar)
                .SetProperty(c => c.DatosExtraidos, SinMasIntentos), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Borra los correos que no quedaron asociados (sin asociar, descartados o pendientes) con más de 90 días desde que se
    /// guardaron, y las filas de archivo SIN empresa de sus adjuntos (las que ya tienen empresa pudieron usarse como respuesta
    /// de un DP). Lo asociado no se toca: la condición se repite en el borrado por si se asoció mientras tanto. Los bytes en el
    /// almacén no tienen borrado desde este servicio.
    /// </summary>
    internal async Task<int> PurgarAsync(CancellationToken ct)
    {
        var limite = reloj.Ahora - Retencion;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var correos = await db.CorreosEntrantes.AsNoTracking()
                .Where(c => c.Estado != EstadoCorreoEntrante.Asociado && c.CreadoEn < limite)
                .Select(c => c.Id).Take(500).ToListAsync(ct).ConfigureAwait(false);
            if (correos.Count == 0)
                return 0;
            var archivosIds = await db.CorreoEntranteAdjuntos.AsNoTracking().Where(a => correos.Contains(a.CorreoId)).Select(a => a.ArchivoId)
                .ToListAsync(ct).ConfigureAwait(false);
            var borrados = await db.CorreosEntrantes
                .Where(c => correos.Contains(c.Id) && c.Estado != EstadoCorreoEntrante.Asociado && c.CreadoEn < limite)
                .ExecuteDeleteAsync(ct).ConfigureAwait(false);
            if (archivosIds.Count > 0)
            {
                // Solo archivos que ya no usa ningún correo (el de un correo que se asoció en el intermedio sigue referenciado).
                await db.Archivos
                    .Where(a => archivosIds.Contains(a.Id) && a.TenantId == null && !db.CorreoEntranteAdjuntos.Any(x => x.ArchivoId == a.Id))
                    .ExecuteDeleteAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return borrados;
        }).ConfigureAwait(false);
    }

    internal static bool EsDescartePermanente(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone } => true,
        HttpRequestException => false,
        ArgumentException or InvalidOperationException => true,
        _ => false,
    };

    /// <summary>
    /// Ronda 5: qué falló, para el log, SIN datos del correo: el diagnóstico de la lectura del buzón (ruta saneada, código HTTP,
    /// tipo JSON) cuando lo armó el lector; de cualquier otro error, solo el tipo (sus mensajes pueden traer datos).
    /// </summary>
    public static string DetalleSeguro(Exception ex) => ex switch
    {
        ErrorLecturaBuzon e => $"{nameof(ErrorLecturaBuzon)}: {e.Message}",
        HttpRequestException h when h.Message.StartsWith("El buzón respondió", StringComparison.Ordinal) => $"{nameof(HttpRequestException)}: {h.Message}",
        HttpRequestException h => $"{nameof(HttpRequestException)} ({(h.StatusCode is { } s ? ((int)s).ToString(System.Globalization.CultureInfo.InvariantCulture) : "sin código")})",
        _ => ex.GetType().Name,
    };

    /// <summary>Texto para <c>buzon_estado.ultimo_error</c>: lo puede ver el superadmin, así que sin nombres de tecnología.</summary>
    internal static string MotivoFalla(Exception ex) => ex switch
    {
        HttpRequestException or TimeoutException or TaskCanceledException => "No hubo conexión con el buzón; se reintentará desde el mismo punto.",
        DbUpdateException or System.Data.Common.DbException => "No se pudo guardar lo leído; se reintentará desde el mismo punto.",
        System.Text.Json.JsonException or InvalidOperationException => "El buzón respondió algo que no se pudo leer; se reintentará desde el mismo punto.",
        _ => "La lectura del buzón falló; se reintentará desde el mismo punto.",
    };

    private static string Recortar(string texto, int maximo) => texto.Length > maximo ? texto[..maximo] : texto;

    [LoggerMessage(Level = LogLevel.Information, Message = "Buzón de respuestas: {Guardados} correos nuevos, {Ruido} ajenos a los DP, {Repetidos} repetidos, {Descartados} adjuntos descartados.")]
    private static partial void LogLectura(ILogger logger, int guardados, int ruido, int repetidos, int descartados);

    [LoggerMessage(Level = LogLevel.Information, Message = "Buzón de respuestas: no está conectado; no se leyó nada.")]
    private static partial void LogNoConectado(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Buzón de respuestas: otra réplica lo está leyendo.")]
    private static partial void LogOcupado(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Buzón de respuestas: se purgaron {Cantidad} correos sin asociar con más de 90 días.")]
    private static partial void LogPurga(ILogger logger, int cantidad);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Buzón de respuestas: falló la lectura ({Detalle}); se reintenta desde el mismo punto.")]
    private static partial void LogFallo(ILogger logger, string detalle);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Buzón de respuestas: una carpeta no se leyó completa ({Detalle}); la marca no pasa de ella.")]
    private static partial void LogCarpetaFallida(ILogger logger, string detalle);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Buzón de respuestas: se descartó un adjunto que no se pudo descargar ({Tipo}).")]
    private static partial void LogAdjuntoDescartado(ILogger logger, string tipo);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Buzón de respuestas: falló la asociación del correo {CorreoId} ({Tipo}).")]
    private static partial void LogAsociacionFallida(ILogger logger, Guid correoId, string tipo);
}

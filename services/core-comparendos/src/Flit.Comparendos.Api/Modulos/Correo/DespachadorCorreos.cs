using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Correo;

/// <summary>
/// Quien necesita saber cómo terminó un correo (el DP pasa a ENVIADO, la solicitud de cambio se confirma…). Se llama
/// en el mismo scope y antes del SaveChanges que guarda el nuevo estado.
/// </summary>
public interface IReaccionCorreo
{
    Task AlTerminarAsync(ComunicacionSaliente comunicacion, ResultadoEnvioCorreo resultado, CancellationToken ct);
}

/// <summary>
/// Envía lo PENDIENTE del Centro de Mensajes (§6.14). Reclama hasta 20 correos con <c>FOR UPDATE SKIP LOCKED</c> (seguro
/// con varias réplicas), los entrega al transporte y guarda cada intento. Transitorio: hasta 3 intentos a 1, 5 y 25
/// minutos; rebote: REBOTADO sin reintento; definitivo: FALLIDO.
/// </summary>
// Esta clase no es sealed y DespacharAsync es virtual SOLO para que las pruebas de ServicioEvidencia puedan simular un
// despacho lento (vencimiento del plazo). No hay herencia en código de producción.
public partial class DespachadorCorreos(IServiceScopeFactory scopes, TimeProvider time, ILogger<DespachadorCorreos> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan[] Esperas = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(25)];

    // Lo que ya se entregó y no se pudo anotar. Cuando vence su marca de 10 minutos se vuelve a tomar, pero solo para anotarlo: el organismo no lo
    // recibe otra vez. Vive en memoria (hay una sola réplica): si el servidor se reinicia antes de anotarlo, sale una vez más.
    private readonly ConcurrentDictionary<Guid, Entrega> _sinAnotar = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                while (await DespacharPendientesAsync(stoppingToken).ConfigureAwait(false) > 0)
                {
                }
            }
            // Si vence el plazo del almacén también llega como cancelación, y dejarla salir detiene la API entera.
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogFallo(logger, ex);
            }

            await Task.Delay(TimeSpan.FromSeconds(10), time, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>Un lote de pendientes vencidos. Devuelve cuántos trató.</summary>
    public async Task<int> DespacharPendientesAsync(CancellationToken ct)
    {
        List<Guid> ids;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
            var ahora = time.GetUtcNow();
            ids = await db.Database.SqlQuery<Guid>($"""
                UPDATE comparendos.comunicacion_saliente SET proximo_intento_en = {ahora.AddMinutes(10)}
                WHERE id IN (SELECT id FROM comparendos.comunicacion_saliente
                             WHERE estado = 'Pendiente' AND (proximo_intento_en IS NULL OR proximo_intento_en <= {ahora})
                             ORDER BY creado_en LIMIT 20 FOR UPDATE SKIP LOCKED)
                RETURNING id AS "Value"
                """).ToListAsync(ct).ConfigureAwait(false);
        }

        foreach (var id in ids)
        {
            try
            {
                await EnviarReclamadoAsync(id, ct).ConfigureAwait(false);
            }
            // Uno que no se pudo anotar no detiene a los demás de la tanda.
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                LogFallo(logger, ex);
            }
        }

        return ids.Count;
    }

    /// <summary>
    /// Envía ya un correo concreto (por ejemplo, el DP al pulsar «Enviar») sin esperar al ciclo. Antes lo reclama con un
    /// UPDATE condicional (la misma concesión de 10 minutos que deja el ciclo): si el ciclo u otra llamada ya lo tomó, no lo
    /// vuelve a enviar y devuelve el estado que tenga (bug #14270: correos duplicados del cambio de contraventor).
    /// </summary>
    // Virtual solo por las pruebas (ver el comentario de la clase).
    public virtual async Task<EstadoComunicacion> DespacharAsync(Guid id, CancellationToken ct)
    {
        await using (var reclamo = scopes.CreateAsyncScope())
        {
            var db = reclamo.ServiceProvider.GetRequiredService<ComparendosDb>();
            var ahora = time.GetUtcNow();
            var reclamado = await db.Database.SqlQuery<Guid>($"""
                UPDATE comparendos.comunicacion_saliente SET proximo_intento_en = {ahora.AddMinutes(10)}
                WHERE id = {id} AND estado = 'Pendiente' AND (proximo_intento_en IS NULL OR proximo_intento_en <= {ahora})
                RETURNING id AS "Value"
                """).ToListAsync(ct).ConfigureAwait(false);
            if (reclamado.Count == 0)
                return await EstadoAsync(db, id, ct).ConfigureAwait(false);
        }

        return await EnviarReclamadoAsync(id, ct).ConfigureAwait(false);
    }

    private static async Task<EstadoComunicacion> EstadoAsync(ComparendosDb db, Guid id, CancellationToken ct) =>
        await db.Comunicaciones.AsNoTracking().Where(x => x.Id == id).Select(x => (EstadoComunicacion?)x.Estado).FirstOrDefaultAsync(ct).ConfigureAwait(false)
        ?? EstadoComunicacion.Fallido;

    /// <summary>Envía un correo que ya se reclamó (el ciclo o <see cref="DespacharAsync"/>).</summary>
    private async Task<EstadoComunicacion> EnviarReclamadoAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var c = await db.Comunicaciones.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (c is null || c.Estado != EstadoComunicacion.Pendiente)
        {
            _sinAnotar.TryRemove(id, out _);
            return c?.Estado ?? EstadoComunicacion.Fallido;
        }

        // Si esa entrega sí quedó anotada (la base confirmó, pero no alcanzó a responder), esta es otra vuelta: el correo sale de verdad.
        if (!_sinAnotar.TryGetValue(id, out var entrega) || await db.ComunicacionIntentos.AnyAsync(i => i.Id == entrega.IntentoId, ct).ConfigureAwait(false))
            _sinAnotar[id] = entrega = await EntregarAsync(scope.ServiceProvider, db, c, ct).ConfigureAwait(false);
        var estado = await AnotarAsync(db, id, entrega).ConfigureAwait(false);
        _sinAnotar.TryRemove(id, out _);
        return estado;
    }

    /// <summary>Arma el correo y se lo da a Notificaciones. No guarda nada.</summary>
    private async Task<Entrega> EntregarAsync(IServiceProvider servicios, ComparendosDb db, ComunicacionSaliente c, CancellationToken ct)
    {
        var almacen = servicios.GetRequiredService<IAlmacenArchivos>();
        var envio = servicios.GetRequiredService<IEnvioCorreo>();
        var reloj = Stopwatch.StartNew();
        CorreoParaEnviar? correo = null;
        ResultadoEnvioCorreo r;
        try
        {
            if (await ImpedimentoAsync(c, ct).ConfigureAwait(false) is { } impedimento)
            {
                r = new ResultadoEnvioCorreo("YA_NO_APLICA", impedimento, false, null);
            }
            else
            {
                correo = await ArmarAsync(db, almacen, servicios.GetRequiredService<IConfiguration>(), c, ct).ConfigureAwait(false);
                reloj.Restart();
                // Desde que se entrega no se corta: si quien lo pidió cierra la página, el correo puede haber salido sin que quede anotado, y saldría
                // otra vez. El límite de tiempo lo pone el cliente de Notificaciones (Modulos.cs).
                r = await envio.EnviarAsync(c.TenantId, correo, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Si no se pudo armar también cuenta como intento: si no, se quedaría en la cola para siempre.
            if (correo is null)
                LogFallo(logger, ex);
            r = new ResultadoEnvioCorreo("PROVEEDOR_NO_DISPONIBLE", correo is null ? "No se pudieron leer los archivos del correo." : ex.Message, false, null);
        }

        return new Entrega(Guid.CreateVersion7(), r, time.GetUtcNow(), (int)reloj.ElapsedMilliseconds);
    }

    /// <summary>
    /// El correo ya salió: lo que falta es anotarlo. El estado final y lo que crean las reacciones (el aviso 4, el DP enviado…) se guardan en una
    /// transacción que bloquea la fila del correo: si otro camino ya lo cerró, no se reacciona dos veces. Si la base se cae al confirmar, la
    /// estrategia de reintentos de Npgsql repite todo el bloque; cada vuelta lee otra vez el correo y las reacciones en un contexto nuevo, porque
    /// el anterior ya da por guardado lo que se perdió (y el correo saldría otra vez) y conserva lo que agregó (y quedaría dos veces). Aquí tampoco
    /// se cancela nada: el correo puede haber salido.
    /// </summary>
    private async Task<EstadoComunicacion> AnotarAsync(ComparendosDb db, Guid id, Entrega entrega) =>
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var limpio = scopes.CreateAsyncScope();
            var guardar = limpio.ServiceProvider.GetRequiredService<ComparendosDb>();
            await using var tx = await guardar.Database.BeginTransactionAsync(CancellationToken.None).ConfigureAwait(false);
            var enviado = (await guardar.Comunicaciones.FromSql($"SELECT * FROM comparendos.comunicacion_saliente WHERE id = {id} AND estado = 'Pendiente' FOR UPDATE")
                .ToListAsync(CancellationToken.None).ConfigureAwait(false)).SingleOrDefault();
            if (enviado is null)
                return await EstadoAsync(guardar, id, CancellationToken.None).ConfigureAwait(false);
            Anotar(guardar, enviado, entrega);
            if (enviado.Estado != EstadoComunicacion.Pendiente)
            {
                foreach (var reaccion in limpio.ServiceProvider.GetServices<IReaccionCorreo>())
                    await reaccion.AlTerminarAsync(enviado, entrega.Resultado, CancellationToken.None).ConfigureAwait(false);
            }

            await guardar.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            await tx.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return enviado.Estado;
        }).ConfigureAwait(false);

    /// <summary>El intento y cómo queda el correo con su resultado. No guarda.</summary>
    private static void Anotar(ComparendosDb db, ComunicacionSaliente c, Entrega entrega)
    {
        var (intentoId, r, ahora, duracion) = entrega;
        c.CantidadReintentos++;
        db.ComunicacionIntentos.Add(new ComunicacionIntento
        {
            Id = intentoId,
            ComunicacionId = c.Id,
            Numero = c.CantidadReintentos,
            ResultadoPlataforma = r.Resultado,
            Mensaje = r.Mensaje is { Length: > 2000 } m ? m[..2000] : r.Mensaje,
            DuracionMs = duracion,
            IntentadoEn = ahora,
        });
        c.ResultadoPlataforma = r.Resultado;
        c.EntregaIdPlataforma = r.EntregaId ?? c.EntregaIdPlataforma;
        c.Desviado = r.Desviado;
        if (r.Exito)
        {
            c.Estado = EstadoComunicacion.Enviado;
            c.EnviadoEn = ahora;
            c.ProximoIntentoEn = null;
            c.MotivoFallo = null;
        }
        // RN-122: hasta 3 reintentos (1, 5 y 25 min) después del primer intento.
        else if (r.Transitorio && c.CantidadReintentos <= Esperas.Length)
        {
            c.ProximoIntentoEn = ahora + Esperas[c.CantidadReintentos - 1];
            c.MotivoFallo = r.Mensaje;
        }
        else
        {
            c.Estado = r.Rebote ? EstadoComunicacion.Rebotado : EstadoComunicacion.Fallido;
            c.ProximoIntentoEn = null;
            c.MotivoFallo = r.Mensaje ?? r.Resultado;
        }
    }

    /// <summary>
    /// DP 2.0: una insistencia dice que el organismo no ha contestado, y su correo puede salir media hora después de armarla. Si ya contestó,
    /// no sale. La automática tampoco si hay algo por leer. Va en otro contexto: bloquea la carta solo mientras mira.
    /// </summary>
    private async Task<string?> ImpedimentoAsync(ComunicacionSaliente c, CancellationToken ct)
    {
        if (c is not { CartaInsistenciaId: { } insistencia, TenantId: { } empresa })
            return null;
        await using var scope = scopes.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<EstadosInsistencia>().ImpedimentoAlSalirAsync(empresa, insistencia, c.Id, ct).ConfigureAwait(false))?.Message
            ?? await scope.ServiceProvider.GetRequiredService<PreparadorInsistencia>().PorLeerSiEsAutomaticaAsync(empresa, insistencia, ct).ConfigureAwait(false);
    }

    private static async Task<CorreoParaEnviar> ArmarAsync(ComparendosDb db, IAlmacenArchivos almacen, IConfiguration configuration, ComunicacionSaliente c, CancellationToken ct)
    {
        var html = await Leer(db, almacen, c.CuerpoHtmlArchivoId, ct).ConfigureAwait(false);
        var adjuntos = new List<AdjuntoCorreo>();
        foreach (var a in await db.ComunicacionAdjuntos.AsNoTracking().Where(x => x.ComunicacionId == c.Id).ToListAsync(ct).ConfigureAwait(false))
        {
            var archivo = await db.Archivos.AsNoTracking().FirstAsync(x => x.Id == a.ArchivoId, ct).ConfigureAwait(false);
            // Un archivo que ya no está no se manda vacío: el organismo recibiría una carta sin documento.
            var bytes = await almacen.LeerAsync(archivo.Referencia, ct).ConfigureAwait(false) ?? throw Falta(archivo.Id);
            adjuntos.Add(new AdjuntoCorreo(a.Nombre, archivo.ContentType, bytes, archivo.Id));
        }

        using var destinatarios = JsonDocument.Parse(c.Destinatarios);
        var para = destinatarios.RootElement.GetProperty("para")[0];
        var bcc = destinatarios.RootElement.TryGetProperty("bcc", out var b) ? b.EnumerateArray().Select(x => x.GetString()!).ToList() : [];
        // Épica #14915: el DP sale desde la cuenta de envío de los DP y con «responder a» (se decide al enviar: vale también
        // para los reintentos y para los DP que ya estaban pendientes, sin guardar nada nuevo).
        var canal = c.CanalCorreo ?? CanalCorreo.FlitSmtp;
        var correoRespuesta = RemitenteDp.EsDelDp(c.Tipo) && c.TenantId is { } tenant
            ? await db.ConfiguracionesEmpresa.AsNoTracking().Where(e => e.TenantId == tenant).Select(e => e.CorreoRespuesta).FirstOrDefaultAsync(ct).ConfigureAwait(false)
            : null;
        var (remitenteClave, responderA) = RemitenteDp.Para(c.Tipo, canal, correoRespuesta, configuration);
        return new CorreoParaEnviar(
            c.PlantillaClave.Length > 0 ? c.PlantillaClave : $"comparendos.{c.Tipo}",
            canal,
            para.GetProperty("email").GetString()!,
            para.TryGetProperty("nombre", out var n) ? n.GetString() : null,
            c.Asunto,
            Encoding.UTF8.GetString(html),
            adjuntos,
            bcc,
            c.RemitenteNombre,
            remitenteClave,
            responderA);
    }

    private static async Task<byte[]> Leer(ComparendosDb db, IAlmacenArchivos almacen, Guid archivoId, CancellationToken ct)
    {
        var referencia = await db.Archivos.AsNoTracking().Where(a => a.Id == archivoId).Select(a => a.Referencia).FirstAsync(ct).ConfigureAwait(false);
        return await almacen.LeerAsync(referencia, ct).ConfigureAwait(false) ?? throw Falta(archivoId);
    }

    private static InvalidOperationException Falta(Guid archivo) => new($"El archivo {archivo} ya no está en el almacén.");

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló el despacho de correos de Comparendos.")]
    private static partial void LogFallo(ILogger logger, Exception ex);

    /// <summary>Cómo terminó una entrega, y cuándo. El intento dice si ya quedó anotada.</summary>
    private sealed record Entrega(Guid IntentoId, ResultadoEnvioCorreo Resultado, DateTimeOffset En, int DuracionMs);
}

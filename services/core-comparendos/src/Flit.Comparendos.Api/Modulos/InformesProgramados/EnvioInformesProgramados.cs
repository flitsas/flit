using Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Modulos.SeguimientoDiario;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.InformesProgramados;

/// <summary>
/// El envío por correo de los informes gerenciales programados. Lo llama <c>EnvioConsultasProgramadas</c> en la misma corrida de
/// cada 15 minutos, con las mismas reglas: se verifica al dueño antes de reclamar y se reclama con un UPDATE condicional sobre
/// <c>proxima_ejecucion</c> (una sola vez aunque corran dos réplicas). Sale siempre, haya o no novedades; si el PDF no se puede
/// generar, no sale.
/// </summary>
public sealed partial class EnvioInformesProgramados(ComparendosDb db, ConsultaBandeja bandeja, ServicioCorreo correo, Reloj reloj, IProductosHabilitados productos,
    IUsuariosEmpresa usuarios, IMarcaEmpresa marca, ILogger logger)
{
    private const int MaxResultado = 300;

    /// <summary>Genera el PDF. Las pruebas lo reemplazan; por defecto, el mismo informe de la descarga.</summary>
    internal Func<Alcance, CancellationToken, Task<(byte[] Pdf, string Archivo)>> GenerarInforme
    {
        get => generarInforme ??= (a, ct) => new InformeGerencialServicio(db, new ServicioReportes(db, bandeja.Calendario, reloj), bandeja, marca, reloj).GenerarAsync(a, ct);
        set => generarInforme = value;
    }

    private Func<Alcance, CancellationToken, Task<(byte[] Pdf, string Archivo)>>? generarInforme;

    public async Task EjecutarAsync(Guid? soloEmpresa, CancellationToken ct)
    {
        var ahora = reloj.Ahora;
        var vencidos = await db.InformesProgramados.AsNoTracking()
            .Where(p => p.Activa && p.ProximaEjecucion != null && p.ProximaEjecucion <= ahora && (soloEmpresa == null || p.TenantId == soloEmpresa))
            .OrderBy(p => p.ProximaEjecucion).ToListAsync(ct).ConfigureAwait(false);
        foreach (var p in vencidos)
        {
            var vieja = p.ProximaEjecucion;
            bool porFlit;
            try
            {
                // El seguimiento solo lo programa el SuperAdmin.
                porFlit = p.Tipo == InformeProgramado.Seguimiento || (await RepositorioInformesProgramados.OrigenAsync(db, p.TenantId, [p], ct).ConfigureAwait(false))[p.Id].PorFlit;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                FalloOrigen(logger, ex, p.Id, p.TenantId);
                return;
            }

            bool? dueno;
            try
            {
                // El que armó el SuperAdmin de FLIT por la empresa no depende de que su dueño sea usuario de ella (no lo es).
                dueno = porFlit ? true : await usuarios.SigueEnLaEmpresaAsync(p.TenantId, p.CreadoPor, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                dueno = null;
                FalloDueno(logger, ex, p.Id, p.TenantId);
            }

            // Identidad no está: ni se envía ni se pausa; siguen vencidos y los toma la corrida siguiente.
            if (dueno is null)
                return;

            if (dueno == false)
            {
                await db.InformesProgramados.Where(x => x.Id == p.Id && x.ProximaEjecucion == vieja && x.Activa)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Activa, false).SetProperty(x => x.ProximaEjecucion, (DateTimeOffset?)null)
                        .SetProperty(x => x.UltimoResultado, "En pausa: quien lo programó ya no está activo en la empresa."), ct).ConfigureAwait(false);
                continue;
            }

            if (!await ReclamarAsync(p.Id, vieja, ReglasInformes.Proxima(p, ahora), ct).ConfigureAwait(false))
                continue;

            var resultado = await IntentarAsync(p, ReglasInformes.FechaDelEnvio(vieja!.Value, ahora),
                "No se envió por un problema temporal; se intentará de nuevo en la próxima fecha.", ct, programadoPara: vieja).ConfigureAwait(false);
            await GuardarResultadoAsync(p.Id, ahora, resultado, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// «Enviar ahora»: el mismo correo, con la fecha de hoy. No mueve la próxima ejecución. Quien llama ya verificó el permiso, los
    /// topes y que el informe es de quien lo pide.
    /// </summary>
    public async Task<string> EnviarAhoraAsync(InformeProgramado p, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(p);
        var ahora = reloj.Ahora;
        var resultado = await IntentarAsync(p, reloj.Hoy, "No se envió por un problema temporal. Intenta de nuevo en unos minutos.", ct).ConfigureAwait(false);
        await GuardarResultadoAsync(p.Id, ahora, resultado, ct).ConfigureAwait(false);
        return resultado;
    }

    internal async Task<bool> ReclamarAsync(Guid id, DateTimeOffset? vieja, DateTimeOffset nueva, CancellationToken ct) =>
        await db.InformesProgramados
            .Where(x => x.Id == id && x.ProximaEjecucion == vieja && x.Activa)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, nueva), ct).ConfigureAwait(false) == 1;

    private async Task GuardarResultadoAsync(Guid id, DateTimeOffset ahora, string resultado, CancellationToken ct)
    {
        var texto = resultado.Length > MaxResultado ? resultado[..MaxResultado] : resultado;
        await db.InformesProgramados.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.UltimaEjecucion, ahora).SetProperty(x => x.UltimoResultado, texto), ct).ConfigureAwait(false);
    }

    private async Task<string> IntentarAsync(InformeProgramado p, DateOnly hoy, string siFalla, CancellationToken ct, DateTimeOffset? programadoPara = null)
    {
        try
        {
            return p.Tipo == InformeProgramado.Seguimiento
                ? await EnviarSeguimientoAsync(p, programadoPara, ct).ConfigureAwait(false)
                : await EnviarAsync(p, hoy, ct).ConfigureAwait(false);
        }
        // Solo se deja escapar la cancelación real (el apagado): un timeout del HttpClient es una falla más de este informe.
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            FalloEnvio(logger, ex, p.Id, p.TenantId);
            db.ChangeTracker.Clear();
            return siFalla;
        }
    }

    private async Task<string> EnviarAsync(InformeProgramado p, DateOnly hoy, CancellationToken ct)
    {
        var empresa = await db.ConfiguracionesEmpresa.AsNoTracking().FirstOrDefaultAsync(e => e.TenantId == p.TenantId, ct).ConfigureAwait(false);
        if (empresa is not { HasReportesModule: true } || !await productos.ComparendosHabilitadoAsync(p.TenantId, ct).ConfigureAwait(false))
            return "No se envió: la empresa no tiene activo el módulo de reportes.";

        // La empresa del informe sale SIEMPRE de la programación.
        var (desde, hasta) = ReglasInformes.PeriodoDelInforme(p.Periodicidad, p.DiasSemana, hoy);
        byte[] pdf;
        string archivo;
        try
        {
            (pdf, archivo) = await GenerarInforme(new Alcance(p.TenantId, null, desde, hasta), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Sin adjunto no hay correo (a diferencia del cierre semanal). El log no lleva datos de la empresa.
            FalloInforme(logger, p.Id, ex.GetType().Name);
            db.ChangeTracker.Clear();
            return ReglasInformes.FalloGeneracion;
        }

        var nombre = string.IsNullOrWhiteSpace(empresa.EmpresaNombre) ? "la empresa" : empresa.EmpresaNombre.Trim();
        var internos = (await db.AlertaConfiguraciones.AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false))?.CorreosInternosReportes ?? [];
        await correo.RegistrarAsync(new CorreoNuevo
        {
            TenantId = p.TenantId,
            Tipo = TipoComunicacion.InformeProgramado,
            Plantilla = "comparendos.informe_programado",
            Para = p.Destinatarios.Select(d => new Destinatario(d)).ToList(),
            Cc = p.Cc,
            Bcc = internos,
            Asunto = ReglasInformes.Asunto(p.Asunto, nombre, desde, hasta),
            Html = HtmlCorreo.DeEmpresa(empresa.ConjuntoPlantillas, "Informe gerencial", ReglasInformes.Cuerpo(p.Cuerpo, nombre, desde, hasta), nombre, $"{correo.AppUrl}/assets/correo",
                (await marca.VigenteAsync(p.TenantId, ct).ConfigureAwait(false)).Correo),
            Adjuntos = [new AdjuntoCorreo(archivo, "application/pdf", pdf)],
            RemitenteNombre = "FLIT Comparendos",
            CreadoPor = p.CreadoPor,
        }, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Enviado(p);
    }

    private static string Enviado(InformeProgramado p)
    {
        var cuantos = p.Destinatarios.Count + p.Cc.Count;
        return cuantos == 1 ? "Enviado a 1 destinatario" : $"Enviado a {cuantos} destinatarios";
    }

    /// <summary>
    /// HU #15277: el mensaje del seguimiento diario, el mismo de la pantalla, en el cuerpo del correo. Es interno de FLIT (dice qué
    /// fuente falló): se registra sin empresa, como las alertas, para que la empresa no lo encuentre en su Centro de Mensajes.
    /// </summary>
    /// <param name="programadoPara">La hora a la que le tocaba; null en «Enviar ahora», que no mueve el corte de los programados.</param>
    private async Task<string> EnviarSeguimientoAsync(InformeProgramado p, DateTimeOffset? programadoPara, CancellationToken ct)
    {
        if (!await productos.ComparendosHabilitadoAsync(p.TenantId, ct).ConfigureAwait(false))
            return "No se envió: la empresa no tiene activo Comparendos.";

        var seguimiento = new ServicioSeguimiento(db, bandeja.Calendario, reloj);
        var periodo = programadoPara is { } toca
            ? PeriodoSeguimiento.DelEnvio(p.CubiertoHasta, toca, reloj.Ahora, await bandeja.Calendario.ActualAsync(ct).ConfigureAwait(false))
            : await seguimiento.PeriodoAsync(null, null, ct).ConfigureAwait(false);
        var datos = await seguimiento.CalcularAsync(p.TenantId, periodo, ct).ConfigureAwait(false);
        await correo.RegistrarAsync(new CorreoNuevo
        {
            Tipo = TipoComunicacion.SeguimientoDiario,
            Plantilla = "comparendos.seguimiento_diario",
            Para = p.Destinatarios.Select(d => new Destinatario(d)).ToList(),
            Cc = p.Cc,
            Asunto = ReglasInformes.Asunto(p.Asunto, datos.Empresa.Nombre, ColombiaTime.DayOf(periodo.Desde), periodo.Dia, ReglasInformes.AsuntoSeguimiento),
            Html = HtmlCorreo.Envolver("Seguimiento diario", MensajeSeguimiento.Html(MensajeSeguimiento.Armar(datos, reloj.Ahora)), recursos: $"{correo.AppUrl}/assets/correo"),
            RemitenteNombre = "FLIT Comparendos",
            CreadoPor = p.CreadoPor,
        }, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        // Avanza cuando el correo queda en la cola de salida. Si un día no se llega hasta aquí, el siguiente cubre los dos. Lo que pase
        // después en la entrega se ve en el Centro de Mensajes, y la pestaña muestra cualquier periodo.
        if (programadoPara is not null)
            await db.InformesProgramados.Where(x => x.Id == p.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.CubiertoHasta, periodo.Hasta), ct).ConfigureAwait(false);
        return Enviado(p);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo leer en la base de datos si el informe programado {Informe} de {Empresa} lo armó FLIT; no se envía en esta corrida")]
    private static partial void FalloOrigen(ILogger logger, Exception ex, Guid informe, Guid empresa);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo verificar en Identidad al dueño del informe programado {Informe} de {Empresa}")]
    private static partial void FalloDueno(ILogger logger, Exception ex, Guid informe, Guid empresa);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo enviar el informe programado {Informe} de la empresa {Empresa}")]
    private static partial void FalloEnvio(ILogger logger, Exception ex, Guid informe, Guid empresa);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF del informe programado {Informe} ({Tipo}).")]
    private static partial void FalloInforme(ILogger logger, Guid informe, string tipo);
}

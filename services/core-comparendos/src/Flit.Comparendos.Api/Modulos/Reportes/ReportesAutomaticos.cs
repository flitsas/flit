using System.Globalization;
using System.Net;
using Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>
/// Reportes automáticos (RN-187, S-61): cierre semanal (viernes en la tarde, lunes a hoy) y mensual (último día, del 1 a
/// hoy) para las empresas con <c>has_reportes_module</c> y destinatarios. Un correo HTML a <c>destinatarios_reportes</c>
/// con copia oculta a la lista interna de FLIT. Un mismo cierre no sale dos veces el mismo día. Epic #14971 (HU #14985): lleva
/// adjunto el informe gerencial en PDF del mismo periodo y de toda la empresa; si el informe no se puede generar, el correo sale
/// igual, sin el adjunto.
/// </summary>
public sealed partial class ReportesAutomaticos(ComparendosDb db, ServicioReportes reportes, ServicioCorreo correo, Reloj reloj, IProductosHabilitados productos,
    Bandeja.ConsultaBandeja bandeja, IUsuariosEmpresa usuarios, IMarcaEmpresa marca, ILogger<ReportesAutomaticos> logger) : IEjecutorTrabajo
{
    public bool Atiende(TipoTrabajo tipo) => tipo is TipoTrabajo.ReporteSemanal or TipoTrabajo.ReporteMensual or TipoTrabajo.ConsultasProgramadas;

    public async Task EjecutarAsync(SolicitudTrabajo solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        // Reportes 2.0: el envío por correo de las consultas guardadas que la empresa programó.
        if (solicitud.Tipo == TipoTrabajo.ConsultasProgramadas)
        {
            await new ConsultasPersonalizadas.EnvioConsultasProgramadas(db, bandeja, correo, reloj, productos, usuarios, marca, logger).EjecutarAsync(solicitud.TenantId, ct).ConfigureAwait(false);
            return;
        }

        var semanal = solicitud.Tipo == TipoTrabajo.ReporteSemanal;
        var hoy = reloj.Hoy;
        var desde = semanal ? hoy.AddDays(-(((int)hoy.DayOfWeek + 6) % 7)) : new DateOnly(hoy.Year, hoy.Month, 1);
        var tipo = semanal ? TipoComunicacion.ReporteSemanal : TipoComunicacion.ReporteMensual;
        var internos = (await db.AlertaConfiguraciones.AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false))?.CorreosInternosReportes ?? [];
        var inicioHoy = Alcance.Utc(hoy);

        var empresas = await db.ConfiguracionesEmpresa.AsNoTracking()
            .Where(e => e.HasReportesModule && e.DestinatariosReportes.Count > 0 && (solicitud.TenantId == null || e.TenantId == solicitud.TenantId))
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var empresa in empresas)
        {
            if (await db.Comunicaciones.AnyAsync(c => c.TenantId == empresa.TenantId && c.Tipo == tipo && c.CreadoEn >= inicioHoy, ct).ConfigureAwait(false)
                || !await productos.ComparendosHabilitadoAsync(empresa.TenantId, ct).ConfigureAwait(false))
                continue;
            var a = new Alcance(empresa.TenantId, null, desde, hoy);
            var html = await ArmarAsync(a, empresa.EmpresaNombre ?? "la empresa", semanal, ct, empresa.ConjuntoPlantillas, (await marca.VigenteAsync(empresa.TenantId, ct).ConfigureAwait(false)).Correo).ConfigureAwait(false);
            var adjuntos = await InformeAdjuntoAsync(a, ct).ConfigureAwait(false);
            await correo.RegistrarAsync(new CorreoNuevo
            {
                TenantId = empresa.TenantId,
                Tipo = tipo,
                Plantilla = semanal ? "comparendos.reporte_semanal" : "comparendos.reporte_mensual",
                Para = empresa.DestinatariosReportes.Select(d => new Destinatario(d)).ToList(),
                Bcc = internos,
                Asunto = $"{(semanal ? "Cierre semanal" : "Cierre mensual")} de comparendos — {empresa.EmpresaNombre} ({Formato.Fecha(desde)} a {Formato.Fecha(hoy)})",
                Html = html,
                Adjuntos = adjuntos,
                RemitenteNombre = "FLIT Comparendos",
            }, ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Genera el informe gerencial del cierre. Las pruebas lo reemplazan; por defecto, el mismo de la descarga.</summary>
    internal Func<Alcance, CancellationToken, Task<(byte[] Pdf, string Archivo)>> GenerarInforme
    {
        get => generarInforme ??= (a, ct) => new InformeGerencialServicio(db, reportes, bandeja, marca, reloj).GenerarAsync(a, ct);
        set => generarInforme = value;
    }

    private Func<Alcance, CancellationToken, Task<(byte[] Pdf, string Archivo)>>? generarInforme;

    /// <summary>El informe como adjunto, o ninguno si falla: un cierre nunca se pierde por el PDF. El log no lleva datos de la empresa.</summary>
    private async Task<IReadOnlyList<AdjuntoCorreo>> InformeAdjuntoAsync(Alcance a, CancellationToken ct)
    {
        try
        {
            var (pdf, archivo) = await GenerarInforme(a, ct).ConfigureAwait(false);
            return [new AdjuntoCorreo(archivo, "application/pdf", pdf)];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogInformeFallido(logger, ex.GetType().Name);
            return [];
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "El cierre sale sin el informe gerencial: no se pudo generar ({Tipo}).")]
    private static partial void LogInformeFallido(ILogger logger, string tipo);

    public async Task<string> ArmarAsync(Alcance a, string empresa, bool semanal, CancellationToken ct, ConjuntoPlantillas conjunto = ConjuntoPlantillas.Flit, MarcaCorreo? propia = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        var k = await reportes.KpisAsync(a, ct).ConfigureAwait(false);
        var (i, f) = (a.InicioUtc, a.FinUtc);
        var nuevos = db.Comparendos.AsNoTracking().Where(c => c.TenantId == a.Tenant && c.CreadoEn >= i && c.CreadoEn < f);
        var dps = db.DerechosPeticion.AsNoTracking().Where(d => d.TenantId == a.Tenant);
        var enviados = ServicioReportes.Enviados(db, dps).Where(d => d.Radicado >= a.Desde && d.Radicado <= a.Hasta);
        var (nEnviados, nCartas) = (await enviados.CountAsync(ct).ConfigureAwait(false), await enviados.Select(d => d.Carta).Distinct().CountAsync(ct).ConfigureAwait(false));
        var pagos = db.Pagos.AsNoTracking().Where(p => p.TenantId == a.Tenant && p.FechaPago >= a.Desde && p.FechaPago <= a.Hasta);
        var radar = await reportes.Radar(a, reloj.Hoy, k.RadarHasta).OrderBy(c => c.FechaLimiteGestion).Take(20)
            .Select(c => new { c.Numero, c.Placa, c.ValorTotal, c.FechaLimiteGestion }).ToListAsync(ct).ConfigureAwait(false);

        // Con el marco de FLIT o el propio, tarjetas y botón; el de Renting conserva sus tablas sencillas.
        var flit = conjunto != ConjuntoPlantillas.Renting || propia is not null;
        var resumen = HtmlCorreo.Tabla(
        [
            ("Deuda activa total", $"{Formato.Pesos(k.DeudaActivaTotal)} en {k.ComparendosConDeuda} comparendos"),
            ("Comparendos nuevos", $"{await nuevos.CountAsync(ct).ConfigureAwait(false)} por {Formato.Pesos(await nuevos.SumAsync(c => c.ValorTotal ?? 0, ct).ConfigureAwait(false))}"),
            ("DPs enviados", nCartas == nEnviados ? $"{nEnviados}" : $"{nEnviados}, en {nCartas} {(nCartas == 1 ? "carta" : "cartas")}"),
            ("DPs respondidos", $"{k.DpFavorables} favorables y {k.DpDesfavorables} desfavorables; {k.DpSinRespuesta} en espera de respuesta"
                + (k.DpPorConfirmar > 0 ? $"; {k.DpPorConfirmar} favorables por confirmar" : string.Empty)),
            ("Tasa de éxito de DP", (k.TasaExitoDp is { } t ? (t * 100).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + " %" : "Sin respuestas en el periodo")
                + (k.DpPorConfirmar > 0 ? $" (+{k.DpPorConfirmar} por confirmar)" : string.Empty)),
            // Frente 2: solo lo confirmado; lo por confirmar en una línea aparte.
            ("Ahorro del periodo", Formato.Pesos(k.AhorroAcumulado) + " (valor al radicar, incluye intereses)"
                + (k.AhorroPorConfirmar > 0 ? $". Además, {Formato.Pesos(k.AhorroPorConfirmar)} por confirmar" : string.Empty)),
            ("Pagos registrados", $"{await pagos.CountAsync(ct).ConfigureAwait(false)} por {Formato.Pesos(await pagos.SumAsync(p => p.ValorPagado, ct).ConfigureAwait(false))}"),
            ("Radar de vencimientos", $"{k.RadarCantidad} comparendos por {Formato.Pesos(k.RadarValor)} vencen su gestión antes del {Formato.Fecha(k.RadarHasta)}"),
        ], flit);
        var lista = radar.Count == 0
            ? "<p>No hay comparendos próximos a vencer.</p>"
            : HtmlCorreo.Tabla(radar.Select(r => ($"{r.Numero} · {r.Placa}", (string?)$"{Formato.Pesos(r.ValorTotal)} — vence {Formato.Fecha(r.FechaLimiteGestion)}")), flit);
        var cuerpo = $"""
            <p>Resumen {(semanal ? "semanal" : "mensual")} de <b>{WebUtility.HtmlEncode(empresa)}</b> del {Formato.Fecha(a.Desde)} al {Formato.Fecha(a.Hasta)}.</p>
            {resumen}
            <h3 style="font-size:15px;margin:20px 0 8px">Próximos a vencer</h3>
            {lista}
            {(flit ? HtmlCorreo.Boton("Ver el dashboard", $"{correo.AppUrl}/reportes", propia?.Color) : $"<p><a href=\"{correo.AppUrl}/reportes\">Ver el dashboard</a></p>")}
            """;
        // Va a los destinatarios de la empresa: lleva su membrete o, sin uno propio, el marco de su conjunto (FLIT o Renting, sin rastro de FLIT).
        return HtmlCorreo.DeEmpresa(conjunto, semanal ? "Cierre semanal de comparendos" : "Cierre mensual de comparendos", cuerpo, empresa, $"{correo.AppUrl}/assets/correo", propia);
    }
}

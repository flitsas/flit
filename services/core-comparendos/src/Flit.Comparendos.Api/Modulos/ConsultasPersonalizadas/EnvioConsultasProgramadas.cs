using System.Globalization;
using System.Net;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Excel;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Queries.Domain;
using Microsoft.EntityFrameworkCore;
using Cell = Flit.Comparendos.Api.Infraestructura.Excel.TabularWorkbookWriter.Cell;
using F = Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas.ComparendoQueryFieldCatalog;

namespace Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;

/// <summary>
/// El envío por correo de las consultas programadas (lo corre <c>ReportesAutomaticos</c> con
/// <see cref="TipoTrabajo.ConsultasProgramadas"/>, cada 15 minutos). Cada programación vencida se ejecuta con el MISMO
/// servicio de <c>/run</c> y con el tenant de la programación, y su Excel va adjunto con el membrete de los cierres.
///
/// <para><b>Una sola vez por ejecución</b>, aunque corran dos réplicas: antes de ejecutar se reclama la programación con
/// un UPDATE condicional sobre <c>proxima_ejecucion</c>. Solo quien lo gana la envía. Si el proceso muere después, ese
/// envío se pierde y no se duplica.</para>
/// </summary>
public sealed partial class EnvioConsultasProgramadas(ComparendosDb db, ConsultaBandeja bandeja, ServicioCorreo correo, Reloj reloj, IProductosHabilitados productos,
    IUsuariosEmpresa usuarios, IMarcaEmpresa marca, ILogger logger)
{
    /// <summary>Largo de <c>consulta_programada.ultimo_resultado</c>.</summary>
    private const int MaxResultado = 300;

    public async Task EjecutarAsync(Guid? soloEmpresa, CancellationToken ct)
    {
        await EjecutarConsultasAsync(soloEmpresa, ct).ConfigureAwait(false);
        // Frente 6: el mismo trabajo manda los informes gerenciales programados. Va aparte: lo que corte la pasada de consultas no lo salta.
        await new InformesProgramados.EnvioInformesProgramados(db, bandeja, correo, reloj, productos, usuarios, marca, logger).EjecutarAsync(soloEmpresa, ct).ConfigureAwait(false);
    }

    private async Task EjecutarConsultasAsync(Guid? soloEmpresa, CancellationToken ct)
    {
        var ahora = reloj.Ahora;
        var vencidas = await db.ConsultasProgramadas.AsNoTracking()
            .Where(p => p.Activa && p.ProximaEjecucion != null && p.ProximaEjecucion <= ahora && (soloEmpresa == null || p.TenantId == soloEmpresa))
            .OrderBy(p => p.ProximaEjecucion).ToListAsync(ct).ConfigureAwait(false);
        foreach (var p in vencidas)
        {
            var nueva = Programaciones.Proxima(p, ahora);
            var vieja = p.ProximaEjecucion;

            // El dueño, ANTES de reclamar: si quien lo programó salió de la empresa o su usuario está inactivo, el Excel
            // no debe seguir saliendo. Solo se pausa con certeza de Identidad (IUsuariosEmpresa.SigueEnLaEmpresaAsync). Si
            // Identidad no responde no se sabe: ni se envía ni se pausa, y sin reclamar la toma la corrida siguiente.
            bool porFlit;
            try
            {
                porFlit = (await ProgramacionesDeFlit.OrigenAsync(db, p.TenantId, [p], ct).ConfigureAwait(false))[p.Id].PorFlit;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Es la base de datos, no Identidad: sin saber quién lo armó no se envía ni se pausa, y la toma la corrida siguiente.
                FalloOrigen(logger, ex, p.Id, p.TenantId);
                return;
            }

            bool? dueno;
            try
            {
                // El envío que armó el SuperAdmin de FLIT por la empresa no depende de que su dueño sea usuario de ella (no lo es).
                dueno = porFlit ? true : await usuarios.SigueEnLaEmpresaAsync(p.TenantId, p.CreadoPor, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                dueno = null;
                FalloDueno(logger, ex, p.Id, p.TenantId);
            }

            if (dueno is null)
            {
                // Identidad no está: las demás van a fallar igual, y cada una esperaría su plazo de 10 s. Se corta la
                // corrida; todas siguen vencidas y las toma la siguiente.
                DuenoDesconocido(logger, p.Id, p.TenantId, vencidas.Count);
                return;
            }

            if (dueno == false)
            {
                await db.ConsultasProgramadas.Where(x => x.Id == p.Id && x.ProximaEjecucion == vieja && x.Activa)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Activa, false).SetProperty(x => x.ProximaEjecucion, (DateTimeOffset?)null)
                        .SetProperty(x => x.UltimoResultado, "En pausa: quien lo programó ya no está activo en la empresa."), ct).ConfigureAwait(false);
                continue;
            }

            if (!await ReclamarAsync(p.Id, vieja, nueva, ct).ConfigureAwait(false))
                continue;

            string resultado;
            DateTimeOffset? corte = null;
            try
            {
                (resultado, corte) = await EnviarAsync(p, ct).ConfigureAwait(false);
            }
            // Solo se deja escapar la cancelación real (el apagado): el timeout del HttpClient también es una
            // TaskCanceledException y, sin cancelar el token, es una falla más de esta programación.
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Ya se reclamó: sin esto el cliente vería el resultado de la vez anterior y las demás programaciones de
                // la corrida no saldrían. Lo que quedó a medias en el contexto no se cuela en el envío siguiente.
                FalloEnvio(logger, ex, p.Id, p.TenantId);
                db.ChangeTracker.Clear();
                resultado = "No se envió por un problema temporal; se intentará de nuevo en la próxima fecha.";
            }

            await GuardarResultadoAsync(p.Id, ahora, resultado, corte, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Cuánto se echa atrás el corte que se guarda. La ingesta sella las fechas de un comparendo antes de confirmar su
    /// transacción: una fila sellada en T1 y confirmada en T3 puede no verse en una lectura hecha en T2, y con el corte en T2
    /// no saldría nunca. Con el margen esa fila sale en el envío siguiente; a cambio, lo de los últimos minutos puede
    /// repetirse (preferimos un repetido a una fila perdida).
    /// </summary>
    internal static readonly TimeSpan MargenCorte = TimeSpan.FromMinutes(15);

    /// <summary>Tope de «Enviar ahora» por EMPRESA en la última hora (los programados no cuentan).</summary>
    internal const int MaxEnviosInmediatosPorHora = 20;

    internal static readonly TimeSpan VentanaEnviosInmediatos = TimeSpan.FromHours(1);

    /// <summary>Tiempo mínimo entre dos «Enviar ahora» de una misma programación.</summary>
    internal static readonly TimeSpan EsperaEnviarAhora = TimeSpan.FromMinutes(2);

    /// <summary>
    /// El corte solo avanza cuando el envío salió (o no había novedades): si falló, lo de ese rango se reintenta. Y solo
    /// AVANZA: «Enviar ahora» y el programado pueden cruzarse y el que llega segundo no lo hace retroceder.
    /// </summary>
    private async Task GuardarResultadoAsync(Guid id, DateTimeOffset ahora, string resultado, DateTimeOffset? corte, CancellationToken ct)
    {
        var texto = resultado.Length > MaxResultado ? resultado[..MaxResultado] : resultado;
        await db.ConsultasProgramadas.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.UltimaEjecucion, ahora).SetProperty(x => x.UltimoResultado, texto)
                .SetProperty(x => x.UltimoCorte, x => corte != null && (x.UltimoCorte == null || corte > x.UltimoCorte) ? corte : x.UltimoCorte), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// «Enviar ahora»: el mismo correo que saldría en la fecha programada, con las filas de este instante. No mueve la
    /// próxima ejecución. Devuelve el resultado en términos de negocio. Quien llama ya verificó el permiso y que la
    /// programación es de quien la pide.
    /// </summary>
    public async Task<string> EnviarAhoraAsync(ConsultaProgramada p, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(p);
        var ahora = reloj.Ahora;
        string resultado;
        DateTimeOffset? corte = null;
        try
        {
            (resultado, corte) = await EnviarAsync(p, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            FalloEnvio(logger, ex, p.Id, p.TenantId);
            db.ChangeTracker.Clear();
            resultado = "No se envió por un problema temporal. Intenta de nuevo en unos minutos.";
        }

        await GuardarResultadoAsync(p.Id, ahora, resultado, corte, ct).ConfigureAwait(false);
        return resultado;
    }

    /// <summary>
    /// Compara y cambia: solo una réplica mueve <c>proxima_ejecucion</c> desde el valor que leyó. La otra, que leyó lo
    /// mismo, espera el candado de la fila, vuelve a evaluar la condición y no afecta ninguna fila.
    /// </summary>
    internal async Task<bool> ReclamarAsync(Guid id, DateTimeOffset? vieja, DateTimeOffset nueva, CancellationToken ct) =>
        await db.ConsultasProgramadas
            .Where(x => x.Id == id && x.ProximaEjecucion == vieja && x.Activa)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, nueva), ct).ConfigureAwait(false) == 1;

    /// <summary>Arma y registra el correo de una programación. Devuelve el resultado en términos de negocio (lo lee la empresa) y, si el envío salió o no había novedades, el nuevo corte.</summary>
    private async Task<(string Resultado, DateTimeOffset? Corte)> EnviarAsync(ConsultaProgramada p, CancellationToken ct)
    {
        var a = await ArmarAsync(new ParametrosEnvio(p.TenantId, p.ConsultaId, false, p.Cc, p.Asunto, p.Cuerpo, p.UltimoCorte), ct).ConfigureAwait(false);
        if (a.Error is not null)
            return (a.Error, null);
        if (a.PorCorte && a.Resultado!.Total == 0)
            return ("Sin novedades desde el último envío: no se envió el correo.", a.Corte);

        // La copia oculta a la lista interna de FLIT es la misma de los cierres semanal y mensual (ReportesAutomaticos): la empresa no la
        // ve ni la edita (no va en el Para ni en el CC, ni en la pantalla).
        var internos = (await db.AlertaConfiguraciones.AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false))?.CorreosInternosReportes ?? [];
        await correo.RegistrarAsync(new CorreoNuevo
        {
            TenantId = p.TenantId,
            Tipo = TipoComunicacion.ConsultaProgramada,
            Plantilla = "comparendos.consulta_programada",
            Para = p.Destinatarios.Select(d => new Destinatario(d)).ToList(),
            Cc = p.Cc,
            Bcc = internos,
            Asunto = a.Asunto,
            Html = a.Html,
            Adjuntos = a.Excel is null ? [] : [new AdjuntoCorreo(a.Archivo, TabularWorkbookWriter.ContentType, a.Excel)],
            RemitenteNombre = "FLIT Comparendos",
            CreadoPor = p.CreadoPor,
        }, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var cuantos = p.Destinatarios.Count + p.Cc.Count;
        return (cuantos == 1 ? "Enviado a 1 destinatario" : $"Enviado a {cuantos} destinatarios", a.Corte);
    }

    /// <summary>Lo que define un correo del reporte: sirve igual para una programación guardada y para la vista previa de una que aún no se guarda.</summary>
    internal sealed record ParametrosEnvio(Guid Tenant, Guid ConsultaId, bool PermitirFabrica, IReadOnlyList<string> Cc, string? Asunto, string? Cuerpo,
        DateTimeOffset? UltimoCorte, bool SoloVista = false);

    /// <param name="Error">Si no es null, el motivo por el que no se puede armar (ya en términos de negocio) y lo demás no vale.</param>
    /// <param name="PorCorte">La consulta mira «nuevos o con cambio desde el último envío».</param>
    /// <param name="Corte">Desde dónde arranca el siguiente envío: el instante de la lectura menos <see cref="MargenCorte"/>.</param>
    internal sealed record Armado(string? Error, string Asunto, string Html, ComparendoQueryResult? Resultado, byte[]? Excel, string Archivo, bool PorCorte,
        DateTimeOffset Corte);

    /// <summary>Corre la consulta y arma asunto, cuerpo y Excel. No envía ni guarda nada.</summary>
    internal async Task<Armado> ArmarAsync(ParametrosEnvio p, CancellationToken ct)
    {
        var corte = reloj.Ahora - MargenCorte;
        Armado Falla(string motivo) => new(motivo, string.Empty, string.Empty, null, null, string.Empty, false, corte);

        var consulta = await db.ConsultasGuardadas.AsNoTracking()
            .FirstOrDefaultAsync(q => q.Id == p.ConsultaId && ((q.TenantId == p.Tenant && !q.DeFabrica) || (p.PermitirFabrica && q.DeFabrica)), ct).ConfigureAwait(false);
        if (consulta is null)
            return Falla("No se envió: la consulta guardada ya no existe.");
        var empresa = await db.ConfiguracionesEmpresa.AsNoTracking().FirstOrDefaultAsync(e => e.TenantId == p.Tenant, ct).ConfigureAwait(false);
        if (empresa is not { HasReportesModule: true } || !await productos.ComparendosHabilitadoAsync(p.Tenant, ct).ConfigureAwait(false))
            return Falla("No se envió: la empresa no tiene activo el módulo de reportes.");

        var alcance = new AlcanceConsulta(p.Tenant);
        QueryDefinition? definicion;
        try
        {
            definicion = JsonSerializer.Deserialize<QueryDefinition>(consulta.Definicion, RepositorioConsultasGuardadas.Json);
        }
        catch (JsonException)
        {
            return Falla("No se envió: la consulta guardada está dañada; ábrela y vuelve a guardarla.");
        }

        // Lo mismo que valida /run: una consulta guardada con un catálogo anterior no debe reventar el envío.
        if (QueryConditionValidator.Validate(alcance.Catalogo, definicion?.Condiciones, ConsultasPersonalizadasEndpoints.Superficie) is { } invalida)
            return Falla($"No se envió: {invalida}");

        ComparendoQueryResult r;
        try
        {
            var request = QueryNormalizer.BuildRequest(alcance.Catalogo, definicion, 1, QueryLimits.MaxPageSize);
            r = await new ServicioConsultasPersonalizadas(db, bandeja).EjecutarAsync(alcance, request, ct, todasLasFilas: true, ultimoCorte: p.UltimoCorte).ConfigureAwait(false);
        }
        catch (SuperAdminQueryTooBroadException ex)
        {
            return Falla($"No se envió: la consulta trae demasiados comparendos (unos {Miles(ex.Total)}). Acórtale el rango de fechas o agrégale un filtro.");
        }
        catch (ReglaException ex)
        {
            return Falla($"No se envió: {ex.Message}");
        }

        var nombre = empresa.EmpresaNombre ?? "la empresa";
        var porCorte = QueryNormalizer.Normalize(alcance.Catalogo, definicion).Fechas.Campo == F.FechaUltimoCambio;
        var hoy = Formato.Fecha(reloj.Hoy) ?? string.Empty;
        var asunto = CuerpoCorreo.ArmarAsunto(p.Asunto, $"{consulta.Nombre} — {nombre} ({Formato.Fecha(r.Desde)} a {Formato.Fecha(r.Hasta)})", nombre, Cantidad(r.Total), hoy);
        // Sin cuerpo propio, el correo de siempre. El Excel con TODAS las filas va siempre adjunto (la tabla del cuerpo es una muestra).
        var cuerpo = p.Cuerpo;
        var propia = (await marca.VigenteAsync(p.Tenant, ct).ConfigureAwait(false)).Correo;
        string html;
        if (cuerpo is null)
        {
            html = Html(consulta.Nombre, nombre, r, empresa.ConjuntoPlantillas, propia);
        }
        else
        {
            var tabla = ReporteCorreo.Tabla(ColumnasDe(definicion), r.Filas, r.Total, porCorte);
            var contenido = CuerpoCorreo.Armar(cuerpo, tabla, nombre, Cantidad(r.Total), hoy, ReporteCorreo.Analisis(r.Filas, r.Total));
            html = HtmlCorreo.DeEmpresa(empresa.ConjuntoPlantillas, consulta.Nombre, contenido, nombre, $"{correo.AppUrl}/assets/correo", propia);
        }

        var archivo = $"{NombreArchivo(consulta.Nombre)}-{reloj.Hoy:yyyyMMdd}.xlsx";
        return new Armado(null, asunto, html, r, p.SoloVista ? null : Excel(definicion, r), archivo, porCorte, corte);
    }

    private string Html(string consulta, string empresa, ComparendoQueryResult r, ConjuntoPlantillas conjunto, MarcaCorreo? propia)
    {
        var conBoton = conjunto != ConjuntoPlantillas.Renting || propia is not null;
        var cuerpo = $"""
            <p>Adjunto va el resultado de la consulta <b>{WebUtility.HtmlEncode(consulta)}</b> de <b>{WebUtility.HtmlEncode(empresa)}</b>,
            del {Formato.Fecha(r.Desde)} al {Formato.Fecha(r.Hasta)}: {Cantidad(r.Total)}.</p>
            {(conBoton ? HtmlCorreo.Boton("Abrir Reportes", $"{correo.AppUrl}/reportes/consultas", propia?.Color) : $"<p><a href=\"{correo.AppUrl}/reportes/consultas\">Abrir Reportes</a></p>")}
            """;
        return HtmlCorreo.DeEmpresa(conjunto, consulta, cuerpo, empresa, $"{correo.AppUrl}/assets/correo", propia);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo leer en la base de datos si la consulta programada {Programacion} de {Empresa} la armó FLIT; no se envía en esta corrida")]
    private static partial void FalloOrigen(ILogger logger, Exception ex, Guid programacion, Guid empresa);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo verificar en Identidad al dueño de la consulta programada {Programacion} de {Empresa}")]
    private static partial void FalloDueno(ILogger logger, Exception ex, Guid programacion, Guid empresa);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consulta programada {Programacion} de {Empresa} sin enviar: no se pudo saber si su dueño sigue con permiso; se corta la corrida y las {Vencidas} vencidas se reintentan en la siguiente")]
    private static partial void DuenoDesconocido(ILogger logger, Guid programacion, Guid empresa, int vencidas);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo enviar la consulta programada {Programacion} de la empresa {Empresa}")]
    private static partial void FalloEnvio(ILogger logger, Exception ex, Guid programacion, Guid empresa);

    /// <summary>«1 comparendo», «0 comparendos», «12.345 comparendos».</summary>
    internal static string Cantidad(int total) => total == 1 ? "1 comparendo" : $"{Miles(total)} comparendos";

    /// <summary>Miles con punto, como se escriben en Colombia (12.345), sin depender de la cultura del proceso.</summary>
    internal static string Miles(int n) => n.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.');

    private static string NombreArchivo(string nombre)
    {
        var limpio = new string(nombre.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray()).Trim('-');
        return limpio.Length == 0 ? "consulta" : limpio[..Math.Min(limpio.Length, 60)];
    }

    // ── Excel ─────────────────────────────────────────────────────────────────────────────────

    private static Cell SiNo(bool? v) => v is null ? Cell.Empty : Cell.Of(v.Value ? "Sí" : "No");

    private static Cell Fecha(DateOnly? d) => d is { } dia ? Cell.Of(dia) : Cell.Empty;

    private static Cell Pesos(decimal? v) => v is { } x ? Cell.Of((double)x) : Cell.Empty;

    private static Cell Etiqueta(string campo, string? valor) => Cell.Of(F.EtiquetaDe(campo, valor));

    /// <summary>Columna del Excel por id de <see cref="ComparendoQueryRow"/> (camelCase): encabezado de negocio y la celda, con ETIQUETAS y no valores.</summary>
    internal static readonly IReadOnlyDictionary<string, (string Encabezado, int Ancho, Func<ComparendoQueryRow, Cell> Celda)> Columnas =
        new Dictionary<string, (string, int, Func<ComparendoQueryRow, Cell>)>(StringComparer.Ordinal)
        {
            ["numero"] = ("No. comparendo", 24, f => Cell.Of(f.Numero)),
            ["placa"] = ("Placa", 10, f => Cell.Of(f.Placa)),
            ["nitMonitoreado"] = ("NIT monitoreado", 16, f => Cell.Of(f.NitMonitoreado)),
            ["titular"] = ("Titular", 30, f => Cell.Of(f.Titular)),
            ["codigoInfraccion"] = ("Código de infracción", 12, f => Cell.Of(f.CodigoInfraccion)),
            ["descripcionInfraccion"] = ("Infracción", 40, f => Cell.Of(f.DescripcionInfraccion)),
            ["esFotomulta"] = ("Fotomulta", 10, f => SiNo(f.EsFotomulta)),
            ["tipoVehiculo"] = ("Tipo del vehículo", 16, f => Cell.Of(f.TipoVehiculo)),
            ["servicioVehiculo"] = ("Servicio del vehículo", 16, f => Cell.Of(f.ServicioVehiculo)),
            ["organismoNombre"] = ("Organismo de tránsito", 34, f => Cell.Of(f.OrganismoNombre)),
            ["departamento"] = ("Departamento", 16, f => Cell.Of(f.Departamento)),
            ["municipio"] = ("Municipio", 16, f => Cell.Of(f.Municipio)),
            ["fechaImposicion"] = ("Fecha de imposición", 14, f => Fecha(f.FechaImposicion)),
            ["fechaNotificacion"] = ("Fecha de notificación", 14, f => Fecha(f.FechaNotificacion)),
            ["fechaIngreso"] = ("Fecha de ingreso", 14, f => Fecha(f.FechaIngreso)),
            ["fechaLimiteGestion"] = ("Límite de gestión", 14, f => Fecha(f.FechaLimiteGestion)),
            ["fechaFinDescuento50"] = ("Fin del descuento del 50 %", 14, f => Fecha(f.FechaFinDescuento50)),
            ["fechaFinDescuento25"] = ("Fin del descuento del 25 %", 14, f => Fecha(f.FechaFinDescuento25)),
            ["fechaCaducidad"] = ("Fecha de caducidad", 14, f => Fecha(f.FechaCaducidad)),
            ["fechaPrescripcion"] = ("Fecha de prescripción", 14, f => Fecha(f.FechaPrescripcion)),
            ["valorCapital"] = ("Valor capital", 14, f => Pesos(f.ValorCapital)),
            ["valorAdicional"] = ("Valor adicional", 14, f => Pesos(f.ValorAdicional)),
            ["valorTotal"] = ("Valor total", 14, f => Pesos(f.ValorTotal)),
            ["activo"] = ("Activo", 8, f => SiNo(f.Activo)),
            ["estadoLegal"] = ("Estado legal", 22, f => Etiqueta(F.EstadoLegal, f.EstadoLegal)),
            ["ventanaDescuento"] = ("Ventana de descuento", 28, f => Etiqueta(F.VentanaDescuento, f.VentanaDescuento)),
            ["finDescuentoVigente"] = ("Fin del descuento", 14, f => Fecha(f.FinDescuentoVigente)),
            ["plazoLegal"] = ("Plazo legal", 26, f => Cell.Of(f.PlazoLegal)),
            ["fuente"] = ("Fuente", 11, f => Cell.Of(ExportacionBandeja.Texto(f.Fuente))),
            ["enCobroCoactivo"] = ("Cobro coactivo", 10, f => SiNo(f.EnCobroCoactivo)),
            ["estadoGestion"] = ("Estado de gestión", 26, f => Etiqueta(F.EstadoGestion, f.EstadoGestion)),
            ["gestionado"] = ("Gestionado", 10, f => SiNo(f.Gestionado)),
            ["pagado"] = ("Pagado", 8, f => SiNo(f.Pagado)),
            ["tieneDp"] = ("Tiene DP", 8, f => SiNo(f.TieneDp)),
            ["dpEstado"] = ("Estado DP", 22, f => Etiqueta(F.DpEstado, f.DpEstado)),
            ["dpRadicado"] = ("Radicado", 24, f => Cell.Of(f.DpRadicado)),
            ["dpTipologia"] = ("Tesis", 30, f => Cell.Of(f.DpTipologia)),
            ["dpEnvioAutomatico"] = ("Enviado automáticamente", 12, f => SiNo(f.DpEnvioAutomatico)),
            ["dpFechaRadicacion"] = ("Fecha de radicación", 14, f => Fecha(f.DpFechaRadicacion)),
            ["dpSentido"] = ("Respuesta del organismo", 24, f => Etiqueta(F.DpSentido, f.DpSentido)),
            ["dpFechaRespuesta"] = ("Fecha de respuesta", 14, f => Fecha(f.DpFechaRespuesta)),
            ["estadoNotificacionConductor"] = ("Avisos al conductor", 18, f => Etiqueta(F.NotificacionConductor, f.EstadoNotificacionConductor)),
            ["notificadoFisicamente"] = ("Notificado físicamente", 12, f => SiNo(f.NotificadoFisicamente)),
            ["estadoCambioContraventor"] = ("Cambio de contraventor", 24, f => Etiqueta(F.CambioContraventor, f.EstadoCambioContraventor)),
            ["estadoConsultaContraventor"] = ("Consulta del contraventor", 30, f => Etiqueta(F.ConsultaContraventor, f.EstadoConsultaContraventor)),
            ["pagoTipo"] = ("Tipo de pago", 22, f => Etiqueta(F.PagoTipo, f.PagoTipo)),
            ["pagoValor"] = ("Valor pagado", 14, f => Pesos(f.PagoValor)),
            ["pagoFecha"] = ("Fecha de pago", 14, f => Fecha(f.PagoFecha)),
            ["etapaSimit"] = ("Etapa en SIMIT", 16, f => Cell.Of(f.EtapaSimit is null ? null : F.EtiquetaDe(F.EtapaSimit, f.EtapaSimit))),
            ["ultimoCambio"] = ("Cambio de estado", 34, f => Cell.Of(f.UltimoCambio)),
            ["numeroResolucion"] = ("No. de resolución", 24, f => Cell.Of(f.NumeroResolucion)),
            ["fechaCambioEstado"] = ("Fecha del cambio de estado", 16, f => Fecha(f.FechaCambioEstado)),
        };

    /// <summary>Las columnas de la consulta que sabemos dibujar; las de siempre si no eligió ninguna.</summary>
    internal static List<string> ColumnasDe(QueryDefinition? definicion)
    {
        var ids = (definicion?.Columnas ?? []).Where(Columnas.ContainsKey).Distinct().ToList();
        return ids.Count == 0 ? [.. PorDefecto] : ids;
    }

    /// <summary>Las mismas y en el mismo orden con que abre la pantalla (<c>COMPARENDO_DEFAULT_COLUMNS</c> del frontend).</summary>
    private static readonly string[] PorDefecto =
    [
        "numero", "placa", "codigoInfraccion", "organismoNombre", "fechaImposicion", "valorTotal", "fuente", "ventanaDescuento",
        "finDescuentoVigente", "plazoLegal", "etapaSimit", "estadoGestion", "dpEstado",
    ];

    /// <summary>
    /// Dos hojas: los comparendos (con autofiltro) y las notas: qué se consultó y qué pasó con cada valor pedido. La nota
    /// de cobertura va en su propia hoja para que no quede dentro del autofiltro de los datos.
    /// </summary>
    internal static byte[] Excel(QueryDefinition? definicion, ComparendoQueryResult r)
    {
        var ids = ColumnasDe(definicion);
        var datos = new TabularWorkbookWriter.Sheet("Comparendos",
            ids.Select(id => new TabularWorkbookWriter.Column(Columnas[id].Encabezado, Columnas[id].Ancho)).ToList(),
            r.Filas.Select(f => (IReadOnlyList<Cell>)ids.Select(id => Columnas[id].Celda(f)).ToList()).ToList());

        var notas = new List<IReadOnlyList<Cell>>
        {
            new[] { Cell.Of("Periodo"), Cell.Of($"{Formato.Fecha(r.Desde)} a {Formato.Fecha(r.Hasta)}") },
            new[] { Cell.Of("Comparendos"), Cell.Of(r.Total) },
        };
        notas.AddRange(r.Cobertura.Select(c => (IReadOnlyList<Cell>)
            [Cell.Of($"{((IQueryFieldCatalog)F.Instance).LabelOf(c.Campo)} {c.Valor}"), Cell.Of(c.Resultado == QueryCoverageResult.Encontrado ? "Encontrado" : c.Motivo)]));
        var hojaNotas = new TabularWorkbookWriter.Sheet("Notas", [new("Dato", 32), new("Detalle", 70)], notas);
        return TabularWorkbookWriter.Write([datos, hojaNotas]);
    }
}

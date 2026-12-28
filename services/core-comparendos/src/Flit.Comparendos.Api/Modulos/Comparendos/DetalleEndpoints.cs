using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Comparendos;

/// <summary>
/// Detalle del comparendo (HU #13497, §7.2): encabezado con el semáforo legal y la ventana de descuento, vehículo y
/// compañía con sus fuentes e historial de cambios, contraventor, cambio de contraventor, avisos, DP y pago; el timeline;
/// las observaciones manuales y la inactivación irreversible.
/// </summary>
public static class DetalleEndpoints
{
    public sealed record NuevaObservacion(string Texto);

    public sealed record Inactivacion(string Motivo);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/comparendos/{id:guid}", Detalle).RequirePermiso(Permisos.BandejaVer);
        api.MapGet("/comparendos/{id:guid}/timeline", Linea).RequirePermiso(Permisos.BandejaVer);
        api.MapGet("/comparendos/{id:guid}/cambios", Cambios).RequirePermiso(Permisos.BandejaVer);
        api.MapPost("/comparendos/{id:guid}/observaciones", Observar).RequirePermiso(Permisos.ComparendoObservar);
        api.MapPost("/comparendos/{id:guid}/inactivar", Inactivar).RequirePermiso(Permisos.ComparendoInactivar);
    }

    private static async Task<IResult> Detalle(Guid id, AccesoComparendo acceso, ComparendosDb db, CalendarioService calendario, DerechosPeticion.Cartas.LecturaCartas cartas, Reloj reloj, UsuarioActual usuario, CancellationToken ct)
    {
        var c = await acceso.ParaLeerAsync(id, ct).ConfigureAwait(false);
        var motor = await calendario.MotorAsync(ct).ConfigureAwait(false);
        var s = motor.Evaluar(Plazos.Fechas(c), reloj.Hoy);
        var ot = c.OrganismoTransitoId is { } otId ? await db.OrganismosTransito.AsNoTracking().FirstOrDefaultAsync(o => o.Id == otId, ct).ConfigureAwait(false) : null;
        var nit = c.IdentificacionMonitoreadaId is { } nid ? await db.IdentificacionesMonitoreadas.AsNoTracking().FirstOrDefaultAsync(n => n.Id == nid, ct).ConfigureAwait(false) : null;
        var placa = c.PlacaMonitoreadaId is { } pid ? await db.PlacasMonitoreadas.AsNoTracking().Where(p => p.Id == pid).Select(p => p.Placa).FirstOrDefaultAsync(ct).ConfigureAwait(false) : null;
        var dp = await db.DerechosPeticion.AsNoTracking().FirstOrDefaultAsync(d => d.ComparendoId == id, ct).ConfigureAwait(false);
        var tipologia = dp is null ? null : await db.Tipologias.AsNoTracking().Where(t => t.Id == dp.TipologiaId).Select(t => new { t.Codigo, t.Nombre }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        // DP 2.0: un derecho de petición puede ir en una carta con otros comparendos.
        var carta = dp is null ? null : await cartas.DelComparendoAsync(dp, c, ct).ConfigureAwait(false);
        var pago = await db.Pagos.AsNoTracking().FirstOrDefaultAsync(p => p.ComparendoId == id, ct).ConfigureAwait(false);
        // Frente 4: el siguiente paso sale del mismo cálculo que la bandeja; el correo confirmable, en el servidor.
        var correoConfirmable = dp is not null && (await SiguientePasoServicio.ConConfirmableAsync(db, [id], ct).ConfigureAwait(false)).Contains(id);
        var siguientePaso = SiguientePasoServicio.Calcular(c, s,
            dp is null ? null : new SiguientePasoServicio.DatosDp(dp.Estado, dp.RespuestaOrigen, dp.RespuestaSentido, dp.FechaLimiteRespuestaOt),
            new SiguientePasoServicio.DatosConductor(c.Contraventor is not null, c.Contraventor?.Correo),
            pago?.FechaPago, correoConfirmable, reloj.Hoy);
        var fuentes = await db.ComparendoFuentes.AsNoTracking().Where(f => f.ComparendoId == id).OrderBy(f => f.PrimeraVezEn)
            .Select(f => new { canal = f.Canal.ToString(), f.MunicipioCodigo, f.Presente, f.PrimeraVezEn, f.UltimaVezVistaEn, f.AusenteDesde }).ToListAsync(ct).ConfigureAwait(false);
        // Frente 2: «verificación de pago … información al»: la última consulta completa de alguna de sus claves (o cuando se vio por última vez).
        var verificacionPagoAl = dp is null ? null : await VerificacionPagoAlAsync(db, c, ct).ConfigureAwait(false);
        // Epic #15109: con qué frecuencia se revisa este favorable por confirmar y cuántas consultas lleva a favor.
        var confirmacion = dp is { RespuestaSentido: SentidoRespuestaOt.FavorablePorConfirmar, RespuestaOrigen: OrigenRespuestaOt.AutomaticaDesaparicion, RespuestaRegistradaEn: { } porConfirmarDesde }
            ? await ConfirmacionAsync(db, c, porConfirmarDesde, ct).ConfigureAwait(false)
            : null;
        var historial = await ConsultasSeguimiento.ConductoresAsync(db, id, recientesPrimero: true, ct).ConfigureAwait(false);
        var documentos = await (from d in db.DocumentosSoporte.AsNoTracking()
                                join a in db.Archivos.AsNoTracking() on d.ArchivoId equals a.Id
                                where d.ComparendoId == id
                                orderby d.CreadoEn descending
                                select new { d.Id, tipo = d.Tipo.ToString(), d.Vigente, d.CreadoEn, archivoId = a.Id, nombre = a.NombreOriginal, a.ContentType }).ToListAsync(ct).ConfigureAwait(false);
        // Frente 7: las resoluciones del comparendo (de la empresa del comparendo), la más reciente primero.
        var resoluciones = await db.Resoluciones.AsNoTracking().Where(r => r.TenantId == c.TenantId && r.ComparendoId == id)
            .OrderBy(r => r.FechaResolucion == null).ThenByDescending(r => r.FechaResolucion).ThenBy(r => r.Numero)
            .Select(r => new { numero = r.Numero, fecha = r.FechaResolucion, estado = r.EstadoFuente, origen = r.Origen }).ToListAsync(ct).ConfigureAwait(false);
        var solicitudes = await ConsultasSeguimiento.IntentosAsync(db, id, recientesPrimero: true, ct).ConfigureAwait(false);
        var avisos = await db.AvisosConductor.AsNoTracking().Where(a => a.ComparendoId == id).OrderByDescending(a => a.RegistradoEn)
            .Select(a => new { a.Id, tipo = a.TipoAviso.ToString(), disparo = a.Disparo.ToString(), ventana = a.VentanaAlEnvio.ToString(), a.PorcentajeDescuento, a.CorreoDestino, a.RegistradoEn, a.ComunicacionId })
            .ToListAsync(ct).ConfigureAwait(false);

        return Results.Ok(new
        {
            c.Id,
            c.TenantId,
            c.Numero,
            c.Placa,
            estadoProceso = ConsultaBandeja.EstadoProceso(c, dp?.RespuestaSentido),
            ultimoHito = ConsultaBandeja.UltimoHito(c),
            siguientePaso,
            correoConfirmable,
            situacion = new
            {
                estadoLegal = s.Estado.ToString(),
                diasHabilesRestantes = s.Estado == Domain.Plazos.EstadoLegal.EnTiempo ? s.HabilesRestantesGestion : null,
                proximoAVencer = c.Activo && !c.Pagado && !c.TieneDp && s.ProximoAVencer,
                ventanaDescuento = Plazos.Ventana(s, c).ToString(),
                finDescuentoVigente = s.FinDescuentoVigente,
                diasHabilesDescuento = s.HabilesRestantesDescuento,
            },
            plazos = Plazos.Fechas(c),
            fuente = ConsultaBandeja.FuenteDe(c.TipoIngreso).ToString(),
            tipoIngreso = c.TipoIngreso.ToString(),
            fuentePrincipal = c.FuentePrincipal?.ToString(),
            vehiculo = new { c.Placa, c.TipoVehiculo, c.ServicioVehiculo },
            compania = new
            {
                c.NitConsultado,
                titular = c.NombreInfractor ?? nit?.NombreTitular,
                tipoDocumentoInfractor = c.TipoDocumentoInfractor?.ToString(),
                // Como en los documentos: «811011779-8» aunque la fuente lo traiga con el dígito pegado (B6-2).
                numeroDocumentoInfractor = c.TipoDocumentoInfractor is null or TipoDocumento.NIT
                    ? Flit.Comparendos.Domain.Identificadores.Nit.ConDigito(c.NumeroDocumentoInfractor, nit?.NumeroBase)
                    : c.NumeroDocumentoInfractor,
                nitMonitoreado = nit is null ? null : new { nit.Id, nit.NumeroBase, nit.DigitoVerificacion, nit.NombreTitular },
                placaMonitoreada = placa,
            },
            infraccion = new { codigo = c.CodigoInfraccion, descripcion = c.DescripcionInfraccion, direccion = c.DireccionInfraccion, c.FechaImposicion, c.HoraImposicion, c.FechaNotificacion, esFotomulta = c.EsFotomulta },
            organismo = ot is null ? null : new { ot.Id, ot.Codigo, ot.Nombre, ot.Municipio, ot.Departamento, tieneCorreo = ot.CorreosRadicacion.Count > 0 },
            c.SecretariaTexto,
            valores = new { c.ValorCapital, c.ValorAdicional, c.ValorTotal },
            c.EstadoFuente,
            c.EnCobroCoactivo,
            etapaSimit = c.EtapaSimit?.ToString(),
            listaSimit = c.ListaSimit?.ToString(),
            numeroResolucion = resoluciones.Count > 0 ? resoluciones[0].numero : null,
            resoluciones,
            evidencia = new { c.ArchivoEvidenciaId, c.FotoEvidenciaUrl },
            c.Activo,
            motivoInactivacion = c.MotivoInactivacion?.ToString(),
            c.DetalleInactivacion,
            c.InactivadoEn,
            estadoGestion = c.EstadoGestion.ToString(),
            estadoNotificacionConductor = c.EstadoNotificacionConductor.ToString(),
            estadoCambioContraventor = c.EstadoCambioContraventor.ToString(),
            estadoConsultaContraventor = c.EstadoConsultaContraventor.ToString(),
            // La respuesta cruda de la consulta del conductor es para soporte de FLIT: la gestora no la recibe.
            errorConsultaContraventor = usuario.EsSuperAdmin ? c.ErrorConsultaContraventor : null,
            c.NotificadoFisicamente,
            c.Pagado,
            c.TieneDp,
            c.Gestionado,
            contraventor = c.Contraventor is { } k ? new
            {
                tipoDocumento = k.TipoDocumento?.ToString(), k.NumeroDocumento, documentoPendiente = k.NumeroDocumento is null, k.Nombres, k.Correo, k.Telefono, k.Direccion, k.Ciudad, k.Sucursal, k.TipoContrato,
                origen = k.Origen.ToString(), k.CreadoEn,
            } : null,
            historialContraventor = historial,
            documentos,
            solicitudesCambio = solicitudes,
            avisos,
            dp = dp is null ? null : new
            {
                dp.Id,
                dp.Radicado,
                tipologia,
                estado = dp.Estado.ToString(),
                dp.FechaRadicacion,
                dp.FechaLimiteRespuestaOt,
                dp.CorreosDestino,
                dp.DocumentoArchivoId,
                dp.ComunicacionId,
                dp.ValorAlRadicar,
                carta,
                puedeRegistrarRespuesta = DerechosPeticion.ServicioDp.PuedeRegistrarRespuesta(dp),
                // HU #15207: solo el estado; el permiso comparendos.dp.anular lo mira la pantalla.
                puedeAnularRespuesta = DerechosPeticion.ServicioDp.PuedeAnularRespuesta(dp),
                puedeAnularConfirmacion = DerechosPeticion.ServicioDp.PuedeAnularConfirmacion(dp),
                verificacionPagoAl,
                confirmacion,
                respuesta = dp.RespuestaSentido is null ? null : new
                {
                    sentido = dp.RespuestaSentido.ToString(), origen = dp.RespuestaOrigen?.ToString(), dp.RespuestaRadicadoOt, dp.RespuestaFecha, dp.RespuestaArchivoId, dp.RespuestaRegistradaEn,
                    dp.ConfirmadaEn, dp.ConfirmacionMotivo, confirmadaPorSistema = dp.ConfirmadaEn is not null && dp.ConfirmadaPor is null,
                },
            },
            pago = pago is null ? null : new { tipo = pago.TipoPago.ToString(), pago.ValorPagado, pago.FechaPago, pago.ComprobanteArchivoId, origen = pago.Origen.ToString(), pago.RegistradoEn, pago.RegistradoPorNombre },
            fuentes,
            c.CreadoEn,
            c.UltimoEventoEn,
        });
    }

    /// <summary>Lo que se muestra de la confirmación: la clave más adelantada y la agenda de su canal (sin proveedor).</summary>
    private static async Task<object> ConfirmacionAsync(ComparendosDb db, Comparendo c, DateTimeOffset desde, CancellationToken ct)
    {
        // HU #15206: si alguna fuente todavía lo trae, no se está acercando a confirmarse (el confirmador tampoco lo haría).
        var sigueApareciendo = await db.ComparendoFuentes.AsNoTracking()
            .AnyAsync(f => f.ComparendoId == c.Id && f.TenantId == c.TenantId && f.Presente, ct).ConfigureAwait(false);
        var evidencia = sigueApareciendo ? []
            : await DerechosPeticion.ConfirmacionDp.ConsultasQueCuentanAsync(db, c.Id, c.TenantId, desde, ct).ConfigureAwait(false);
        var mejor = evidencia.OrderByDescending(e => e.Cantidad).ThenBy(e => e.Canal).FirstOrDefault();
        var canal = mejor?.Canal ?? await db.ComparendoFuentes.AsNoTracking().Where(f => f.ComparendoId == c.Id && f.TenantId == c.TenantId)
            .OrderBy(f => f.PrimeraVezEn).Select(f => (CanalIngesta?)f.Canal).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var configurado = canal is null ? null : await db.ConfiguracionConsultaCanales.AsNoTracking()
            .FirstOrDefaultAsync(k => k.TenantId == c.TenantId && k.Canal == canal && k.Encendido
                && db.ConfiguracionesConsultas.Any(g => g.TenantId == c.TenantId && g.Estado == EstadoConfiguracionConsultas.Activa), ct).ConfigureAwait(false);
        return new
        {
            frecuencia = configurado?.Agenda().Describir(),
            consultas = Math.Min(mejor?.Cantidad ?? 0, DerechosPeticion.ConfirmacionDp.ConsultasMinimas),
            necesarias = DerechosPeticion.ConfirmacionDp.ConsultasMinimas,
            // Las mismas guardas del confirmador: con esto puesto no se confirma por más consultas que sume.
            detenida = DerechosPeticion.RespuestaAutomaticaDp.EnCobroCoactivo(c) || DerechosPeticion.RespuestaAutomaticaDp.HayPagoEnCurso(c),
            sigueApareciendo,
        };
    }

    private static async Task<IResult> Linea(Guid id, string? tipo, AccesoComparendo acceso, ComparendosDb db, CancellationToken ct)
    {
        await acceso.ParaLeerAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(await ConsultasSeguimiento.EventosAsync(db, id, tipo, recientesPrimero: true, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> Cambios(Guid id, AccesoComparendo acceso, ComparendosDb db, CancellationToken ct)
    {
        await acceso.ParaLeerAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(await ConsultasSeguimiento.CambiosAsync(db, id, recientesPrimero: true, ConsultasSeguimiento.TopeCambios, ct).ConfigureAwait(false));
    }

    /// <summary>Observación manual: un hito más del timeline, que no se edita ni se borra (RN-188).</summary>
    private static async Task<IResult> Observar(Guid id, NuevaObservacion pedido, AccesoComparendo acceso, Timeline timeline, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var texto = pedido.Texto?.Trim() ?? string.Empty;
        if (texto.Length is 0 or > 2000)
            throw new ReglaException("OBSERVACION_INVALIDA", "La observación debe tener entre 1 y 2.000 caracteres.");
        var c = await acceso.ParaOperarAsync(id, ct).ConfigureAwait(false);
        var evento = timeline.Agregar(c, TipoEventoTimeline.NotaManual, texto, Actor.De(usuario));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { evento.Id, evento.OcurridoEn });
    }

    /// <summary>
    /// Inactivación manual, irreversible (MOD06 RN-05): pide motivo; la doble confirmación la hace la pantalla. Un
    /// comparendo ya inactivo por desaparición también se puede inactivar para que no se reactive solo (S-28).
    /// </summary>
    private static async Task<IResult> Inactivar(Guid id, Inactivacion pedido, AccesoComparendo acceso, Timeline timeline, UsuarioActual usuario, ComparendosDb db, Reloj reloj, CancellationToken ct)
    {
        var motivo = pedido.Motivo?.Trim() ?? string.Empty;
        if (motivo.Length is < 5 or > 1000)
            throw new ReglaException("MOTIVO_REQUERIDO", "Escribe el motivo de la inactivación (al menos 5 caracteres).");
        var c = await acceso.ParaOperarAsync(id, ct).ConfigureAwait(false);
        if (c.MotivoInactivacion == MotivoInactivacion.InactivadoOperador)
            throw ReglaException.Conflicto("YA_INACTIVO", "El comparendo ya fue inactivado por un usuario.");

        var ahora = reloj.Ahora;
        c.Activo = false;
        c.MotivoInactivacion = MotivoInactivacion.InactivadoOperador;
        c.DetalleInactivacion = motivo;
        c.InactivadoEn = ahora;
        c.InactivadoPor = usuario.Id;
        await db.PortalEnlaces.Where(p => p.ComparendoId == c.Id && p.RevocadoEn == null)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.RevocadoEn, ahora).SetProperty(p => p.MotivoRevocacion, "COMPARENDO_INACTIVO"), ct).ConfigureAwait(false);
        timeline.Agregar(c, TipoEventoTimeline.InactivadoOperador, $"Inactivado por un usuario: {motivo}", Actor.De(usuario));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>Frente 2: cuándo fue la última consulta exitosa de alguna de las claves que traían el comparendo.</summary>
    private static async Task<DateTimeOffset?> VerificacionPagoAlAsync(ComparendosDb db, Persistence.Modelo.Comparendo c, CancellationToken ct)
    {
        var claves = await db.ComparendoFuentes.AsNoTracking().Where(f => f.ComparendoId == c.Id)
            .Select(f => new { f.Canal, f.IdentificacionMonitoreadaId, f.PlacaMonitoreadaId, f.MunicipioCodigo, f.UltimaVezVistaEn, f.RevisionProveedor }).ToListAsync(ct).ConfigureAwait(false);
        DateTimeOffset? ultima = claves.Count == 0 ? null : claves.Max(f => f.UltimaVezVistaEn);
        foreach (var f in claves)
        {
            var fin = await db.LogMigracion.AsNoTracking()
                .Where(l => l.TenantId == c.TenantId && l.Canal == f.Canal && l.IdentificacionMonitoreadaId == f.IdentificacionMonitoreadaId
                    && l.PlacaMonitoreadaId == f.PlacaMonitoreadaId && l.MunicipioCodigo == f.MunicipioCodigo
                    && l.Resultado == ResultadoCiclo.Exitoso && !l.ConsultaDeReferenciaProveedor && l.CoberturaProveedor != CoberturaCambioProveedor.Pendiente
                    && !l.DesaparicionMasivaPendiente
                    && (l.RevisionProveedor == null || l.CoberturaProveedor != null)
                    && (l.CoberturaProveedor != CoberturaCambioProveedor.SoloRevisionActual || l.RevisionProveedor == f.RevisionProveedor))
                .MaxAsync(l => (DateTimeOffset?)l.InicioEn, ct).ConfigureAwait(false);
            if (fin is { } v && (ultima is null || v > ultima))
                ultima = v;
        }

        return ultima;
    }
}

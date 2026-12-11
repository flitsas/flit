using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Plataforma;

namespace Flit.Diagnostico.Api.Modulos.Tablero;

/// <summary>
/// Tablero del lote (HU #13743, F04-H1, plan §6.1 fila 04, MOD04), todo con <c>diagnostico.diagnosticos.ver</c> y la
/// visibilidad de <see cref="AccesoLote"/> (otra compañía o lote ajeno con PROPIOS: 404):
/// <list type="bullet">
/// <item><c>GET /diagnosticos/{id}/grilla?desde={version}</c>: grilla incremental (<see cref="ConsultaGrilla"/>); sin
/// <c>desde</c> es 0 (todo); negativo, 400 <c>DESDE_INVALIDO</c>.</item>
/// <item><c>POST /diagnosticos/{id}/cerrar-panel</c>: EN_PROCESO con ERROR → INCOMPLETO (<see cref="CierrePanel"/>); si no
/// procede, 409.</item>
/// <item><c>GET /diagnosticos/{id}/historial</c>: transiciones del lote (<see cref="HistorialLote"/>); el llenado manual se
/// presenta como <c>AUTO</c> y sin usuario (HU #13798, Q5).</item>
/// <item><c>GET /diagnosticos/{id}/vehiculos/{vid}/consultas/{fuente}</c>: detalle normalizado de una celda con los documentos
/// de persona enmascarados (<see cref="DetalleCelda"/>, HU #13798).</item>
/// <item><c>GET /diagnosticos/{id}/avance</c>: avance de celdas del lote con una consulta agregada por estado
/// (<see cref="AvanceCeldas"/>, HU #14805); sondeo en vivo, sin caché. El estimado solo con <c>?estimado=true</c>.</item>
/// </list>
/// Ningún endpoint edita el estado a mano: COMPLETADO lo pone el procesador (<see cref="RecalculadorEstado"/>).
/// </summary>
internal static class EndpointsTablero
{
    public const string RutaGrilla = DiagnosticosEndpoints.Ruta + "/{id:guid}/grilla";
    public const string RutaCierrePanel = DiagnosticosEndpoints.Ruta + "/{id:guid}/cerrar-panel";
    public const string RutaHistorial = DiagnosticosEndpoints.Ruta + "/{id:guid}/historial";
    public const string RutaAvance = DiagnosticosEndpoints.Ruta + "/{id:guid}/avance";
    public const string RutaDetalleCelda = DiagnosticosEndpoints.Ruta + "/{id:guid}/vehiculos/{vid:guid}/consultas/{fuente}";

    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet(RutaGrilla, Grilla).RequirePermiso(Permisos.DiagnosticosVer).WithName("ObtenerGrillaDiagnostico");
        api.MapPost(RutaCierrePanel, Cerrar).RequirePermiso(Permisos.DiagnosticosVer).WithName("CerrarPanelDiagnostico");
        api.MapGet(RutaHistorial, Historial).RequirePermiso(Permisos.DiagnosticosVer).WithName("ObtenerHistorialDiagnostico");
        // HU #14563 M2: el detalle trae respuesta_proveedor, respuesta_fuente y personas; no se guarda en caché.
        api.MapGet(RutaDetalleCelda, Detalle).RequirePermiso(Permisos.DiagnosticosVer).SinCacheEnRespuesta().WithName("ObtenerDetalleCelda");
        // Feature B (Oleada 5): PDF de la «Auditoría de consulta» de la celda (compañía): el mismo permiso que el detalle y, como las demás
        // descargas, además reportes.descargar + DescargaSegura (decisión de S0). Sin respuesta de la fuente ni personas (JULES).
        api.MapGet(RutaDetalleCelda + "/auditoria/pdf", (Guid id, Guid vid, string fuente, DetalleCelda detalle,
                    Reportes.Tracking.IDocumentoPdfGenerador generador, ILoggerFactory loggers, CancellationToken ct) =>
                Reportes.Tracking.DocumentoPdfRespuestas.EjecutarAsync(async () =>
                    {
                        var a = await detalle.AuditoriaAsync(id, vid, fuente, ct).ConfigureAwait(false);
                        if (a.Auditoria is { } aud && aud.IntentosDetalle.Count > Reportes.Tracking.DocumentoPdfRespuestas.TopeFilas)
                            throw new Reportes.Tracking.DocumentoPdfDemasiadoGrandeException();
                        return (Reportes.Tracking.AuditoriaConsultaPdfMapper.Mapear(a.Fuente, a.RotuloIdentificador, a.Identificador, a.Estado, a.MotivoNa, a.DatoObtenidoEn, a.Reutilizada, a.Auditoria),
                            Reportes.Tracking.AuditoriaConsultaPdfMapper.NombreArchivo(a.Fuente, vid));
                    },
                    generador, Reportes.Tracking.DocumentoPdfMensajes.AuditoriaFallo, Reportes.Tracking.DocumentoPdfMensajes.AuditoriaFuera,
                    loggers.CreateLogger("AuditoriaConsultaPdf"), ct))
            .RequirePermiso(Permisos.DiagnosticosVer)
            .RequirePermiso(Permisos.ReportesDescargar)
            .DescargaSegura()
            .WithName("DescargarAuditoriaConsultaPdf");
        // HU #14805: sondeo en vivo del avance de celdas; no se guarda en caché.
        api.MapGet(RutaAvance, Avance).RequirePermiso(Permisos.DiagnosticosVer).SinCacheEnRespuesta().WithName("ObtenerAvanceDiagnostico");
    }

    public static IServiceCollection AddTablero(this IServiceCollection services)
    {
        services.AddScoped<ConsultaGrilla>();
        services.AddScoped<CierrePanel>();
        services.AddScoped<HistorialLote>();
        services.AddScoped<DetalleCelda>();
        services.AddScoped<AvanceCeldas>();
        return services;
    }

    private static async Task<IResult> Grilla(
        Guid id, long? desde, ConsultaGrilla consulta, Persistence.DiagnosticoDb db,
        Microsoft.Extensions.Options.IOptions<Derivacion.OpcionesDerivacion> derivacion, CancellationToken ct) =>
        Results.Ok(await Derivacion.DerivacionEndpoints.CompletarGrillaAsync(
            await consulta.ObtenerAsync(id, desde ?? 0, ct).ConfigureAwait(false), db, derivacion.Value, ct).ConfigureAwait(false));

    private static async Task<IResult> Cerrar(Guid id, CierrePanel cierre, CancellationToken ct) =>
        Results.Ok(await cierre.CerrarAsync(id, ct).ConfigureAwait(false));

    private static async Task<IResult> Historial(Guid id, HistorialLote historial, CancellationToken ct) =>
        Results.Ok(await historial.ObtenerAsync(id, ct).ConfigureAwait(false));

    private static async Task<IResult> Avance(Guid id, bool? estimado, AvanceCeldas avance, CancellationToken ct) =>
        Results.Ok(await avance.ObtenerAsync(id, estimado == true, ct).ConfigureAwait(false));

    private static async Task<IResult> Detalle(Guid id, Guid vid, string fuente, DetalleCelda detalle, CancellationToken ct) =>
        Results.Ok(await detalle.ObtenerAsync(id, vid, fuente, ct).ConfigureAwait(false));
}

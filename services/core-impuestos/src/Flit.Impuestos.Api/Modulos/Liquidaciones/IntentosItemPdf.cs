using Flit.Impuestos.Api.Infraestructura.Pdf;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>
/// Feature B (Oleada 4) — PDF del historial de intentos de una placa (pantalla <c>DetalleItem</c>, «Historial de intentos»).
/// <para>
/// MISMO permiso (<c>impuestos.liquidaciones.ver</c>), la MISMA regla de <c>?empresa</c> con la lectura del Super Admin auditada
/// (<see cref="LiquidacionesEndpoints.EmpresaDeLecturaAsync"/>) y la MISMA lectura que el detalle
/// (<see cref="ConsultaLiquidaciones.ItemDetalleAsync"/>, que exige que el ítem sea de esa liquidación y de esa empresa).
/// </para>
/// <para>
/// LISTA BLANCA: el estado por <c>ESTADOS_ITEM</c> del front; el mensaje SOLO por el código de error (<c>MENSAJES_ERROR</c>, reescrito
/// sin hablar de la tecnología), nunca el <c>errorMensaje</c> crudo: con código desconocido →
/// <see cref="DocumentoPdfTexto.MotivoNoMostrable"/>. NUNCA el propietario (nombre y documento), el resultado de la consulta ni el
/// código crudo. Quien relanzó: si es un correo, enmascarado.
/// </para>
/// </summary>
internal static class IntentosItemPdf
{
    public const string Ruta = "/{id:guid}/items/{itemId:guid}/intentos/pdf";

    internal static readonly IReadOnlyDictionary<string, string> Estado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["PENDIENTE"] = "Pendiente",
        ["CONSULTANDO_RUNT"] = "Consultando RUNT",
        ["REINTENTO_PROGRAMADO"] = "Reintento programado",
        ["ENVIANDO"] = "Enviando",
        ["ENVIADO"] = "Esperando resultado",
        ["INCIERTO"] = "Incierto",
        ["INCIERTO_REQUIERE_DECISION"] = "Incierto — requiere decisión",
        ["DATOS_INCOMPLETOS"] = "Datos incompletos",
        ["DEPARTAMENTO_NO_HABILITADO"] = "Departamento no habilitado",
        ["EXITOSO"] = "Exitosa",
        ["ERROR"] = "Con error",
        ["SIN_RESULTADO_LOTE_CERRADO"] = "Sin resultado (lote cerrado)",
        ["NO_APLICA"] = "No aplica (servicio público)",
        ["OMITIDA"] = "Ya liquidada hoy",
    };

    private const string MasTarde = "Puedes relanzar la placa más tarde.";

    /// <summary>
    /// <c>MENSAJES_ERROR</c> del front por código. <c>source_inactive</c> se reescribe (el front nombra al proveedor); el resto es el
    /// mismo texto.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, Func<string?, string>> Mensaje = new Dictionary<string, Func<string?, string>>(StringComparer.Ordinal)
    {
        ["invalid_params"] = _ => "Los datos enviados para esta placa no son válidos. Revísalos y crea una nueva liquidación.",
        ["owner_validation_failed"] = _ => "Los datos del propietario no coinciden con los del portal del departamento. Revísalos y crea una nueva liquidación.",
        ["vehicle_data_required"] = _ => "El portal del departamento pide datos del vehículo que no tenemos. Complétalos y crea una nueva liquidación.",
        ["portal_rejected"] = _ => "El portal del departamento rechazó la consulta de esta placa.",
        ["captcha_blocked"] = _ => "El portal del departamento bloqueó el ingreso. Relánzala en unos minutos.",
        ["auth_failed"] = _ => $"No se pudo ingresar al portal del departamento. {MasTarde}",
        ["rate_limited"] = _ => "El portal del departamento recibió demasiadas consultas. Relánzala en unos minutos.",
        ["timeout"] = _ => "El portal del departamento tardó demasiado en responder. Puedes relanzar la placa.",
        ["http_status"] = _ => FraseErrorPlaca.PortalFallo,
        ["proxy_failed"] = _ => $"No se pudo conectar con el portal del departamento. {MasTarde}",
        ["source_inactive"] = d => $"La consulta está deshabilitada temporalmente para {(d is null ? "este departamento" : $"el departamento de {d}")}. {MasTarde}",
        ["adapter_unavailable"] = _ => $"La consulta para este departamento no está disponible por ahora. {MasTarde}",
        ["parse_error"] = _ => FraseErrorPlaca.PortalCambio,
        ["unexpected"] = _ => "Ocurrió una falla inesperada al liquidar esta placa. Puedes relanzarla.",
        ["worker_lost"] = _ => "La consulta se interrumpió antes de terminar. Puedes relanzar la placa.",
        ["servicio_publico"] = _ => "El RUNT reporta el vehículo como de servicio público. Los vehículos de servicio público no pagan impuesto vehicular.",
    };

    /// <summary>Placa no inscrita (<c>esPlacaNoInscrita</c> del front): texto fijo, sin copiar el mensaje del portal.</summary>
    internal const string PlacaNoInscrita = "La placa no se encuentra inscrita en el portal del departamento o no tiene vigencias pendientes.";

    public static void Map(RouteGroupBuilder liquidaciones) =>
        liquidaciones.MapGet(Ruta, DescargarAsync).RequirePermiso(Permisos.LiquidacionesVer).DescargaSegura().WithName("DescargarIntentosItemPdf");

    private static Task<IResult> DescargarAsync(
        Guid id, Guid itemId, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        AuditoriaLecturaBackoffice auditoria, ConsultaLiquidaciones consulta, IDocumentoPdfGenerador generador, ILoggerFactory loggers,
        CancellationToken ct) =>
        DocumentoPdfRespuestas.EjecutarAsync(
            async () =>
            {
                var (empresa, referencia) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(
                    http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
                var detalle = await consulta.ItemDetalleAsync(empresa, id, itemId, referencia, ct).ConfigureAwait(false);
                if (detalle.Intentos.Count > DocumentoPdfRespuestas.TopeFilas)
                    throw new DocumentoPdfDemasiadoGrandeException();
                return (Mapear(detalle), NombreArchivo(id, itemId));
            },
            generador, DocumentoPdfMensajes.IntentosFallo, DocumentoPdfMensajes.IntentosFuera, loggers.CreateLogger("IntentosItemPdf"), ct);

    /// <summary>Sin la placa (JULES): los ids cortos de la liquidación y del ítem (dos placas del mismo lote no chocan).</summary>
    public static string NombreArchivo(Guid liquidacion, Guid item) =>
        $"historial-intentos-{DocumentoPdfRespuestas.Corto(liquidacion)}-{DocumentoPdfRespuestas.Corto(item)}";

    public static DocumentoPdf Mapear(ItemDetalleDto d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var departamento = DocumentoPdfTexto.Presente(d.Departamento?.Nombre);
        var ficha = new List<CampoFicha>();
        DocumentoPdfTexto.Campo(ficha, "Placa", d.Placa);
        DocumentoPdfTexto.Campo(ficha, "Estado actual", DocumentoPdfTexto.DeListaBlanca(Estado, d.Estado) ?? "Sin clasificar");
        DocumentoPdfTexto.Campo(ficha, "Intento en curso", d.NumeroIntento.ToString(System.Globalization.CultureInfo.InvariantCulture));
        DocumentoPdfTexto.Campo(ficha, "Liquidación", DocumentoPdfRespuestas.Corto(d.LiquidacionId));
        DocumentoPdfTexto.Campo(ficha, "Departamento", departamento);
        DocumentoPdfTexto.Campo(ficha, "Total a pagar", DocumentoPdfRespuestas.Pesos(d.TotalAPagar) ?? "Sin dato");
        DocumentoPdfTexto.Campo(ficha, "Compañía", DocumentoPdfTexto.SinCifrasLargas(d.Empresa.Nombre), 3);

        // La pantalla lista los intentos cerrados del más reciente al más antiguo; la línea de tiempo va del más antiguo al más reciente.
        var tarjetas = d.Intentos.OrderBy(i => i.Numero).Select(i => Tarjeta(i, departamento)).ToList();
        return new DocumentoPdf("Impuestos vehiculares", "Historial de intentos de la placa", $"Placa {d.Placa}", ficha,
        [
            new SeccionLinea("Intentos", tarjetas, "Esta placa no tiene intentos anteriores: el intento en curso es el primero.",
                "El intento en curso se muestra en «Estado actual»."),
        ]);
    }

    internal static TarjetaPdf Tarjeta(IntentoItemDto i, string? departamento)
    {
        var estado = DocumentoPdfTexto.DeListaBlanca(Estado, i.Estado);
        var campos = new List<CampoTarjeta>();
        DocumentoPdfTexto.Campo(campos, "Fecha", FechaColombia.FechaHora(i.RegistradoEn));
        DocumentoPdfTexto.Campo(campos, "Estado", estado ?? "Sin clasificar");
        DocumentoPdfTexto.Campo(campos, "Mensaje", MensajeDe(i.Estado, i.ErrorCodigo, i.ErrorMensaje, departamento, i.ErrorDetalle, i.ErrorHttpStatus));
        DocumentoPdfTexto.Campo(campos, "Total a pagar", DocumentoPdfRespuestas.Pesos(i.TotalAPagar));
        DocumentoPdfTexto.Campo(campos, "Relanzó", Relanzador(i.RelanzadoPor));
        var alerta = i.Estado is "ERROR" or "INCIERTO" or "INCIERTO_REQUIERE_DECISION" or "DATOS_INCOMPLETOS";
        return new TarjetaPdf($"Intento {i.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture)}", campos, estado, alerta,
            alerta ? "#bd3a00" : i.Estado == "EXITOSO" ? "#1f8a4c" : "#557eff");
    }

    /// <summary>
    /// El mensaje del intento: sin código ni mensaje → nada; placa no inscrita → texto fijo; código conocido → su texto; código
    /// desconocido o solo un mensaje → <see cref="DocumentoPdfTexto.MotivoNoMostrable"/> (existe, pero no se imprime crudo).
    /// </summary>
    internal static string? MensajeDe(string estado, string? codigo, string? mensaje, string? departamento, string? detalle = null, int? httpStatus = null)
    {
        var c = DocumentoPdfTexto.Presente(codigo);
        var m = DocumentoPdfTexto.Presente(mensaje);
        var d = DocumentoPdfTexto.Presente(detalle);
        if (c is null && m is null && d is null)
            return null;
        if (estado == "ERROR" && ClasificacionErrores.EsPlacaNoInscrita(c, m, d))
            return PlacaNoInscrita;
        if (estado == "ERROR" && (c is "http_status" or "parse_error" || httpStatus is 400 or >= 500 and <= 599))
            return FraseErrorPlaca.De(c, httpStatus, d, m, departamento);
        return c is not null && Mensaje.TryGetValue(c, out var texto) ? texto(departamento) : DocumentoPdfTexto.MotivoNoMostrable;
    }

    /// <summary>Quien relanzó: un correo, enmascarado; un nombre, saneado y sin cifras largas.</summary>
    internal static string? Relanzador(string? relanzadoPor)
    {
        if (DocumentoPdfTexto.Presente(relanzadoPor) is not { } r)
            return null;
        if (r.Contains('@', StringComparison.Ordinal))
            return Privacidad.Correo(r);
        return DocumentoPdfTexto.SinCifrasLargas(PdfSaneo.Limpio(Privacidad.EnTexto(r)));
    }
}

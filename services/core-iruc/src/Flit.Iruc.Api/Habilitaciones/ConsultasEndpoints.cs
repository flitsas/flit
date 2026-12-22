using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Lo que usa el cliente de IRUC, bajo <c>/api/v1/iruc</c> (política <see cref="PoliticaUsuarioIruc"/>; todo limitado a la
/// compañía del token): <c>POST consultas/{servicio}</c> (HU #14856: 200, 409 sin cupo o sin credencial, 404 no habilitado, 502
/// si el proveedor falla sin descontar), <c>GET consultas/historial</c> (HUs #14857/#14858: fecha, servicio, resultado) y
/// <c>GET reportes</c> (HUs #14860/#14861: el Super Admin ve todas las compañías; los demás solo la suya, 403 si piden otra).
/// </summary>
internal static class ConsultasEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var grupo = app.MapGroup(HabilitacionesEndpoints.Prefijo).RequireAuthorization(PoliticaUsuarioIruc.Nombre);
        grupo.MapPost("/consultas/{servicio}", async (string servicio, Dictionary<string, JsonElement>? cuerpo, HttpContext http, ConsultaServicioHandler h, CancellationToken ct) =>
            ResponderConsulta(await h.EjecutarAsync(Alcance.De(http.User), servicio, SolicitudDesde(cuerpo), ct).ConfigureAwait(false)))
            .WithName("ConsultarServicioIruc");

        // Épica #14780 — consulta por API. Solo la fachada de core-api llama aquí, con su token de servicio (ver
        // PoliticaConsumoExternoIruc). El origen lo fija el servidor: "api". Quien consume queda como "api:<cliente>".
        var externa = app.MapGroup(HabilitacionesEndpoints.Prefijo).RequireAuthorization(PoliticaConsumoExternoIruc.Nombre);
        externa.MapPost("/consultas/externa/{servicio}", async (string servicio, Dictionary<string, JsonElement>? cuerpo, HttpContext http, ConsultaServicioHandler h, CancellationToken ct) =>
        {
            var compania = Guid.TryParse(http.Request.Headers[PoliticaConsumoExternoIruc.HeaderCompania].ToString(), out var t) && t != Guid.Empty ? t : (Guid?)null;
            var consumidor = http.Request.Headers[PoliticaConsumoExternoIruc.HeaderConsumidor].ToString().Trim();
            if (compania is null || consumidor.Length == 0)
                return Results.BadRequest(new { codigo = "cliente_sin_compania", mensaje = "Falta la compañía o el cliente que consulta." });

            // Consulta de prueba de FLIT por API: core-api la marca solo para clientes de prueba de compañías FLIT. Mismo modo
            // prueba que la consulta web del Super Admin: sin habilitación, sin cupo, sin cobro y sin historial.
            if (string.Equals(http.Request.Headers["x-flit-modo-prueba"].ToString(), "true", StringComparison.OrdinalIgnoreCase))
                return ResponderConsulta(await h.EjecutarPruebaExternaAsync(compania.Value, consumidor, servicio, SolicitudDesde(cuerpo), ct).ConfigureAwait(false));

            var quien = new Alcance(false, compania, "api:" + consumidor) { NombreVisible = consumidor };
            var solicitud = SolicitudDesde(cuerpo, "api");
            return ResponderConsulta(await h.EjecutarAsync(quien, servicio, solicitud, ct).ConfigureAwait(false));
        }).WithName("ConsultarServicioIrucExterna");

        // HU #15160 — PDF del resumen que la pantalla ya muestra. No consulta al proveedor, no descuenta cupo, no escribe en
        // IrucDb ni en disco, y no registra el contenido en logs (Habeas Data). Tope de cuerpo: 256 KB.
        grupo.MapPost("/consultas/resumen-pdf", (ResumenPdfSolicitud? cuerpo) =>
        {
            var error = ResumenPdfGenerador.Validar(cuerpo);
            if (error is not null)
                return Results.BadRequest(new { codigo = "resumen_invalido", mensaje = error });
            return Results.File(ResumenPdfGenerador.Generar(cuerpo!), "application/pdf");
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(ResumenPdfGenerador.MaxBytesCuerpo))
          .WithName("ResumenPdfConsultaIruc");

        grupo.MapGet("/consultas/historial", async (HttpContext http, HistorialHandler h, Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta,
            string? servicio, string? resultado, int? pagina, int? tamano, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ListarAsync(Alcance.De(http.User), tenantId, desde, hasta, servicio, resultado, pagina ?? 1, tamano ?? 20, ct).ConfigureAwait(false)))
            .WithName("HistorialConsultasIruc");

        grupo.MapGet("/consultas/historial/{id:guid}", async (Guid id, HttpContext http, HistorialHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.DetalleAsync(Alcance.De(http.User), id, ct).ConfigureAwait(false)))
            .WithName("DetalleConsultaIruc");

        grupo.MapGet("/reportes", async (HttpContext http, ReportesHandler h, Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ResumenAsync(Alcance.De(http.User), tenantId, desde, hasta, ct).ConfigureAwait(false)))
            .WithName("ReporteConsumoIruc");

        // Consumo por semana para la gráfica del Inicio: solo quien ve dinero (403 con motivo para los demás).
        grupo.MapGet("/reportes/serie-semanal", async (HttpContext http, ReportesHandler h, Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct) =>
            ResultadoConMensaje(await h.SerieSemanalAsync(Alcance.De(http.User), tenantId, desde, hasta, ct).ConfigureAwait(false)))
            .WithName("SerieSemanalIruc");

        // Solo Super Admin (403 con motivo para los demás): recargas recientes de todas las compañías y envíos programados fallidos.
        grupo.MapGet("/recargas/recientes", async (HttpContext http, RecargasRecientesHandler h, Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct) =>
            ResultadoConMensaje(await h.ListarAsync(Alcance.De(http.User), tenantId, desde, hasta, ct).ConfigureAwait(false)))
            .WithName("RecargasRecientesIruc");
        grupo.MapGet("/reportes/programaciones-fallidas", async (HttpContext http, ReportesHandler h, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct) =>
            ResultadoConMensaje(await h.ProgramacionesFallidasAsync(Alcance.De(http.User), desde, hasta, ct).ConfigureAwait(false)))
            .WithName("ProgramacionesFallidasIruc");

        // Fallos y su motivo, sin dinero: cualquier usuario de la compañía. Proveedor y latencia, solo Super Admin.
        grupo.MapGet("/reportes/fallos", async (HttpContext http, ReportesHandler h, Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct) =>
            ResultadoConMensaje(await h.FallosAsync(Alcance.De(http.User), tenantId, desde, hasta, ct).ConfigureAwait(false)))
            .WithName("ReporteFallosIruc");

        // Solo quien ve dinero (Super Admin o administrador de la compañía): 403 con el motivo en lenguaje normal para los demás.
        grupo.MapGet("/reportes/por-usuario", async (HttpContext http, ReportesHandler h, Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct) =>
            ResultadoConMensaje(await h.PorUsuarioAsync(Alcance.De(http.User), tenantId, desde, hasta, ct).ConfigureAwait(false)))
            .WithName("ReportePorUsuarioIruc");

        grupo.MapPost("/reportes/consulta-personalizada", async (SolicitudConsultaPersonalizada solicitud, HttpContext http, ConsultaPersonalizadaHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.EjecutarAsync(Alcance.De(http.User), solicitud, ct).ConfigureAwait(false)))
            .WithName("ConsultaPersonalizadaIruc");

        // Opciones de los desplegables de filtro: usuarios solo para quien ve dinero, proveedores solo para el Super Admin.
        grupo.MapGet("/reportes/consulta-personalizada/opciones", async (HttpContext http, ConsultaPersonalizadaHandler h, Guid? tenantId, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.OpcionesAsync(Alcance.De(http.User), tenantId, ct).ConfigureAwait(false)))
            .WithName("OpcionesConsultaPersonalizadaIruc");

        MapMisConsultas(grupo);
    }

    /// <summary>Como <see cref="PreciosEndpoints.Resultado{T}"/>, pero el 403 lleva el mensaje del motivo (para mostrarlo tal cual).</summary>
    internal static IResult ResultadoConMensaje<T>(ResultadoOperacion<T> r) =>
        r.Estado == EstadoOperacion.Prohibido
            ? Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Sin acceso a esos datos.", detail: r.Errores.Values.SelectMany(v => v).FirstOrDefault())
            : PreciosEndpoints.Resultado(r);

    /// <summary>«Mis consultas» (HU #15165): las del sistema y las propias del usuario.</summary>
    private static void MapMisConsultas(RouteGroupBuilder grupo)
    {
        const string ruta = "/reportes/consultas-guardadas";
        grupo.MapGet(ruta, async (HttpContext http, MisConsultasHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ListarAsync(Alcance.De(http.User), ct).ConfigureAwait(false)))
            .WithName("ListarConsultasGuardadasIruc");
        grupo.MapGet(ruta + "/{id}", async (string id, HttpContext http, MisConsultasHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ObtenerAsync(Alcance.De(http.User), id, ct).ConfigureAwait(false)))
            .WithName("ObtenerConsultaGuardadaIruc");
        grupo.MapPost(ruta, async (SolicitudGuardarConsulta solicitud, HttpContext http, MisConsultasHandler h, CancellationToken ct) =>
        {
            var r = await h.CrearAsync(Alcance.De(http.User), solicitud, ct).ConfigureAwait(false);
            return r.Estado == EstadoOperacion.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status201Created) : PreciosEndpoints.Resultado(r);
        }).WithName("GuardarConsultaIruc");
        grupo.MapPut(ruta + "/{id}", async (string id, SolicitudGuardarConsulta solicitud, HttpContext http, MisConsultasHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ActualizarAsync(Alcance.De(http.User), id, solicitud, ct).ConfigureAwait(false)))
            .WithName("ActualizarConsultaGuardadaIruc");
        grupo.MapDelete(ruta + "/{id}", async (string id, HttpContext http, MisConsultasHandler h, CancellationToken ct) =>
        {
            var r = await h.BorrarAsync(Alcance.De(http.User), id, ct).ConfigureAwait(false);
            return r.Estado == EstadoOperacion.Ok ? Results.NoContent() : PreciosEndpoints.Resultado(r);
        }).WithName("BorrarConsultaGuardadaIruc");
    }

    /// <summary>Mismo contrato de respuesta para la consulta web y la de API.</summary>
    /// <summary>
    /// El dato se guarda como texto, pero se entrega como objeto JSON. Si el proveedor no devolvió JSON válido,
    /// se entrega el texto tal cual para no perder la respuesta.
    /// </summary>
    private static object? DatosComoObjeto(string? datos)
    {
        if (string.IsNullOrWhiteSpace(datos))
            return null;
        try
        {
            return JsonNode.Parse(datos);
        }
        catch (JsonException)
        {
            return datos;
        }
    }

    /// <summary>
    /// Cuerpo de la consulta: todos los campos de texto (el que pide el servicio, p. ej. «documentNumber», y «dato» como respaldo).
    /// «origen» lo envía la consulta web; la API lo fija el servidor.
    /// </summary>
    private static ConsultarSolicitud SolicitudDesde(Dictionary<string, JsonElement>? cuerpo, string? origenFijo = null)
    {
        // core-api reenvía los campos del cliente dentro de «campos»; la consulta web los manda en el primer nivel.
        var campos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in cuerpo ?? [])
        {
            if (kv.Value.ValueKind == JsonValueKind.String)
                campos[kv.Key] = kv.Value.GetString() ?? string.Empty;
            else if (kv.Value.ValueKind == JsonValueKind.Object && string.Equals(kv.Key, "campos", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var c in kv.Value.EnumerateObject())
                {
                    if (c.Value.ValueKind == JsonValueKind.String)
                        campos[c.Name] = c.Value.GetString() ?? string.Empty;
                }
            }
        }
        return new ConsultarSolicitud
        {
            Dato = campos.GetValueOrDefault("dato"),
            Campos = campos,
            Origen = origenFijo ?? campos.GetValueOrDefault("origen"),
        };
    }

    internal static IResult ResponderConsulta(RespuestaConsulta r)
    {
        // Los mismos códigos que anuncia el contrato del servicio (HU #15205). Sin código, el cuerpo queda como antes.
        var codigo = r.Resultado switch
        {
            ResultadoConsulta.ServicioNoDisponible => CodigosErrorConsulta.NoHabilitado,
            ResultadoConsulta.ProveedorFallo => CodigosErrorConsulta.ProveedorNoResponde,
            _ => r.Codigo,
        };
        object cuerpo = codigo is null ? new { r.Mensaje, r.CupoRestante } : new { codigo, r.Mensaje, r.CupoRestante };
        return r.Resultado switch
        {
            ResultadoConsulta.Exitosa => Results.Ok(new { r.Mensaje, r.CupoRestante, datos = DatosComoObjeto(r.Datos) }),
            ResultadoConsulta.Invalida => Results.BadRequest(cuerpo),
            ResultadoConsulta.ServicioNoDisponible => Results.NotFound(cuerpo),
            ResultadoConsulta.SinCredencial => Results.Conflict(new { codigo = "sin_credencial", r.Mensaje }),
            ResultadoConsulta.CupoAgotado => Results.Conflict(new { codigo = CodigosErrorConsulta.CupoAgotado, r.Mensaje, r.CupoRestante }),
            ResultadoConsulta.ContadorNoDisponible => Results.Json(cuerpo, statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Results.Json(cuerpo, statusCode: StatusCodes.Status502BadGateway),
        };
    }
}

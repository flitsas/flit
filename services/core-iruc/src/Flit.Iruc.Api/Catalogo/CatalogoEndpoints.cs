using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>Proveedor tal como lo ve quien administra: nunca la credencial, solo si tiene una guardada.</summary>
public sealed record ProveedorRespuesta(Guid Id, string Nombre, string UrlBase, string TipoAutenticacion, bool TieneCredencial);

/// <summary>Resultado de la prueba: nunca repite la credencial ni el cuerpo del proveedor.</summary>
public sealed record PruebaConexionRespuesta(bool Conectado, string Resultado, int? EstadoHttp, string Mensaje);

/// <summary>Edición completa: todo lo que se da de alta. Reemplaza el servicio (PUT); el código no cambia.</summary>
public sealed record EdicionServicioSolicitud(
    string? Nombre, string? Categoria, string? Estado, Guid? ProveedorId, string? Url, string? Metodo,
    IReadOnlyList<ParametroSolicitud>? Parametros, IReadOnlyList<CampoMapeoSolicitud>? Mapeo,
    ProveedorNuevoSolicitud? ProveedorNuevo = null, string? ClaveProveedor = null, string? PruebaContrato = null);

public sealed record ServicioRespuesta(
    Guid Id, string Codigo, string Nombre, string Categoria, string Estado, ProveedorRespuesta Proveedor,
    string? Url, string Metodo, IReadOnlyList<ParametroServicio> Parametros, IReadOnlyList<CampoMapeo> Mapeo, ContratoVista Contrato);

/// <summary>
/// Administración del catálogo, solo Super Admin (<see cref="PoliticaSuperAdmin"/>). <c>POST /api/v1/iruc/catalogo/servicios</c>
/// (HU #14839): alta de un servicio con proveedor existente o nuevo. 201 si queda publicado; 400 con el motivo por campo; 409 si el
/// código o el nombre del proveedor ya existen. <c>POST .../proveedores/probar-conexion</c> (HU #14842): llama al proveedor con la
/// credencial recibida sin guardarla; 200 con <c>conectado</c> true/false y el motivo, 400 si los datos no son válidos. Ninguna
/// respuesta incluye la credencial.
/// </summary>
internal static class CatalogoEndpoints
{
    public const string Prefijo = "/api/v1/iruc/catalogo";

    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var grupo = app.MapGroup(Prefijo).RequireAuthorization(PoliticaSuperAdmin.Nombre);
        grupo.MapPost("/servicios", AltaServicioAsync).WithName("AltaServicioIruc");
        grupo.MapPut("/servicios/{codigo}", EditarServicioAsync).WithName("EditarServicioIruc");
        grupo.MapDelete("/servicios/{codigo}", EliminarServicioAsync).WithName("EliminarServicioIruc");
        grupo.MapPost("/proveedores/probar-conexion", ProbarConexionAsync).WithName("ProbarConexionProveedorIruc");
        grupo.MapPost("/servicios/probar-contrato", ProbarContratoAsync).WithName("ProbarContratoServicioIruc");
        // HU #14840 (listado con filtros), detalle y categorías para el filtro. Solo lectura; mismo alcance Super Admin.
        grupo.MapGet("/servicios", ListarServiciosAsync).WithName("ListarCatalogoIruc");
        grupo.MapGet("/servicios/{codigo}", ObtenerServicioAsync).WithName("ObtenerServicioCatalogoIruc");
        grupo.MapGet("/categorias", async (ICatalogoRepositorio repo, CancellationToken ct) =>
            Results.Ok(await repo.CategoriasAsync(ct).ConfigureAwait(false))).WithName("CategoriasCatalogoIruc");
    }

    private static async Task<IResult> ListarServiciosAsync(string? categoria, string? estado, int? pagina, int? tamano, ICatalogoRepositorio repo, CancellationToken ct)
    {
        EstadoServicio? filtroEstado = null;
        if (!string.IsNullOrWhiteSpace(estado))
        {
            if (!Enum.TryParse<EstadoServicio>(estado.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["estado"] = ["Estado no válido: use Activo o Inactivo."] });
            filtroEstado = parsed;
        }

        var servicios = await repo.ListarServiciosFiltradosAsync(categoria, filtroEstado, pagina ?? 1, tamano ?? 50, ct).ConfigureAwait(false);
        return Results.Ok(servicios.Select(s => Respuesta(s, s.Proveedor!)));
    }

    private static async Task<IResult> ObtenerServicioAsync(string codigo, ICatalogoRepositorio repo, CancellationToken ct)
    {
        var servicio = await repo.ObtenerServicioPorCodigoAsync(codigo, ct).ConfigureAwait(false);
        return servicio?.Proveedor is { } proveedor
            ? Results.Ok(Respuesta(servicio, proveedor))
            : Results.NotFound();
    }

    private static async Task<IResult> AltaServicioAsync(AltaServicioSolicitud solicitud, AltaServicioHandler handler, HttpContext http, CancellationToken ct)
    {
        var resultado = await handler.EjecutarAsync(solicitud, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
        return resultado.Tipo switch
        {
            ResultadoAltaTipo.Publicado => Results.Json(Respuesta(resultado.Servicio!, resultado.Proveedor!), statusCode: StatusCodes.Status201Created),
            ResultadoAltaTipo.CodigoDuplicado or ResultadoAltaTipo.ProveedorDuplicado =>
                Results.ValidationProblem(Copiar(resultado.Errores), statusCode: StatusCodes.Status409Conflict, title: "El registro ya existe."),
            _ => Results.ValidationProblem(Copiar(resultado.Errores), title: "El servicio no se guardó: revise los datos."),
        };
    }

    /// <summary>
    /// Edita el servicio completo (mismos datos que el alta). Una categoría escrita a mano se reutiliza si ya existe.
    /// Si el cambio no cumple, responde con el motivo por campo y no guarda nada.
    /// </summary>
    private static async Task<IResult> EditarServicioAsync(string codigo, EdicionServicioSolicitud solicitud, ICatalogoRepositorio repo, IGuardaCredencialProveedor guardador, SelloPruebaContrato sello, HttpContext http, CancellationToken ct)
    {
        var servicio = await repo.ObtenerServicioRastreadoAsync(codigo, ct).ConfigureAwait(false);
        if (servicio is null)
            return Results.NotFound();

        var errores = new Dictionary<string, List<string>>();
        void Agregar(string campo, string motivo)
        {
            if (!errores.TryGetValue(campo, out var lista))
                errores[campo] = lista = [];
            lista.Add(motivo);
        }

        if (!Enum.TryParse<EstadoServicio>(solicitud.Estado?.Trim(), ignoreCase: true, out var estado) || !Enum.IsDefined(estado))
            Agregar("estado", "Estado no válido: use Activo o Inactivo.");

        Proveedor? proveedor = null;
        Proveedor? proveedorNuevo = null;
        if (solicitud.ProveedorNuevo is not null && solicitud.ProveedorId is not null)
            Agregar("proveedorId", "Indique un proveedor existente o uno nuevo, no ambos.");
        else if (solicitud.ProveedorNuevo is { } pn)
        {
            // Proveedor nuevo: mismas reglas que el alta (tipo de autenticación y clave).
            proveedorNuevo = AltaServicioHandler.CrearProveedorNuevo(pn, PoliticaSuperAdmin.Usuario(http.User), DateTimeOffset.UtcNow, errores);
            proveedor = proveedorNuevo;
        }
        else if (solicitud.ProveedorId is not { } proveedorId || proveedorId == Guid.Empty)
            Agregar("proveedorId", "Indique el proveedor del servicio.");
        else
        {
            // Si el proveedor no cambia, se usa la instancia que EF ya rastrea (no se pueden rastrear dos con la misma clave).
            proveedor = proveedorId == servicio.ProveedorId && servicio.Proveedor is not null
                ? servicio.Proveedor
                : await repo.ObtenerProveedorAsync(proveedorId, ct).ConfigureAwait(false);
            if (proveedor is null)
                Agregar("proveedorId", "El proveedor indicado no existe.");
        }

        var parametros = AltaServicioHandler.LeerParametros(solicitud.Parametros);
        var motivoParametros = ParametroServicio.Validar(parametros);
        if (motivoParametros is not null)
            Agregar("parametros", motivoParametros);

        if (string.IsNullOrWhiteSpace(solicitud.Url))
            Agregar("url", "Indique la URL del endpoint del proveedor.");
        if (string.IsNullOrWhiteSpace(solicitud.Metodo))
            Agregar("metodo", "Elija el método de la consulta: GET o POST.");
        var mapeo = AltaServicioHandler.LeerMapeo(solicitud.Mapeo);

        var categoria = (solicitud.Categoria ?? string.Empty).Trim();
        if (categoria.Length > 0)
            categoria = (await repo.CategoriasAsync(ct).ConfigureAwait(false))
                .FirstOrDefault(c => string.Equals(c, categoria, StringComparison.OrdinalIgnoreCase)) ?? categoria;

        // Clave a registrar en FLIT Consultas: la del proveedor nuevo, o la que se cambia en un proveedor existente que la pide.
        string? claveAGuardar = null;
        if (proveedorNuevo is not null && proveedor is not null && proveedor.TipoAutenticacion != TipoAutenticacion.Ninguna)
            claveAGuardar = solicitud.ProveedorNuevo!.Credencial;
        else if (proveedorNuevo is null && proveedor is not null && !string.IsNullOrWhiteSpace(solicitud.ClaveProveedor))
        {
            var clave = solicitud.ClaveProveedor.Trim();
            if (proveedor.TipoAutenticacion == TipoAutenticacion.Ninguna)
                Agregar("claveProveedor", "Este proveedor no pide clave. Deja el campo vacío.");
            else if (ReglasCredencial.Motivo(proveedor.TipoAutenticacion, clave) is { } motivoClave)
                Agregar("claveProveedor", motivoClave);
            else
                claveAGuardar = clave;
        }

        if (errores.Count == 0)
        {
            try
            {
                servicio.Editar(solicitud.Nombre ?? string.Empty, categoria, estado, proveedor!, solicitud.Url, solicitud.Metodo,
                    parametros, mapeo, PoliticaSuperAdmin.Usuario(http.User), DateTimeOffset.UtcNow);
                if (!string.IsNullOrWhiteSpace(solicitud.PruebaContrato)
                    && sello.Aplicar(servicio, solicitud.PruebaContrato, PoliticaSuperAdmin.Usuario(http.User), proveedorNuevo) is { } motivoPrueba)
                    Agregar(SelloPruebaContrato.Campo, motivoPrueba);
            }
            catch (ArgumentException ex)
            {
                Agregar(ex.ParamName switch { "url" => "url", "metodo" => "metodo", "mapeo" => "mapeo", "parametros" => "parametros", _ => ex.ParamName ?? "solicitud" }, ex.Message);
            }
        }

        if (errores.Count > 0)
            return Results.ValidationProblem(errores.ToDictionary(e => e.Key, e => e.Value.ToArray()), title: "El servicio no se guardó: revise los datos.");

        // La clave va a FLIT Consultas y el cambio a IRUC en la misma transacción: si la clave no se registra, nada cambia.
        var proveedorGuardado = proveedor!;
        try
        {
            await repo.GuardarEdicionAsync(servicio, proveedorNuevo, async token =>
            {
                if (claveAGuardar is null) return;
                var (guardada, _) = await guardador.GuardarAsync(Guid.Empty, proveedorGuardado.Id, claveAGuardar, token).ConfigureAwait(false);
                if (!guardada) throw new CredencialNoRegistradaException();
            }, ct).ConfigureAwait(false);
        }
        catch (CredencialNoRegistradaException)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["claveProveedor"] = [AltaServicioHandler.MensajeClaveNoRegistrada] }, title: "El servicio no se guardó: revise los datos.");
        }
        catch (global::Grpc.Core.RpcException)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["claveProveedor"] = [AltaServicioHandler.MensajeClaveNoRegistrada] }, title: "El servicio no se guardó: revise los datos.");
        }
        catch (ProveedorDuplicadoException ex)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["proveedorNuevo.nombre"] = [ex.Message] }, title: "El servicio no se guardó: revise los datos.");
        }

        return Results.Ok(Respuesta(servicio, proveedorGuardado));
    }

    /// <summary>Elimina un servicio sin clientes habilitados. Si tiene habilitaciones, responde 409 y se debe inactivar en su lugar.</summary>
    private static async Task<IResult> EliminarServicioAsync(string codigo, ICatalogoRepositorio repo, CancellationToken ct)
    {
        var servicio = await repo.ObtenerServicioRastreadoAsync(codigo, ct).ConfigureAwait(false);
        if (servicio is null)
            return Results.NotFound();

        if (await repo.TieneHabilitacionesAsync(servicio.Id, ct).ConfigureAwait(false))
            return Results.Problem(
                title: "El servicio tiene clientes habilitados.",
                detail: "No se puede eliminar mientras haya clientes con este servicio. Inactívalo para dejar de ofrecerlo.",
                statusCode: StatusCodes.Status409Conflict);

        await repo.EliminarServicioAsync(servicio, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ProbarConexionAsync(ProbarConexionSolicitud solicitud, ProbarConexionHandler handler, CancellationToken ct)
    {
        var resultado = await handler.EjecutarAsync(solicitud, ct).ConfigureAwait(false);
        if (resultado.Tipo == ResultadoPruebaTipo.Invalido)
            return Results.ValidationProblem(Copiar(resultado.Errores), title: "No se pudo probar la conexión: revise los datos.");

        var c = resultado.Conexion!;
        return Results.Ok(new PruebaConexionRespuesta(c.Conectado, c.Tipo.ToString(), c.EstadoHttp, c.Motivo));
    }

    private static async Task<IResult> ProbarContratoAsync(ProbarContratoSolicitud solicitud, ProbarContratoHandler handler, HttpContext http, CancellationToken ct)
    {
        var r = await handler.EjecutarAsync(solicitud, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
        http.Response.Headers.CacheControl = "no-store";
        return r.Tipo switch
        {
            ResultadoPruebaContrato.Probado => Results.Ok(r.Valor),
            ResultadoPruebaContrato.Invalido => Results.ValidationProblem(Copiar(r.Errores!), title: r.Mensaje),
            ResultadoPruebaContrato.DemasiadasPruebas => Results.Json(new { codigo = "demasiadas_pruebas", mensaje = r.Mensaje }, statusCode: StatusCodes.Status429TooManyRequests),
            ResultadoPruebaContrato.NoConfigurada => Results.Json(new { codigo = "prueba_no_configurada", mensaje = r.Mensaje }, statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Results.Json(new { codigo = "proveedor_no_responde", mensaje = r.Mensaje }, statusCode: StatusCodes.Status502BadGateway),
        };
    }

    private static Dictionary<string, string[]> Copiar(IReadOnlyDictionary<string, string[]> errores) =>
        errores.ToDictionary(e => e.Key, e => e.Value);

    internal static ServicioRespuesta Respuesta(ServicioCatalogo s, Proveedor p) =>
        new(s.Id, s.Codigo, s.Nombre, s.Categoria, s.Estado.ToString(),
            new ProveedorRespuesta(p.Id, p.Nombre, p.UrlBase, p.TipoAutenticacion.ToString(), p.CredencialCifrada is { Length: > 0 }),
            s.Url, s.Metodo ?? "GET", s.Parametros, s.Mapeo, ContratoVista.De(s));
}

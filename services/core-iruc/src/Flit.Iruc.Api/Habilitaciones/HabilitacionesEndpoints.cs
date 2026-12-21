using System.Globalization;
using Flit.Iruc.Api.Adjuntos;
using Flit.Iruc.Api.Catalogo;
using Microsoft.AspNetCore.Http.Features;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Habilitación de servicios a clientes. Administración (solo Super Admin) bajo <c>/api/v1/iruc/habilitaciones</c>:
/// <c>POST</c> (HU #14847: sin cupo no se guarda), <c>GET ?tenantId=</c> (con estado calculado, HU #14850),
/// <c>PATCH {id}/estado</c> (Activa/Pausada), <c>POST {id}/recargas</c> (HU #14849; exige destinatarios, HU #15185) y
/// <c>GET {id}/recargas/destinatarios</c> (HU #15186). Cliente: <c>GET /api/v1/iruc/servicios</c>,
/// los servicios que puede consultar su compañía (activos y vigentes; los pausados no aparecen).
/// </summary>
internal static class HabilitacionesEndpoints
{
    public const string Prefijo = "/api/v1/iruc";

    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var admin = app.MapGroup(Prefijo + "/habilitaciones").RequireAuthorization(PoliticaSuperAdmin.Nombre);
        // JSON (sin econtrato) o multipart/form-data con el campo de archivo opcional «econtrato». Si el archivo es inválido no se crea nada.
        admin.MapPost("", async (HttpContext http, HabilitacionesHandler h, CancellationToken ct) =>
        {
            LimitarCuerpo(http);
            var (solicitud, archivo, error) = await LeerHabilitarAsync(http, ct).ConfigureAwait(false);
            if (error is not null)
                return error;
            try
            {
                var r = await h.HabilitarAsync(solicitud!, PoliticaSuperAdmin.Usuario(http.User), ct, archivo).ConfigureAwait(false);
                return r.Estado == EstadoOperacion.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status201Created) : PreciosEndpoints.Resultado(r);
            }
            catch (AlmacenNoDisponibleException)
            {
                return AlmacenCaido();
            }
        }).WithName("HabilitarServicioIruc");
        // Agregar o reemplazar el econtrato de una habilitación (multipart, campo «econtrato»).
        admin.MapPost("/{id:guid}/econtrato", async (Guid id, HttpContext http, HabilitacionesHandler h, CancellationToken ct) =>
        {
            LimitarCuerpo(http);
            if (!http.Request.HasFormContentType)
                return Invalido("Envíe el PDF como multipart/form-data en el campo «econtrato».");
            var (form, error) = await LeerFormularioAsync(http, ct).ConfigureAwait(false);
            if (error is not null)
                return error;
            var archivo = await LeerArchivoAsync(form!, ct).ConfigureAwait(false);
            try
            {
                return PreciosEndpoints.Resultado(await h.CargarEcontratoAsync(id, archivo, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false));
            }
            catch (AlmacenNoDisponibleException)
            {
                return AlmacenCaido();
            }
        }).WithName("CargarEcontratoHabilitacionIruc");
        // Compañías con IRUC encendido (de Identidad): alimenta el selector de «Habilitar servicio a un cliente».
        admin.MapGet("/companias", async (ICompaniasPlataforma companias, CancellationToken ct) =>
        {
            try
            {
                var lista = await companias.ListarAsync(ct).ConfigureAwait(false);
                return lista is null
                    ? Results.Problem(title: "La lista de compañías no está configurada.", statusCode: StatusCodes.Status503ServiceUnavailable)
                    : Results.Ok(lista);
            }
            catch (global::Grpc.Core.RpcException)
            {
                return Results.Problem(title: "La lista de compañías no está disponible por ahora.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).WithName("ListarCompaniasIruc");
        admin.MapGet("", async (Guid? tenantId, int? pagina, int? tamano, HabilitacionesHandler h, CancellationToken ct) =>
            Results.Ok(await h.ListarAsync(tenantId, false, pagina ?? 1, tamano ?? 50, ct).ConfigureAwait(false))).WithName("ListarHabilitacionesIruc");
        admin.MapPatch("/{id:guid}/estado", async (Guid id, CambiarEstadoSolicitud s, HabilitacionesHandler h, HttpContext http, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.CambiarEstadoAsync(id, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false))).WithName("CambiarEstadoHabilitacionIruc");
        admin.MapPost("/{id:guid}/recargas", async (Guid id, RecargarSolicitud s, HabilitacionesHandler h, HttpContext http, CancellationToken ct) =>
        {
            var r = await h.RecargarAsync(id, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
            return r.Estado == EstadoOperacion.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status201Created) : PreciosEndpoints.Resultado(r);
        }).WithName("RecargarHabilitacionIruc");
        // HU #15186: destinatarios marcados por defecto en el aviso de recarga.
        admin.MapGet("/{id:guid}/recargas/destinatarios", async (Guid id, DestinatariosSugeridosHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ObtenerAsync(id, ct).ConfigureAwait(false))).WithName("DestinatariosRecargaIruc");

        // Descarga del econtrato: Super Admin o Admin de la compañía de la habilitación (decisión del 18/12/2026). Queda registrada en el log.
        app.MapGet(Prefijo + "/habilitaciones/{id:guid}/econtrato", async (Guid id, HttpContext http, HabilitacionesHandler h, CancellationToken ct) =>
        {
            var usuario = http.User.FindFirst("sub")?.Value ?? "desconocido";
            ResultadoOperacion<EcontratoDescarga> r;
            try
            {
                r = await h.DescargarEcontratoAsync(id, tenant => PoliticaDescargaEcontrato.PuedeDescargar(http.User, tenant), usuario, ct).ConfigureAwait(false);
            }
            catch (AlmacenNoDisponibleException)
            {
                return AlmacenCaido();
            }

            if (r.Estado != EstadoOperacion.Ok)
                return PreciosEndpoints.Resultado(r);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(r.Valor!.Contenido, ReglasAdjunto.ContentTypePdf, r.Valor.Nombre);
        }).RequireAuthorization(PoliticaDescargaEcontrato.Nombre).WithName("DescargarEcontratoHabilitacionIruc");

        // HU #14865: credencial propia del cliente ante el proveedor. Solo se escribe; nunca se devuelve.
        app.MapPut(Prefijo + "/clientes/{tenantId:guid}/proveedores/{proveedorId:guid}/credencial",
            async (Guid tenantId, Guid proveedorId, FijarCredencialClienteSolicitud s, CredencialesClienteHandler h, HttpContext http, CancellationToken ct) =>
            {
                var r = await h.FijarAsync(tenantId, proveedorId, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
                return r.Estado == EstadoOperacion.Ok ? Results.NoContent() : PreciosEndpoints.Resultado(r);
            }).RequireAuthorization(PoliticaSuperAdmin.Nombre).WithName("FijarCredencialClienteIruc");

        app.MapGet(Prefijo + "/servicios", async (Guid? tenantId, HttpContext http, HabilitacionesHandler h, CancellationToken ct) =>
        {
            var (permitido, tenant) = Alcance.De(http.User).Resolver(tenantId);
            if (!permitido)
                return Results.Forbid();
            return Results.Ok(await h.ListarAsync(tenant, true, 1, 100, ct).ConfigureAwait(false));
        }).RequireAuthorization(PoliticaUsuarioIruc.Nombre).WithName("ServiciosHabilitadosIruc");
    }

    /// <summary>
    /// Tope del cuerpo completo (12 MB): deja llegar un archivo algo mayor que el máximo para responder 400 con el motivo, y
    /// corta los envíos desproporcionados sin leerlos.
    /// </summary>
    private const long MaximoCuerpoBytes = 2 * (ReglasAdjunto.MaximoBytes + 1024 * 1024);

    private static void LimitarCuerpo(HttpContext http)
    {
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f)
            f.MaxRequestBodySize = MaximoCuerpoBytes;
    }

    private static IResult Invalido(string motivo, string campo = "econtrato") =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [motivo] }, title: "Revise los datos.");

    private static IResult AlmacenCaido() =>
        Results.Problem(title: "El econtrato no se pudo procesar en este momento. Intente de nuevo.", statusCode: StatusCodes.Status503ServiceUnavailable);

    private static async Task<(IFormCollection? Form, IResult? Error)> LeerFormularioAsync(HttpContext http, CancellationToken ct)
    {
        IFormCollection form;
        try
        {
            form = await http.Request.ReadFormAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is BadHttpRequestException or InvalidDataException)
        {
            return (null, Invalido($"El envío no es válido o supera el tamaño permitido (PDF máx. {ReglasAdjunto.MaximoBytes / 1024 / 1024} MB)."));
        }

        // Un archivo en otro campo no se ignora en silencio: se habilitaría sin el econtrato que se quiso adjuntar.
        return form.Files.Any(f => f.Name != "econtrato") || form.Files.Count > 1
            ? (null, Invalido("Adjunte un solo archivo, en el campo «econtrato»."))
            : (form, null);
    }

    private static async Task<ArchivoEcontrato?> LeerArchivoAsync(IFormCollection form, CancellationToken ct)
    {
        var f = form.Files.GetFile("econtrato");
        // Un selector de archivo vacío llega sin nombre y sin bytes: es «sin archivo». Un archivo con nombre y vacío es inválido.
        if (f is null || (f.Length == 0 && string.IsNullOrEmpty(f.FileName)))
            return null;
        // Un archivo mayor al máximo se rechaza sin copiarlo a memoria: el handler recibe un contenido que no pasa la validación.
        if (f.Length > ReglasAdjunto.MaximoBytes)
            return new ArchivoEcontrato(f.FileName, new byte[ReglasAdjunto.MaximoBytes + 1]);
        using var ms = new MemoryStream((int)f.Length);
        await f.CopyToAsync(ms, ct).ConfigureAwait(false);
        return new ArchivoEcontrato(f.FileName, ms.ToArray());
    }

    private static async Task<(HabilitarSolicitud? Solicitud, ArchivoEcontrato? Archivo, IResult? Error)> LeerHabilitarAsync(HttpContext http, CancellationToken ct)
    {
        if (!http.Request.HasFormContentType)
        {
            if (!http.Request.HasJsonContentType())
                return (null, null, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
            HabilitarSolicitud? json;
            try
            {
                json = await http.Request.ReadFromJsonAsync<HabilitarSolicitud>(ct).ConfigureAwait(false);
            }
            catch (System.Text.Json.JsonException)
            {
                json = null;
            }

            return json is null
                ? (null, null, Results.ValidationProblem(new Dictionary<string, string[]> { ["solicitud"] = ["La solicitud no es válida."] }))
                : (json, null, null);
        }

        var (form, errorFormulario) = await LeerFormularioAsync(http, ct).ConfigureAwait(false);
        if (errorFormulario is not null)
            return (null, null, errorFormulario);
        var errores = new Dictionary<string, string[]>();
        string? Texto(string n) => form!.TryGetValue(n, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
        Guid? tenant = Guid.TryParse(Texto("tenantId"), out var g) ? g : null;
        if (Texto("tenantId") is not null && tenant is null)
            errores["cliente"] = ["El cliente no es válido."];
        decimal? precio = null;
        if (Texto("precio") is { } p)
        {
            if (decimal.TryParse(p, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) precio = d; else errores["precio"] = ["El precio pactado no es válido."];
        }

        long? cupo = null;
        if (Texto("cupo") is { } c)
        {
            if (long.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) cupo = l; else errores["cupo"] = ["El cupo no es válido."];
        }

        DateOnly? Fecha(string n, string campo)
        {
            if (Texto(n) is not { } t)
                return null;
            if (DateOnly.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                return d;
            errores[campo] = ["La fecha no es válida (use AAAA-MM-DD)."];
            return null;
        }

        var inicio = Fecha("inicio", "inicio");
        var fin = Fecha("fin", "fin");
        if (errores.Count > 0)
            return (null, null, Results.ValidationProblem(errores));
        var solicitud = new HabilitarSolicitud
        {
            TenantId = tenant, NombreCliente = Texto("nombreCliente"), Servicio = Texto("servicio"), Precio = precio, Cupo = cupo,
            Inicio = inicio, Fin = fin, CorreoAvisos = Texto("correoAvisos"),
        };
        return (solicitud, await LeerArchivoAsync(form!, ct).ConfigureAwait(false), null);
    }
}

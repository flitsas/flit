using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>
/// Proveedor que se crea junto con el servicio. Es una clase (no un record) con <see cref="ToString"/> propio: el
/// <c>ToString</c> de un record imprimiría la credencial si alguien lo interpola en un log.
/// </summary>
public sealed class ProveedorNuevoSolicitud
{
    public string? Nombre { get; init; }
    public string? UrlBase { get; init; }
    public string? TipoAutenticacion { get; init; }
    public string? Credencial { get; init; }

    public override string ToString() => $"ProveedorNuevoSolicitud({Nombre})";
}

/// <summary>Parámetro tal como llega del formulario (texto plano; se valida al dar de alta).</summary>
/// <summary>Campo de la respuesta que IRUC muestra, tal como llega del formulario.</summary>
public sealed class CampoMapeoSolicitud
{
    public string? CampoProveedor { get; init; }
    public string? CampoIruc { get; init; }
}

public sealed class ParametroSolicitud
{
    public string? Nombre { get; init; }
    public string? Origen { get; init; }
    public string? Etiqueta { get; init; }
    public string? ValorFijo { get; init; }
    public string? Ubicacion { get; init; }
}

/// <summary>Formulario de alta: un proveedor existente (<see cref="ProveedorId"/>) o uno nuevo, no ambos.</summary>
public sealed class AltaServicioSolicitud
{
    public string? Codigo { get; init; }
    public string? Nombre { get; init; }
    public string? Categoria { get; init; }
    public Guid? ProveedorId { get; init; }
    public ProveedorNuevoSolicitud? ProveedorNuevo { get; init; }
    public IReadOnlyList<ParametroSolicitud>? Parametros { get; init; }
    public string? Url { get; init; }
    public string? Metodo { get; init; }
    public IReadOnlyList<CampoMapeoSolicitud>? Mapeo { get; init; }

    /// <summary>Comprobante de «Probar con un dato de ejemplo»: el contrato queda como probado (HU #15197).</summary>
    public string? PruebaContrato { get; init; }

    public override string ToString() => $"AltaServicioSolicitud({Codigo})";
}

public enum ResultadoAltaTipo
{
    Publicado,
    Invalido,
    CodigoDuplicado,
    ProveedorDuplicado,
}

/// <summary>Resultado del alta. En <see cref="ResultadoAltaTipo.Invalido"/> y duplicados, <see cref="Errores"/> trae el motivo por campo.</summary>
public sealed record ResultadoAlta(
    ResultadoAltaTipo Tipo,
    ServicioCatalogo? Servicio,
    Proveedor? Proveedor,
    IReadOnlyDictionary<string, string[]> Errores)
{
    internal static ResultadoAlta Fallo(ResultadoAltaTipo tipo, Dictionary<string, List<string>> errores) =>
        new(tipo, null, null, errores.ToDictionary(e => e.Key, e => e.Value.ToArray()));
}

/// <summary>Reglas del formulario de credencial (HU #14839): qué es una credencial utilizable para cada tipo de autenticación.</summary>
/// <summary>FLIT Consultas no pudo registrar la llave del proveedor: la transacción se revierte.</summary>
internal sealed class CredencialNoRegistradaException : Exception;

public static class ReglasCredencial
{
    public const int Minimo = 8;
    public const int Maximo = 2000;

    /// <summary>Devuelve el motivo si la credencial no sirve para el tipo; <c>null</c> si es válida. Nunca incluye el valor.</summary>
    public static string? Motivo(TipoAutenticacion tipo, string? credencial)
    {
        if (tipo == TipoAutenticacion.Ninguna)
            return string.IsNullOrWhiteSpace(credencial) ? null : "Un proveedor sin autenticación no lleva credencial.";
        if (string.IsNullOrWhiteSpace(credencial))
            return $"La credencial es obligatoria para la autenticación {tipo}.";
        if (credencial.Length < Minimo)
            return $"La credencial es demasiado corta (mínimo {Minimo} caracteres).";
        if (credencial.Length > Maximo)
            return $"La credencial es demasiado larga (máximo {Maximo} caracteres).";
        if (credencial.Any(char.IsControl))
            return "La credencial contiene caracteres no permitidos.";
        if (tipo == TipoAutenticacion.Basic && !credencial.Contains(':', StringComparison.Ordinal))
            return "Para autenticación Basic la credencial debe tener la forma usuario:clave.";
        return null;
    }
}

/// <summary>
/// Alta de un servicio del catálogo (HU #14839). Con proveedor existente publica el servicio; con proveedor nuevo exige una
/// credencial válida, la guarda cifrada (HU #14864) y crea proveedor y servicio en una sola transacción. Si algo no
/// cumple, no se guarda nada y se informa el motivo por campo.
/// </summary>
public sealed class AltaServicioHandler(ICatalogoRepositorio repositorio, IGuardaCredencialProveedor guardador, TimeProvider reloj, ILogger<AltaServicioHandler> logger, SelloPruebaContrato? sello = null)
{
    public const string CampoProveedor = "proveedor";

    private static readonly Action<ILogger, string, Guid, bool, Exception?> Publicado =
        LoggerMessage.Define<string, Guid, bool>(LogLevel.Information, new EventId(1201, "ServicioPublicado"),
            "Servicio {Codigo} publicado en el catálogo (proveedor {ProveedorId}, nuevo: {Nuevo})");

    public async Task<ResultadoAlta> EjecutarAsync(AltaServicioSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var errores = new Dictionary<string, List<string>>();
        var ahora = reloj.GetUtcNow();

        if (solicitud.ProveedorId is not null && solicitud.ProveedorNuevo is not null)
            Agregar(errores, CampoProveedor, "Indique un proveedor existente o uno nuevo, no ambos.");
        else if (solicitud.ProveedorId is null && solicitud.ProveedorNuevo is null)
            Agregar(errores, CampoProveedor, "Indique el proveedor del servicio: uno existente o uno nuevo.");

        Proveedor? proveedor = null;
        var nuevo = false;
        if (errores.Count == 0)
        {
            if (solicitud.ProveedorNuevo is { } pn)
            {
                nuevo = true;
                proveedor = CrearProveedorNuevo(pn, usuario, ahora, errores);
            }
            else
            {
                proveedor = await repositorio.ObtenerProveedorAsync(solicitud.ProveedorId!.Value, ct).ConfigureAwait(false);
                if (proveedor is null)
                    Agregar(errores, "proveedorId", "El proveedor indicado no existe.");
            }
        }

        // Parámetros que IRUC enviará a la API externa: nombre, origen y ubicación. Se validan antes de guardar.
        var parametros = LeerParametros(solicitud.Parametros);
        var motivoParametros = ParametroServicio.Validar(parametros);
        if (motivoParametros is not null)
            Agregar(errores, "parametros", motivoParametros);

        // Endpoint y método de la consulta: son del servicio. Campos de la respuesta que IRUC muestra (opcional).
        if (string.IsNullOrWhiteSpace(solicitud.Url))
            Agregar(errores, "url", "Indique la URL del endpoint del proveedor.");
        if (string.IsNullOrWhiteSpace(solicitud.Metodo))
            Agregar(errores, "metodo", "Elija el método de la consulta: GET o POST.");
        var campos = LeerMapeo(solicitud.Mapeo);
        var motivoMapeo = CampoMapeo.Validar(campos);
        if (motivoMapeo is not null)
            Agregar(errores, "mapeo", motivoMapeo);

        // Una categoría escrita a mano se reutiliza si ya existe (sin importar mayúsculas): no se crean duplicados.
        var categoriaLimpia = (solicitud.Categoria ?? string.Empty).Trim();
        if (categoriaLimpia.Length > 0)
            categoriaLimpia = (await repositorio.CategoriasAsync(ct).ConfigureAwait(false))
                .FirstOrDefault(c => string.Equals(c, categoriaLimpia, StringComparison.OrdinalIgnoreCase)) ?? categoriaLimpia;

        ServicioCatalogo? servicio = null;
        try
        {
            servicio = ServicioCatalogo.Crear(
                solicitud.Codigo ?? string.Empty, solicitud.Nombre ?? string.Empty, categoriaLimpia,
                proveedor?.Id ?? Guid.NewGuid(), usuario, ahora, parametros, solicitud.Url, solicitud.Metodo, campos);
        }
        catch (ArgumentException ex)
        {
            Agregar(errores, Campo(ex.ParamName), SinParametro(ex));
        }

        if (servicio is not null && proveedor is not null && !string.IsNullOrWhiteSpace(solicitud.PruebaContrato))
        {
            var motivoPrueba = sello is null
                ? SelloPruebaContrato.MensajeNoVale
                : sello.Aplicar(servicio, solicitud.PruebaContrato, usuario, nuevo ? proveedor : null);
            if (motivoPrueba is not null)
                Agregar(errores, SelloPruebaContrato.Campo, motivoPrueba);
        }

        if (errores.Count > 0 || servicio is null || proveedor is null)
            return ResultadoAlta.Fallo(ResultadoAltaTipo.Invalido, errores);

        // La llave del proveedor nuevo va a core-consultas, nunca a IRUC (ADR-0065 opción B). Se registra dentro de la misma
        // transacción que el proveedor y el servicio: si la llave no se registra, no queda nada publicado. Es del proveedor
        // (tenant vacío): sirve a todas las empresas habilitadas.
        var llave = nuevo && proveedor.TipoAutenticacion != TipoAutenticacion.Ninguna ? solicitud.ProveedorNuevo!.Credencial! : null;
        try
        {
            if (nuevo)
            {
                await repositorio.AgregarServicioConProveedorNuevoAsync(proveedor, servicio, async token =>
                {
                    if (llave is null) return;
                    var (guardada, _) = await guardador.GuardarAsync(Guid.Empty, proveedor.Id, llave, token).ConfigureAwait(false);
                    if (!guardada) throw new CredencialNoRegistradaException();
                }, ct).ConfigureAwait(false);
            }
            else
            {
                await repositorio.AgregarServicioAsync(servicio, ct).ConfigureAwait(false);
            }
        }
        catch (CredencialNoRegistradaException)
        {
            Agregar(errores, "proveedorNuevo.credencial", MensajeClaveNoRegistrada);
            return ResultadoAlta.Fallo(ResultadoAltaTipo.Invalido, errores);
        }
        catch (global::Grpc.Core.RpcException)
        {
            Agregar(errores, "proveedorNuevo.credencial", MensajeClaveNoRegistrada);
            return ResultadoAlta.Fallo(ResultadoAltaTipo.Invalido, errores);
        }
        catch (CodigoServicioDuplicadoException ex)
        {
            Agregar(errores, "codigo", ex.Message);
            return ResultadoAlta.Fallo(ResultadoAltaTipo.CodigoDuplicado, errores);
        }
        catch (ProveedorDuplicadoException ex)
        {
            Agregar(errores, "proveedorNuevo.nombre", ex.Message);
            return ResultadoAlta.Fallo(ResultadoAltaTipo.ProveedorDuplicado, errores);
        }
        catch (ProveedorInexistenteException)
        {
            Agregar(errores, "proveedorId", "El proveedor indicado no existe.");
            return ResultadoAlta.Fallo(ResultadoAltaTipo.Invalido, errores);
        }

        Publicado(logger, servicio.Codigo, proveedor.Id, nuevo, null);
        return new ResultadoAlta(ResultadoAltaTipo.Publicado, servicio, proveedor, new Dictionary<string, string[]>());
    }

    /// <summary>Parámetros del formulario ya recortados y en la forma en que se guardan.</summary>
    internal static List<ParametroServicio> LeerParametros(IReadOnlyList<ParametroSolicitud>? parametros) => (parametros ?? []).Select(p => new ParametroServicio(
        (p.Nombre ?? string.Empty).Trim(), (p.Origen ?? string.Empty).Trim().ToLowerInvariant(), (p.Etiqueta ?? string.Empty).Trim(),
        (p.ValorFijo ?? string.Empty).Trim(), (p.Ubicacion ?? string.Empty).Trim().ToLowerInvariant())).ToList();

    internal static List<CampoMapeo> LeerMapeo(IReadOnlyList<CampoMapeoSolicitud>? mapeo) =>
        (mapeo ?? []).Select(c => new CampoMapeo((c.CampoProveedor ?? string.Empty).Trim(), (c.CampoIruc ?? string.Empty).Trim())).ToList();

    internal const string MensajeClaveNoRegistrada = "No se pudo registrar la clave en FLIT Consultas. No se guardó nada. Intente de nuevo.";

    internal static Proveedor? CrearProveedorNuevo(ProveedorNuevoSolicitud pn, string usuario, DateTimeOffset ahora, Dictionary<string, List<string>> errores)
    {
        var tipo = TipoAutenticacion.Ninguna;
        if (!Enum.TryParse(pn.TipoAutenticacion, ignoreCase: true, out tipo) || !Enum.IsDefined(tipo))
        {
            Agregar(errores, "proveedorNuevo.tipoAutenticacion", $"Tipo de autenticación no válido. Valores: {string.Join(", ", Enum.GetNames<TipoAutenticacion>())}.");
            tipo = TipoAutenticacion.Ninguna;
        }
        else
        {
            var motivo = ReglasCredencial.Motivo(tipo, pn.Credencial);
            if (motivo is not null)
                Agregar(errores, "proveedorNuevo.credencial", motivo);
        }

        Proveedor? proveedor = null;
        try
        {
            proveedor = Proveedor.Crear(pn.Nombre ?? string.Empty, pn.UrlBase ?? string.Empty, tipo, null, usuario, ahora);
        }
        catch (ArgumentException ex)
        {
            Agregar(errores, "proveedorNuevo." + Campo(ex.ParamName), SinParametro(ex));
        }

        return proveedor;
    }

    private static void Agregar(Dictionary<string, List<string>> errores, string campo, string motivo)
    {
        if (!errores.TryGetValue(campo, out var lista))
            errores[campo] = lista = [];
        lista.Add(motivo);
    }

    private static string Campo(string? parametro) => parametro switch
    {
        "urlBase" => "urlBase",
        "nombre" => "nombre",
        "categoria" => "categoria",
        "codigo" => "codigo",
        "proveedorId" => "proveedorId",
        "url" => "url",
        "metodo" => "metodo",
        "mapeo" => "mapeo",
        _ => parametro ?? "solicitud",
    };

    // ArgumentException.Message agrega "(Parameter 'x')"; el motivo para el usuario es solo el texto.
    private static string SinParametro(ArgumentException ex)
    {
        var i = ex.Message.IndexOf(" (Parameter", StringComparison.Ordinal);
        if (i < 0)
            i = ex.Message.IndexOf(" (Par", StringComparison.Ordinal);
        return i > 0 ? ex.Message[..i] : ex.Message;
    }
}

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

/// <summary>Formulario de alta: un proveedor existente (<see cref="ProveedorId"/>) o uno nuevo, no ambos.</summary>
public sealed class AltaServicioSolicitud
{
    public string? Codigo { get; init; }
    public string? Nombre { get; init; }
    public string? Categoria { get; init; }
    public Guid? ProveedorId { get; init; }
    public ProveedorNuevoSolicitud? ProveedorNuevo { get; init; }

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
public sealed class AltaServicioHandler(ICatalogoRepositorio repositorio, ICredencialesProveedor credenciales, TimeProvider reloj, ILogger<AltaServicioHandler> logger)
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

        ServicioCatalogo? servicio = null;
        try
        {
            servicio = ServicioCatalogo.Crear(
                solicitud.Codigo ?? string.Empty, solicitud.Nombre ?? string.Empty, solicitud.Categoria ?? string.Empty,
                proveedor?.Id ?? Guid.NewGuid(), usuario, ahora);
        }
        catch (ArgumentException ex)
        {
            Agregar(errores, Campo(ex.ParamName), SinParametro(ex));
        }

        if (errores.Count > 0 || servicio is null || proveedor is null)
            return ResultadoAlta.Fallo(ResultadoAltaTipo.Invalido, errores);

        try
        {
            if (nuevo)
                await repositorio.AgregarServicioConProveedorNuevoAsync(proveedor, servicio, ct).ConfigureAwait(false);
            else
                await repositorio.AgregarServicioAsync(servicio, ct).ConfigureAwait(false);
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

    private Proveedor? CrearProveedorNuevo(ProveedorNuevoSolicitud pn, string usuario, DateTimeOffset ahora, Dictionary<string, List<string>> errores)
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

        if (proveedor is not null && errores.Count == 0 && tipo != TipoAutenticacion.Ninguna)
            credenciales.Proteger(proveedor, new CredencialSecreta(pn.Credencial!));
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

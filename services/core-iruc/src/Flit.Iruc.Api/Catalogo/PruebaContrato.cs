using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>Configuración del servicio tal como está en el formulario; el dato de ejemplo NO viene del cliente.</summary>
public sealed class ProbarContratoSolicitud
{
    public string? Codigo { get; init; }
    public Guid? ProveedorId { get; init; }
    /// <summary>Proveedor aún sin guardar (alternativa a <see cref="ProveedorId"/>): no se crea ni se guarda su credencial.</summary>
    public ProveedorNuevoSolicitud? ProveedorNuevo { get; init; }
    public string? Url { get; init; }
    public string? Metodo { get; init; }
    public IReadOnlyList<ParametroSolicitud>? Parametros { get; init; }
    /// <summary>La prueba lo ignora: se consulta la respuesta completa y el mapeo se elige después.</summary>
    public IReadOnlyList<CampoMapeoSolicitud>? Mapeo { get; init; }

    public override string ToString() => $"ProbarContratoSolicitud({Codigo})";
}

public enum ResultadoPruebaContrato
{
    Probado,
    Invalido,
    DemasiadasPruebas,
    NoConfigurada,
    ProveedorNoResponde,
}

/// <summary>Campo de la respuesta que se puede elegir en el mapeo. Tipo: texto, numero, sino, lista, objeto o nulo.</summary>
public sealed record CampoRespuesta(string Ruta, string Tipo);

/// <summary>
/// Contrato ya enmascarado, el comprobante que se envía al guardar para que quede como «probado» y los campos elegibles.
/// </summary>
/// <summary><see cref="RespuestaReal"/> es lo que devolvió el proveedor, sin enmascarar: solo viaja a quien prueba (Super Admin); no se guarda,
/// no entra en el sello ni en los logs, y el contrato que ven los clientes sigue con valores de ejemplo.</summary>
public sealed record PruebaContratoRespuesta(ContratoVista Contrato, string PruebaContrato, IReadOnlyList<CampoRespuesta> Campos, JsonNode? RespuestaReal);

public sealed record ResultadoContrato(
    ResultadoPruebaContrato Tipo, string Mensaje, PruebaContratoRespuesta? Valor = null, IReadOnlyDictionary<string, string[]>? Errores = null);

/// <summary>
/// Límite de pruebas por usuario en una ventana deslizante de un minuto. Vive en memoria: con varias réplicas el límite es por
/// réplica.
/// </summary>
public sealed class LimiteDePruebas(TimeProvider reloj)
{
    public const int Maximo = 10;
    private static readonly TimeSpan Ventana = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _porUsuario = new(StringComparer.Ordinal);
    private readonly Lock _candado = new();

    public bool Permitir(string usuario)
    {
        var ahora = reloj.GetUtcNow();
        lock (_candado)
        {
            if (!_porUsuario.TryGetValue(usuario, out var usos))
                _porUsuario[usuario] = usos = new Queue<DateTimeOffset>();
            while (usos.Count > 0 && ahora - usos.Peek() >= Ventana)
                usos.Dequeue();
            if (usos.Count >= Maximo)
                return false;
            usos.Enqueue(ahora);
            return true;
        }
    }
}

/// <summary>
/// Comprobante de una prueba exitosa. El servidor cifra y autentica la respuesta completa ya enmascarada junto con quién probó,
/// cuándo y sobre qué consulta: así quien guarda no puede fabricar un contrato «probado» ni meter datos sin enmascarar. El
/// mapeo y el código no hacen parte de la consulta: se eligen después de probar y el contrato se arma al guardar.
/// </summary>
public sealed class SelloPruebaContrato(Func<ICifradorCredenciales> cifrador, TimeProvider reloj)
{
    public const string Campo = "pruebaContrato";
    public const string MensajeNoVale = "La prueba ya no corresponde a esta configuración o venció. Vuelva a probar y guarde.";
    public const string MensajeSinCampos = "La respuesta del proveedor no es JSON: no se pueden elegir campos. Quítelos y guarde.";
    private const string Contexto = "iruc.catalog_services.contrato-probado";
    private static readonly TimeSpan Vigencia = TimeSpan.FromHours(1);

    private sealed record Sello(string Huella, string Usuario, DateTimeOffset ProbadoEn, string Datos, bool EsJson);

    /// <summary>
    /// Un proveedor guardado se identifica por su id; uno nuevo aún no lo tiene definitivo, así que se identifica por su URL
    /// base y su tipo de autenticación.
    /// </summary>
    private static string Huella(ServicioCatalogo servicio, Proveedor? proveedorNuevo) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            ProveedorId = proveedorNuevo is null ? servicio.ProveedorId : (Guid?)null,
            UrlBase = proveedorNuevo?.UrlBase,
            Autenticacion = proveedorNuevo?.TipoAutenticacion,
            servicio.Url,
            servicio.Metodo,
            servicio.Parametros,
        })));

    /// <param name="datos">Respuesta completa del proveedor, ya enmascarada.</param>
    /// <param name="esJson"><c>false</c> si el proveedor no respondió JSON: ese comprobante no admite mapeo.</param>
    /// <param name="proveedorNuevo">El proveedor, solo si todavía no está guardado.</param>
    public string Sellar(ServicioCatalogo servicio, string usuario, string datos, DateTimeOffset probadoEn, bool esJson = true, Proveedor? proveedorNuevo = null)
    {
        ArgumentNullException.ThrowIfNull(servicio);
        var json = JsonSerializer.Serialize(new Sello(Huella(servicio, proveedorNuevo), usuario, probadoEn, datos, esJson));
        return Convert.ToBase64String(cifrador().Cifrar(json, Contexto));
    }

    /// <summary>
    /// Arma el contrato con el mapeo actual del servicio sobre los datos sellados y lo registra como probado. Si el
    /// comprobante no sirve devuelve el motivo y no cambia nada; <c>null</c> si quedó registrado.
    /// </summary>
    public string? Aplicar(ServicioCatalogo servicio, string comprobante, string usuario, Proveedor? proveedorNuevo = null)
    {
        ArgumentNullException.ThrowIfNull(servicio);
        ArgumentNullException.ThrowIfNull(comprobante);
        Sello? sello;
        try
        {
            sello = JsonSerializer.Deserialize<Sello>(cifrador().Descifrar(Convert.FromBase64String(comprobante), Contexto));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or JsonException or ArgumentException)
        {
            return MensajeNoVale;
        }

        if (sello?.Datos is null || sello.Usuario != usuario || sello.Huella != Huella(servicio, proveedorNuevo) || reloj.GetUtcNow() - sello.ProbadoEn > Vigencia)
            return MensajeNoVale;
        if (!sello.EsJson && servicio.Mapeo.Count > 0)
            return MensajeSinCampos;

        var datos = CampoMapeo.Aplicar(servicio.Mapeo, sello.Datos, out var motivo);
        if (motivo is not null)
            return motivo;
        servicio.RegistrarContrato(GeneradorContrato.Construir(servicio.Codigo, servicio.Parametros, JsonNode.Parse(datos!)),
            OrigenContrato.Probado, sello.ProbadoEn);
        return null;
    }
}

/// <summary>
/// «Probar con un dato de ejemplo» (HU #15197): llama al proveedor real con la empresa de pruebas de FLIT, enmascara en el
/// servidor la respuesta completa y devuelve el contrato y los campos elegibles. La credencial es la guardada en
/// core-consultas o, si el proveedor es nuevo, la del formulario (solo para esa llamada). No reserva cupo, no cobra, no deja
/// historial y no escribe nada en la base. El cuerpo del proveedor, el dato de ejemplo y la credencial nunca se registran ni
/// se devuelven.
/// </summary>
public sealed class ProbarContratoHandler(
    ICatalogoRepositorio catalogo, IProveedorConsulta proveedorConsulta, LimiteDePruebas limite, SelloPruebaContrato sello,
    IConfiguration configuration, TimeProvider reloj, ILogger<ProbarContratoHandler> logger)
{
    public const string ClaveTenant = "Iruc:ContratoPrueba:TenantId";
    public const string ClaveDato = "Iruc:ContratoPrueba:Dato";
    public const string SeccionDatos = "Iruc:ContratoPrueba:Datos";
    public const string MensajeSinRespuesta = "El proveedor no respondió. El contrato guardado no cambió.";

    public TimeSpan TiempoMaximo { get; init; } = TimeSpan.FromSeconds(15);

    public async Task<ResultadoContrato> EjecutarAsync(ProbarContratoSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var errores = new Dictionary<string, string[]>();
        var parametros = AltaServicioHandler.LeerParametros(solicitud.Parametros);
        if (ParametroServicio.Validar(parametros) is { } motivoParametros)
            errores["parametros"] = [motivoParametros];
        if (string.IsNullOrWhiteSpace(solicitud.Url))
            errores["url"] = ["Indique la URL del endpoint del proveedor."];
        if (string.IsNullOrWhiteSpace(solicitud.Metodo))
            errores["metodo"] = ["Elija el método de la consulta: GET o POST."];

        Proveedor? proveedor = null;
        var nuevo = solicitud.ProveedorNuevo;
        if (nuevo is not null && solicitud.ProveedorId is not null)
            errores["proveedor"] = ["Indique un proveedor existente o uno nuevo, no ambos."];
        else if (nuevo is not null)
        {
            var delProveedor = new Dictionary<string, List<string>>();
            proveedor = AltaServicioHandler.CrearProveedorNuevo(new ProveedorNuevoSolicitud
            {
                // El nombre no interviene en la consulta: se puede probar antes de escribirlo.
                Nombre = string.IsNullOrWhiteSpace(nuevo.Nombre) ? "Proveedor de prueba" : nuevo.Nombre,
                UrlBase = nuevo.UrlBase,
                TipoAutenticacion = nuevo.TipoAutenticacion,
                Credencial = nuevo.Credencial,
            }, usuario, reloj.GetUtcNow(), delProveedor);
            foreach (var (campo, motivos) in delProveedor)
                errores[campo] = [.. motivos];
        }
        else
        {
            if (solicitud.ProveedorId is { } id && id != Guid.Empty)
                proveedor = await catalogo.ObtenerProveedorAsync(id, ct).ConfigureAwait(false);
            if (proveedor is null)
                errores["proveedorId"] = ["Para probar, elija un proveedor guardado o complete los datos de uno nuevo."];
        }

        ServicioCatalogo? servicio = null;
        if (errores.Count == 0)
        {
            try
            {
                // Sin mapeo: se prueba la respuesta completa. Sin código todavía, uno provisional.
                servicio = ServicioCatalogo.Crear(string.IsNullOrWhiteSpace(solicitud.Codigo) ? "NUEVO-SERVICIO" : solicitud.Codigo,
                    "Prueba de contrato", "Prueba", proveedor!.Id, usuario, reloj.GetUtcNow(), parametros, solicitud.Url, solicitud.Metodo);
            }
            catch (ArgumentException ex)
            {
                errores[ex.ParamName ?? "solicitud"] = [ex.Message.Split(" (Par")[0]];
            }
        }

        if (servicio is null || proveedor is null)
            return new ResultadoContrato(ResultadoPruebaContrato.Invalido, "No se pudo probar: revise los datos.", Errores: errores);

        var clave = servicio.Parametros.FirstOrDefault(p => p.Origen == ParametroServicio.OrigenUsuario)?.Nombre ?? GeneradorContrato.CampoDatoRespaldo;
        var dato = configuration[$"{SeccionDatos}:{clave}"] is { Length: > 0 } propio ? propio : configuration[ClaveDato];
        if (!Guid.TryParse(configuration[ClaveTenant], out var empresaPruebas) || empresaPruebas == Guid.Empty || string.IsNullOrWhiteSpace(dato))
            return new ResultadoContrato(ResultadoPruebaContrato.NoConfigurada, "La empresa de pruebas de FLIT o el dato de ejemplo no están configurados en este ambiente.");

        if (!limite.Permitir(usuario))
            return new ResultadoContrato(ResultadoPruebaContrato.DemasiadasPruebas, $"Llegó al límite de {LimiteDePruebas.Maximo} pruebas por minuto. Espere un momento.");

        var credencialPrueba = nuevo is not null && proveedor.TipoAutenticacion != TipoAutenticacion.Ninguna ? nuevo.Credencial : null;
        var datos = await ConsultarYEnmascararAsync(proveedor, servicio, empresaPruebas, usuario, dato.Trim(), credencialPrueba, ct).ConfigureAwait(false);
        if (datos.Error is { } error)
            return new ResultadoContrato(ResultadoPruebaContrato.ProveedorNoResponde, error);

        var probadoEn = reloj.GetUtcNow();
        var contrato = GeneradorContrato.Construir(servicio.Codigo, servicio.Parametros, datos.Datos);
        servicio.RegistrarContrato(contrato, OrigenContrato.Probado, probadoEn);
        var comprobante = sello.Sellar(servicio, usuario, datos.Datos?.ToJsonString() ?? "null", probadoEn, datos.EsJson,
            nuevo is null ? null : proveedor);
        return new ResultadoContrato(ResultadoPruebaContrato.Probado, "Contrato probado con el proveedor.",
            new PruebaContratoRespuesta(ContratoVista.De(servicio), comprobante, datos.Campos, datos.Real));
    }

    private sealed record Consultado(JsonNode? Datos, IReadOnlyList<CampoRespuesta> Campos, bool EsJson, string? Error)
    {
        public JsonNode? Real { get; init; }

        public static Consultado Fallo(string error) => new(null, [], false, error);
    }

    private async Task<Consultado> ConsultarYEnmascararAsync(
        Proveedor proveedor, ServicioCatalogo servicio, Guid empresaPruebas, string usuario, string dato, string? credencialPrueba, CancellationToken ct)
    {
        using var limiteTiempo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limiteTiempo.CancelAfter(TiempoMaximo);
        try
        {
            var respuesta = await proveedorConsulta.ProbarAsync(proveedor, servicio, empresaPruebas, usuario, dato, credencialPrueba, limiteTiempo.Token)
                .WaitAsync(limiteTiempo.Token).ConfigureAwait(false);
            if (!respuesta.Exitosa || string.IsNullOrWhiteSpace(respuesta.Cuerpo))
                return Consultado.Fallo(MensajeSinRespuesta);

            try
            {
                using var json = JsonDocument.Parse(respuesta.Cuerpo);
                return new Consultado(EnmascaradorContrato.Enmascarar(json.RootElement), EnmascaradorContrato.Campos(json.RootElement), true, null) { Real = JsonNode.Parse(respuesta.Cuerpo) };
            }
            catch (JsonException)
            {
                // Respuesta que no es JSON: se sabe que es texto, nada más, y no hay campos para elegir.
                return new Consultado(JsonValue.Create(GeneradorContrato.TextoEjemplo), [], false, null) { Real = JsonValue.Create(respuesta.Cuerpo) };
            }
        }
#pragma warning disable CA1031 // Cualquier falla del proveedor o del transporte es «no respondió»; se registra sin el dato ni el cuerpo.
        catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            // Solo el tipo: el mensaje de la excepción podría traer parte de la respuesta del proveedor.
            logger.ErrorSinSecretos("Prueba de contrato con el proveedor", new InvalidOperationException(ex.GetType().Name), dato);
            return Consultado.Fallo(MensajeSinRespuesta);
        }
    }
}

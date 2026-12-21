using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>Configuración del servicio tal como está en el formulario; el dato de ejemplo NO viene del cliente.</summary>
public sealed class ProbarContratoSolicitud
{
    public string? Codigo { get; init; }
    public Guid? ProveedorId { get; init; }
    public string? Url { get; init; }
    public string? Metodo { get; init; }
    public IReadOnlyList<ParametroSolicitud>? Parametros { get; init; }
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

/// <summary>Contrato ya enmascarado más el comprobante que se envía al guardar para que quede como «probado».</summary>
public sealed record PruebaContratoRespuesta(ContratoVista Contrato, string PruebaContrato);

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
/// Comprobante de una prueba exitosa. El servidor cifra y autentica el contrato enmascarado junto con quién probó, cuándo y
/// sobre qué configuración: así quien guarda no puede fabricar un contrato «probado» ni meter datos sin enmascarar.
/// </summary>
public sealed class SelloPruebaContrato(Func<ICifradorCredenciales> cifrador, TimeProvider reloj)
{
    public const string Campo = "pruebaContrato";
    public const string MensajeNoVale = "La prueba ya no corresponde a esta configuración o venció. Vuelva a probar y guarde.";
    private const string Contexto = "iruc.catalog_services.contrato-probado";
    private static readonly TimeSpan Vigencia = TimeSpan.FromHours(1);

    private sealed record Sello(string Huella, string Usuario, DateTimeOffset ProbadoEn, string Contrato);

    public string Sellar(ServicioCatalogo servicio, string usuario, string contrato, DateTimeOffset probadoEn)
    {
        ArgumentNullException.ThrowIfNull(servicio);
        var json = JsonSerializer.Serialize(new Sello(servicio.HuellaContrato(), usuario, probadoEn, contrato));
        return Convert.ToBase64String(cifrador().Cifrar(json, Contexto));
    }

    /// <summary>Registra el contrato probado en el servicio. <c>false</c> si el comprobante no sirve: no cambia nada.</summary>
    public bool Aplicar(ServicioCatalogo servicio, string comprobante, string usuario)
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
            return false;
        }

        if (sello is null || sello.Usuario != usuario || sello.Huella != servicio.HuellaContrato() || reloj.GetUtcNow() - sello.ProbadoEn > Vigencia)
            return false;
        servicio.RegistrarContrato(sello.Contrato, OrigenContrato.Probado, sello.ProbadoEn);
        return true;
    }
}

/// <summary>
/// «Probar con un dato de ejemplo» (HU #15197): llama al proveedor real con la credencial de la empresa de pruebas de FLIT (la
/// guarda core-consultas), enmascara en el servidor y devuelve el contrato. No reserva cupo, no cobra, no deja historial y no
/// escribe nada en la base. El cuerpo del proveedor y el dato de ejemplo nunca se registran ni se devuelven.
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
        if (solicitud.ProveedorId is { } id && id != Guid.Empty)
            proveedor = await catalogo.ObtenerProveedorAsync(id, ct).ConfigureAwait(false);
        if (proveedor is null)
            errores["proveedorId"] = ["Para probar, elija un proveedor ya guardado. Si es nuevo, guarde el servicio y pruébelo desde su edición."];

        ServicioCatalogo? servicio = null;
        if (errores.Count == 0)
        {
            try
            {
                servicio = ServicioCatalogo.Crear(solicitud.Codigo ?? string.Empty, "Prueba de contrato", "Prueba", proveedor!.Id, usuario,
                    reloj.GetUtcNow(), parametros, solicitud.Url, solicitud.Metodo, AltaServicioHandler.LeerMapeo(solicitud.Mapeo));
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

        var datos = await ConsultarYEnmascararAsync(proveedor, servicio, empresaPruebas, usuario, dato.Trim(), ct).ConfigureAwait(false);
        if (datos.Error is { } error)
            return new ResultadoContrato(ResultadoPruebaContrato.ProveedorNoResponde, error);

        var probadoEn = reloj.GetUtcNow();
        var contrato = GeneradorContrato.Construir(servicio.Codigo, servicio.Parametros, datos.Datos);
        servicio.RegistrarContrato(contrato, OrigenContrato.Probado, probadoEn);
        return new ResultadoContrato(ResultadoPruebaContrato.Probado, "Contrato probado con el proveedor.",
            new PruebaContratoRespuesta(ContratoVista.De(servicio), sello.Sellar(servicio, usuario, contrato, probadoEn)));
    }

    private async Task<(System.Text.Json.Nodes.JsonNode? Datos, string? Error)> ConsultarYEnmascararAsync(
        Proveedor proveedor, ServicioCatalogo servicio, Guid empresaPruebas, string usuario, string dato, CancellationToken ct)
    {
        using var limiteTiempo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limiteTiempo.CancelAfter(TiempoMaximo);
        try
        {
            var respuesta = await proveedorConsulta.ConsultarAsync(proveedor, servicio, empresaPruebas, usuario, dato, limiteTiempo.Token)
                .WaitAsync(limiteTiempo.Token).ConfigureAwait(false);
            if (!respuesta.Exitosa || string.IsNullOrWhiteSpace(respuesta.Cuerpo))
                return (null, MensajeSinRespuesta);

            var mapeado = CampoMapeo.Aplicar(servicio.Mapeo, respuesta.Cuerpo, out var motivoMapeo);
            if (motivoMapeo is not null)
                return (null, motivoMapeo);
            try
            {
                using var json = JsonDocument.Parse(mapeado!);
                var confiables = servicio.Mapeo.Select(m => m.CampoIruc).ToHashSet(StringComparer.Ordinal);
                return (EnmascaradorContrato.Enmascarar(json.RootElement, confiables), null);
            }
            catch (JsonException)
            {
                // Respuesta que no es JSON (solo posible sin mapeo): se sabe que es texto, nada más.
                return (System.Text.Json.Nodes.JsonValue.Create(GeneradorContrato.TextoEjemplo), null);
            }
        }
#pragma warning disable CA1031 // Cualquier falla del proveedor o del transporte es «no respondió»; se registra sin el dato ni el cuerpo.
        catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            // Solo el tipo: el mensaje de la excepción podría traer parte de la respuesta del proveedor.
            logger.ErrorSinSecretos("Prueba de contrato con el proveedor", new InvalidOperationException(ex.GetType().Name), dato);
            return (null, MensajeSinRespuesta);
        }
    }
}

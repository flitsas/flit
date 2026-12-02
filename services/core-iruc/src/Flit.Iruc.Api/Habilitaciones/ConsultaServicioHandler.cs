using System.Net.Http.Json;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

public sealed class ConsultarSolicitud
{
    public string? Dato { get; init; }

    /// <summary><c>web</c> (por defecto) o <c>api</c>.</summary>
    public string? Origen { get; init; }

    /// <summary>El dato consultado es personal: ni el log ni la representación en texto lo muestran.</summary>
    public override string ToString() => "ConsultarSolicitud(***)";
}

public enum ResultadoConsulta
{
    Exitosa,
    Invalida,
    ServicioNoDisponible,

    /// <summary>El cliente no tiene credencial propia ante el proveedor (HU #14865): la consulta no salió.</summary>
    SinCredencial,
    CupoAgotado,

    /// <summary>El proveedor falló: el cupo reservado se devolvió y no se cobró.</summary>
    ProveedorFallo,

    /// <summary>El contador de cupos no respondió: no se reservó nada, la consulta no salió.</summary>
    ContadorNoDisponible,
}

public sealed record RespuestaConsulta(ResultadoConsulta Resultado, string Mensaje, string? Datos = null, long? CupoRestante = null);

/// <summary>
/// Consulta rápida de un servicio (HUs #14856, #14857 y #14865). Orden: servicio y habilitación vigentes → credencial propia del
/// cliente → reserva atómica de un cupo (core-consultas) → proveedor. Si el proveedor falla, el cupo vuelve y nada se cobra.
/// Solo se guarda quién consultó, desde dónde y cómo terminó: el dato consultado y la respuesta del proveedor no se guardan ni se
/// registran. Un fallo guardando el registro o el aviso nunca tumba la consulta.
/// </summary>
public sealed class ConsultaServicioHandler(
    ICatalogoRepositorio catalogo, IPreciosRepositorio precios, IHabilitacionesRepositorio habilitaciones, IConsumosRepositorio consumos,
    CredencialesClienteHandler credenciales, IContadorCupos contador, IProveedorConsulta proveedorConsulta, TimeProvider reloj, ILogger<ConsultaServicioHandler> logger)
{
    public const int LargoMaximoDato = 100;

    public async Task<RespuestaConsulta> EjecutarAsync(Alcance quien, string codigoServicio, ConsultarSolicitud solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        ArgumentNullException.ThrowIfNull(solicitud);
        if (quien.TenantId is not { } tenantId || string.IsNullOrEmpty(quien.Usuario))
            return new RespuestaConsulta(ResultadoConsulta.Invalida, "La consulta se hace a nombre de una compañía.");
        var dato = solicitud.Dato?.Trim();
        if (string.IsNullOrEmpty(dato) || dato.Length > LargoMaximoDato || dato.Any(char.IsControl))
            return new RespuestaConsulta(ResultadoConsulta.Invalida, $"Indique el dato a consultar (máximo {LargoMaximoDato} caracteres).");
        var origen = string.IsNullOrWhiteSpace(solicitud.Origen) ? "web" : solicitud.Origen.Trim().ToLowerInvariant();
        if (!Consumo.Origenes.Contains(origen))
            return new RespuestaConsulta(ResultadoConsulta.Invalida, "El origen debe ser web o api.");

        // 1. Servicio habilitado y vigente para ESTA compañía (los pausados no se consultan).
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        var h = servicio is null ? null : await habilitaciones.ObtenerAsync(tenantId, servicio.Id, ct).ConfigureAwait(false);
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        if (servicio is null || servicio.Proveedor is null || servicio.Estado != EstadoServicio.Activo || h is null || h.Estado != EstadoHabilitacion.Activa || !h.Vigente(hoy))
            return new RespuestaConsulta(ResultadoConsulta.ServicioNoDisponible, "El servicio no está habilitado para su compañía.");

        // 2. Credencial propia del cliente: sin ella la consulta no sale al proveedor ni gasta cupo.
        var credencial = await credenciales.ResolverAsync(tenantId, servicio.Proveedor, ct).ConfigureAwait(false);
        if (credencial.Estado == EstadoCredencialCliente.Faltante)
            return new RespuestaConsulta(ResultadoConsulta.SinCredencial, "Su compañía no tiene credencial configurada para este proveedor. Contacte a FLIT.");

        // 3. Reserva atómica de un cupo.
        (bool Reservado, CupoContador Estado) reserva;
        try
        {
            reserva = await ReservarAsync(h, servicio.Codigo, ct).ConfigureAwait(false);
        }
        catch (ContadorNoDisponibleException ex)
        {
            IrucLog.ContadorNoLeido(logger, servicio.Codigo, ex);
            return new RespuestaConsulta(ResultadoConsulta.ContadorNoDisponible, "No se pudo verificar el cupo. Intente de nuevo en un momento.");
        }

        if (!reserva.Reservado)
            return new RespuestaConsulta(ResultadoConsulta.CupoAgotado, "El cupo de este servicio se agotó.", CupoRestante: 0);

        // 4. Proveedor. Cualquier falla (o cancelación) devuelve el cupo reservado.
        RespuestaProveedor respuesta;
        try
        {
            respuesta = await proveedorConsulta.ConsultarAsync(servicio.Proveedor, credencial.Credencial, dato, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Cualquier error del proveedor es "fallo del proveedor": se devuelve el cupo y se registra sin el dato.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            logger.ErrorSinSecretos("Consulta al proveedor", ex, dato, credencial.Credencial?.Revelar());
            respuesta = new RespuestaProveedor(false, null, null);
        }
        catch (OperationCanceledException)
        {
            await DevolverAsync(servicio.Codigo, tenantId).ConfigureAwait(false);
            throw;
        }

        if (!respuesta.Exitosa)
        {
            await DevolverAsync(servicio.Codigo, tenantId).ConfigureAwait(false);
            await RegistrarAsync(h, quien.Usuario, origen, ResultadoConsumo.Fallida, 0m, servicio.Codigo, null).ConfigureAwait(false);
            return new RespuestaConsulta(ResultadoConsulta.ProveedorFallo, "El proveedor no pudo atender la consulta. No se descontó de su cupo.", CupoRestante: Restante(h, reserva.Estado, devuelto: true));
        }

        var costo = (await precios.ObtenerPrecioBaseAsync(servicio.Id, ct).ConfigureAwait(false))?.Valor ?? 0m;
        await RegistrarAsync(h, quien.Usuario, origen, ResultadoConsumo.Exitosa, costo, servicio.Codigo, reserva.Estado).ConfigureAwait(false);
        return new RespuestaConsulta(ResultadoConsulta.Exitosa, "Consulta realizada.", respuesta.Cuerpo, Restante(h, reserva.Estado, devuelto: false));
    }

    private async Task<(bool Reservado, CupoContador Estado)> ReservarAsync(Habilitacion h, string servicio, CancellationToken ct)
    {
        var r = await contador.ReservarAsync(h.TenantId, servicio, ct).ConfigureAwait(false);
        if (r.Reservado || r.Estado.Total >= h.CupoTotal)
            return r;

        // El contador quedó por debajo de lo vendido (una recarga cuya sincronización falló): se repara y se reintenta una vez.
        await contador.FijarTotalAsync(h.TenantId, servicio, h.CupoTotal, ct).ConfigureAwait(false);
        return await contador.ReservarAsync(h.TenantId, servicio, ct).ConfigureAwait(false);
    }

    private static long Restante(Habilitacion h, CupoContador estado, bool devuelto) =>
        Math.Max(0, Math.Max(h.CupoTotal, estado.Total) - estado.Consumido + (devuelto ? 1 : 0));

    private async Task DevolverAsync(string servicio, Guid tenantId)
    {
        try
        {
            await contador.DevolverAsync(tenantId, servicio, CancellationToken.None).ConfigureAwait(false);
        }
        catch (ContadorNoDisponibleException ex)
        {
            IrucLog.CupoNoDevuelto(logger, servicio, ex);
        }
    }

    /// <summary>Guarda el consumo (sin el dato) y, si corresponde, el aviso del 80 % o del 100 %. Nada de esto tumba la consulta.</summary>
    private async Task RegistrarAsync(Habilitacion h, string usuario, string origen, ResultadoConsumo resultado, decimal costo, string servicio, CupoContador? estado)
    {
        try
        {
            consumos.Agregar(Consumo.Registrar(h, usuario, origen, resultado, costo, reloj.GetUtcNow()));
            await consumos.GuardarAsync(CancellationToken.None).ConfigureAwait(false);
            if (estado is not null)
                await AvisarSiCorrespondeAsync(h, estado).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // El registro de consumo y los avisos nunca tumban la consulta (el cupo ya se movió).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            IrucLog.ConsumoNoGuardado(logger, servicio, ex);
        }
    }

    /// <summary>
    /// Aviso al llegar al 80 % o al 100 %, una sola vez por ciclo: si ya hay uno de este ciclo con umbral igual o mayor, no se
    /// crea otro. Si se cruzan los dos umbrales a la vez, solo se avisa el mayor.
    /// </summary>
    private async Task AvisarSiCorrespondeAsync(Habilitacion h, CupoContador estado)
    {
        var total = Math.Max(h.CupoTotal, estado.Total);
        var umbral = EstadoDeCupo.Alcanza(total, estado.Consumido, EstadoDeCupo.UmbralAgotada) ? EstadoDeCupo.UmbralAgotada
            : EstadoDeCupo.Alcanza(total, estado.Consumido, EstadoDeCupo.UmbralPorAgotarse) ? EstadoDeCupo.UmbralPorAgotarse : 0;
        if (umbral == 0 || await consumos.ExisteAvisoAsync(h.Id, h.Ciclo, umbral, CancellationToken.None).ConfigureAwait(false))
            return;
        consumos.Agregar(AvisoCupo.Crear(h, umbral, estado.Consumido, reloj.GetUtcNow()));
        await consumos.GuardarAvisoAsync(CancellationToken.None).ConfigureAwait(false);
    }
}

/// <summary>
/// Cliente HTTP del proveedor: <c>POST {UrlBase}</c> con <c>{"dato": …}</c> y la credencial del cliente en el encabezado que
/// corresponde al tipo de autenticación; sin redirecciones y con la guarda contra la red interna. El contrato exacto de cada
/// proveedor no está definido todavía (pendiente de la HU de integración): este es el formato genérico.
/// </summary>
public sealed class ProveedorConsultaHttp(HttpClient http, ILogger<ProveedorConsultaHttp> logger) : IProveedorConsulta
{
    public const string ClienteNombre = "iruc-consulta-proveedor";

    public async Task<RespuestaProveedor> ConsultarAsync(Proveedor proveedor, CredencialSecreta? credencial, string dato, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(proveedor);
        using var peticion = new HttpRequestMessage(HttpMethod.Post, proveedor.UrlBase) { Content = JsonContent.Create(new { dato }) };
        ProbadorConexionHttp.Aplicar(peticion, proveedor.TipoAutenticacion, credencial);
        try
        {
            using var respuesta = await http.SendAsync(peticion, ct).ConfigureAwait(false);
            if (!respuesta.IsSuccessStatusCode)
                return new RespuestaProveedor(false, null, (int)respuesta.StatusCode);
            return new RespuestaProveedor(true, await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false), (int)respuesta.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.ErrorSinSecretos("Consulta al proveedor", ex, dato, credencial?.Revelar());
            return new RespuestaProveedor(false, null, null);
        }
    }
}

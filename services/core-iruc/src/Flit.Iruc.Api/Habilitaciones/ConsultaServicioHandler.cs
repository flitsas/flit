using System.Text.Json;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

public sealed class ConsultarSolicitud
{
    /// <summary>Dato genérico (respaldo): se usa si el cuerpo no trae el campo que define el servicio.</summary>
    public string? Dato { get; init; }

    /// <summary>Campos del cuerpo tal cual los envió el cliente de API. El que define el servicio (p. ej. «cedula») es el dato.</summary>
    public IReadOnlyDictionary<string, string>? Campos { get; init; }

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

/// <summary><see cref="Codigo"/> solo se fija donde el resultado no basta para saberlo (400 por el dato frente a otros 400).</summary>
public sealed record RespuestaConsulta(ResultadoConsulta Resultado, string Mensaje, string? Datos = null, long? CupoRestante = null, string? Codigo = null);

/// <summary>
/// Consulta rápida de un servicio (HUs #14856, #14857 y #14865). Orden: servicio y habilitación vigentes → credencial propia del
/// cliente → reserva atómica de un cupo (core-consultas) → proveedor. Si el proveedor falla, el cupo vuelve y nada se cobra.
/// Se guarda quién consultó, desde dónde, cómo terminó y el contenido de la consulta (dato y respuesta), cifrado. Un fallo
/// guardando el registro o el aviso nunca tumba la consulta.
/// </summary>
public sealed class ConsultaServicioHandler(
    ICatalogoRepositorio catalogo, IPreciosRepositorio precios, IHabilitacionesRepositorio habilitaciones, IConsumosRepositorio consumos,
    IContadorCupos contador, IProveedorConsulta proveedorConsulta, ICifradorCredenciales cifrador, TimeProvider reloj, ILogger<ConsultaServicioHandler> logger)
{
    public const int LargoMaximoDato = 100;

    public async Task<RespuestaConsulta> EjecutarAsync(Alcance quien, string codigoServicio, ConsultarSolicitud solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        ArgumentNullException.ThrowIfNull(solicitud);
        if (quien.TenantId is not { } tenantId || string.IsNullOrEmpty(quien.Usuario))
            return new RespuestaConsulta(ResultadoConsulta.Invalida, "La consulta se hace a nombre de una compañía.");
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        var (dato, nombreDato) = ResolverDato(solicitud, servicio);
        if (string.IsNullOrEmpty(dato) || dato.Length > LargoMaximoDato || dato.Any(char.IsControl))
            return new RespuestaConsulta(ResultadoConsulta.Invalida, MensajeDatoInvalido(nombreDato), Codigo: CodigosErrorConsulta.DatoRequerido);
        var origen = string.IsNullOrWhiteSpace(solicitud.Origen) ? "web" : solicitud.Origen.Trim().ToLowerInvariant();
        if (!Consumo.Origenes.Contains(origen))
            return new RespuestaConsulta(ResultadoConsulta.Invalida, "El origen debe ser web o api.");

        // Modo prueba del Super Admin: prueba los servicios del catálogo sin habilitación, sin cupo, sin cobro y sin historial.
        if (quien.EsSuperAdmin)
            return await PruebaAsync(quien.TenantId ?? Guid.Empty, quien.Usuario, codigoServicio, dato, ct).ConfigureAwait(false);

        // 1. Servicio habilitado y vigente para ESTA compañía (los pausados no se consultan).
        var h = servicio is null ? null : await habilitaciones.ObtenerAsync(tenantId, servicio.Id, ct).ConfigureAwait(false);
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        if (servicio is null || servicio.Proveedor is null || servicio.Estado != EstadoServicio.Activo || h is null || h.Estado != EstadoHabilitacion.Activa || !h.Vigente(hoy))
            return new RespuestaConsulta(ResultadoConsulta.ServicioNoDisponible, "El servicio no está habilitado para su compañía.");

        // 2. Reserva atómica de un cupo.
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

        // 3. Proveedor (vía core-consultas, con la credencial de la empresa). Cualquier falla (o cancelación) devuelve el cupo reservado.
        RespuestaProveedor respuesta;
        var inicio = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            respuesta = await proveedorConsulta.ConsultarAsync(servicio.Proveedor, servicio, tenantId, quien.Usuario, dato, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Cualquier error del proveedor es "fallo del proveedor": se devuelve el cupo y se registra sin el dato.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            logger.ErrorSinSecretos("Consulta al proveedor", ex, dato, null);
            respuesta = new RespuestaProveedor(false, null, null);
        }
        catch (OperationCanceledException)
        {
            await DevolverAsync(servicio.Codigo, tenantId).ConfigureAwait(false);
            throw;
        }

        var duracionMs = (int)Math.Min(int.MaxValue, (long)System.Diagnostics.Stopwatch.GetElapsedTime(inicio).TotalMilliseconds);
        if (!respuesta.Exitosa)
        {
            await DevolverAsync(servicio.Codigo, tenantId).ConfigureAwait(false);
            await RegistrarAsync(h, quien.Usuario, quien.NombreVisible, origen, ResultadoConsumo.Fallida, 0m, servicio.Codigo, null, new ContenidoConsulta(dato, respuesta.Cuerpo, null),
                duracionMs, MotivosFallo.Clasificar(respuesta.EstadoHttp)).ConfigureAwait(false);
            return new RespuestaConsulta(ResultadoConsulta.ProveedorFallo, respuesta.Mensaje ?? "El proveedor no pudo atender la consulta. No se descontó de su cupo.", CupoRestante: Restante(h, reserva.Estado, devuelto: true));
        }

        // Los campos que pidió el servicio (mapeo) se extraen de la respuesta. Si no se puede, la consulta falla y no se cobra.
        var datos = CampoMapeo.Aplicar(servicio.Mapeo, respuesta.Cuerpo, out var motivoMapeo);
        if (motivoMapeo is not null)
        {
            await DevolverAsync(servicio.Codigo, tenantId).ConfigureAwait(false);
            await RegistrarAsync(h, quien.Usuario, quien.NombreVisible, origen, ResultadoConsumo.Fallida, 0m, servicio.Codigo, null, new ContenidoConsulta(dato, respuesta.Cuerpo, null),
                duracionMs, MotivosFallo.RespuestaInesperada).ConfigureAwait(false);
            return new RespuestaConsulta(ResultadoConsulta.ProveedorFallo, motivoMapeo, CupoRestante: Restante(h, reserva.Estado, devuelto: true));
        }

        var costo = (await precios.ObtenerPrecioBaseAsync(servicio.Id, ct).ConfigureAwait(false))?.Valor ?? 0m;
        await RegistrarAsync(h, quien.Usuario, quien.NombreVisible, origen, ResultadoConsumo.Exitosa, costo, servicio.Codigo, reserva.Estado, new ContenidoConsulta(dato, respuesta.Cuerpo, datos), duracionMs).ConfigureAwait(false);
        return new RespuestaConsulta(ResultadoConsulta.Exitosa, "Consulta realizada.", datos, Restante(h, reserva.Estado, devuelto: false));
    }

    /// <summary>
    /// Consulta de prueba de FLIT por API (cliente de prueba de una compañía FLIT, ver core-api). Mismo modo prueba que la web:
    /// sin habilitación, sin cupo, sin cobro y sin historial. El dato se valida como en la consulta normal.
    /// </summary>
    public async Task<RespuestaConsulta> EjecutarPruebaExternaAsync(Guid tenantId, string consumidor, string codigoServicio, ConsultarSolicitud solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        var (valor, nombreDato) = ResolverDato(solicitud, servicio);
        if (string.IsNullOrEmpty(valor) || valor.Length > LargoMaximoDato || valor.Any(char.IsControl))
            return new RespuestaConsulta(ResultadoConsulta.Invalida, MensajeDatoInvalido(nombreDato), Codigo: CodigosErrorConsulta.DatoRequerido);
        return await PruebaAsync(tenantId, "api-prueba:" + consumidor, codigoServicio, valor, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Dato a consultar: el campo que el servicio define para el usuario, con el nombre que espera el proveedor (p. ej. «cedula»).
    /// «dato» queda como respaldo para quien aún lo envía. Devuelve también el nombre que se pide, para el mensaje de error.
    /// </summary>
    private static (string? Valor, string Nombre) ResolverDato(ConsultarSolicitud solicitud, ServicioCatalogo? servicio)
    {
        var definido = servicio?.Parametros.FirstOrDefault(p => p.Origen == ParametroServicio.OrigenUsuario)?.Nombre;
        var nombre = string.IsNullOrWhiteSpace(definido) ? "dato" : definido.Trim();
        string? valor = null;
        if (solicitud.Campos is not null)
            valor = solicitud.Campos.FirstOrDefault(kv => string.Equals(kv.Key, nombre, StringComparison.OrdinalIgnoreCase)).Value;
        valor ??= solicitud.Dato;
        return (valor?.Trim(), nombre);
    }

    private static string MensajeDatoInvalido(string nombre) =>
        $"Indique el dato a consultar: envíe el campo «{nombre}» (máximo {LargoMaximoDato} caracteres).";

    /// <summary>
    /// Consulta de prueba (Super Admin): usa el proveedor y la credencial de su propia cuenta. No reserva cupo, no cobra
    /// y no deja registro en el historial de consumo.
    /// </summary>
    private async Task<RespuestaConsulta> PruebaAsync(Guid tenantId, string usuario, string codigoServicio, string dato, CancellationToken ct)
    {
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null || servicio.Proveedor is null || servicio.Estado != EstadoServicio.Activo)
            return new RespuestaConsulta(ResultadoConsulta.ServicioNoDisponible, "El servicio no está activo o no tiene proveedor configurado.");

        RespuestaProveedor respuesta;
        try
        {
            respuesta = await proveedorConsulta.ConsultarAsync(servicio.Proveedor, servicio, tenantId, usuario, dato, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Cualquier error del proveedor en prueba se devuelve como fallo, sin el dato.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            logger.ErrorSinSecretos("Consulta de prueba al proveedor", ex, dato, null);
            respuesta = new RespuestaProveedor(false, null, null);
        }

        if (!respuesta.Exitosa)
            return new RespuestaConsulta(ResultadoConsulta.ProveedorFallo, respuesta.Mensaje ?? "El proveedor no pudo atender la consulta de prueba. Revisa su conexión y la credencial de tu cuenta.");

        var datos = CampoMapeo.Aplicar(servicio.Mapeo, respuesta.Cuerpo, out var motivoMapeo);
        if (motivoMapeo is not null)
            return new RespuestaConsulta(ResultadoConsulta.ProveedorFallo, motivoMapeo);
        return new RespuestaConsulta(ResultadoConsulta.Exitosa, "Consulta de prueba realizada. No descontó cupo ni se cobró.", datos);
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

    /// <summary>Guarda el consumo con su contenido cifrado y, si corresponde, el aviso del 80 % o del 100 %. Nada de esto tumba la consulta.</summary>
    private async Task RegistrarAsync(Habilitacion h, string usuario, string nombreUsuario, string origen, ResultadoConsumo resultado, decimal costo, string servicio, CupoContador? estado, ContenidoConsulta contenido, int? duracionMs = null, string? motivoFallo = null)
    {
        try
        {
            var consumo = Consumo.Registrar(h, usuario, origen, resultado, costo, reloj.GetUtcNow(), nombreUsuario);
            consumo.AsignarPlacaDe(contenido.Dato);
            consumo.AsignarMedicion(duracionMs, motivoFallo);
            consumo.AdjuntarContenido(cifrador.Cifrar(JsonSerializer.Serialize(contenido), $"consumo:{consumo.Id:D}"));
            consumos.Agregar(consumo);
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

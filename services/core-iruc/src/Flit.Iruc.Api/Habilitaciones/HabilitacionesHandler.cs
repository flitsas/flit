using Flit.Iruc.Api.Adjuntos;
using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

public sealed class HabilitarSolicitud
{
    public Guid? TenantId { get; init; }
    public string? NombreCliente { get; init; }
    public string? Servicio { get; init; }
    public decimal? Precio { get; init; }
    public long? Cupo { get; init; }
    public DateOnly? Inicio { get; init; }
    public DateOnly? Fin { get; init; }
    public string? CorreoAvisos { get; init; }
}

public sealed class RecargarSolicitud
{
    public decimal? Valor { get; init; }
    /// <summary>A quién se avisa de la recarga (HU #15185): de 1 a 10 correos.</summary>
    public IReadOnlyList<string?>? Destinatarios { get; init; }
}

public sealed class CambiarEstadoSolicitud
{
    public string? Estado { get; init; }
}

public sealed record HabilitacionVista(
    Guid Id, Guid TenantId, string Cliente, string Servicio, string ServicioNombre, decimal Precio, string Moneda, long CupoTotal,
    long Consumido, long Restante, int PorcentajeConsumido, string Estado, decimal SaldoAFavor, DateOnly Inicio, DateOnly? Fin, bool CupoSincronizado,
    string CampoConsulta, string ClaveConsulta, IReadOnlyList<string> CamposRespuesta, ContratoVista Contrato,
    bool TieneEcontrato = false, string? EcontratoNombre = null, long? EcontratoTamano = null, DateTimeOffset? EcontratoCargadoEn = null, string? Mensaje = null);

/// <summary>Archivo del econtrato recibido en la solicitud (nombre original y bytes). El contenido se valida en el servidor.</summary>
public sealed record ArchivoEcontrato(string Nombre, byte[] Contenido);

/// <summary>El almacén de adjuntos no respondió al guardar o leer el econtrato: la operación no se completó.</summary>
public sealed class AlmacenNoDisponibleException(Exception interna) : Exception("El almacén de adjuntos no está disponible.", interna);

/// <summary>El econtrato descargado: bytes del PDF y el nombre saneado.</summary>
public sealed record EcontratoDescarga(byte[] Contenido, string Nombre);

public sealed record RecargaVista(
    Guid Id, decimal ValorPagado, decimal PrecioUnitario, long CuposSumados, long CupoTotal, decimal SaldoAFavor, bool CupoSincronizado,
    string Cliente, string Mensaje);

/// <summary>
/// Habilitación de servicios a clientes (HUs #14847, #14849, #14850). El cupo vendido vive en la habilitación; el contador atómico
/// de core-consultas lleva lo consumido. Primero se guarda aquí y después se sincroniza el total con el contador; si el contador
/// no responde, la operación sigue y la consulta repara el total antes de reservar (<see cref="ConsultaServicioHandler"/>).
/// </summary>
public sealed class HabilitacionesHandler(
    ICatalogoRepositorio catalogo, IHabilitacionesRepositorio habilitaciones, IPreciosPactadosRepositorio pactados, IContadorCupos contador,
    IAlmacenAdjuntos adjuntos, TimeProvider reloj, ILogger<HabilitacionesHandler> logger)
{
    public async Task<ResultadoOperacion<HabilitacionVista>> HabilitarAsync(HabilitarSolicitud solicitud, string usuario, CancellationToken ct, ArchivoEcontrato? econtrato = null)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var errores = new Dictionary<string, string[]>();
        if (solicitud.TenantId is null || solicitud.TenantId == Guid.Empty)
            errores["cliente"] = ["El cliente es obligatorio."];
        if (string.IsNullOrWhiteSpace(solicitud.NombreCliente) || solicitud.NombreCliente.Trim().Length > 200)
            errores["nombreCliente"] = ["El nombre del cliente es obligatorio (máximo 200 caracteres)."];
        if (solicitud.Cupo is null or <= 0)
            errores["cupo"] = ["El cupo es obligatorio y debe ser mayor que cero."];
        if (solicitud.Precio is null)
            errores["precio"] = ["El precio pactado es obligatorio."];
        else if (solicitud.Precio <= 0)
            errores["precio"] = ["El precio pactado debe ser mayor que cero."];
        else if (Dinero.Motivo(solicitud.Precio.Value) is { } motivo)
            errores["precio"] = [motivo];
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var inicio = solicitud.Inicio ?? hoy;
        if (solicitud.Fin is { } f && f < inicio)
            errores["fin"] = ["El fin del periodo no puede ser anterior al inicio."];
        if (string.IsNullOrWhiteSpace(solicitud.Servicio))
            errores["servicio"] = ["El servicio es obligatorio."];
        if (econtrato is not null && ValidarArchivo(econtrato) is { } motivoArchivo)
            errores["econtrato"] = [motivoArchivo];
        if (errores.Count > 0)
            return new ResultadoOperacion<HabilitacionVista>(EstadoOperacion.Invalido, default, errores);

        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(solicitud.Servicio!, ct).ConfigureAwait(false);
        if (servicio is null)
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.NoEncontrado, "servicio", "El servicio no existe en el catálogo.");
        if (servicio.Estado != EstadoServicio.Activo)
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.Invalido, "servicio", "El servicio está inactivo en el catálogo.");
        if (await habilitaciones.ObtenerAsync(solicitud.TenantId!.Value, servicio.Id, ct).ConfigureAwait(false) is not null)
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.Conflicto, "servicio", "El cliente ya tiene habilitado este servicio: recargue su cupo.");

        var h = Habilitacion.Crear(solicitud.TenantId.Value, solicitud.NombreCliente!, servicio.Id, solicitud.Precio!.Value, solicitud.Cupo!.Value,
            inicio, solicitud.Fin, solicitud.CorreoAvisos, usuario, reloj.GetUtcNow());
        habilitaciones.Agregar(h);
        if (econtrato is not null)
            await GuardarEcontratoAsync(h, econtrato, ct).ConfigureAwait(false);

        // Si el cliente aún no tiene precio pactado para este servicio, el precio de esta habilitación queda como su precio pactado
        // (mismo guardado). Si ya tiene uno, no se cambia: un precio distinto solo aplica a esta habilitación.
        var ahora = reloj.GetUtcNow();
        if (await pactados.ObtenerAsync(solicitud.TenantId.Value, servicio.Id, null, ct).ConfigureAwait(false) is null)
        {
            pactados.Agregar(PrecioPactado.Crear(solicitud.TenantId.Value, servicio.Id, null, solicitud.Precio!.Value, usuario, ahora));
            pactados.Agregar(HistorialPrecioPactado.Registrar(solicitud.TenantId.Value, servicio.Id, null, null, solicitud.Precio!.Value, usuario, ahora));
        }

        try
        {
            await habilitaciones.GuardarAsync(ct).ConfigureAwait(false);
        }
        catch (CambioConcurrenteException)
        {
            // Si ya se había subido el archivo queda sin referencia en el almacén (no hay borrado): nadie puede leerlo.
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.Conflicto, "servicio", "El cliente ya tiene habilitado este servicio: recargue su cupo.");
        }

        if (h.TieneEcontrato)
            IrucLog.EcontratoCargado(logger, h.Id, usuario);
        var estado = await SincronizarAsync(h, servicio, ct).ConfigureAwait(false);
        var mensaje = h.TieneEcontrato ? $"Habilitación guardada. Econtrato: {h.EcontratoNombre}" : "Habilitación guardada sin econtrato.";
        return ResultadoOperacion<HabilitacionVista>.Ok(Vista(h, servicio, estado) with { Mensaje = mensaje });
    }

    /// <summary>Agrega o reemplaza el econtrato de una habilitación existente (solo Super Admin, lo exige el endpoint).</summary>
    public async Task<ResultadoOperacion<HabilitacionVista>> CargarEcontratoAsync(Guid id, ArchivoEcontrato? archivo, string usuario, CancellationToken ct)
    {
        if (archivo is null)
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.Invalido, "econtrato", "Adjunte el archivo PDF del econtrato.");
        if (ValidarArchivo(archivo) is { } motivo)
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.Invalido, "econtrato", motivo);
        var h = await habilitaciones.ObtenerAsync(id, ct).ConfigureAwait(false);
        if (h is null)
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.NoEncontrado, "habilitacion", "La habilitación no existe.");
        await GuardarEcontratoAsync(h, archivo, ct).ConfigureAwait(false);
        h.RegistrarActualizacion(usuario, reloj.GetUtcNow());
        try
        {
            await habilitaciones.GuardarAsync(ct).ConfigureAwait(false);
        }
        catch (CambioConcurrenteException ex)
        {
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.Conflicto, "habilitacion", ex.Message);
        }

        IrucLog.EcontratoCargado(logger, h.Id, usuario);
        var r = await ListarUnaAsync(h, ct).ConfigureAwait(false);
        return ResultadoOperacion<HabilitacionVista>.Ok(r.Valor! with { Mensaje = "Econtrato cargado." });
    }

    /// <summary>
    /// El econtrato para descargar. <c>Prohibido</c> si el usuario no es Super Admin ni Admin de esa compañía (<paramref name="puede"/>);
    /// <c>NoEncontrado</c> si la habilitación no tiene econtrato o el almacén no lo entrega.
    /// </summary>
    public async Task<ResultadoOperacion<EcontratoDescarga>> DescargarEcontratoAsync(Guid id, Func<Guid, bool> puede, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(puede);
        var h = await habilitaciones.ObtenerAsync(id, ct).ConfigureAwait(false);
        if (h is null)
            return ResultadoOperacion<EcontratoDescarga>.Falla(EstadoOperacion.NoEncontrado, "habilitacion", "La habilitación no existe.");
        if (!puede(h.TenantId))
            return new ResultadoOperacion<EcontratoDescarga>(EstadoOperacion.Prohibido, default, new Dictionary<string, string[]>());
        if (!h.TieneEcontrato)
            return ResultadoOperacion<EcontratoDescarga>.Falla(EstadoOperacion.NoEncontrado, "econtrato", "La habilitación no tiene econtrato.");
        byte[]? bytes;
        try
        {
            bytes = await adjuntos.LeerAsync(h.TenantId, h.EcontratoClave!, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (EsFalloDelAlmacen(ex, ct))
        {
            throw new AlmacenNoDisponibleException(ex);
        }

        if (bytes is null)
            return ResultadoOperacion<EcontratoDescarga>.Falla(EstadoOperacion.NoEncontrado, "econtrato", "El econtrato no está disponible.");
        IrucLog.EcontratoDescargado(logger, h.Id, usuario);
        return ResultadoOperacion<EcontratoDescarga>.Ok(new EcontratoDescarga(bytes, h.EcontratoNombre!));
    }

    private static string? ValidarArchivo(ArchivoEcontrato archivo)
    {
        var nombre = Habilitacion.SanearNombreArchivo(archivo.Nombre);
        if (!nombre.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return "El archivo debe tener extensión .pdf.";
        try
        {
            ReglasAdjunto.ValidarPdf(archivo.Contenido);
        }
        catch (AdjuntoInvalidoException ex)
        {
            return ex.Message;
        }

        return null;
    }

    private async Task GuardarEcontratoAsync(Habilitacion h, ArchivoEcontrato archivo, CancellationToken ct)
    {
        AdjuntoGuardado guardado;
        try
        {
            guardado = await adjuntos.GuardarEcontratoAsync(h.TenantId, Guid.NewGuid(), archivo.Contenido, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (EsFalloDelAlmacen(ex, ct))
        {
            throw new AlmacenNoDisponibleException(ex);
        }

        h.RegistrarEcontrato(guardado.Referencia, archivo.Nombre, guardado.Tamano, reloj.GetUtcNow());
    }

    private static bool EsFalloDelAlmacen(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException
        || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    public async Task<ResultadoOperacion<RecargaVista>> RecargarAsync(Guid id, RecargarSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        if (solicitud.Valor is not { } valor)
            return ResultadoOperacion<RecargaVista>.Falla(EstadoOperacion.Invalido, "valor", "El valor pagado es obligatorio.");
        if (Dinero.Motivo(valor) is { } motivo)
            return ResultadoOperacion<RecargaVista>.Falla(EstadoOperacion.Invalido, "valor", motivo);
        // Antes de tocar nada (HU #15185): sin destinatarios válidos no hay recarga.
        var (destinatarios, errorDestinatarios) = DestinatariosRecarga.Validar(solicitud.Destinatarios);
        if (errorDestinatarios is not null)
            return ResultadoOperacion<RecargaVista>.Falla(EstadoOperacion.Invalido, "destinatarios", errorDestinatarios);

        var h = await habilitaciones.ObtenerAsync(id, ct).ConfigureAwait(false);
        if (h is null)
            return ResultadoOperacion<RecargaVista>.Falla(EstadoOperacion.NoEncontrado, "habilitacion", "La habilitación no existe.");
        if (valor < h.PrecioUnitario)
            return ResultadoOperacion<RecargaVista>.Falla(EstadoOperacion.Invalido, "valor", $"El valor es menor al precio pactado ({h.PrecioUnitario:0.##}): no alcanza para un cupo.");

        var recarga = h.Recargar(valor, usuario, reloj.GetUtcNow());
        habilitaciones.Agregar(recarga);
        foreach (var correo in destinatarios)
            habilitaciones.Agregar(AvisoRecarga.Crear(recarga, correo, recarga.RecargadoEn));
        try
        {
            await habilitaciones.GuardarAsync(ct).ConfigureAwait(false);
        }
        catch (CambioConcurrenteException ex)
        {
            return ResultadoOperacion<RecargaVista>.Falla(EstadoOperacion.Conflicto, "habilitacion", ex.Message);
        }

        var servicio = (await catalogo.ObtenerServiciosAsync([h.ServicioId], ct).ConfigureAwait(false)) is { Count: > 0 } l ? l[0] : null;
        var estado = servicio is null ? null : await SincronizarAsync(h, servicio, ct).ConfigureAwait(false);
        return ResultadoOperacion<RecargaVista>.Ok(new RecargaVista(
            recarga.Id, recarga.ValorPagado, recarga.PrecioUnitario, recarga.Cupos, h.CupoTotal, h.SaldoAFavor, estado is not null && estado.Total >= h.CupoTotal,
            h.NombreCliente, $"Se avisó la recarga de {h.NombreCliente.TrimEnd('.')}."));
    }

    public async Task<ResultadoOperacion<HabilitacionVista>> CambiarEstadoAsync(Guid id, CambiarEstadoSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        if (!Enum.TryParse<EstadoHabilitacion>(solicitud.Estado, ignoreCase: true, out var nuevo) || !Enum.IsDefined(nuevo))
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.Invalido, "estado", "El estado debe ser Activa o Pausada.");
        var h = await habilitaciones.ObtenerAsync(id, ct).ConfigureAwait(false);
        if (h is null)
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.NoEncontrado, "habilitacion", "La habilitación no existe.");
        h.CambiarEstado(nuevo, usuario, reloj.GetUtcNow());
        try
        {
            await habilitaciones.GuardarAsync(ct).ConfigureAwait(false);
        }
        catch (CambioConcurrenteException ex)
        {
            return ResultadoOperacion<HabilitacionVista>.Falla(EstadoOperacion.Conflicto, "habilitacion", ex.Message);
        }

        return (await ListarUnaAsync(h, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// Habilitaciones con su estado calculado. Con <paramref name="soloConsultables"/> (lo que ve el cliente): solo las activas y
    /// dentro del periodo; las pausadas y vencidas no aparecen. Un cupo agotado sí aparece (deshabilitado, con su aviso).
    /// </summary>
    public async Task<IReadOnlyList<HabilitacionVista>> ListarAsync(Guid? tenantId, bool soloConsultables, int pagina, int tamano, CancellationToken ct)
    {
        var lista = await habilitaciones.ListarAsync(tenantId, pagina, tamano, ct).ConfigureAwait(false);
        var servicios = (await catalogo.ObtenerServiciosAsync([.. lista.Select(h => h.ServicioId).Distinct()], ct).ConfigureAwait(false)).ToDictionary(s => s.Id);
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var vistas = new List<HabilitacionVista>();
        foreach (var h in lista)
        {
            if (!servicios.TryGetValue(h.ServicioId, out var s))
                continue;
            if (soloConsultables && (h.Estado != EstadoHabilitacion.Activa || !h.Vigente(hoy) || s.Estado != EstadoServicio.Activo))
                continue;
            CupoContador? estado = null;
            try
            {
                estado = await contador.ObtenerAsync(h.TenantId, s.Codigo, ct).ConfigureAwait(false);
            }
            catch (ContadorNoDisponibleException ex)
            {
                IrucLog.ContadorNoLeido(logger, s.Codigo, ex);
            }

            vistas.Add(Vista(h, s, estado, hoy));
        }

        return vistas;
    }

    private async Task<ResultadoOperacion<HabilitacionVista>> ListarUnaAsync(Habilitacion h, CancellationToken ct)
    {
        var s = (await catalogo.ObtenerServiciosAsync([h.ServicioId], ct).ConfigureAwait(false))[0];
        CupoContador? estado = null;
        try
        {
            estado = await contador.ObtenerAsync(h.TenantId, s.Codigo, ct).ConfigureAwait(false);
        }
        catch (ContadorNoDisponibleException ex)
        {
            IrucLog.ContadorNoLeido(logger, s.Codigo, ex);
        }

        return ResultadoOperacion<HabilitacionVista>.Ok(Vista(h, s, estado));
    }

    /// <summary>Deja el total del contador igual al vendido; si el contador no responde, devuelve <c>null</c> y se repara al consultar.</summary>
    private async Task<CupoContador?> SincronizarAsync(Habilitacion h, ServicioCatalogo servicio, CancellationToken ct)
    {
        try
        {
            return await contador.FijarTotalAsync(h.TenantId, servicio.Codigo, h.CupoTotal, ct).ConfigureAwait(false);
        }
        catch (ContadorNoDisponibleException ex)
        {
            IrucLog.ContadorNoSincronizado(logger, servicio.Codigo, ex);
            return null;
        }
    }

    private HabilitacionVista Vista(Habilitacion h, ServicioCatalogo s, CupoContador? estado, DateOnly? hoy = null)
    {
        var dia = hoy ?? DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var consumido = estado?.Consumido ?? 0;
        var calculado = EstadoDeCupo.Calcular(h.Estado == EstadoHabilitacion.Pausada, h.Vigente(dia), h.CupoTotal, consumido);
        return new HabilitacionVista(
            h.Id, h.TenantId, h.NombreCliente, s.Codigo, s.Nombre, h.PrecioUnitario, Dinero.Moneda, h.CupoTotal, consumido,
            Math.Max(0, h.CupoTotal - consumido), EstadoDeCupo.Porcentaje(h.CupoTotal, consumido), calculado.ToString(), h.SaldoAFavor,
            h.PeriodoInicio, h.PeriodoFin, estado is not null && estado.Total >= h.CupoTotal,
            s.Parametros.FirstOrDefault(p => p.Origen == ParametroServicio.OrigenUsuario)?.Etiqueta is { Length: > 0 } campo ? campo : "Dato a consultar",
            s.Parametros.FirstOrDefault(p => p.Origen == ParametroServicio.OrigenUsuario)?.Nombre ?? "dato",
            s.Mapeo.Select(m => m.CampoIruc).ToList(), ContratoVista.De(s),
            h.TieneEcontrato, h.EcontratoNombre, h.EcontratoTamano, h.EcontratoCargadoEn);
    }
}

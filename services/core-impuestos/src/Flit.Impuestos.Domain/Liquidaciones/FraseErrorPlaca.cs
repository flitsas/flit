namespace Flit.Impuestos.Domain.Liquidaciones;

/// <summary>
/// Frase clara de una placa fallida (épica 15107). La arma Impuestos a partir del código y, si existe, del status HTTP.
/// No repite el código, el status, la URL ni la frase cruda del portal. La placa no inscrita conserva el texto que el
/// producto ya muestra.
/// </summary>
public static class FraseErrorPlaca
{
    public const string PortalFallo = "El portal del departamento falló al responder. Puedes relanzar la placa.";
    public const string PortalCambio = "El portal del departamento cambió y no se pudo completar la consulta. Lo revisa soporte técnico.";
    public const string Timeout = "El portal del departamento tardó demasiado en responder. Puedes relanzar la placa.";
    public const string Acceso = "No se pudo ingresar al portal. Lo resuelve operación.";
    public const string Rechazo = "El portal del departamento rechazó la consulta de esta placa.";
    public const string PlacaNoInscrita = "La placa no se encuentra inscrita en el portal del departamento o no tiene vigencias pendientes.";
    public const string Respaldo = "El proveedor no pudo liquidar esta placa.";

    private const string MasTarde = "Puedes relanzar la placa más tarde.";

    /// <summary>
    /// Lo que se muestra. Sin código ni status se conserva el mensaje (una omisión, por ejemplo). Con ellos, la frase clara.
    /// </summary>
    public static string? Visible(string? codigo, int? httpStatus, string? detalle, string? mensajeLegado, string? departamento) =>
        codigo is null && httpStatus is null ? mensajeLegado : De(codigo, httpStatus, detalle, mensajeLegado, departamento);

    /// <summary>
    /// Frase para quien mira la placa. <paramref name="detalle"/> es el texto del portal o el detalle técnico;
    /// <paramref name="mensajeLegado"/> es el mensaje ya guardado (filas anteriores al detalle, o la frase de catálogo).
    /// La detección de placa no inscrita mira los dos.
    /// </summary>
    public static string De(string? codigo, int? httpStatus, string? detalle, string? mensajeLegado, string? departamento)
    {
        if (ClasificacionErrores.EsPlacaNoInscrita(codigo, mensajeLegado, detalle))
            return PlacaNoInscrita;
        if (codigo == "parse_error" || httpStatus == 400)
            return PortalCambio;
        if (httpStatus is >= 500 and <= 599 || (codigo == "http_status" && httpStatus is null))
            return PortalFallo;
        if (codigo == "timeout")
            return Timeout;
        if (codigo == "auth_failed" || httpStatus is >= 401 and <= 499)
            return Acceso;
        if (codigo == "portal_rejected")
            return Rechazo;
        return Catalogo(codigo, departamento);
    }

    private static string Catalogo(string? codigo, string? departamento) => codigo switch
    {
        "invalid_params" => "Los datos enviados para esta placa no son válidos. Revísalos y crea una nueva liquidación.",
        "owner_validation_failed" => "Los datos del propietario no coinciden con los del portal del departamento. Revísalos y crea una nueva liquidación.",
        "vehicle_data_required" => "El portal del departamento pide datos del vehículo que no tenemos. Complétalos y crea una nueva liquidación.",
        "captcha_blocked" => "El portal del departamento bloqueó el ingreso. Relánzala en unos minutos.",
        "rate_limited" => "El portal del departamento recibió demasiadas consultas. Relánzala en unos minutos.",
        "proxy_failed" => $"No se pudo conectar con el portal del departamento. {MasTarde}",
        "source_inactive" => $"El proveedor tiene deshabilitado temporalmente {(string.IsNullOrWhiteSpace(departamento) ? "este departamento" : $"el departamento de {departamento.Trim()}")}. {MasTarde}",
        "adapter_unavailable" => $"La consulta para este departamento no está disponible por ahora. {MasTarde}",
        "debt_not_liquidable" => "El portal reconoce deuda pero no la liquida en línea. Gestiónala directamente con el departamento.",
        "department_unsupported" => "El proveedor no liquida este departamento.",
        "solver_unavailable" => "El servicio de captcha no está disponible. Se reintentará; operación está avisada.",
        "unexpected" => "Ocurrió una falla inesperada al liquidar esta placa. Puedes relanzarla.",
        "worker_lost" => "La consulta se interrumpió antes de terminar. Puedes relanzar la placa.",
        "servicio_publico" => "El RUNT reporta el vehículo como de servicio público. Los vehículos de servicio público no pagan impuesto vehicular.",
        _ => Respaldo,
    };
}

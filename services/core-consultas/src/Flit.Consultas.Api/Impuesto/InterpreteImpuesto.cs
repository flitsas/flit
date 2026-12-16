using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Flit.Consultas.Api.Impuesto;

/// <summary>
/// Lee el cuerpo del GET /consultas/{id} en estado terminal (diseño §2.5). Lo primero que aplica gana.
/// Nunca copia <c>sent</c>, <c>portal</c> ni <c>message</c>. <c>status</c>, <c>result.status</c> y <c>error_code</c> viajan en el
/// veredicto solo si pasan <c>^[a-z0-9_]{1,64}$</c> (si no, <c>no_reconocido</c>), para el log de quien tiene el logger.
/// Una validación <c>mismatch</c> (de cualquier campo, incluidos <c>OwnerName</c> y <c>vehicleModel</c>) nunca bloquea el
/// resultado: viaja aparte como advertencia y el veredicto sale de <c>status</c>/<c>result.status</c> y las vigencias.
/// En <c>failed</c>/<c>error</c>, el código sale de <c>result.error.code</c> y, si no viene, de <c>error_code</c>.
/// <c>result.error.httpStatus</c> (entero o ausente) y <c>result.error.detail</c> distinguen la frase, igual que Impuestos
/// (épica 15107): no se copia <c>message</c> ni el texto del portal. <c>invalid_params</c> → <c>SOLICITUD_INVALIDA</c>,
/// <c>source_inactive</c> → <c>FUENTE_INACTIVA</c>, <c>department_unsupported</c> → <c>DEPARTAMENTO_NO_SOPORTADO</c>,
/// <c>owner_validation_failed</c> → <c>PROPIETARIO_NO_COINCIDE</c>, <c>captcha_blocked</c> → <c>CAPTCHA_BLOQUEADO</c>.
/// Una placa no inscrita (<c>portal_rejected</c> y «no se encuentra inscrita» en el detalle o en el mensaje legado) →
/// <c>PLACA_NO_INSCRITA</c>. <c>parse_error</c> o status 400 → <c>PORTAL_CAMBIO</c>; status 5xx o <c>http_status</c> sin
/// número → <c>PORTAL_FALLO</c>; <c>timeout</c> → <c>PORTAL_TIEMPO</c>; <c>auth_failed</c> u otro 4xx → <c>PORTAL_ACCESO</c>;
/// <c>portal_rejected</c> sin eso → <c>PORTAL_RECHAZO</c>. Cualquier otro → <c>NO_CONFIRMADO</c>.
/// <para>
/// Excepción al «nunca texto libre de la fuente» (HU #14959): <c>pendingPeriods[].fiscalProcesses[]</c> se copia por vigencia
/// (<c>code</c>, <c>description</c>, <c>status</c>, <c>resolutionNumber</c>), porque el contrato del webhook (§4.2.1) garantiza que no
/// trae el nombre ni el documento del deudor. Se sanea: sin caracteres de control, espacios colapsados, <c>description</c> de hasta
/// 300 caracteres y los demás de hasta 64, vacío = null; un proceso todo null se descarta y se guardan como mucho 20 por vigencia.
/// Una vigencia sin <c>totalToPay</c> (ausente o null) queda <c>ValorPorConfirmar</c> con valor 0.
/// </para>
/// <para>
/// HU #14959 (§4.4 y §4.6): con veredicto confirmado (con o sin deuda, también parcial) se copian <c>result.documents[]</c> (tipos
/// <c>payment_history</c>, <c>account_statement</c> y <c>notification</c>; otro tipo se descarta; textos saneados como los procesos
/// fiscales; <c>date</c> AAAA-MM-DD o null; <c>fileId</c> con la forma segura o null; como mucho 20) y
/// <c>result.consultationRecordFileId</c> (constancia de consulta, no es paz y salvo). Su ausencia es [] y null.
/// </para>
/// </summary>
internal static class InterpreteImpuesto
{
    private static readonly HashSet<string> CamposDetail = new(StringComparer.Ordinal)
    {
        "secretaryDepartmentCode", "secretaryDepartmentDescription", "secretaryName", "secretaryCity",
        "vehicleModel", "vehicleServiceType", "vehicleFuelType", "vehicleType", "vehicleBrand",
        "OwnerName", "DocumentNumber", "OwnerCellPhone", "OwnerPhone", "OwnerEmail",
        "OwnerAddressDepartment", "OwnerAddressCity", "OwnerAddressComplete",
        "OwnerAddressTypeRoad", "OwnerAddressNumber1", "OwnerAddressLetter1", "OwnerAddressBis1",
        "OwnerAddressSuffixletter1", "OwnerAddressCardinality1", "OwnerAddressNumber2", "OwnerAddressLetter2",
        "OwnerAddressBis2", "OwnerAddressSuffixletter2", "OwnerAddressPlate", "OwnerAddressCardinality2",
    };

    private static readonly Regex CodigoAviso = new("^[a-z0-9_]{1,64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex IdArchivo = new("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ReferenciaPago = new("^[A-Za-z0-9-]{1,64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Tope de procesos fiscales por vigencia (HU #14959).</summary>
    internal const int MaxProcesosFiscales = 20;

    /// <summary>Largo máximo de <c>description</c> de un proceso fiscal; los demás campos, <see cref="MaxTextoProceso"/>.</summary>
    internal const int MaxDescripcionProceso = 300;

    internal const int MaxTextoProceso = 64;

    /// <summary>Tope de documentos del portal por consulta (HU #14959, contrato del webhook §4.6).</summary>
    internal const int MaxDocumentos = 20;

    public static VeredictoImpuesto Interpretar(string json)
    {
        JsonDocument documento;
        try
        {
            documento = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return Error("RESPUESTA_INVALIDA");
        }

        using (documento)
        {
            var raiz = documento.RootElement;
            if (raiz.ValueKind != JsonValueKind.Object)
                return Error("RESPUESTA_INVALIDA");

            var status = Texto(raiz, "status");
            var result = Objeto(raiz, "result");
            var resultStatus = result.ValueKind == JsonValueKind.Object ? Texto(result, "status") : "";
            var errorCode = Texto(raiz, "error_code");

            // Solo para el log de core-consultas: códigos con forma estricta, nunca texto libre de la fuente.
            return Decidir(raiz, status, result, resultStatus, errorCode) with
            {
                EstadoFuente = CodigoSeguro(status),
                EstadoResultadoFuente = CodigoSeguro(resultStatus),
                CodigoErrorFuente = CodigoSeguro(errorCode),
            };
        }
    }

    /// <summary>Código de la fuente apto para el log: pasa <c>^[a-z0-9_]{1,64}$</c> o queda en <see cref="NoReconocido"/>.</summary>
    internal static string CodigoSeguro(string? valor) =>
        valor is not null && CodigoAviso.IsMatch(valor) ? valor : NoReconocido;

    /// <summary>Lo que se registra en lugar de un código de la fuente que no pasa la forma estricta.</summary>
    internal const string NoReconocido = "no_reconocido";

    private static VeredictoImpuesto Decidir(JsonElement raiz, string status, JsonElement result, string resultStatus, string errorCode)
    {
        var advertencias = LeerAdvertencias(raiz);

        if (string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(resultStatus, "error", StringComparison.OrdinalIgnoreCase))
            return Error(CodigoDeFallo(raiz, result, errorCode), advertencias);

        var (vigencias, parcialPeriodos) = Vigencias(result);
        var deudaLeida = string.Equals(resultStatus, "con_deuda", StringComparison.OrdinalIgnoreCase)
            || vigencias.Any(v => v.Valor > 0);

        if (string.Equals(status, "partial", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(resultStatus, "paz_y_salvo", StringComparison.OrdinalIgnoreCase))
            {
                if (vigencias.Any(v => v.Valor > 0))
                    return Error("NO_CONFIRMADO", advertencias);
                return Confirmado(result, false, null, vigencias, datoParcial: true, advertencias);
            }

            if (deudaLeida)
                return Confirmado(result, true, MontoTotal(result), vigencias, datoParcial: true, advertencias);
            return new VeredictoImpuesto(false, "NO_CONFIRMADO", false, null, false, true, vigencias,
                null, null, null, null, null, null, null, null, null, advertencias);
        }

        if (string.Equals(status, "succeeded", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(resultStatus, "con_deuda", StringComparison.OrdinalIgnoreCase))
                return Confirmado(result, true, MontoTotal(result), vigencias, parcialPeriodos, advertencias);

            if (string.Equals(resultStatus, "paz_y_salvo", StringComparison.OrdinalIgnoreCase))
            {
                if (vigencias.Any(v => v.Valor > 0))
                    return Error("NO_CONFIRMADO", advertencias);
                return Confirmado(result, false, null, vigencias, parcialPeriodos, advertencias);
            }
        }

        return Error("NO_CONFIRMADO", advertencias);
    }

    private static VeredictoImpuesto Confirmado(
        JsonElement result, bool deuda, long? monto, List<VigenciaLeida> vigencias, bool datoParcial,
        IReadOnlyList<AdvertenciaLeida> advertencias)
    {
        var totals = Objeto(result, "totals");
        var ultimo = Objeto(result, "lastPayment");
        var avaluoComercial = vigencias.Count == 0
            ? null
            : vigencias.OrderByDescending(v => v.Anio).First().Avaluo;
        return new VeredictoImpuesto(
            true,
            null,
            deuda,
            monto,
            deuda && monto is not null,
            datoParcial,
            vigencias,
            Monto(totals, "interest"),
            Monto(totals, "penalty"),
            avaluoComercial,
            IdSeguro(Texto(result, "consolidatedFileId")),
            null,
            null,
            Anio(ultimo, "period"),
            Monto(ultimo, "amount"),
            LectorFechaImpuesto.Leer(Texto(ultimo, "date")),
            advertencias)
        {
            PazYSalvoArchivoId = deuda ? null : IdPazYSalvo(result),
            Documentos = Documentos(result),
            ConstanciaConsultaArchivoId = IdSeguro(Texto(result, "consultationRecordFileId")),
        };
    }

    /// <summary>
    /// <c>result.documents[]</c> saneado. Ausente, null o no arreglo (avisos viejos) es vacío; un elemento que no es objeto o de tipo
    /// desconocido se descarta; como mucho <see cref="MaxDocumentos"/>, en el orden del portal.
    /// </summary>
    private static List<DocumentoPortalLeido> Documentos(JsonElement result)
    {
        var lista = new List<DocumentoPortalLeido>();
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("documents", out var arreglo)
            || arreglo.ValueKind != JsonValueKind.Array)
            return lista;
        foreach (var item in arreglo.EnumerateArray())
        {
            if (lista.Count == MaxDocumentos)
                break;
            if (item.ValueKind != JsonValueKind.Object)
                continue;
            TipoDocumentoPortalLeido? tipo = Texto(item, "type") switch
            {
                "payment_history" => TipoDocumentoPortalLeido.HistorialPagos,
                "account_statement" => TipoDocumentoPortalLeido.EstadoCuenta,
                "notification" => TipoDocumentoPortalLeido.Notificacion,
                _ => null,
            };
            if (tipo is null)
                continue;
            lista.Add(new DocumentoPortalLeido(
                tipo.Value,
                Anio(item, "period"),
                TextoProceso(item, "number", MaxTextoProceso),
                FechaIso(Texto(item, "date")),
                TextoProceso(item, "description", MaxDescripcionProceso),
                IdSeguro(Texto(item, "fileId"))));
        }

        return lista;
    }

    /// <summary>Fecha <c>AAAA-MM-DD</c> que existe en el calendario; cualquier otra forma es null.</summary>
    private static string? FechaIso(string texto) =>
        DateOnly.TryParseExact(texto.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)
            ? fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    /// <summary><c>result.clearance.fileId</c> si pasa la forma de archivo. <c>clearance.number</c> no se copia.</summary>
    private static string? IdPazYSalvo(JsonElement result)
    {
        var clearance = Objeto(result, "clearance");
        return clearance.ValueKind == JsonValueKind.Object ? IdSeguro(Texto(clearance, "fileId")) : null;
    }

    /// <summary>Fragmento con el que el portal dice que la placa no está inscrita. No distingue mayúsculas.</summary>
    private const string FragmentoPlacaNoInscrita = "no se encuentra inscrita";

    /// <summary>
    /// Código de Diagnóstico para un cierre fallido. El status y el detalle solo eligen el código: ni la URL ni la frase
    /// del portal salen del intérprete.
    /// </summary>
    private static string CodigoDeFallo(JsonElement raiz, JsonElement result, string errorCode)
    {
        var error = Objeto(result, "error");
        var anidado = error.ValueKind == JsonValueKind.Object ? Texto(error, "code") : "";
        var codigo = string.IsNullOrEmpty(errorCode) ? anidado : errorCode;
        var http = HttpStatus(error);
        var detalle = error.ValueKind == JsonValueKind.Object ? Vacio(Texto(error, "detail")) : null;
        var mensaje = error.ValueKind == JsonValueKind.Object ? Vacio(Texto(error, "message")) : null;
        var legado = Vacio(Texto(raiz, "error_message"));

        if (PlacaNoInscrita(codigo, detalle, mensaje, legado))
            return "PLACA_NO_INSCRITA";
        if (Igual(codigo, "invalid_params"))
            return "SOLICITUD_INVALIDA";
        if (Igual(codigo, "source_inactive"))
            return "FUENTE_INACTIVA";
        if (Igual(codigo, "department_unsupported"))
            return "DEPARTAMENTO_NO_SOPORTADO";
        if (Igual(codigo, "owner_validation_failed"))
            return "PROPIETARIO_NO_COINCIDE";
        if (Igual(codigo, "captcha_blocked"))
            return "CAPTCHA_BLOQUEADO";
        if (Igual(codigo, "parse_error") || http == 400)
            return "PORTAL_CAMBIO";
        if (http is >= 500 and <= 599 || (Igual(codigo, "http_status") && http is null))
            return "PORTAL_FALLO";
        if (Igual(codigo, "timeout"))
            return "PORTAL_TIEMPO";
        if (Igual(codigo, "auth_failed") || http is >= 401 and <= 499)
            return "PORTAL_ACCESO";
        if (Igual(codigo, "portal_rejected"))
            return "PORTAL_RECHAZO";
        return "NO_CONFIRMADO";
    }

    private static bool PlacaNoInscrita(string codigo, string? detalle, string? mensaje, string? legado) =>
        Igual(codigo, "portal_rejected") && (Contiene(detalle) || Contiene(mensaje) || Contiene(legado));

    private static bool Contiene(string? texto) =>
        texto is not null && texto.Contains(FragmentoPlacaNoInscrita, StringComparison.OrdinalIgnoreCase);

    private static bool Igual(string codigo, string esperado) =>
        string.Equals(codigo, esperado, StringComparison.OrdinalIgnoreCase);

    private static string? Vacio(string texto) => string.IsNullOrWhiteSpace(texto) ? null : texto;

    /// <summary><c>result.error.httpStatus</c>. Null si no vino, no es entero o no es un status.</summary>
    private static int? HttpStatus(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object || !error.TryGetProperty("httpStatus", out var nodo)
            || nodo.ValueKind != JsonValueKind.Number || !nodo.TryGetInt32(out var status) || status <= 0)
            return null;
        return status;
    }

    private static VeredictoImpuesto Error(string codigo, IReadOnlyList<AdvertenciaLeida>? advertencias = null) =>
        new(false, codigo, false, null, false, false, [], null, null, null, null, null, null, null, null, null,
            advertencias ?? []);

    private static List<AdvertenciaLeida> LeerAdvertencias(JsonElement raiz)
    {
        var lista = new List<AdvertenciaLeida>();
        var result = Objeto(raiz, "result");
        if (result.ValueKind != JsonValueKind.Object)
            return lista;

        if (result.TryGetProperty("validations", out var validations) && validations.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in validations.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                if (!string.Equals(Texto(item, "result"), "mismatch", StringComparison.OrdinalIgnoreCase))
                    continue;
                var campo = Texto(item, "field");
                lista.Add(new AdvertenciaLeida(
                    TipoAdvertenciaLeida.Validacion,
                    CamposDetail.Contains(campo) ? campo : "otro",
                    "",
                    null));
            }
        }

        if (result.TryGetProperty("warnings", out var warnings) && warnings.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in warnings.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                var codigo = Texto(item, "code");
                var codigoLimpio = CodigoAviso.IsMatch(codigo) ? codigo : "otro";
                var campo = string.Empty;
                if (codigoLimpio == "payload_mismatch")
                {
                    var field = Texto(item, "field");
                    campo = CamposDetail.Contains(field) ? field : "otro";
                }

                lista.Add(new AdvertenciaLeida(
                    TipoAdvertenciaLeida.Aviso,
                    campo,
                    codigoLimpio,
                    Anio(item, "period")));
            }
        }

        // El portal repite el mismo desajuste en validations[].mismatch y en warnings[].payload_mismatch. Los campos de validación se
        // calculan antes: RemoveAll compacta la lista mientras recorre, así que no se consulta la misma lista dentro del predicado.
        var camposValidados = lista.Where(v => v.Tipo == TipoAdvertenciaLeida.Validacion).Select(v => v.Campo).ToHashSet(StringComparer.Ordinal);
        lista.RemoveAll(a => a.Codigo == "payload_mismatch" && camposValidados.Contains(a.Campo));

        return lista;
    }

    private static (List<VigenciaLeida> Lista, bool Parcial) Vigencias(JsonElement result)
    {
        var lista = new List<VigenciaLeida>();
        var parcial = false;
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("pendingPeriods", out var arreglo)
            || arreglo.ValueKind != JsonValueKind.Array)
            return (lista, false);

        foreach (var item in arreglo.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                parcial = true;
                continue;
            }

            var anio = Anio(item, "period");
            var valor = Monto(item, "totalToPay") ?? 0;
            var porConfirmar = !item.TryGetProperty("totalToPay", out var total) || total.ValueKind == JsonValueKind.Null;
            if (anio is null)
            {
                if (valor > 0)
                    parcial = true;
                continue;
            }

            lista.Add(new VigenciaLeida(
                anio.Value,
                valor,
                false,
                IdSeguro(Texto(item, "fileId")),
                Monto(item, "appraisal"),
                RefSegura(Texto(item, "paymentReference")),
                LectorFechaImpuesto.Leer(Texto(item, "dueDate")),
                ProcesosFiscales(item),
                porConfirmar));
        }

        return (lista, parcial);
    }

    /// <summary>
    /// <c>fiscalProcesses[]</c> de la vigencia, saneado. Ausente, null o no arreglo (avisos viejos) es vacío; un elemento que no es
    /// objeto o que queda sin ningún campo se descarta; como mucho <see cref="MaxProcesosFiscales"/>, en el orden del portal.
    /// </summary>
    private static List<ProcesoFiscalLeido> ProcesosFiscales(JsonElement vigencia)
    {
        var lista = new List<ProcesoFiscalLeido>();
        if (!vigencia.TryGetProperty("fiscalProcesses", out var arreglo) || arreglo.ValueKind != JsonValueKind.Array)
            return lista;
        foreach (var item in arreglo.EnumerateArray())
        {
            if (lista.Count == MaxProcesosFiscales)
                break;
            if (item.ValueKind != JsonValueKind.Object)
                continue;
            var proceso = new ProcesoFiscalLeido(
                TextoProceso(item, "code", MaxTextoProceso),
                TextoProceso(item, "description", MaxDescripcionProceso),
                TextoProceso(item, "status", MaxTextoProceso),
                TextoProceso(item, "resolutionNumber", MaxTextoProceso));
            if (proceso is { Codigo: null, Descripcion: null, Estado: null, Resolucion: null })
                continue;
            lista.Add(proceso);
        }

        return lista;
    }

    /// <summary>Texto de un campo del proceso: control → espacio, espacios colapsados, recortado al máximo; vacío = null.</summary>
    private static string? TextoProceso(JsonElement proceso, string campo, int maximo)
    {
        var texto = Texto(proceso, campo);
        if (texto.Length == 0)
            return null;
        var limpio = new System.Text.StringBuilder(texto.Length);
        var espacio = false;
        foreach (var c in texto)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                espacio = limpio.Length > 0;
                continue;
            }

            if (espacio)
                limpio.Append(' ');
            espacio = false;
            limpio.Append(c);
        }

        if (limpio.Length > maximo)
        {
            limpio.Length = char.IsHighSurrogate(limpio[maximo - 1]) ? maximo - 1 : maximo;
            while (limpio.Length > 0 && limpio[^1] == ' ')
                limpio.Length--;
        }

        return limpio.Length == 0 ? null : limpio.ToString();
    }

    private static long? MontoTotal(JsonElement result)
    {
        var totals = Objeto(result, "totals");
        var total = Monto(totals, "totalToPay");
        return total is > 0 ? total : null;
    }

    private static long? Monto(JsonElement elemento, string campo)
    {
        if (elemento.ValueKind != JsonValueKind.Object || !elemento.TryGetProperty(campo, out var nodo)
            || nodo.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return nodo.ValueKind switch
        {
            JsonValueKind.Number => Redondear(nodo.GetDecimal()),
            JsonValueKind.String => LectorMontoImpuesto.Leer(nodo.GetString()) ?? RedondearTexto(nodo.GetString()),
            _ => null,
        };
    }

    private static long? Redondear(decimal valor) =>
        valor < 0 ? null : (long)Math.Round(valor, MidpointRounding.AwayFromZero);

    private static long? RedondearTexto(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        return decimal.TryParse(texto.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
            ? Redondear(d)
            : null;
    }

    private static int? Anio(JsonElement elemento, string campo)
    {
        if (elemento.ValueKind != JsonValueKind.Object || !elemento.TryGetProperty(campo, out var nodo))
            return null;
        return nodo.ValueKind switch
        {
            JsonValueKind.Number when nodo.TryGetInt32(out var n) => n is >= 1900 and <= 2100 ? n : null,
            JsonValueKind.String => LectorFechaImpuesto.Anio(nodo.GetString()),
            _ => null,
        };
    }

    private static string? IdSeguro(string texto)
    {
        var limpio = texto.Trim();
        return limpio.Length > 0 && IdArchivo.IsMatch(limpio) ? limpio : null;
    }

    private static string? RefSegura(string texto)
    {
        var limpio = texto.Trim();
        return limpio.Length > 0 && ReferenciaPago.IsMatch(limpio) ? limpio : null;
    }

    private static JsonElement Objeto(JsonElement raiz, string campo) =>
        raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty(campo, out var valor)
        && valor.ValueKind == JsonValueKind.Object
            ? valor
            : default;

    private static string Texto(JsonElement elemento, string campo)
    {
        if (elemento.ValueKind != JsonValueKind.Object || !elemento.TryGetProperty(campo, out var valor))
            return "";
        return valor.ValueKind switch
        {
            JsonValueKind.String => valor.GetString() ?? "",
            JsonValueKind.Number => valor.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => "",
        };
    }
}

using System.Globalization;
using System.Text.Json;
using Flit.Impuestos.Api.Modulos.ApiLiquidacion;
using Flit.Impuestos.Api.Modulos.Credenciales;

namespace Flit.Impuestos.Api.Modulos.Resultados;

/// <summary>Una vigencia de <c>result.pendingPeriods</c>; todo monto puede ser null («Sin dato», nunca 0).</summary>
public sealed record PeriodoLeido(
    string Periodo,
    decimal? Avaluo,
    decimal? Impuesto,
    decimal? Sancion,
    decimal? Intereses,
    decimal? Descuentos,
    decimal? PagosPrevios,
    decimal? TotalAPagar,
    string OtrosCargosJson,
    DateOnly? Vencimiento,
    string? ReferenciaPago,
    string? FileId,
    bool NoLiquidable)
{
    /// <summary>
    /// <c>fiscalProcesses[]</c> de la vigencia (CONTRATO §4.2.1), saneados; vacío si no hay o el aviso es anterior al campo. La
    /// vigencia tiene proceso fiscal si la lista no está vacía (no se ramifica por el texto).
    /// </summary>
    public IReadOnlyList<ProcesoFiscal> ProcesosFiscales { get; init; } = [];
}

/// <summary>
/// Un proceso fiscal o de cobro coactivo de una vigencia (<c>{code, description, status, resolutionNumber}</c> del portal, CONTRATO
/// §4.2.1): cada texto saneado o null. El contrato garantiza que nunca trae el nombre ni el documento del deudor.
/// </summary>
public sealed record ProcesoFiscal(string? Codigo, string? Descripcion, string? Estado, string? Resolucion);

/// <summary><c>result.vehicle</c> del portal (CONTRATO §4.1): cada campo puede ser null.</summary>
public sealed record VehiculoLeido(string? Combustible, string? Clase, string? Servicio, string? Modelo, decimal? Avaluo);

/// <summary>
/// Lo que el servicio usa de una consulta del proveedor (el <c>consulta</c> del aviso o la respuesta de
/// <c>GET /api/v1/consultas/{id}</c>, que tienen la misma forma, guía §6–§7): estado, <c>attempt</c>, error, montos sin PII y el
/// JSON completo de la consulta (<see cref="ConsultaJson"/>), que se guarda cifrado porque <c>validations[].sent</c> puede traer
/// datos del propietario. <see cref="ToString"/> no imprime el JSON.
/// </summary>
public sealed record ResultadoLeido(
    string ConsultaId,
    string Status,
    int Attempt,
    string? ErrorCodigo,
    string? ErrorMensaje,
    string? ResultadoStatus,
    string? DepartamentoCodigo,
    string? DepartamentoNombre,
    decimal? TotalAPagar,
    IReadOnlyList<PeriodoLeido> Periodos,
    IReadOnlyList<string> Warnings,
    bool TieneArchivos,
    string ConsultaJson)
{
    public const string Exitosa = "succeeded";
    public const string Parcial = "partial";
    public const string Fallida = "failed";

    /// <summary>La consulta terminó (<c>succeeded</c>, <c>partial</c> o <c>failed</c>); <c>queued</c> o <c>running</c> no.</summary>
    public bool EsFinal => Status is Exitosa or Parcial or Fallida;

    /// <summary>
    /// <c>result.warnings</c> y <c>file_errors</c> como <c>[{code, field, period}]</c> (jsonb), sin el <c>message</c> del portal
    /// (HU #14959, C.0).
    /// </summary>
    public string WarningsJson { get; init; } = "[]";

    /// <summary><c>statusReason.code</c> (solo con <c>sin_obligacion</c>).</summary>
    public string? StatusMotivo { get; init; }

    /// <summary><c>result.consultedAt</c>: la fecha del snapshot.</summary>
    public DateTimeOffset? ConsultadoEn { get; init; }

    /// <summary><c>lastPayment</c> del portal: vigencia, fecha y monto (cualquiera puede faltar).</summary>
    public (int? Vigencia, DateOnly? Fecha, decimal? Monto)? UltimoPago { get; init; }

    /// <summary><c>clearance.fileId</c>.</summary>
    public string? PazYSalvoArchivoId { get; init; }

    /// <summary><c>result.vehicle</c> (E4): datos no personales del vehículo; null si el portal no lo trae.</summary>
    public VehiculoLeido? Vehiculo { get; init; }

    /// <summary><c>result.error.httpStatus</c>. Null si la corrida no nació de un status HTTP o el aviso es anterior al campo.</summary>
    public int? ErrorHttpStatus { get; init; }

    /// <summary><c>result.error.detail</c>: texto del portal o detalle técnico redactado. No es la frase que ve el gestor.</summary>
    public string? ErrorDetalle { get; init; }

    public override string ToString() =>
        $"ResultadoLeido {{ ConsultaId = {ConsultaId}, Status = {Status}, Attempt = {Attempt}, ErrorCodigo = {ErrorCodigo}, Periodos = {Periodos.Count}, [cuerpo REDACTADO] }}";
}

/// <summary>Un aviso del webhook ya leído: su <c>delivery_id</c> y su <c>event</c> del cuerpo, y la consulta.</summary>
public sealed record AvisoLeido(string? DeliveryId, string? Evento, ResultadoLeido Consulta);

/// <summary>Resultado de consultar una consulta por GET.</summary>
public enum ClaseLectura
{
    /// <summary>El proveedor respondió la consulta (final o en curso, ver <see cref="ResultadoLeido.EsFinal"/>).</summary>
    Leida,

    /// <summary>La compañía no tiene api_key guardada.</summary>
    SinCredencial,

    /// <summary>El proveedor respondió 401 a la api_key.</summary>
    CredencialRechazada,

    /// <summary>No salió, incierto, otro estado HTTP o cuerpo ilegible: se vuelve a intentar según el calendario.</summary>
    Fallo,
}

public sealed record LecturaConsulta(ClaseLectura Clase, ResultadoLeido? Resultado = null, int? Status = null);

/// <summary>
/// Lee el resultado de una consulta del proveedor (guía §6–§9, plan §3.2; los <c>file_errors</c> de un <c>partial</c> se suman a los warnings): del cuerpo crudo del aviso
/// (<see cref="LeerAviso"/>), del JSON de una consulta (<see cref="DesdeConsulta"/>) o pidiéndola por GET con la api_key de la
/// compañía (<see cref="ConsultarAsync"/>, respaldo y conciliación). Tolerante con la forma: un campo ausente o de otro tipo es
/// null, nunca 0 (F2-CF14). Un <c>warning</c> puede venir como texto o como objeto con <c>code</c>; el de una vigencia
/// (<c>period_not_liquidable</c>) la marca no liquidable. No registra nada del cuerpo.
/// </summary>
/// <example>
/// <code>
/// var aviso = LectorResultado.LeerAviso(cuerpoCrudo);              // null si no es un aviso legible
/// var lectura = await lector.ConsultarAsync(empresa, "8d1e0c55-…", ct);
/// </code>
/// </example>
public sealed class LectorResultado(ClienteApiLiquidacion api, AlmacenCredenciales almacen)
{
    public const string AvisoNoLiquidable = "period_not_liquidable";

    /// <summary>Procesos fiscales que se leen por vigencia; los demás se ignoran.</summary>
    public const int MaximoProcesosFiscales = 20;

    /// <summary>Largo máximo de <c>description</c> de un proceso fiscal.</summary>
    public const int MaximoDescripcionProceso = 300;

    /// <summary>Largo máximo de <c>code</c>, <c>status</c> y <c>resolutionNumber</c> de un proceso fiscal.</summary>
    public const int MaximoCampoProceso = 64;

    /// <summary>La consulta por GET con la api_key de la compañía, clasificada.</summary>
    public async Task<LecturaConsulta> ConsultarAsync(Guid empresa, string consultaId, CancellationToken ct)
    {
        var credenciales = await almacen.LeerAsync(empresa, ct).ConfigureAwait(false);
        if (credenciales is null)
            return new LecturaConsulta(ClaseLectura.SinCredencial);

        var r = await api.ObtenerConsultaAsync(credenciales.ApiKey, consultaId, ct).ConfigureAwait(false);
        if (r is { Clase: ClaseEnvio.Respuesta, Status: StatusCodes.Status401Unauthorized })
            return new LecturaConsulta(ClaseLectura.CredencialRechazada, Status: r.Status);
        if (!r.Exitoso)
            return new LecturaConsulta(ClaseLectura.Fallo, Status: r.Status);

        var leido = DesdeConsulta(r.Valor!.CuerpoCrudo);
        return leido is null ? new LecturaConsulta(ClaseLectura.Fallo, Status: r.Status) : new LecturaConsulta(ClaseLectura.Leida, leido, r.Status);
    }

    /// <summary>El aviso del webhook (<c>{delivery_id, event, consulta}</c>); null si no es JSON o no trae una consulta con id.</summary>
    public static AvisoLeido? LeerAviso(ReadOnlyMemory<byte> cuerpo)
    {
        try
        {
            using var doc = JsonDocument.Parse(cuerpo);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("consulta", out var consulta))
                return null;
            var leido = Leer(consulta);
            return leido is null ? null : new AvisoLeido(Texto(doc.RootElement, "delivery_id"), Texto(doc.RootElement, "event"), leido);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Una consulta (forma de <c>GET /api/v1/consultas/{id}</c>); null si no es JSON o no trae id y estado.</summary>
    public static ResultadoLeido? DesdeConsulta(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Leer(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ResultadoLeido? Leer(JsonElement consulta)
    {
        if (consulta.ValueKind != JsonValueKind.Object || Texto(consulta, "id") is not { Length: > 0 } id || Texto(consulta, "status") is not { Length: > 0 } status)
            return null;

        var resultado = Objeto(consulta, "result");
        var error = resultado is { } r ? Objeto(r, "error") : null;
        var departamento = resultado is { } rd ? Objeto(rd, "department") : null;
        var totales = resultado is { } rt ? Objeto(rt, "totals") : null;
        var warnings = resultado is { } rw ? Codigos(rw, "warnings") : [];
        // partial: los montos se conservan y los errores de archivo quedan registrados junto a los warnings (guía §6).
        foreach (var codigo in Codigos(consulta, "file_errors"))
        {
            if (!warnings.Contains(codigo, StringComparer.Ordinal))
                warnings.Add(codigo);
        }
        var noLiquidables = resultado is { } rn ? PeriodosNoLiquidables(rn) : [];
        var periodos = new List<PeriodoLeido>();
        var hayArchivo = false;
        if (resultado is { } rp && rp.TryGetProperty("pendingPeriods", out var lista) && lista.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in lista.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object))
            {
                var periodo = TextoONumero(p, "period") ?? string.Empty;
                var fileId = Texto(p, "fileId");
                hayArchivo |= fileId is not null;
                periodos.Add(new PeriodoLeido(
                    periodo,
                    Monto(p, "appraisal"),
                    Monto(p, "tax"),
                    Monto(p, "penalty"),
                    Monto(p, "interest"),
                    Monto(p, "discounts"),
                    Monto(p, "previousPayments"),
                    Monto(p, "totalToPay"),
                    OtrosCargos(p),
                    Fecha(p, "dueDate"),
                    Texto(p, "paymentReference"),
                    fileId,
                    noLiquidables.Contains(periodo) || string.Equals(Texto(p, "warning"), AvisoNoLiquidable, StringComparison.Ordinal))
                {
                    ProcesosFiscales = ProcesosFiscales(p),
                });
            }
        }

        if (resultado is { } ra)
        {
            hayArchivo |= Texto(ra, "consolidatedFileId") is not null;
            hayArchivo |= Objeto(ra, "clearance") is { } paz && Texto(paz, "fileId") is not null;
            // Contrato del webhook §4.4 y §4.6: la constancia de consulta y los documentos del portal solo piden la descarga de
            // recibos; no tocan el estado, las vigencias ni el paz y salvo (PazYSalvoArchivoId sigue siendo clearance.fileId).
            hayArchivo |= Texto(ra, "consultationRecordFileId") is not null;
            hayArchivo |= Recibos.DescargaRecibos.Documentos(ra).Any(d => d.FileId is not null);
        }

        var pago = resultado is { } rl ? Objeto(rl, "lastPayment") : null;
        var motivo = resultado is { } rm ? Objeto(rm, "statusReason") : null;
        var clearance = resultado is { } rc ? Objeto(rc, "clearance") : null;
        var vehiculo = resultado is { } rv ? Objeto(rv, "vehicle") : null;
        return new ResultadoLeido(
            id,
            status,
            Entero(consulta, "attempt") ?? 1,
            Texto(consulta, "error_code") ?? (error is { } e1 ? Texto(e1, "code") : null),
            (error is { } e2 ? Texto(e2, "message") : null) ?? Texto(consulta, "error_message"),
            resultado is { } rs ? Texto(rs, "status") : null,
            departamento is { } d1 ? Texto(d1, "code") : null,
            departamento is { } d2 ? Texto(d2, "name") : null,
            totales is { } t ? Monto(t, "totalToPay") : null,
            periodos,
            warnings,
            hayArchivo,
            consulta.GetRawText())
        {
            WarningsJson = WarningsSinMensaje(resultado, consulta),
            StatusMotivo = motivo is { } m ? Texto(m, "code") : null,
            ConsultadoEn = resultado is { } rcons && Texto(rcons, "consultedAt") is { } c
                && DateTimeOffset.TryParse(c, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var cuando)
                ? cuando : null,
            UltimoPago = pago is { } up ? (Entero(up, "period"), Fecha(up, "date"), Monto(up, "amount")) : null,
            PazYSalvoArchivoId = clearance is { } cl ? Texto(cl, "fileId") : null,
            Vehiculo = vehiculo is { } v
                ? new VehiculoLeido(Texto(v, "fuelType"), Texto(v, "class"), Texto(v, "serviceType"), TextoONumero(v, "model"), Monto(v, "appraisal"))
                : null,
            ErrorHttpStatus = error is { } eh ? Entero(eh, "httpStatus") : null,
            ErrorDetalle = error is { } ed ? Texto(ed, "detail") : null,
        };
    }

    /// <summary><c>[{code, field, period}]</c> de <c>result.warnings</c> y de <c>file_errors</c>; el <c>message</c> del portal no se guarda.</summary>
    private static string WarningsSinMensaje(JsonElement? resultado, JsonElement consulta)
    {
        var avisos = new System.Text.Json.Nodes.JsonArray();
        void Sumar(JsonElement padre, string nombre)
        {
            if (!padre.TryGetProperty(nombre, out var lista) || lista.ValueKind != JsonValueKind.Array)
                return;
            foreach (var w in lista.EnumerateArray())
            {
                var (codigo, campo, periodo) = w.ValueKind switch
                {
                    JsonValueKind.String => (w.GetString(), null, null),
                    JsonValueKind.Object => (Texto(w, "code") ?? Texto(w, "type") ?? Texto(w, "error_code"), Texto(w, "field"), Entero(w, "period")),
                    _ => ((string?)null, (string?)null, (int?)null),
                };
                if (string.IsNullOrWhiteSpace(codigo))
                    continue;
                avisos.Add(new System.Text.Json.Nodes.JsonObject { ["code"] = codigo, ["field"] = campo, ["period"] = periodo });
            }
        }

        if (resultado is { } r)
            Sumar(r, "warnings");
        Sumar(consulta, "file_errors");
        return avisos.ToJsonString();
    }

    /// <summary>Códigos de una lista de <c>warnings</c> o <c>file_errors</c>: texto, o el <c>code</c> (o <c>type</c>/<c>error_code</c>) de un objeto.</summary>
    private static List<string> Codigos(JsonElement padre, string nombre)
    {
        var codigos = new List<string>();
        if (!padre.TryGetProperty(nombre, out var lista) || lista.ValueKind != JsonValueKind.Array)
            return codigos;
        foreach (var w in lista.EnumerateArray())
        {
            var codigo = w.ValueKind switch
            {
                JsonValueKind.String => w.GetString(),
                JsonValueKind.Object => Texto(w, "code") ?? Texto(w, "type") ?? Texto(w, "error_code"),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(codigo) && !codigos.Contains(codigo, StringComparer.Ordinal))
                codigos.Add(codigo);
        }

        return codigos;
    }

    private static HashSet<string> PeriodosNoLiquidables(JsonElement resultado)
    {
        var periodos = new HashSet<string>(StringComparer.Ordinal);
        if (!resultado.TryGetProperty("warnings", out var lista) || lista.ValueKind != JsonValueKind.Array)
            return periodos;
        foreach (var w in lista.EnumerateArray().Where(w => w.ValueKind == JsonValueKind.Object))
        {
            if (string.Equals(Texto(w, "code") ?? Texto(w, "type"), AvisoNoLiquidable, StringComparison.Ordinal) && TextoONumero(w, "period") is { } p)
                periodos.Add(p);
        }

        return periodos;
    }

    /// <summary>
    /// <c>fiscalProcesses</c> de la vigencia (CONTRATO §4.2.1): ausente o de otro tipo es vacío (avisos anteriores al campo). Cada
    /// texto saneado con <see cref="TextoProceso"/>; un proceso sin ningún dato se descarta; máximo <see cref="MaximoProcesosFiscales"/>.
    /// Sin redacción por dígitos: las resoluciones son números y el contrato garantiza que no llegan nombre ni documento del deudor.
    /// </summary>
    private static List<ProcesoFiscal> ProcesosFiscales(JsonElement periodo)
    {
        var procesos = new List<ProcesoFiscal>();
        if (!periodo.TryGetProperty("fiscalProcesses", out var lista) || lista.ValueKind != JsonValueKind.Array)
            return procesos;
        foreach (var f in lista.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.Object))
        {
            var proceso = new ProcesoFiscal(
                TextoProceso(Texto(f, "code"), MaximoCampoProceso),
                TextoProceso(Texto(f, "description"), MaximoDescripcionProceso),
                TextoProceso(Texto(f, "status"), MaximoCampoProceso),
                TextoProceso(Texto(f, "resolutionNumber"), MaximoCampoProceso));
            if (proceso is { Codigo: null, Descripcion: null, Estado: null, Resolucion: null })
                continue;
            procesos.Add(proceso);
            if (procesos.Count == MaximoProcesosFiscales)
                break;
        }

        return procesos;
    }

    /// <summary>Sin caracteres de control, espacios colapsados y recortado a <paramref name="maximo"/>; null si no queda texto.</summary>
    internal static string? TextoProceso(string? texto, int maximo)
    {
        if (string.IsNullOrEmpty(texto))
            return null;
        // Solo se examina el comienzo: lo que pase de 4 veces el máximo nunca se publica.
        var limite = Math.Min(texto.Length, 4 * maximo);
        var limpio = new System.Text.StringBuilder(limite);
        var espacio = false;
        foreach (var c in texto.AsSpan(0, limite))
        {
            if (char.IsWhiteSpace(c))
            {
                espacio = limpio.Length > 0;
                continue;
            }

            if (char.IsControl(c))
                continue;
            if (espacio)
            {
                limpio.Append(' ');
                espacio = false;
            }

            limpio.Append(c);
        }

        if (limpio.Length == 0)
            return null;
        if (limpio.Length <= maximo)
            return limpio.ToString();
        var corte = char.IsHighSurrogate(limpio[maximo - 1]) ? maximo - 1 : maximo;
        return limpio.ToString(0, corte).TrimEnd();
    }

    /// <summary><c>otherCharges</c> con los nombres del contrato REST (<c>{descripcion, monto}</c>); el monto puede ser null.</summary>
    private static string OtrosCargos(JsonElement periodo)
    {
        if (!periodo.TryGetProperty("otherCharges", out var lista) || lista.ValueKind != JsonValueKind.Array)
            return "[]";
        var cargos = lista.EnumerateArray()
            .Where(c => c.ValueKind == JsonValueKind.Object)
            .Select(c => new { descripcion = Texto(c, "description") ?? string.Empty, monto = Monto(c, "amount") })
            .ToList();
        return JsonSerializer.Serialize(cargos);
    }

    private static JsonElement? Objeto(JsonElement padre, string nombre) =>
        padre.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string? Texto(JsonElement padre, string nombre) =>
        padre.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? TextoONumero(JsonElement padre, string nombre) =>
        padre.TryGetProperty(nombre, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                _ => null,
            }
            : null;

    private static decimal? Monto(JsonElement padre, string nombre) =>
        padre.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d : null;

    private static int? Entero(JsonElement padre, string nombre) =>
        padre.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static DateOnly? Fecha(JsonElement padre, string nombre) =>
        Texto(padre, nombre) is { } s && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;
}

using System.Globalization;
using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>
/// <c>GET /liquidaciones/placas/{placa}/ejecuciones</c> (HU #14959 B3 y B11; impuestos.v1.yaml 1.4.0 <c>PaginaEjecucionesPlaca</c>):
/// todas las ejecuciones (intentos, plan C.0) de la placa en la compañía, la más reciente primero (<c>iniciadoEn DESC, numero
/// DESC</c>), de a 20 (máximo 100), con vigencias, recibos, último pago, orígenes de contacto y señales. Las señales y el resumen
/// se calculan sobre todas las ejecuciones con <c>hoy</c> en America/Bogota y la ventana de la compañía (B12). El intento abierto
/// lee los datos vivos del ítem; uno cerrado, su foto. Sin documento ni nombre de ningún propietario: el documento solo se
/// descifra aquí para comparar ejecuciones. Una placa sin ejecuciones en la compañía responde 404 PLACA_NO_ENCONTRADA.
/// </summary>
/// <example>
/// <code>
/// var pagina = await EjecucionesPlaca.LeerAsync(db, proteccion, empresa, "ABC123", 1, 20, ahora, ct);
/// </code>
/// </example>
public static class EjecucionesPlaca
{
    public const string PlacaNoEncontrada = "PLACA_NO_ENCONTRADA";
    public const string LiteralPlacaNoEncontrada = "No encontramos esta placa en tu compañía.";

    public static void Map(RouteGroupBuilder liquidaciones)
    {
        ArgumentNullException.ThrowIfNull(liquidaciones);
        liquidaciones.MapGet("/placas/{placa}/ejecuciones", EjecucionesAsync).RequirePermiso(Permisos.LiquidacionesVer).WithName("EjecucionesPlaca");
    }

    private static async Task<IResult> EjecucionesAsync(
        string placa, int? page, int? pageSize, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        AlmacenCredenciales almacen, AuditoriaLecturaBackoffice auditoria, IProteccionImpuestos proteccion, TimeProvider reloj, CancellationToken ct)
    {
        if (!Placa.TryNormalizar(placa, out var normalizada))
            throw ErroresLiquidaciones.Placa();
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(
            http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        var pagina = page is > 0 ? page.Value : 1;
        var tamano = pageSize is > 0 and <= 100 ? pageSize.Value : 20;
        return Results.Ok(await LeerAsync(db, proteccion, normalizada, pagina, tamano, reloj.GetUtcNow(), ct).ConfigureAwait(false));
    }

    public static async Task<object> LeerAsync(
        ImpuestosDb db, IProteccionImpuestos proteccion, string placa, int pagina, int tamano, DateTimeOffset ahora, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(proteccion);
        var (vistas, ventana) = await VistasAsync(db, [placa], ct).ConfigureAwait(false);
        if (vistas.Count == 0)
            throw new ReglaException(PlacaNoEncontrada, LiteralPlacaNoEncontrada, StatusCodes.Status404NotFound);
        var hoy = ServicioHistorialPlaca.FechaColombia(ahora);
        var senales = SenalesPlaca.Evaluar([.. vistas.Select(v => ParaSenales(v, proteccion))], hoy, ventana);
        var resumenSenales = Resumir(vistas, senales);
        var ultima = vistas[^1];
        var resumen = new
        {
            departamento = Departamento(ultima.Item),
            ultimaEjecucion = ultima.IniciadoEn,
            vigenciasVencidas = resumenSenales.VigenciasVencidas,
            recibosPorVencer = resumenSenales.RecibosPorVencer.Select(x => new { periodo = x.Periodo, dias = x.Dias }).ToList(),
            deudaSinCuantificar = resumenSenales.DeudaSinCuantificar,
            cambioPropietario = resumenSenales.CambioPropietario,
            puedeVerificarPago = ultima.Estado == EstadoItem.Exitoso
                && string.Equals(ultima.ResultadoStatus, "con_deuda", StringComparison.Ordinal),
        };

        var ordenadas = vistas.Select((v, i) => (v, s: senales[i])).Reverse().ToList();
        return new
        {
            placa,
            resumen,
            items = ordenadas.Skip((pagina - 1) * tamano).Take(tamano).Select(x => Ejecucion(x.v, x.s, proteccion)).ToList(),
            total = vistas.Count,
            page = pagina,
            pageSize = tamano,
        };
    }

    /// <summary>
    /// Placas de <paramref name="placas"/> con alguna señal activa en el resumen de su detalle (C1 <c>senalesActivas</c>, B11):
    /// vigencias vencidas, recibos por vencer, deuda sin cuantificar o cambio de propietario.
    /// </summary>
    internal static async Task<HashSet<string>> PlacasConSenalesAsync(
        ImpuestosDb db, IProteccionImpuestos proteccion, IReadOnlyCollection<string> placas, DateTimeOffset ahora, CancellationToken ct)
    {
        var activas = new HashSet<string>(StringComparer.Ordinal);
        if (placas.Count == 0)
            return activas;
        var (vistas, ventana) = await VistasAsync(db, placas, ct).ConfigureAwait(false);
        var hoy = ServicioHistorialPlaca.FechaColombia(ahora);
        foreach (var grupo in vistas.GroupBy(v => v.Item.Placa, StringComparer.Ordinal))
        {
            var deLaPlaca = grupo.ToList();
            var senales = SenalesPlaca.Evaluar([.. deLaPlaca.Select(v => ParaSenales(v, proteccion))], hoy, ventana);
            var r = Resumir(deLaPlaca, senales);
            if (r.VigenciasVencidas > 0 || r.RecibosPorVencer.Count > 0 || r.DeudaSinCuantificar || r.CambioPropietario)
                activas.Add(grupo.Key);
        }

        return activas;
    }

    private sealed record ResumenSenales(int VigenciasVencidas, List<(int Periodo, int Dias)> RecibosPorVencer, bool DeudaSinCuantificar, bool CambioPropietario);

    /// <summary>Señales de la cabecera del detalle: las de la última ejecución exitosa y el cambio de propietario de la última.</summary>
    private static ResumenSenales Resumir(List<VistaEjecucion> vistas, IReadOnlyList<SenalesEjecucion> senales)
    {
        var ultimaExitosa = vistas.Select((v, i) => (v, i)).LastOrDefault(x => x.v.Estado == EstadoItem.Exitoso);
        var s = ultimaExitosa.v is null ? null : senales[ultimaExitosa.i];
        return new ResumenSenales(
            s?.PorVigencia.Values.Count(x => x.Any(y => y.Tipo == TipoSenalVigencia.Vencida)) ?? 0,
            s is null ? [] : [.. s.PorVigencia
                .SelectMany(kv => kv.Value.Where(x => x.Tipo == TipoSenalVigencia.ReciboPorVencer).Select(x => (kv.Key, x.Dias ?? 0)))
                .OrderBy(x => x.Item2)],
            s?.PorVigencia.Values.Any(x => x.Any(y => y.Tipo == TipoSenalVigencia.CoactivoOEmbargo)) ?? false,
            senales.Count > 0 && senales[^1].CambioPropietario);
    }

    /// <summary>Todas las ejecuciones de las placas, en orden cronológico (inicio, número), y la ventana de la compañía.</summary>
    private static async Task<(List<VistaEjecucion> Vistas, int Ventana)> VistasAsync(ImpuestosDb db, IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var items = await db.Set<LiquidacionItem>().AsNoTracking().Where(i => placas.Contains(i.Placa)).ToListAsync(ct).ConfigureAwait(false);
        var ventana = await db.Set<ConfiguracionEmpresa>().AsNoTracking().Select(c => (int?)c.VentanaReciboPorVencerDias)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? ConfiguracionEmpresa.VentanaPorDefecto;
        if (items.Count == 0)
            return ([], ventana);
        var ids = items.Select(i => i.Id).ToList();
        var porItem = items.ToDictionary(i => i.Id);
        var loteIds = items.Select(i => i.LiquidacionId).Distinct().ToList();
        var lotes = await db.Set<Liquidacion>().AsNoTracking().Where(l => loteIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct).ConfigureAwait(false);
        var intentos = await db.Set<LiquidacionItemIntento>().AsNoTracking().Where(t => ids.Contains(t.ItemId)).ToListAsync(ct).ConfigureAwait(false);
        var reales = intentos.Select(t => t.Id).ToHashSet();
        // Ítems sin fila de intento (anteriores a M2 sin backfill): su intento en curso sale del propio ítem, sin id de ejecución.
        foreach (var sinFila in items.Where(i => !intentos.Any(t => t.ItemId == i.Id && t.Numero == i.NumeroIntento)))
        {
            var lote = lotes[sinFila.LiquidacionId];
            intentos.Add(LiquidacionItemIntento.Abrir(sinFila, RelanzamientoItem.DisparoDe(lote), sinFila.CreadoEn ?? lote.CreadaEn, lote.CreadaPorNombre));
        }

        var periodos = await db.Set<LiquidacionPeriodo>().AsNoTracking().Where(p => ids.Contains(p.ItemId)).ToListAsync(ct).ConfigureAwait(false);
        var recibos = await db.Set<Recibo>().AsNoTracking().Where(r => ids.Contains(r.ItemId)).ToListAsync(ct).ConfigureAwait(false);
        var vistas = intentos.Select(t => Vista(t, porItem[t.ItemId], lotes[porItem[t.ItemId].LiquidacionId], periodos, recibos, reales.Contains(t.Id)))
            .OrderBy(v => v.IniciadoEn).ThenBy(v => v.Numero).ToList();
        return (vistas, ventana);
    }

    /// <summary>Una ejecución con los datos vivos del ítem si está abierta, o con su foto si está cerrada.</summary>
    private sealed record VistaEjecucion(
        LiquidacionItemIntento Intento, LiquidacionItem Item, Liquidacion Lote, int Numero, DateTimeOffset IniciadoEn, DateTimeOffset? TerminadoEn,
        EstadoItem Estado, string? ResultadoStatus, CapaFallo? Capa, string? ErrorCodigo, ClaseError? ErrorClase, string? ErrorMensaje,
        decimal? Total, bool Parcial, byte[]? Propietario, string? OrigenDireccion, string? OrigenCorreo, string? OrigenTelefono, string? ContactoNombre,
        Guid? ConsultaRunt, byte[]? ResultadoCifrado,
        List<LiquidacionPeriodo> Periodos, List<Recibo> Recibos, bool Registrada);

    private static VistaEjecucion Vista(
        LiquidacionItemIntento t, LiquidacionItem i, Liquidacion lote, List<LiquidacionPeriodo> periodos, List<Recibo> recibos, bool registrada)
    {
        var vivo = t.Abierto || t.Numero == i.NumeroIntento;
        var terminado = t.TerminadoEn ?? (vivo && EstadosItem.EsFinal(i.Estado) ? i.ActualizadoEn : null);
        return new VistaEjecucion(
            t, i, lote, t.Numero, t.IniciadoEn, terminado,
            vivo ? i.Estado : t.Estado,
            vivo ? i.ResultadoStatus ?? t.ResultadoStatus : t.ResultadoStatus,
            vivo ? i.CapaFallo : t.CapaFallo,
            vivo ? i.ErrorCodigo : t.ErrorCodigo,
            vivo ? i.ErrorClase : t.ErrorClase,
            vivo ? i.ErrorMensaje : t.ErrorMensaje,
            vivo ? i.TotalAPagar : t.TotalAPagar,
            vivo ? i.Parcial : t.Parcial,
            vivo ? i.DocumentoNumeroCifrado ?? t.PropietarioCifrado : t.PropietarioCifrado,
            vivo ? i.OrigenDireccion : t.OrigenDireccion,
            vivo ? i.OrigenCorreo : t.OrigenCorreo,
            vivo ? i.OrigenTelefono : t.OrigenTelefono,
            vivo ? i.ContactoNombre : t.ContactoNombre,
            vivo ? i.ConsultaRuntId : t.ConsultaRuntId,
            vivo ? i.ResultadoCifrado ?? t.ResultadoCifrado : t.ResultadoCifrado,
            [.. periodos.Where(p => p.ItemId == i.Id && p.IntentoNumero == t.Numero).OrderBy(p => p.Periodo, StringComparer.Ordinal)],
            [.. recibos.Where(r => r.ItemId == i.Id && r.IntentoNumero == t.Numero).OrderBy(r => r.Id)],
            registrada);
    }

    private static EjecucionParaSenales ParaSenales(VistaEjecucion v, IProteccionImpuestos proteccion) => new(
        v.Estado == EstadoItem.Exitoso,
        v.ResultadoStatus,
        v.Intento.ConsultadoEn?.Year,
        [.. v.Periodos.Select(p => new VigenciaParaSenales(Anio(p.Periodo), p.TotalAPagar, p.Vencimiento))],
        [.. Avisos(v.Intento.Warnings).Select(a => new AvisoParaSenales(a.Codigo, a.Periodo))],
        Documento(v.Propietario, proteccion));

    private static object Ejecucion(VistaEjecucion v, SenalesEjecucion s, IProteccionImpuestos proteccion)
    {
        var motivos = v.Periodos.Any(p => p.NoLiquidable) ? MotivosNoLiquidable(v.ResultadoCifrado, proteccion) : new Dictionary<int, string>();
        return EjecucionDto(v, s, motivos);
    }

    private static object EjecucionDto(VistaEjecucion v, SenalesEjecucion s, Dictionary<int, string> motivos) => new
    {
        ejecucionId = v.Registrada ? v.Intento.Id : (Guid?)null,
        numero = v.Numero,
        itemId = v.Item.Id,
        liquidacion = new { id = v.Lote.Id, tipo = CodigosDeEnum.Codigo(v.Lote.Tipo), nombreArchivo = v.Lote.NombreArchivo },
        disparo = CodigosDeEnum.Codigo(v.Intento.Disparo),
        iniciadoEn = v.IniciadoEn,
        terminadoEn = v.TerminadoEn,
        estado = CodigosDeEnum.Codigo(v.Estado),
        marca = Marca(v.Estado),
        resultado = v.ResultadoStatus,
        resultadoMotivo = v.Intento.StatusMotivo,
        parcial = v.Parcial,
        capa = v.Capa is { } c ? CodigosDeEnum.Codigo(c) : null,
        errorCodigo = v.ErrorCodigo,
        errorClase = v.ErrorClase is { } k ? CodigosDeEnum.Codigo(k) : null,
        mensajeAmigable = v.ErrorMensaje,
        departamento = Departamento(v.Item),
        secretaria = v.Item.SecretariaCiudad is null && v.Item.SecretariaNombre is null
            ? null : new { ciudad = v.Item.SecretariaCiudad, nombre = v.Item.SecretariaNombre },
        total = v.Total,
        vigencias = v.Periodos.Select(p => new
        {
            periodo = Anio(p.Periodo),
            avaluo = p.Avaluo,
            impuesto = p.Impuesto,
            sancion = p.Sancion,
            intereses = p.Intereses,
            descuentos = p.Descuentos,
            otrosCargos = OtrosCargos(p.OtrosCargos),
            total = p.TotalAPagar,
            fechaLimite = p.Vencimiento,
            referencia = p.ReferenciaPago,
            noLiquidable = p.NoLiquidable,
            motivoNoLiquidable = p.NoLiquidable && motivos.TryGetValue(Anio(p.Periodo), out var motivo) ? motivo : null,
            senales = s.De(Anio(p.Periodo)).Select(x => new { tipo = CodigosDeEnum.Codigo(x.Tipo), texto = x.Texto, dias = x.Dias }),
        }),
        recibos = v.Recibos.Select(r => new
        {
            id = r.Id,
            tipo = r.Tipo == TipoRecibo.PazYSalvo ? "PAZ_Y_SALVO" : "RECIBO",
            periodos = r.Periodos.Select(Anio),
            estado = CodigosDeEnum.Codigo(r.Estado),
            descarga = r.Estado == EstadoRecibo.Guardado
                ? $"{Program.Prefijo}/liquidaciones/{v.Lote.Id}/items/{v.Item.Id}/recibos/{r.Id}" : null,
        }),
        pazYSalvo = v.Intento.PazYSalvoArchivoId is { } archivo ? new { archivoId = archivo } : null,
        ultimoPago = v.Intento.UltimoPagoVigencia is null && v.Intento.UltimoPagoFecha is null && v.Intento.UltimoPagoMonto is null
            ? null : new { vigencia = v.Intento.UltimoPagoVigencia, fecha = v.Intento.UltimoPagoFecha, monto = v.Intento.UltimoPagoMonto },
        contacto = new
        {
            origenDireccion = Origen(v.OrigenDireccion),
            origenCorreo = Origen(v.OrigenCorreo),
            origenTelefono = Origen(v.OrigenTelefono),
            nombre = v.ContactoNombre,
        },
        tieneRunt = v.ConsultaRunt is not null,
        iniciadoPor = v.Intento.IniciadoPor ?? v.Lote.CreadaPorNombre,
        senales = new { cambioPropietario = s.CambioPropietario },
    };

    /// <summary>Marca del acordeón (B6): verde, roja, azul o gris.</summary>
    internal static string Marca(EstadoItem estado) => estado switch
    {
        EstadoItem.Exitoso => "EXITOSA",
        EstadoItem.Omitida => "OMITIDA",
        EstadoItem.Pendiente or EstadoItem.ConsultandoRunt or EstadoItem.ReintentoProgramado or EstadoItem.Enviando
            or EstadoItem.Enviado or EstadoItem.Incierto => "EN_CURSO",
        _ => "FALLIDA",
    };

    private static object? Departamento(LiquidacionItem? item) =>
        item?.DepartamentoCodigo is { } codigo ? new { codigo, nombre = item.DepartamentoNombre } : null;

    /// <summary>RUNT, CONFIGURACION (contacto de liquidación; RESPALDO en ejecuciones anteriores a M5) o sin dato.</summary>
    private static string Origen(string? origen) => origen switch
    {
        "RUNT" => "RUNT",
        null or "" => "NINGUNO",
        _ => "CONFIGURACION",
    };

    private static int Anio(string periodo) =>
        int.TryParse(periodo.AsSpan(0, Math.Min(4, periodo.Length)), NumberStyles.None, CultureInfo.InvariantCulture, out var anio) ? anio : 0;

    private static string? Documento(byte[]? cifrado, IProteccionImpuestos proteccion)
    {
        if (cifrado is null)
            return null;
        try
        {
            return proteccion.DesprotegerPii(cifrado);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private static List<(string Codigo, int? Periodo)> Avisos(string json)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
        var avisos = new List<(string, int?)>();
        foreach (var w in doc.RootElement.EnumerateArray().Where(w => w.ValueKind == JsonValueKind.Object))
        {
            if (w.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String)
                avisos.Add((c.GetString()!, w.TryGetProperty("period", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : null));
        }

        return avisos;
    }

    /// <summary>
    /// Motivo del portal por vigencia no liquidable (ajustes Kyverum D): el <c>message</c> de cada warning
    /// <c>period_not_liquidable</c> de <c>result.warnings</c> del resultado guardado (cifrado), por su <c>period</c>. La columna
    /// <c>warnings</c> del intento no guarda el <c>message</c>; sin resultado o ilegible, ninguno (no se inventa texto).
    /// </summary>
    private static Dictionary<int, string> MotivosNoLiquidable(byte[]? cifrado, IProteccionImpuestos proteccion)
    {
        var motivos = new Dictionary<int, string>();
        if (cifrado is null)
            return motivos;
        try
        {
            using var doc = JsonDocument.Parse(proteccion.DesprotegerResultado(cifrado));
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object
                || !result.TryGetProperty("warnings", out var warnings) || warnings.ValueKind != JsonValueKind.Array)
                return motivos;
            foreach (var w in warnings.EnumerateArray().Where(w => w.ValueKind == JsonValueKind.Object))
            {
                var codigo = Texto(w, "code") ?? Texto(w, "type");
                if (!string.Equals(codigo, SenalesPlaca.AvisoNoLiquidable, StringComparison.Ordinal) || Texto(w, "message") is not { Length: > 0 } mensaje)
                    continue;
                int? periodo = w.TryGetProperty("period", out var p) ? p.ValueKind switch
                {
                    JsonValueKind.Number when p.TryGetInt32(out var n) => n,
                    JsonValueKind.String => Anio(p.GetString() ?? string.Empty),
                    _ => null,
                } : null;
                if (periodo is > 0)
                    motivos.TryAdd(periodo.Value, mensaje);
            }
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            motivos.Clear();
        }

        return motivos;
    }

    private static string? Texto(JsonElement padre, string nombre) =>
        padre.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary><c>otros_cargos</c> (<c>[{descripcion, monto}]</c>) como <c>[{concepto, valor}]</c>; un monto sin dato es null.</summary>
    private static List<object> OtrosCargos(string json)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
        var cargos = new List<object>();
        foreach (var c in doc.RootElement.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object))
        {
            var concepto = c.TryGetProperty("descripcion", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            decimal? valor = c.TryGetProperty("monto", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetDecimal(out var x) ? x : null;
            cargos.Add(new { concepto = concepto ?? string.Empty, valor });
        }

        return cargos;
    }
}

using Flit.Consultas.Grpc.V1;

namespace Flit.Diagnostico.Api.Modulos.Consultas.Fuentes;

/// <summary>
/// Una vigencia (año gravable) del impuesto en el payload de la celda: año, valor en pesos enteros y si está pagada.
/// HU #14959: <c>procesos_fiscales</c> (lo que el portal informa, vacío si no hay) y <c>valor_por_confirmar</c> (el portal no dio el
/// monto: <c>valor</c> queda en 0 solo por compatibilidad). Un payload guardado antes de estos campos se lee con [] y false.
/// </summary>
public sealed record VigenciaResultadoImpuesto(
    int Anio,
    long Valor,
    bool Pagada,
    string? LiquidacionId = null,
    long? Avaluo = null,
    string? ReferenciaPago = null,
    string? FechaVencimiento = null,
    IReadOnlyList<ProcesoFiscalResultadoImpuesto>? ProcesosFiscales = null,
    bool ValorPorConfirmar = false);

/// <summary>Un proceso fiscal o de cobro coactivo de la vigencia (HU #14959). Un campo vacío queda null y no se guarda.</summary>
public sealed record ProcesoFiscalResultadoImpuesto(string? Codigo, string? Descripcion, string? Estado, string? Resolucion);

/// <summary>
/// Un PDF del portal aparte de los recibos y del paz y salvo (HU #14959, webhook §4.6). <see cref="Tipo"/> es <c>HISTORIAL_PAGOS</c>,
/// <c>ESTADO_CUENTA</c> o <c>NOTIFICACION</c>. <see cref="ArchivoId"/> se guarda en el payload para la descarga por posición
/// (<c>documento-{n}</c>) y nunca viaja al navegador; null si la fuente no guardó el PDF.
/// </summary>
public sealed record DocumentoPortalResultadoImpuesto(
    string Tipo, int? Anio, string? Numero, string? Fecha, string? Descripcion, string? ArchivoId);

/// <summary>Último pago informado. Un campo vacío queda null: no se inventa cero ni fecha.</summary>
public sealed record UltimoPagoResultadoImpuesto(int? Anio, long? Valor, string? Fecha);

/// <summary>
/// Aviso no bloqueante o validación que no coincidió (D6). <see cref="Tipo"/> es <c>VALIDACION</c> o <c>AVISO</c>.
/// Nunca el valor enviado ni el del portal.
/// </summary>
public sealed record AdvertenciaResultadoImpuesto(string Tipo, string Campo, string Codigo, int? Anio);

/// <summary>
/// Resultado normalizado del impuesto departamental, guardado en el payload de la celda IMPUESTO_DEPARTAMENTAL en snake_case.
/// <c>tiene_deuda</c> es la confirmación. <c>monto_total</c> es null cuando el servicio no informó valor (también con deuda).
/// El vacío de un opcional no se convierte en cero. Nunca el proveedor, la transacción ni el origen (R-20).
/// </summary>
public sealed record ResultadoImpuesto(
    long? MontoTotal,
    IReadOnlyList<VigenciaResultadoImpuesto> Vigencias,
    string DepartamentoCodigo,
    bool TieneDeuda = false,
    long? InteresesMora = null,
    long? Sanciones = null,
    long? AvaluoComercial = null,
    UltimoPagoResultadoImpuesto? UltimoPago = null,
    string? LiquidacionConsolidadaId = null,
    string? PeriodoCertificacion = null,
    string? FechaConsultaProveedor = null,
    bool DatoParcial = false,
    IReadOnlyList<AdvertenciaResultadoImpuesto>? Advertencias = null,
    string? PazYSalvoArchivoId = null,
    IReadOnlyList<DocumentoPortalResultadoImpuesto>? DocumentosPortal = null,
    string? ConstanciaConsultaArchivoId = null)
{
    /// <summary>
    /// Lee el monto, las vigencias y los opcionales. <c>monto_total</c> solo si <c>monto_informado</c>; un negativo es sin dato.
    /// Las cadenas en blanco quedan null.
    /// </summary>
    public static ResultadoImpuesto Normalizar(ConsultarImpuestoVehicularResponse respuesta, string departamentoCodigo)
    {
        ArgumentNullException.ThrowIfNull(respuesta);
        ArgumentException.ThrowIfNullOrWhiteSpace(departamentoCodigo);
        var vigencias = respuesta.Vigencias
            .OrderBy(v => v.Anio)
            .Select(v => new VigenciaResultadoImpuesto(
                v.Anio,
                Math.Max(v.Valor, 0),
                v.Pagada,
                v.HasLiquidacionId ? Texto(v.LiquidacionId) : null,
                v.HasAvaluo ? NoNegativo(v.Avaluo) : null,
                v.HasReferenciaPago ? Texto(v.ReferenciaPago) : null,
                v.HasFechaVencimiento ? Texto(v.FechaVencimiento) : null,
                Procesos(v),
                v.ValorPorConfirmar))
            .ToList();
        return new ResultadoImpuesto(
            respuesta.MontoInformado ? NoNegativo(respuesta.MontoTotal) : null,
            vigencias,
            departamentoCodigo.Trim(),
            respuesta.TieneDeuda,
            respuesta.HasInteresesMora ? NoNegativo(respuesta.InteresesMora) : null,
            respuesta.HasSanciones ? NoNegativo(respuesta.Sanciones) : null,
            respuesta.HasAvaluoComercial ? NoNegativo(respuesta.AvaluoComercial) : null,
            Pago(respuesta.UltimoPago),
            respuesta.HasLiquidacionConsolidadaId ? Texto(respuesta.LiquidacionConsolidadaId) : null,
            respuesta.HasPeriodoCertificacion ? Texto(respuesta.PeriodoCertificacion) : null,
            respuesta.HasFechaConsultaProveedor ? Texto(respuesta.FechaConsultaProveedor) : null,
            respuesta.DatoParcial,
            LeerAdvertencias(respuesta),
            respuesta.HasPazYSalvoArchivoId ? Texto(respuesta.PazYSalvoArchivoId) : null,
            Documentos(respuesta),
            respuesta.HasConstanciaConsultaArchivoId ? Texto(respuesta.ConstanciaConsultaArchivoId) : null);
    }

    /// <summary>
    /// Documentos del portal en el orden de la fuente (HU #14959). Un tipo sin especificar no se guarda; sin documentos queda null y
    /// la clave no se escribe, así el payload de un aviso viejo no cambia.
    /// </summary>
    /// <summary>Tope de documentos del portal guardados: el mismo de la fuente y del patrón <c>documento-{n}</c> (n 1..20).</summary>
    public const int MaxDocumentosPortal = 20;

    private static List<DocumentoPortalResultadoImpuesto>? Documentos(ConsultarImpuestoVehicularResponse respuesta)
    {
        var lista = new List<DocumentoPortalResultadoImpuesto>(respuesta.Documentos.Count);
        foreach (var d in respuesta.Documentos)
        {
            if (lista.Count == MaxDocumentosPortal)
                break;
            var tipo = d.Tipo switch
            {
                TipoDocumentoPortalImpuesto.HistorialPagos => "HISTORIAL_PAGOS",
                TipoDocumentoPortalImpuesto.EstadoCuenta => "ESTADO_CUENTA",
                TipoDocumentoPortalImpuesto.Notificacion => "NOTIFICACION",
                _ => null,
            };
            if (tipo is null)
                continue;
            lista.Add(new DocumentoPortalResultadoImpuesto(
                tipo,
                d.HasAnio ? d.Anio : null,
                d.HasNumero ? Texto(d.Numero) : null,
                d.HasFecha ? Texto(d.Fecha) : null,
                d.HasDescripcion ? Texto(d.Descripcion) : null,
                d.HasArchivoId ? Texto(d.ArchivoId) : null));
        }

        return lista.Count == 0 ? null : lista;
    }

    private static List<AdvertenciaResultadoImpuesto>? LeerAdvertencias(ConsultarImpuestoVehicularResponse respuesta)
    {
        if (respuesta.Advertencias.Count == 0)
            return null;
        var lista = new List<AdvertenciaResultadoImpuesto>(respuesta.Advertencias.Count);
        foreach (var a in respuesta.Advertencias)
        {
            var tipo = a.Tipo switch
            {
                TipoAdvertenciaImpuesto.Validacion => "VALIDACION",
                TipoAdvertenciaImpuesto.Aviso => "AVISO",
                _ => null,
            };
            if (tipo is null)
                continue;
            lista.Add(new AdvertenciaResultadoImpuesto(
                tipo,
                Texto(a.Campo) ?? string.Empty,
                Texto(a.Codigo) ?? string.Empty,
                a.HasAnio ? a.Anio : null));
        }

        return lista.Count == 0 ? null : lista;
    }

    /// <summary>Procesos fiscales de la vigencia: textos recortados (vacío = null); un proceso sin ningún campo se descarta.</summary>
    private static List<ProcesoFiscalResultadoImpuesto> Procesos(VigenciaImpuesto vigencia) =>
        [.. vigencia.ProcesosFiscales
            .Select(p => new ProcesoFiscalResultadoImpuesto(
                p.HasCodigo ? Texto(p.Codigo) : null,
                p.HasDescripcion ? Texto(p.Descripcion) : null,
                p.HasEstado ? Texto(p.Estado) : null,
                p.HasResolucion ? Texto(p.Resolucion) : null))
            .Where(p => p is not { Codigo: null, Descripcion: null, Estado: null, Resolucion: null })];

    private static long? NoNegativo(long valor) => valor < 0 ? null : valor;

    private static string? Texto(string? valor)
    {
        var limpio = valor?.Trim();
        return string.IsNullOrEmpty(limpio) ? null : limpio;
    }

    private static UltimoPagoResultadoImpuesto? Pago(UltimoPagoImpuesto? pago)
    {
        if (pago is null)
            return null;
        var anio = pago.HasAnio ? pago.Anio : (int?)null;
        var valor = pago.HasValor ? NoNegativo(pago.Valor) : null;
        var fecha = pago.HasFecha ? Texto(pago.Fecha) : null;
        return anio is null && valor is null && fecha is null ? null : new UltimoPagoResultadoImpuesto(anio, valor, fecha);
    }
}

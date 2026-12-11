namespace Flit.Consultas.Api.Impuesto;

internal enum TipoAdvertenciaLeida { Validacion, Aviso }

internal sealed record AdvertenciaLeida(TipoAdvertenciaLeida Tipo, string Campo, string Codigo, int? Anio);

/// <summary>
/// Una vigencia leída. <paramref name="Pagada"/> queda en falso: el detalle de la fuente es lo no pagado.
/// <paramref name="ValorPorConfirmar"/> es verdadero si la fuente no trajo <c>totalToPay</c> (ausente o null): <paramref name="Valor"/>
/// queda en 0 solo por compatibilidad. <paramref name="ProcesosFiscales"/> nunca es null (vacío si no hay procesos).
/// </summary>
internal sealed record VigenciaLeida(
    int Anio,
    long Valor,
    bool Pagada,
    string? LiquidacionId,
    long? Avaluo,
    string? ReferenciaPago,
    string? FechaVencimiento,
    IReadOnlyList<ProcesoFiscalLeido> ProcesosFiscales,
    bool ValorPorConfirmar);

/// <summary>Un proceso fiscal de la vigencia (<c>fiscalProcesses[]</c>), saneado. Al menos un campo no es null.</summary>
internal sealed record ProcesoFiscalLeido(string? Codigo, string? Descripcion, string? Estado, string? Resolucion);

/// <summary>Tipo de un documento del portal (<c>documents[].type</c>, contrato del webhook §4.6). Un tipo desconocido no se lee.</summary>
internal enum TipoDocumentoPortalLeido { HistorialPagos, EstadoCuenta, Notificacion }

/// <summary>
/// Un PDF del portal aparte de los recibos y del paz y salvo (<c>documents[]</c>, HU #14959), saneado como los procesos fiscales.
/// <paramref name="ArchivoId"/> es null si la fuente no lo guardó o no pasa la forma segura; <paramref name="Fecha"/> es AAAA-MM-DD o null.
/// </summary>
internal sealed record DocumentoPortalLeido(
    TipoDocumentoPortalLeido Tipo, int? Anio, string? Numero, string? Fecha, string? Descripcion, string? ArchivoId);

/// <summary>
/// Lo que el intérprete puede afirmar. No lleva textos del proveedor.
/// <see cref="MontoTotal"/> es null cuando la fuente no informó un valor, también si escribió «0» habiendo deuda.
/// <para>
/// <see cref="EstadoFuente"/> (<c>status</c>), <see cref="EstadoResultadoFuente"/> (<c>result.status</c>) y
/// <see cref="CodigoErrorFuente"/> (<c>error_code</c>) son solo para el log de diagnóstico de core-consultas: pasan la forma
/// <c>^[a-z0-9_]{1,64}$</c> o quedan en <c>no_reconocido</c>. No viajan al proto ni a Diagnóstico.
/// </para>
/// </summary>
internal sealed record VeredictoImpuesto(
    bool Confirmado,
    string? Codigo,
    bool TieneDeuda,
    long? MontoTotal,
    bool MontoInformado,
    bool DatoParcial,
    IReadOnlyList<VigenciaLeida> Vigencias,
    long? InteresesMora,
    long? Sanciones,
    long? AvaluoComercial,
    string? LiquidacionConsolidadaId,
    string? PeriodoCertificacion,
    string? FechaConsulta,
    int? UltimoPagoAnio,
    long? UltimoPagoValor,
    string? UltimoPagoFecha,
    IReadOnlyList<AdvertenciaLeida> Advertencias,
    string? EstadoFuente = null,
    string? EstadoResultadoFuente = null,
    string? CodigoErrorFuente = null,
    string? PazYSalvoArchivoId = null)
{
    /// <summary><c>result.documents[]</c> (HU #14959). Nunca null; vacío si no hay, en avisos viejos o sin veredicto confirmado.</summary>
    public IReadOnlyList<DocumentoPortalLeido> Documentos { get; init; } = [];

    /// <summary><c>result.consultationRecordFileId</c> (HU #14959): constancia de consulta, no es paz y salvo. Null si no vino.</summary>
    public string? ConstanciaConsultaArchivoId { get; init; }

    public override string ToString() =>
        $"VeredictoImpuesto {{ Confirmado = {Confirmado}, Codigo = {Codigo}, TieneDeuda = {TieneDeuda}, MontoTotal = {MontoTotal}, DatoParcial = {DatoParcial}, Vigencias = {Vigencias.Count}, Advertencias = {Advertencias.Count} }}";
}

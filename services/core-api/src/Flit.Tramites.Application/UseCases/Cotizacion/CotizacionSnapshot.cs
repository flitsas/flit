using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// De lo calculado a lo guardado, y de lo guardado a la respuesta (contrato F4b §3.5 y §4). No escribe en la base: una
/// simulación puede usar los dos pasos sin guardar.
/// </summary>
/// <example>
/// <code>
/// var nueva = CotizacionSnapshot.Crear(solicitud, insumos, CotizadorCompaniaCalculator.Calcular(insumos), actorId);
/// var dto = CotizacionSnapshot.Proyectar(await cotizaciones.GetCurrentAsync(tramiteId, tenantId, ct));
/// </code>
/// </example>
public static class CotizacionSnapshot
{
    /// <summary>CHECK de <c>procedure_instance_quote_lines.detail</c>.</summary>
    private const int MaximoDetalle = 262_144;

    private const int LargoClaseRunt = 80;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Solo <c>Fines</c> lleva números de comparendo: el resto se copia a <c>audit.audit_logs</c> (SF-10).</summary>
    public static ProcedureInstanceQuote Crear(
        CotizacionSolicitud solicitud, CotizacionInsumos insumos, CotizacionCalculada calculada, Guid? actorId)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        ArgumentNullException.ThrowIfNull(insumos);
        ArgumentNullException.ThrowIfNull(calculada);

        var cotizacion = new ProcedureInstanceQuote
        {
            Id = Guid.CreateVersion7(),
            TenantId = solicitud.TenantId,
            ProcedureInstanceId = solicitud.TramiteId ?? Guid.Empty,
            TariffYear = checked((short)calculada.AnioTarifas),
            QuotedAt = insumos.QuotedAt,
            QuotedBy = actorId,
            TotalCop = calculada.TotalCop,
            OrganismAmountCop = calculada.Rubros.Single(r => r.Concepto == CotizacionConceptos.Organismo).ValorCop,
            RuntClass = ClaseGuardable(insumos.ClaseRunt),
            VehicleTariffClassId = insumos.ClaseCanonicaId,
            TransitOfficeId = insumos.Organismo.Id,
            AppraisalCop = calculada.AvaluoCop,
            SaleCop = calculada.VentaCop,
            SaleBelowAppraisal = calculada.VentaMenorAlAvaluo,
            ChargesTaxOrSemaforizacion = calculada.CobraImpuestoOSemaforizacion,
            CreatedAt = insumos.QuotedAt,
            CreatedBy = actorId,
        };

        foreach (var (rubro, posicion) in calculada.Rubros.Select((r, i) => (r, i)))
        {
            cotizacion.Lines.Add(new ProcedureInstanceQuoteLine
            {
                Id = Guid.CreateVersion7(),
                TenantId = cotizacion.TenantId,
                QuoteId = cotizacion.Id,
                Concept = rubro.Concepto,
                Status = rubro.Estado,
                AmountCop = rubro.ValorCop,
                Label = rubro.Etiqueta,
                ReasonCode = rubro.Motivo,
                Warning = rubro.Aviso,
                SourceRef = rubro.ReferenciaId?.ToString(),
                Detail = Detalle(rubro.Concepto, calculada),
                SortOrder = (short)(posicion + 1),
                CreatedAt = cotizacion.CreatedAt,
                CreatedBy = actorId,
            });
        }

        foreach (var comparendo in calculada.Comparendos)
        {
            cotizacion.Fines.Add(new ProcedureInstanceQuoteFine
            {
                Id = Guid.CreateVersion7(),
                TenantId = cotizacion.TenantId,
                QuoteId = cotizacion.Id,
                FineNumber = comparendo.Numero,
                AmountCop = comparendo.ValorCop,
                SourceKind = comparendo.Fuente,
                CreatedAt = cotizacion.CreatedAt,
                CreatedBy = actorId,
            });
        }

        return cotizacion;
    }

    /// <exception cref="ArgumentException">No hay cotización vigente.</exception>
    public static QuoteDto Proyectar(CotizacionDelTramite leida)
    {
        ArgumentNullException.ThrowIfNull(leida);
        var vigente = leida.Vigente ?? throw new ArgumentException("El trámite no tiene cotización.", nameof(leida));

        var organismo = Leer<DetalleOrganismo>(vigente, CotizacionConceptos.Organismo);
        var comparendos = Leer<DetalleComparendos>(vigente, CotizacionConceptos.Comparendos);
        return new QuoteDto
        {
            Id = vigente.Id,
            ProcedureInstanceId = vigente.ProcedureInstanceId,
            QuotedAt = vigente.QuotedAt,
            TariffYear = vigente.TariffYear,
            FrozenAt = vigente.FrozenAt,
            CanRequote = leida.Estado == TramiteEstado.Borrador,
            TotalCop = vigente.TotalCop,
            TransitOffice = vigente.TransitOfficeId is { } id && leida.Organismo is { } nombre ? new QuoteTransitOfficeDto(id, nombre) : null,
            RuntClass = vigente.RuntClass,
            CanonicalClass = leida.Clase is { } clase && clase.Id == vigente.VehicleTariffClassId ? Clase(clase) : null,
            SaleCop = vigente.SaleCop,
            AppraisalCop = vigente.AppraisalCop,
            SaleBelowAppraisal = vigente.SaleBelowAppraisal,
            TaxOrSemaforizacionNotice = vigente.ChargesTaxOrSemaforizacion,
            HasFines = comparendos.HasFines,
            Lines = [.. vigente.Lines.OrderBy(l => l.SortOrder).Select(Linea)],
            OrganismBreakdown = organismo.Breakdown,
            Matrix = organismo.Matrix,
            AdditionalCharges = organismo.AdditionalCharges,
            FinesSources = comparendos.FinesSources,
            Fines = [.. vigente.Fines
                .OrderBy(f => OrdenDeFuente(f.SourceKind))
                .ThenBy(f => f.FineNumber is null)
                .ThenBy(f => f.FineNumber, StringComparer.Ordinal)
                .ThenBy(f => f.Id)
                .Select(f => new QuoteFineDto(f.FineNumber, f.AmountCop, f.SourceKind))],
            Reconciliation = leida.Conciliacion is { } c
                ? new QuoteReconciliationDto(
                    c.Id, c.InvoiceAmountCop, c.QuotedOrganismAmountCop, c.DifferenceCop, c.ReconciledAt, c.QuoteId == vigente.Id)
                : null,
        };
    }

    private static QuoteLineDto Linea(ProcedureInstanceQuoteLine linea)
    {
        var rubro = CotizadorCompaniaCalculator.Rubro(linea.Concept);
        return new QuoteLineDto(
            linea.Concept, rubro.Grupo, linea.Status, linea.AmountCop, linea.Label, linea.ReasonCode, linea.Warning, rubro.Fuente);
    }

    private static string Detalle(string concepto, CotizacionCalculada calculada) => concepto switch
    {
        CotizacionConceptos.Organismo => DetalleDelOrganismo(calculada),
        CotizacionConceptos.Comparendos => JsonSerializer.Serialize(
            new DetalleComparendos
            {
                FinesSources = [.. calculada.FuentesComparendos.Select(f => new QuoteFinesSourceDto(f.Tipo, f.Estado, f.Motivo, f.Cantidad, f.ValorCop))],
                HasFines = calculada.TieneComparendos,
            },
            Json),
        _ => "{}",
    };

    /// <summary>
    /// La matriz y los cobros solo informan. Si no caben, se quitan en este orden: matriz, textos de los cobros y cobros
    /// desde el final (enmienda 13).
    /// </summary>
    private static string DetalleDelOrganismo(CotizacionCalculada calculada)
    {
        var detalle = new DetalleOrganismo
        {
            Breakdown = [.. calculada.DesgloseOrganismo.Select(c => new QuoteBreakdownDto(c.Concepto, c.ValorCop))],
            Matrix = calculada.Matriz is { } matriz ? Matriz(matriz) : null,
            AdditionalCharges = [.. calculada.CobrosAdicionales.Select(c =>
                new QuoteAdditionalChargeDto(c.Concepto, c.Aplica, c.TextoTramites, c.TipoValor, c.ValorCop, c.Tasa))],
        };
        if (SiCabe(detalle) is { } completo)
            return completo;

        detalle = detalle with { Matrix = null };
        if (SiCabe(detalle) is { } sinMatriz)
            return sinMatriz;

        detalle = detalle with { AdditionalCharges = [.. detalle.AdditionalCharges.Select(c => c with { ProceduresText = null })] };
        string? json;
        while ((json = SiCabe(detalle)) is null && detalle.AdditionalCharges.Count > 0)
            detalle = detalle with { AdditionalCharges = [.. detalle.AdditionalCharges.Take(detalle.AdditionalCharges.Count / 2)] };
        return json ?? "{}";

        static string? SiCabe(DetalleOrganismo detalle) =>
            JsonSerializer.Serialize(detalle, Json) is var texto && Cabe(texto) ? texto : null;
    }

    /// <summary>PostgreSQL mide el jsonb como texto, con un espacio después de cada coma y cada dos puntos.</summary>
    private static bool Cabe(string json) => Encoding.UTF8.GetByteCount(json) + json.Count(c => c is ',' or ':') <= MaximoDetalle;

    private static QuoteMatrixDto Matriz(CotizacionMatriz matriz) => new(
        [.. matriz.Clases.Select(Clase)],
        [.. matriz.Filas.Select(f => new QuoteMatrixRowDto(
            f.TipoTramiteId, f.Nombre, [.. f.Celdas.Select(c => new QuoteMatrixCellDto(c.ClaseId, c.TotalCop, c.Usada))]))]);

    private static QuoteClassDto Clase(CotizacionMatrizClase clase) => new(clase.Id, clase.Codigo, clase.Nombre);

    private static T Leer<T>(ProcedureInstanceQuote cotizacion, string concepto)
        where T : new() =>
        cotizacion.Lines.FirstOrDefault(l => l.Concept == concepto) is { } linea
            ? JsonSerializer.Deserialize<T>(linea.Detail, Json) ?? new T()
            : new T();

    /// <summary>Es texto del proveedor: se quita lo que la columna no admite.</summary>
    private static string? ClaseGuardable(string? clase)
    {
        var limpia = string.Concat((clase ?? string.Empty).Where(c => !char.IsControl(c) && !char.IsSurrogate(c))).Trim();
        return limpia.Length == 0 ? null : limpia[..Math.Min(limpia.Length, LargoClaseRunt)];
    }

    private static int OrdenDeFuente(string fuente) => fuente switch
    {
        CotizacionFuentesComparendos.Vehiculo => 0,
        CotizacionFuentesComparendos.Comprador => 1,
        _ => 2,
    };

    private sealed record DetalleOrganismo
    {
        public IReadOnlyList<QuoteBreakdownDto> Breakdown { get; init; } = [];

        public QuoteMatrixDto? Matrix { get; init; }

        public IReadOnlyList<QuoteAdditionalChargeDto> AdditionalCharges { get; init; } = [];
    }

    private sealed record DetalleComparendos
    {
        public IReadOnlyList<QuoteFinesSourceDto> FinesSources { get; init; } = [];

        /// <summary>Se guarda aparte: una fuente puede avisar que hay comparendos sin decir cuáles.</summary>
        public bool HasFines { get; init; }
    }
}

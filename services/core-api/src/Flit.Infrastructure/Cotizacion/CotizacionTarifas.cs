using Flit.Admin.Domain.Plataforma.FlitService;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.Soat;
using Flit.Admin.Domain.Plataforma.VehicleTariff;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Cotizacion;

/// <summary>Lee las tarifas del motor de cotización (HU #15301). Una consulta tras otra: comparten el contexto.</summary>
internal sealed class CotizacionTarifas(
    FlitDbContext context,
    IVehicleTariffClassResolver clases,
    IOtTariffQuoteLookup filas,
    ICompanyFlitServiceTariffRepository servicios,
    ISoatTariffRepository soat) : ICotizacionTarifas
{
    /// <summary>CONTROL que pone la plantilla a una fila que cotiza con aviso (D-11).</summary>
    private const string ControlPorRevisar = "REVISAR";

    private const int MaximoCobros = 200;

    public async Task<CotizacionTarifasLeidas> LeerAsync(CotizacionTarifasConsulta consulta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(consulta);

        var anio = checked((short)consulta.Anio);
        var clase = await ClaseAsync(consulta.ClaseRunt, ct).ConfigureAwait(false);
        var prima = clase is { } c
            ? await soat.FindTariffAsync(anio, c, consulta.CilindrajeCc, ct).ConfigureAwait(false)
            : null;

        return new CotizacionTarifasLeidas
        {
            ClaseCanonicaId = clase,
            Organismo = await OrganismoAsync(consulta, anio, clase, ct).ConfigureAwait(false),
            ServicioFlit = await ServicioAsync(consulta, anio, ct).ConfigureAwait(false),
            EstadoSoat = prima?.Status switch
            {
                SoatTariffLookupStatus.Disponible => CotizacionSoatTarifaEstado.Disponible,
                SoatTariffLookupStatus.SinCilindraje => CotizacionSoatTarifaEstado.SinCilindraje,
                SoatTariffLookupStatus.SinTramo => CotizacionSoatTarifaEstado.SinTramo,
                _ => CotizacionSoatTarifaEstado.SinTarifa,
            },
            Soat = prima is { Status: SoatTariffLookupStatus.Disponible, AmountCop: { } monto } ? new CotizacionTarifa(monto, prima.TariffId) : null,
        };
    }

    private async Task<Guid?> ClaseAsync(string? claseRunt, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(claseRunt))
            return null;

        var resuelta = await clases.ResolveAsync(new VehicleTariffClassResolveRequest(claseRunt, null, null), ct).ConfigureAwait(false);
        return resuelta.HasUsableCanonicalClass ? resuelta.VehicleTariffClassId : null;
    }

    /// <summary>Solo la de esta empresa: una empresa hija sin tarifa no usa la de su compañía principal (SF-9).</summary>
    private async Task<CotizacionTarifa?> ServicioAsync(CotizacionTarifasConsulta consulta, short anio, CancellationToken ct)
    {
        var activo = await context.ProcedureTypes.AsNoTracking()
            .AnyAsync(t => t.Id == consulta.TipoTramiteId && t.IsActive, ct).ConfigureAwait(false);
        if (!activo)
            return null;

        var valor = await servicios.FindAmountAsync(consulta.TenantId, anio, consulta.TipoTramiteId, ct).ConfigureAwait(false);
        return valor is null ? null : new CotizacionTarifa(valor.AmountCop, valor.TariffId);
    }

    private async Task<CotizacionOrganismo> OrganismoAsync(CotizacionTarifasConsulta consulta, short anio, Guid? clase, CancellationToken ct)
    {
        var anioExiste = await context.CompanyTariffYears.AsNoTracking().AnyAsync(y => y.Year == anio, ct).ConfigureAwait(false);
        if (consulta.OrganismoId is not { } organismo || !anioExiste)
            return new CotizacionOrganismo { Id = consulta.OrganismoId, AnioExiste = anioExiste, Fila = null };

        return new CotizacionOrganismo
        {
            Id = organismo,
            AnioExiste = true,
            Fila = clase is { } c ? await FilaAsync(organismo, anio, consulta.TipoTramiteId, c, ct).ConfigureAwait(false) : null,
            CobraImpuestoOSemaforizacion = await context.TransitOfficeYearSettings.AsNoTracking()
                .AnyAsync(s => s.TariffYear == anio && s.TransitOfficeId == organismo && s.ChargesTaxOrSemaforizacion, ct).ConfigureAwait(false),
            CobrosAdicionales = await CobrosAsync(organismo, anio, clase, ct).ConfigureAwait(false),
            Matriz = await MatrizAsync(organismo, anio, clase, ct).ConfigureAwait(false),
        };
    }

    private async Task<CotizacionFilaOrganismo?> FilaAsync(Guid organismo, short anio, Guid tipo, Guid clase, CancellationToken ct)
    {
        var cotizable = await filas.FindQuotableAsync(organismo, anio, tipo, clase, ct).ConfigureAwait(false);
        if (cotizable is null)
            return null;

        var fila = await context.TransitOfficeTariffRows.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == cotizable.RowId, ct).ConfigureAwait(false);
        return new CotizacionFilaOrganismo(
            cotizable.RowId, cotizable.TotalCop, cotizable.ControlStatus == ControlPorRevisar, fila is null ? [] : Desglose(fila));
    }

    /// <summary>Conceptos de la plantilla con valor, en su orden. Los que vienen vacíos no se muestran en 0.</summary>
    private static List<CotizacionConceptoOrganismo> Desglose(TransitOfficeTariffRow fila)
    {
        (string Concepto, long? ValorCop)[] conceptos =
        [
            ("Derechos del organismo", fila.OrganismRightsCop),
            ("Derechos Ministerio", fila.MinistryRightsCop),
            ("Derechos RUNT", fila.RuntRightsCop),
            ("CUPL (Ministerio + RUNT en un cobro)", fila.CuplCop),
            ("Licencia, tarjeta o lámina", fila.LicenseOrPlateCop),
            ("Especie venal placa", fila.PlateSpeciesCop),
            ("Expedición de placa", fila.PlateIssueCop),
            ("Permiso provisional sin placa", fila.ProvisionalPermitCop),
            ("Autoadhesivos (taxi)", fila.TaxiStickersCop),
            ("Tarjeta de operación", fila.OperationCardCop),
        ];
        return [.. conceptos.Where(c => c.ValorCop is not null).Select(c => new CotizacionConceptoOrganismo(c.Concepto, c.ValorCop))];
    }

    /// <summary>Los generales y los de la clase cotizada, también los que no aplican o están por confirmar.</summary>
    private async Task<IReadOnlyList<CotizacionCobroAdicional>> CobrosAsync(Guid organismo, short anio, Guid? clase, CancellationToken ct) =>
        await context.TransitOfficeAdditionalCharges.AsNoTracking()
            .Where(c => c.TariffYear == anio && c.TransitOfficeId == organismo && c.IsCurrent
                && (c.VehicleTariffClassId == null || c.VehicleTariffClassId == clase))
            .OrderBy(c => c.Concept).ThenBy(c => c.Id)
            .Take(MaximoCobros)
            .Select(c => new CotizacionCobroAdicional(
                c.Concept, c.Applies, c.ProceduresText, c.VehicleTariffClassId, c.ValueType, c.AmountCop, c.Rate))
            .ToListAsync(ct).ConfigureAwait(false);

    /// <summary>
    /// Valores cotizables del organismo y año por tipo y clase activos. La clase cotizada va siempre, aunque no tenga
    /// valores (EF-2). Hay una sola fila vigente sin variante por tipo y clase: lo garantiza un índice único.
    /// </summary>
    private async Task<CotizacionMatriz?> MatrizAsync(Guid organismo, short anio, Guid? cotizada, CancellationToken ct)
    {
        var celdas = await (
            from f in context.TransitOfficeTariffRows.AsNoTracking()
            join t in context.ProcedureTypes on f.ProcedureTypeId equals t.Id
            join c in context.VehicleTariffClasses on f.VehicleTariffClassId equals c.Id
            where f.TariffYear == anio && f.TransitOfficeId == organismo && f.IsCurrent && f.Variant == string.Empty
                && f.TotalCop > 0 && t.IsActive && c.IsActive && c.DeletedAt == null
            orderby t.Name, t.Id, c.Code
            select new { TipoId = t.Id, Tipo = t.Name, ClaseId = c.Id, Total = f.TotalCop!.Value })
            .Take(OtTariffTemplateCatalog.MaxCurrentRows)
            .ToListAsync(ct).ConfigureAwait(false);
        if (celdas.Count == 0)
            return null;

        var ids = celdas.Select(c => c.ClaseId).ToHashSet();
        if (cotizada is { } id)
            ids.Add(id);
        var encabezados = await context.VehicleTariffClasses.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .OrderBy(c => c.Code)
            .Select(c => new CotizacionMatrizClase(c.Id, c.Code, c.Name))
            .ToListAsync(ct).ConfigureAwait(false);

        return new CotizacionMatriz(
            encabezados,
            [.. celdas.GroupBy(c => (c.TipoId, c.Tipo)).Select(g => new CotizacionMatrizFila(
                g.Key.TipoId, g.Key.Tipo, [.. g.Select(c => new CotizacionMatrizCelda(c.ClaseId, c.Total))]))]);
    }
}

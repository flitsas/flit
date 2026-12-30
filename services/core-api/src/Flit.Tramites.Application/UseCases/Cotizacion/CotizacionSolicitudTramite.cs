using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>Arma la solicitud de un trámite existente (<c>GetByIdWithWizardGraphAsync</c>). No lo modifica.</summary>
public static class CotizacionSolicitudTramite
{
    private const string Comprador = "comprador";
    private const string Vendedor = "vendedor";

    /// <param name="tramite">Con tipo, campos, actores y datos comerciales cargados; null si no existe para la empresa.</param>
    public static (CotizacionSolicitud? Solicitud, string? Error) Crear(ProcedureInstance? tramite)
    {
        if (tramite is null)
            return (null, CotizacionErrores.TramiteNoEncontrado);

        var familia = tramite.Family;
        var compradores = Personas(tramite, Comprador);
        var vendedores = Personas(tramite, Vendedor);
        var loEligeElGestor = familia == ProcedureFamily.Matriculas
            || ProcedureTypeGateProfile.FromJson(tramite.ProcedureType?.GateProfile).OperatorChoosesTransitOffice();

        return (new CotizacionSolicitud
        {
            TenantId = tramite.TenantId,
            TramiteId = tramite.Id,
            TipoTramiteId = tramite.ProcedureTypeId,
            Familia = familia,
            Placa = Campo(tramite, CotizacionCampos.Placa) ?? Limpio(tramite.Plate),
            Vin = Campo(tramite, CotizacionCampos.Vin) ?? Limpio(tramite.Vin),
            DocumentoPropietario = Propietario(tramite, familia == ProcedureFamily.Traspaso ? vendedores : compradores),
            CriterioOrganismo = new CotizacionCriterioOrganismo(loEligeElGestor, Organismo(tramite)),
            VentaCop = tramite.Commercial?.ValorVenta,
            Compradores = compradores,
            Vendedores = vendedores,
        }, null);
    }

    private static Guid? Organismo(ProcedureInstance tramite) =>
        tramite.TransitOfficeId ?? (Guid.TryParse(Campo(tramite, TransitOfficeFieldKeys.Id), out var id) ? id : null);

    private static CotizacionDocumento? Propietario(ProcedureInstance tramite, IReadOnlyList<CotizacionDocumento> porOmision)
    {
        var guardado = new CotizacionDocumento(
            Campo(tramite, CotizacionCampos.TipoDocumentoPropietario), Campo(tramite, CotizacionCampos.NumeroDocumentoPropietario));
        return guardado.Completo ? guardado : porOmision is [var primero, ..] ? primero : null;
    }

    private static List<CotizacionDocumento> Personas(ProcedureInstance tramite, string rol) =>
        [.. tramite.Actors
            .Where(a => string.Equals(a.ActorType, rol, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.Ordinal)
            .Select(a => new CotizacionDocumento(a.DocumentType, a.DocumentNumber))];

    private static string? Campo(ProcedureInstance tramite, string clave) =>
        Limpio(tramite.FieldValues.FirstOrDefault(f => string.Equals(f.FieldKey, clave, StringComparison.OrdinalIgnoreCase))?.ValueText);

    private static string? Limpio(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}

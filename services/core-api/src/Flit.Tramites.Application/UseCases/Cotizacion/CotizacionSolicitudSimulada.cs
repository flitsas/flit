using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Cotizacion;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// Valida lo que se pide simular y arma la solicitud del motor (contrato F6 §3.1 y §3.3). Un rechazo nunca repite el
/// valor recibido (SG-8).
/// </summary>
internal static partial class CotizacionSolicitudSimulada
{
    private const int LargoVin = 17;

    /// <summary>Placa normalizada, o el motivo por el que no sirve. No se admite un VIN ni en su campo ni en el de la placa.</summary>
    public static (string? Placa, string? Error) LeerPlaca(SimularCotizacionRequest pedido)
    {
        var placa = (pedido.Plate ?? string.Empty)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        if (placa.Length is 0 or LargoVin || pedido.Vin is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) })
            return (null, CotizacionErrores.SimulacionRequierePlaca);

        return FormatoPlaca().IsMatch(placa) ? (placa, null) : (null, CotizacionErrores.PlacaInvalida);
    }

    /// <param name="placa">La que devolvió <see cref="LeerPlaca"/>.</param>
    public static (CotizacionSolicitud? Solicitud, string? Error, string? Campo) Crear(
        SimularCotizacionRequest pedido, string placa, SimulacionTipoTramite tipo, SimulacionCompania compania)
    {
        if (!EsValido(pedido.BuyerDocument))
            return (null, CotizacionErrores.DocumentoInvalido, "buyerDocument");
        if (!EsValido(pedido.SellerDocument))
            return (null, CotizacionErrores.DocumentoInvalido, "sellerDocument");

        var esTraspaso = tipo.Familia == ProcedureFamily.Traspaso;
        if (!esTraspaso && (pedido.SellerIsNaturalPerson is not null || pedido.SellerDocument is not null))
            return (null, CotizacionErrores.VendedorNoAplica, null);
        if (pedido is { SellerIsNaturalPerson: { } natural, SellerDocument: { } suyo } && natural == CotizadorCompaniaCalculator.EsPersonaJuridica(suyo.Type))
            return (null, CotizacionErrores.VendedorInconsistente, null);
        if (pedido.SaleCop is { } venta && (venta < 0 || venta > CotizadorCompaniaCalculator.MaximoCop || venta != decimal.Truncate(venta)))
            return (null, CotizacionErrores.MontoInvalido, null);

        var comprador = Documento(pedido.BuyerDocument);
        var vendedor = Documento(pedido.SellerDocument);
        return (new CotizacionSolicitud
        {
            TenantId = compania.Id,
            TramiteId = null,
            TipoTramiteId = tipo.Id,
            Familia = tipo.Familia,
            Placa = placa,
            DocumentoPropietario = esTraspaso ? vendedor : comprador,
            // Nadie lo elige: es el que devuelve el RUNT, también en matrícula.
            CriterioOrganismo = new CotizacionCriterioOrganismo(LoEligeElGestor: false, OrganismoId: null),
            VentaCop = pedido.SaleCop,
            Compradores = comprador is null ? [] : [comprador],
            Vendedores = vendedor is null ? [] : [vendedor],
            VendedorNatural = pedido.SellerIsNaturalPerson,
        }, null, null);
    }

    private static CotizacionDocumento? Documento(SimulacionDocumentoRequest? documento) =>
        documento is null ? null : new CotizacionDocumento(documento.Type, documento.Number);

    /// <summary>
    /// Un NIT de 10 dígitos que empieza por 8 o 9 trae el dígito de verificación: se consultaría a otra empresa. El que
    /// empieza por 1 es de una persona natural y sí vale.
    /// </summary>
    private static bool EsValido(SimulacionDocumentoRequest? documento) =>
        documento is null
        || (documento.Type is "CC" or "CE" or "NIT" or "PAS" or "TI" or "PPT"
            && documento.Number is { } numero
            && FormatoNumero().IsMatch(numero)
            && !(documento.Type == "NIT" && NitConDigitoDeVerificacion().IsMatch(numero)));

    [GeneratedRegex(@"\A[A-Z0-9]{5,7}\z")]
    private static partial Regex FormatoPlaca();

    [GeneratedRegex(@"\A[A-Z0-9]{3,20}\z")]
    private static partial Regex FormatoNumero();

    [GeneratedRegex(@"\A[89][0-9]{9}\z")]
    private static partial Regex NitConDigitoDeVerificacion();
}

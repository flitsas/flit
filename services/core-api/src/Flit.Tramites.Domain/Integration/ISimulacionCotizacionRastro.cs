namespace Flit.Tramites.Domain.Integration;

/// <summary>
/// Deja constancia consultable de quién pidió una simulación, porque puede consultar a un tercero sin que haya trámite
/// (CG-2). Se registra antes de consultar; no recibe token: cortar la petición no lo evita (SG-4).
/// </summary>
public interface ISimulacionCotizacionRastro
{
    Task RegistrarAsync(SimulacionCotizacionRegistro registro);
}

/// <summary>Solo dice si se enviaron documentos: nunca la placa ni el documento.</summary>
/// <param name="CompaniaId">Gestora con cuya configuración se consulta.</param>
public sealed record SimulacionCotizacionRegistro(
    Guid ActorId, Guid CompaniaId, Guid TipoTramiteId, bool ConDocumentoComprador, bool ConDocumentoVendedor);

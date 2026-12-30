using System.Text.Json;
using Flit.Admin.Application.Auditing;
using Flit.Tramites.Domain.Integration;
using Microsoft.AspNetCore.Http;

namespace Flit.Infrastructure.Cotizacion;

/// <summary>
/// Deja el rastro de una simulación en <c>admin.tenant_config_audit_logs</c> con el escritor administrativo (CG-2).
/// <c>success</c> significa que se aceptó y se iba a consultar: el resultado de la consulta queda en el log.
/// </summary>
internal sealed class SimulacionCotizacionRastro(
    IAdminAuditWriter escritor, IAuditContextAccessor origen, IHttpContextAccessor peticion) : ISimulacionCotizacionRastro
{
    /// <summary>La deja puesta <c>CorrelationIdMiddleware</c>, ya depurada.</summary>
    private const string CabeceraCorrelacion = "X-Correlation-Id";

    public Task RegistrarAsync(SimulacionCotizacionRegistro registro)
    {
        ArgumentNullException.ThrowIfNull(registro);

        var cabeceras = peticion.HttpContext?.Request.Headers;
        return escritor.WriteAsync(
            new AdminAuditEntry(
                TenantId: registro.CompaniaId,
                TenantType: null,
                Module: AuditVocabulary.Modules.Tramites,
                EntityName: "quote_simulation",
                Operation: AuditVocabulary.Operations.Simulate,
                Result: AuditVocabulary.Results.Success,
                ErrorCode: null,
                ActorUserId: registro.ActorId,
                TargetEntityType: "COMPANY",
                TargetEntityId: registro.CompaniaId,
                ClientIp: origen.ClientIp,
                UserAgent: Texto(cabeceras?.UserAgent.ToString()),
                NewValue: JsonSerializer.Serialize(new
                {
                    procedureTypeId = registro.TipoTramiteId,
                    buyerDocument = registro.ConDocumentoComprador,
                    sellerDocument = registro.ConDocumentoVendedor,
                    correlationId = Texto(cabeceras?[CabeceraCorrelacion].ToString()),
                })),
            CancellationToken.None);
    }

    private static string? Texto(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor;
}

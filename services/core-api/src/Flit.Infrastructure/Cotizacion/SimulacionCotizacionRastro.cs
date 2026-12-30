using System.Text.Json;
using Flit.Admin.Application.Auditing;
using Flit.Tramites.Domain.Integration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Cotizacion;

/// <summary>
/// Deja el rastro de una simulación en <c>admin.tenant_config_audit_logs</c> con el escritor administrativo (CG-2).
/// <c>success</c> significa que se aceptó y se iba a consultar: el resultado de la consulta queda en el log.
/// </summary>
internal sealed partial class SimulacionCotizacionRastro(
    IAdminAuditWriter escritor, IAuditContextAccessor origen, IHttpContextAccessor peticion, ILogger<SimulacionCotizacionRastro> logger)
    : ISimulacionCotizacionRastro
{
    /// <summary>La deja puesta <c>CorrelationIdMiddleware</c>, ya depurada.</summary>
    private const string CabeceraCorrelacion = "X-Correlation-Id";

    /// <summary>Una base lenta no puede gastar el tiempo de la simulación (Enmienda 3).</summary>
    private static readonly TimeSpan Tope = TimeSpan.FromSeconds(5);

    /// <summary>Si no se puede guardar, o no a tiempo, la simulación sigue y queda un error en el log.</summary>
    public async Task RegistrarAsync(SimulacionCotizacionRegistro registro)
    {
        ArgumentNullException.ThrowIfNull(registro);

        var cabeceras = peticion.HttpContext?.Request.Headers;
        var entrada = new AdminAuditEntry(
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
            }));

        // Solo lo corta el tope: que el cliente cancele no evita el rastro (SG-4).
        using var tope = new CancellationTokenSource(Tope);
        try
        {
            await escritor.WriteAsync(entrada, tope.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            RastroVencido(logger, registro.CompaniaId, registro.ActorId, Tope.TotalSeconds);
        }
    }

    [LoggerMessage(EventId = 15312, Level = LogLevel.Error,
        Message = "No se guardó el rastro de la simulación para {CompaniaId}, por {ActorId}: pasaron {TopeSegundos} s")]
    private static partial void RastroVencido(ILogger logger, Guid companiaId, Guid actorId, double topeSegundos);

    private static string? Texto(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor;
}

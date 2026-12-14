using Flit.Tramites.Application.UseCases.ProcedureInstances;

namespace Flit.Api.Visor;

/// <summary>
/// Bug #14912 — arma la RUTA del visor de documentos, <b>relativa a la raíz del API</b>:
/// <c>/api/v1/visor-documento/{ticket}/{nombreEscapado}</c>. No lleva esquema ni host: el cliente la resuelve con la base del API
/// de su dominio (api.&lt;env&gt;, marca blanca en el mismo origen, local). Así el servidor no confía en ninguna cabecera de host.
/// </summary>
internal sealed class VisorDocumentoLinkFactory(IVisorDocumentoTicketProtector tickets) : IVisorDocumentoLinkFactory
{
    public const string RutaBase = "/api/v1/visor-documento";

    public string? Create(VisorDocumentoTicket ticket, string filename)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return string.IsNullOrWhiteSpace(filename)
            ? null
            : $"{RutaBase}/{tickets.Issue(ticket)}/{Uri.EscapeDataString(filename)}";
    }
}

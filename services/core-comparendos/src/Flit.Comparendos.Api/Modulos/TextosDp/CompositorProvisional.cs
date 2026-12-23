using System.Net;
using System.Text;
using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <summary>
/// PROVISIONAL (base del sprint): un PDF con los datos y los textos de los argumentos, marcado «PROVISIONAL» en cada hoja, para que el
/// envío y las pantallas se puedan hacer mientras llega el documento de verdad (piezas S2.2 y S2.3, que lo reemplazan).
/// </summary>
internal sealed class CompositorProvisional(ITextosDp textos, IMarcaEmpresa marca) : ICompositorCarta
{
    public async Task<DocumentoCarta> CartaAsync(SolicitudCarta solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (texto, membrete) = (await TextoAsync(solicitud.TenantId, ct).ConfigureAwait(false), await MarcaAsync(solicitud, ct).ConfigureAwait(false));
        var html = new StringBuilder($"<h1>Derecho de petición {E(solicitud.Radicado)}</h1><p>{E(solicitud.Destinatario.Nombre)}</p><p>{E(solicitud.Peticionario.Nombre)}, {E(solicitud.Peticionario.Documento)}</p>");
        foreach (var a in texto.Contenido.Argumentos.Where(a => solicitud.Renglones.Any(r => r.Letras.Contains(a.Letra))))
            html.Append($"<h2>{a.Letra}. {E(a.Titulo)}</h2>").AppendJoin(string.Empty, a.Fundamento.Select(p => $"<p>{E(p)}</p>"));
        html.Append("<table><tr><th>N.º</th><th>Comparendo</th><th>Placa</th><th>Argumentos</th></tr>")
            .AppendJoin(string.Empty, solicitud.Renglones.Select(r => $"<tr><td>{r.Orden}</td><td>{E(r.Numero)}</td><td>{E(r.Placa)}</td><td>{string.Join(", ", r.Letras)}</td></tr>")).Append("</table>");
        return new DocumentoCarta(HtmlAPdf.Generar(html.ToString(), "PROVISIONAL", $"Derecho de petición {solicitud.Radicado}", membrete.Documento), texto.VersionId, membrete.MembreteId);
    }

    public async Task<CorreoCarta> CorreoCartaAsync(SolicitudCarta solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        await TextoAsync(solicitud.TenantId, ct).ConfigureAwait(false);
        return new CorreoCarta($"PROVISIONAL · Derecho de petición {solicitud.Radicado}", $"<p>Derecho de petición {E(solicitud.Radicado)} con {solicitud.Renglones.Count} comparendos.</p>");
    }

    public async Task<DocumentoCarta> InsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        return await CartaAsync(solicitud.Original with { Radicado = solicitud.Radicado, Fecha = solicitud.Fecha }, ct).ConfigureAwait(false);
    }

    public async Task<CorreoCarta> CorreoInsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var correo = await CorreoCartaAsync(solicitud.Original with { Radicado = solicitud.Radicado }, ct).ConfigureAwait(false);
        return correo with { Asunto = $"PROVISIONAL · Insistencia {solicitud.Radicado}" };
    }

    private Task<MarcaVigente> MarcaAsync(SolicitudCarta s, CancellationToken ct) =>
        s.Marca is { } congelada ? marca.DeVersionAsync(s.TenantId, congelada.MembreteId, ct) : marca.VigenteAsync(s.TenantId, ct);

    private async Task<TextoVigente> TextoAsync(Guid tenantId, CancellationToken ct) =>
        await textos.VigenteAsync(tenantId, ct).ConfigureAwait(false) ?? throw new ReglaException("SIN_TEXTO_APROBADO", "No hay un texto aprobado para los derechos de petición.");

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
}

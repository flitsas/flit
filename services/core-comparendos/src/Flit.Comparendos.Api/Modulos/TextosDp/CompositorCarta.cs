using System.Net;
using Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;
using Flit.Comparendos.Api.Modulos.Camaras;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <summary>DP 2.0 (piezas S2.2 y S2.3): busca el texto, el membrete y la copia del registro de cámaras, y arma el documento.</summary>
internal sealed class CompositorCarta(ComparendosDb db, ITextosDp textos, IMarcaEmpresa marca, IVeredictoCamaras camaras) : ICompositorCarta
{
    public async Task<DocumentoCarta> CartaAsync(SolicitudCarta solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (version, texto) = await TextoAsync(solicitud, ct).ConfigureAwait(false);
        var membrete = await MarcaAsync(solicitud, ct).ConfigureAwait(false);
        var corte = solicitud.Renglones.Any(r => r.Letras.Contains(LetraArgumento.I)) ? await camaras.CorteAsync(ct).ConfigureAwait(false) : null;
        var pdf = DocumentoLegalPdf.Generar(RedactorDp.Carta(texto, solicitud, corte), membrete.Documento);
        return new DocumentoCarta(pdf, version, membrete.MembreteId);
    }

    // PROVISIONAL hasta S2.3: el correo y la insistencia.
    public async Task<CorreoCarta> CorreoCartaAsync(SolicitudCarta solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        await TextoAsync(solicitud, ct).ConfigureAwait(false);
        return new CorreoCarta($"PROVISIONAL · Derecho de petición {solicitud.Radicado}", $"<p>Derecho de petición {WebUtility.HtmlEncode(solicitud.Radicado)} con {solicitud.Renglones.Count} comparendos.</p>");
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

    /// <summary>El vigente o el que se pide. Un borrador solo sirve para una vista previa: nada sale con un texto sin aprobar.</summary>
    private async Task<(Guid Version, ContenidoTextoDp Texto)> TextoAsync(SolicitudCarta s, CancellationToken ct)
    {
        if (s.TextoVersionId is not { } id)
            return await textos.VigenteAsync(s.TenantId, ct).ConfigureAwait(false) is { } vigente
                ? (vigente.VersionId, vigente.Contenido)
                : throw new ReglaException("SIN_TEXTO_APROBADO", "No hay un texto aprobado para los derechos de petición.");
        var v = await db.TextosDpVersion.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.TenantId == s.TenantId || x.TenantId == null), ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La versión del texto");
        if (v.Estado == EstadoTextoDp.Borrador && !s.VistaPrevia)
            throw new ReglaException("TEXTO_SIN_APROBAR", "Ese texto es un borrador. Apruébalo antes de enviar una carta con él.");
        return (v.Id, ContenidoTextoJson.Leer(v.Contenido));
    }
}

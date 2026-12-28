using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;
using Flit.Comparendos.Api.Modulos.Camaras;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <summary>DP 2.0 (piezas S2.2 y S2.3): busca el texto, el membrete y la copia del registro de cámaras, y arma el documento.</summary>
internal sealed class CompositorCarta(ComparendosDb db, ITextosDp textos, IMarcaEmpresa marca, IVeredictoCamaras camaras, Capacidades capacidades, ServicioPlantillas plantillas) : ICompositorCarta
{
    public async Task<DocumentoCarta> CartaAsync(SolicitudCarta solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (version, texto) = await TextoAsync(solicitud, ct).ConfigureAwait(false);
        var membrete = await MarcaAsync(solicitud.TenantId, solicitud.Marca, ct).ConfigureAwait(false);
        var corte = solicitud.Renglones.Any(r => r.Letras.Contains(LetraArgumento.I)) ? await camaras.CorteAsync(ct).ConfigureAwait(false) : null;
        var pdf = DocumentoLegalPdf.Generar(RedactorDp.Carta(texto, solicitud, corte), membrete.Documento);
        return new DocumentoCarta(pdf, version, membrete.MembreteId);
    }

    public async Task<CorreoCarta> CorreoCartaAsync(SolicitudCarta solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (_, texto) = await TextoAsync(solicitud, ct).ConfigureAwait(false);
        return await EnMarcoAsync(solicitud.TenantId, solicitud.Marca, RedactorDp.CorreoCarta(texto, solicitud), ct).ConfigureAwait(false);
    }

    public async Task<DocumentoCarta> InsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (version, texto) = await TextoAsync(solicitud.Original, ct).ConfigureAwait(false);
        var membrete = await MarcaAsync(solicitud.Original.TenantId, solicitud.Original.Marca, ct).ConfigureAwait(false);
        return new DocumentoCarta(DocumentoLegalPdf.Generar(RedactorDp.Insistencia(texto, solicitud), membrete.Documento), version, membrete.MembreteId);
    }

    public async Task<CorreoCarta> CorreoInsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (_, texto) = await TextoAsync(solicitud.Original, ct).ConfigureAwait(false);
        return await EnMarcoAsync(solicitud.Original.TenantId, solicitud.Original.Marca, RedactorDp.CorreoInsistencia(texto, solicitud), ct).ConfigureAwait(false);
    }

    /// <summary>El marco del correo de DP de hoy: el de FLIT o el de Renting. Si la empresa publicó un membrete de correo, manda sobre los dos.</summary>
    /// <param name="tenant">Vacío = FLIT mira su propio texto: sale con su marco y sin empresa.</param>
    internal async Task<CorreoCarta> EnMarcoAsync(Guid? tenant, MarcaCongelada? congelada, (string Asunto, string Cuerpo) correo, CancellationToken ct)
    {
        var config = tenant is { } t ? await capacidades.DeAsync(t, ct).ConfigureAwait(false) : null;
        var propia = (await MarcaAsync(tenant, congelada, ct).ConfigureAwait(false)).Correo;
        var renting = config?.ConjuntoPlantillas == ConjuntoPlantillas.Renting;
        var html = renting && propia is null
            ? HtmlCorreo.RentingSistema(correo.Cuerpo, config!.EmpresaNombre, plantillas.Recursos, seResponde: true)
            : HtmlCorreo.Flit(correo.Cuerpo, config?.EmpresaNombre, plantillas.Recursos, cierre: false, propia, conFlit: !renting, seResponde: true);
        return new CorreoCarta(correo.Asunto, html);
    }

    internal Task<MarcaVigente> MarcaAsync(Guid? tenant, MarcaCongelada? congelada, CancellationToken ct) =>
        tenant is not { } t ? Task.FromResult(new MarcaVigente(null, MembretePdf.Flit, null))
        : congelada is { } c ? marca.DeVersionAsync(t, c.MembreteId, ct) : marca.VigenteAsync(t, ct);

    /// <summary>El vigente o el que se pide. Un borrador solo sirve para una vista previa: nada sale con un texto sin aprobar.</summary>
    private async Task<(Guid Version, ContenidoTextoDp Texto)> TextoAsync(SolicitudCarta s, CancellationToken ct)
    {
        if (s.TextoVersionId is not { } id)
            return await textos.VigenteAsync(s.TenantId, ct).ConfigureAwait(false) is { } vigente
                ? (vigente.VersionId, vigente.Contenido)
                : throw new ReglaException("SIN_TEXTO_APROBADO", "No hay un texto aprobado para los derechos de petición.");
        var v = await db.TextosDpVersion.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.TenantId == s.TenantId || (x.TenantId == null && x.Estado != EstadoTextoDp.Borrador)), ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La versión del texto");
        if (v.Estado == EstadoTextoDp.Borrador && !s.VistaPrevia)
            throw new ReglaException("TEXTO_SIN_APROBAR", "Ese texto es un borrador. Apruébalo antes de enviar una carta con él.");
        return (v.Id, ContenidoTextoJson.Leer(v.Contenido));
    }
}

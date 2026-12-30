using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <param name="MembreteId">El membrete publicado con que salió. Vacío = el de FLIT, o sin membrete en Renting.</param>
public sealed record DocumentoDp(byte[] Pdf, Guid VersionId, Guid? MembreteId);

/// <summary>El documento, su radicado y el correo.</summary>
public sealed partial class ServicioDp
{
    /// <summary>El PDF del DP: con el radicado (envío) o enmascarado <c>PREFIJO-XXXXXXXXXXXX-XXX</c> (vista previa).</summary>
    public async Task<DocumentoDp> DocumentoAsync(Comparendo c, PreparacionDp p, string radicado, bool vistaPrevia, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(p);
        var firma = p.Representante?.FirmaArchivoId is { } f ? (await archivos.LeerAsync(f, ct).ConfigureAwait(false))?.Contenido : null;
        var valores = await ValoresAsync(c, new ExtrasContexto(Representante: p.Representante, FirmaPng: firma, Radicado: radicado, Tipologia: p.Tipologia), ct).ConfigureAwait(false);
        var armado = await plantillas.ArmarAsync(p.Config.ConjuntoPlantillas, TipoPlantilla.DpDocumento, p.Tipologia.Id, valores, ct).ConfigureAwait(false);
        // El membrete es de la empresa, no de su canal de correo.
        var membrete = await marca.VigenteAsync(p.Config.TenantId, ct).ConfigureAwait(false);
        return new DocumentoDp(ServicioPlantillas.Pdf(armado, vistaPrevia ? "VISTA PREVIA" : null, $"Derecho de petición {(vistaPrevia ? "(vista previa)" : radicado)} — {c.Numero}",
            membrete.Documento), armado.VersionId, membrete.MembreteId);
    }

    public static string RadicadoEnmascarado(TipologiaDp t)
    {
        ArgumentNullException.ThrowIfNull(t);
        return $"{t.PrefijoRadicado}-XXXXXXXXXXXX-XXX";
    }

    /// <summary>Formato de la Epic #12980: prefijo, fecha y hora de Colombia al segundo y milisegundos.</summary>
    public static string FormatoRadicado(string prefijo, DateTimeOffset momentoColombia) =>
        $"{prefijo}-{momentoColombia.ToString("yyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture)}-{momentoColombia.Millisecond:D3}";

    /// <summary>
    /// Radicado del envío (Epic #12980: <c>PREFIJO-AAMMDDHHMMSS-mmm</c>). Se reserva con un INSERT atómico; si el
    /// milisegundo ya está tomado (otra carta u otra réplica), se corre al siguiente.
    /// </summary>
    /// <param name="prefijo">El de una carta (<c>DP</c>), una insistencia (<c>IDP</c>) o un escrito a mano (el de su tipología).</param>
    public async Task<string> AsignarRadicadoAsync(string prefijo, CancellationToken ct)
    {
        var momento = reloj.AhoraColombia;
        for (var intento = 0; intento < 1000; intento++, momento = momento.AddMilliseconds(1))
        {
            var candidato = FormatoRadicado(prefijo, momento);
            var ahora = reloj.Ahora;
            var reservado = await db.Database.SqlQuery<string>($"""
                INSERT INTO comparendos.radicado_reservado (radicado, reservado_en) VALUES ({candidato}, {ahora})
                ON CONFLICT (radicado) DO NOTHING
                RETURNING radicado AS "Value"
                """).ToListAsync(ct).ConfigureAwait(false);
            if (reservado.Count == 1)
                return candidato;
        }

        throw new InvalidOperationException("No se pudo reservar un radicado único.");
    }

    /// <summary>Los datos de las plantillas, con el organismo por su nombre oficial, como en las cartas. El del catálogo viene abreviado de la fuente.</summary>
    internal async Task<Dictionary<string, string?>> ValoresAsync(Comparendo c, ExtrasContexto extras, CancellationToken ct)
    {
        var valores = await contexto.DeAsync(c, extras, ct).ConfigureAwait(false);
        if (c.OrganismoTransitoId is { } id && await db.OrganismosCanalDp.AsNoTracking().Where(o => o.OrganismoTransitoId == id).Select(o => o.NombreOficial).FirstOrDefaultAsync(ct).ConfigureAwait(false) is { Length: > 0 } oficial)
            valores["ot.nombre"] = valores["comparendo.secretaria"] = oficial;
        return valores;
    }

    /// <summary>El correo al organismo, armado con la plantilla publicada y siempre con asunto.</summary>
    internal async Task<Armado> CuerpoAlOtAsync(Comparendo c, PreparacionDp p, string radicado, CancellationToken ct)
    {
        var valores = await ValoresAsync(c, new ExtrasContexto(Representante: p.Representante, Radicado: radicado, Tipologia: p.Tipologia), ct).ConfigureAwait(false);
        var propia = (await marca.VigenteAsync(c.TenantId, ct).ConfigureAwait(false)).Correo;
        var cuerpo = await plantillas.ArmarAsync(p.Config.ConjuntoPlantillas, TipoPlantilla.CorreoDpOt, null, valores, ct, propia).ConfigureAwait(false);
        return cuerpo with { Asunto = cuerpo.Asunto ?? $"Derecho de petición {radicado}" };
    }
}

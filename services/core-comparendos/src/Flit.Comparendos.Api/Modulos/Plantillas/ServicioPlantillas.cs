using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plantillas;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Plantillas;

/// <summary>Un documento o correo armado con la versión de plantilla que se usó (los DP y comunicaciones la guardan).</summary>
public sealed record Armado(Guid VersionId, string? Asunto, string Html);

/// <summary>
/// Elige la versión publicada de una plantilla para el conjunto de la empresa (si Renting no tiene la suya, la de FLIT,
/// S-23) y la arma con los valores del comparendo. Los correos van dentro del marco HTML: el de FLIT, o uno neutro sin
/// rastro de FLIT para el conjunto Renting (D9), aunque el texto venga de la plantilla de FLIT por respaldo.
/// </summary>
public class ServicioPlantillas(ComparendosDb db, IConfiguration configuration)
{
    /// <summary>Imágenes de los correos (HU #13883): las publica el frontend de Comparendos en /assets/correo.</summary>
    public string Recursos => $"{(configuration["Comparendos:AppUrl"] ?? "http://127.0.0.1:4023").TrimEnd('/')}/assets/correo";

    public virtual async Task<PlantillaVersion?> PublicadaAsync(ConjuntoPlantillas conjunto, TipoPlantilla tipo, Guid? tipologiaId, CancellationToken ct)
    {
        foreach (var c in conjunto == ConjuntoPlantillas.Flit ? new[] { ConjuntoPlantillas.Flit } : [conjunto, ConjuntoPlantillas.Flit])
        {
            var version = await (from p in db.Plantillas.AsNoTracking()
                                 join v in db.PlantillaVersiones.AsNoTracking() on p.VersionPublicadaId equals v.Id
                                 where p.Conjunto == c && p.Tipo == tipo && p.TipologiaId == tipologiaId && p.Activo
                                 select v).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (version is not null)
                return version;
        }

        return null;
    }

    public virtual async Task<Armado> ArmarAsync(ConjuntoPlantillas conjunto, TipoPlantilla tipo, Guid? tipologiaId, IReadOnlyDictionary<string, string?> valores, CancellationToken ct,
        MarcaCorreo? marca = null)
    {
        var version = await PublicadaAsync(conjunto, tipo, tipologiaId, ct).ConfigureAwait(false)
            ?? throw new ReglaException("SIN_PLANTILLA", $"No hay una plantilla publicada de «{tipo}» para el conjunto de la empresa.");
        // Lo que va al organismo a nombre del propietario no sale sin su nombre.
        if (tipo is TipoPlantilla.DpDocumento or TipoPlantilla.CorreoDpOt or TipoPlantilla.FormatoCambioContraventor && string.IsNullOrWhiteSpace(valores?.GetValueOrDefault("peticionario.nombre")))
            throw new ReglaException("SIN_NOMBRE_PROPIETARIO", $"No sabemos el nombre del propietario con documento {valores?.GetValueOrDefault("peticionario.numero_documento")}: agrégalo en los NITs vigilados.");
        return Armar(version, tipo, valores!, conjunto, Recursos, marca);
    }

    /// <summary>
    /// Los correos que lleva el conductor o el organismo (HU #13883): van en el marco de Trámites (FLIT) o en el de V1
    /// (Renting). Las alertas y reportes internos conservan el marco sencillo.
    /// </summary>
    public static bool ConMarca(TipoPlantilla tipo) => tipo is TipoPlantilla.CorreoAviso1 or TipoPlantilla.CorreoAviso2 or TipoPlantilla.CorreoAviso3
        or TipoPlantilla.CorreoAviso4 or TipoPlantilla.CorreoCambioContraventorOt or TipoPlantilla.CorreoEvidencia;

    /// <summary>
    /// HU #14621: correos a organismos y a la empresa con cabecera con imagen: la de FLIT, o la de Renting sin el texto de
    /// «Fotomulta pendiente de pago» y sin el pie de dudas de los avisos al conductor (<see cref="HtmlCorreo.RentingSistema"/>).
    /// </summary>
    public static bool ConCabeceraSistema(TipoPlantilla tipo) => tipo is TipoPlantilla.CorreoDpOt or TipoPlantilla.CorreoAlertaSinRl;

    /// <param name="marca">DP 2.0: el membrete de correo que publicó la empresa; manda sobre el marco del conjunto. Los documentos no lo usan.</param>
    public static Armado Armar(PlantillaVersion version, TipoPlantilla tipo, IReadOnlyDictionary<string, string?> valores, ConjuntoPlantillas conjunto = ConjuntoPlantillas.Flit,
        string recursos = "http://127.0.0.1:4023/assets/correo", MarcaCorreo? marca = null)
    {
        ArgumentNullException.ThrowIfNull(version);
        var cuerpo = MotorPlantillas.Renderizar(version.CuerpoHtml, valores);
        var asunto = version.Asunto is null ? null : MotorPlantillas.Renderizar(version.Asunto, valores, html: false);
        if (!EsCorreo(tipo))
            return new Armado(version.Id, asunto, cuerpo);
        var empresa = valores.GetValueOrDefault("empresa.razon_social") is { Length: > 0 } e ? e : null;
        var flit = conjunto == ConjuntoPlantillas.Flit;
        if (marca is not null)
        {
            var propio = HtmlCorreo.ConColor(cuerpo, marca.Color);
            return new Armado(version.Id, asunto, ConMarca(tipo) || ConCabeceraSistema(tipo)
                ? HtmlCorreo.Flit(propio, empresa, recursos, cierre: flit && ConMarca(tipo) && tipo != TipoPlantilla.CorreoCambioContraventorOt, marca, conFlit: flit, seResponde: tipo == TipoPlantilla.CorreoDpOt)
                : HtmlCorreo.DeEmpresa(conjunto, asunto ?? empresa ?? "Comparendos", propio, empresa, recursos, marca));
        }

        if (ConMarca(tipo))
            return new Armado(version.Id, asunto, flit ? HtmlCorreo.Flit(cuerpo, empresa, recursos, cierre: tipo != TipoPlantilla.CorreoCambioContraventorOt) : HtmlCorreo.Renting(cuerpo, recursos));
        // El DP lo firma el representante y el aviso es del sistema: el marco no agrega «Cordialmente».
        if (ConCabeceraSistema(tipo))
            return new Armado(version.Id, asunto, flit ? HtmlCorreo.Flit(cuerpo, empresa, recursos, cierre: false) : HtmlCorreo.RentingSistema(cuerpo, empresa, recursos, seResponde: tipo == TipoPlantilla.CorreoDpOt));
        var pie = empresa is null ? null : flit ? $"{empresa} · Comunicación enviada con FLIT." : $"{empresa} · Correo automático, no lo respondas.";
        return new Armado(version.Id, asunto, HtmlCorreo.Envolver(asunto ?? (flit ? "Comparendos" : empresa ?? "Comparendos"), cuerpo, pie, flit, flit ? recursos : null));
    }

    public static bool EsCorreo(TipoPlantilla tipo) => tipo.ToString().StartsWith("Correo", StringComparison.Ordinal);

    public static byte[] Pdf(Armado armado, string? marcaDeAgua = null, string? titulo = null, MembretePdf? membrete = null)
    {
        ArgumentNullException.ThrowIfNull(armado);
        return HtmlAPdf.Generar(armado.Html, marcaDeAgua, titulo, membrete);
    }

    /// <summary>
    /// El membrete de los documentos del conjunto: HU #13884, el de Renting de V1 (página completa) para la autorización; Correos 2.0,
    /// las bandas del membrete FLIT para el conjunto FLIT.
    /// </summary>
    public static MembretePdf Membrete(ConjuntoPlantillas conjunto)
    {
        if (conjunto != ConjuntoPlantillas.Renting)
            return MembretePdf.Flit;
        var asm = typeof(ServicioPlantillas).Assembly;
        using var stream = asm.GetManifestResourceStream(asm.GetManifestResourceNames().Single(n => n.EndsWith(".Membretes.renting.jpg", StringComparison.Ordinal)))!;
        using var memoria = new MemoryStream();
        stream.CopyTo(memoria);
        return MembretePdf.DeFondo(memoria.ToArray());
    }

    /// <summary>
    /// Correos 2.0: el membrete del DP, el formato y la carta de cambio de contraventor (y su vista previa). FLIT lleva sus bandas;
    /// Renting sigue como en V1, sin membrete en estos documentos (el suyo solo va en la autorización).
    /// </summary>
    public static MembretePdf? MembreteDeDocumento(ConjuntoPlantillas conjunto) => conjunto == ConjuntoPlantillas.Flit ? MembretePdf.Flit : null;
}

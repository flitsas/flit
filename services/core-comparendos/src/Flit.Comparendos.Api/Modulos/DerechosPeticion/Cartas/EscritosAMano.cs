using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>
/// DP 2.0: los tres escritos que una persona elige a mano (audiencia, notificación y acto administrativo). Van en una carta de un solo
/// comparendo, pero su texto sale de las plantillas de siempre: no llevan argumentos ni esperan el texto aprobado por el abogado.
/// </summary>
public sealed class EscritosAMano(ComparendosDb db, ServicioDp servicio, CanalesDp canales)
{
    /// <summary>Las demás tipologías pasaron a ser argumentos de la carta.</summary>
    public static readonly IReadOnlyList<string> Codigos = ["DA", "AN", "AA"];

    /// <summary>Lo que impide el escrito por el comparendo mismo; lo demás son bloqueos de la carta y se arreglan en la configuración.</summary>
    private static readonly string[] DelComparendo = ["COMPARENDO_INACTIVO", "COMPARENDO_PAGADO", "YA_TIENE_DP", "ESTADO_LEGAL_NO_PERMITIDO", "OT_SIN_MAPEAR", "PROPIETARIO_AJENO"];

    internal async Task<(IReadOnlyList<GrupoCarta> Grupos, IReadOnlyList<FueraDto> Fuera)> AgruparAsync(IReadOnlyList<Comparendo> comparendos, Guid tipologiaId, bool conDescuento, CancellationToken ct)
    {
        if (comparendos is not [var c])
            throw new ReglaException("TIPOLOGIA_DE_A_UNO", "Este escrito se envía de a un comparendo.");
        var p = await servicio.PrepararAsync(c, tipologiaId, masivo: false, reintento: false, ct).ConfigureAwait(false);
        if (!Codigos.Contains(p.Tipologia.Codigo))
            throw new ReglaException("TIPOLOGIA_NO_DISPONIBLE", $"«{p.Tipologia.Nombre}» ya no se envía sola: va como argumento en la carta.");
        var propietario = PropietarioCarta.Documento(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado);
        if ((Fuera(c, p) ?? (propietario is null ? new FueraDto(c.Id, c.Numero, c.Placa, "PROPIETARIO_AJENO", "La fuente no dice quién es el propietario.") : null)) is { } fuera)
            return ([], [fuera]);

        var canal = (await canales.DeAsync([p.Organismo!.Id], ct).ConfigureAwait(false))[p.Organismo.Id];
        var datos = (await PreparadorCartas.PropietariosAsync(db, c.TenantId, [propietario!], p.Config, ct).ConfigureAwait(false))[propietario!];
        var pesos = await PreparadorCartas.PesosAsync(db, c.TenantId, [p.Representante], ct).ConfigureAwait(false);
        var (anexos, advertencias) = servicio.AnexosDe(p.Representante, p.Tipologia.AdjuntosRequeridos, pesos.ContainsKey);
        // El canal del organismo manda sobre los correos del catálogo: por portal no hace falta ninguno.
        var bloqueos = p.Bloqueos.Where(b => b.Codigo != "OT_SIN_CORREO").Concat(PreparadorCartas.DelCorreo(canal, anexos.Sum(a => pesos[a.ArchivoId]))).ToList();
        return ([PreparadorCartas.Componer(
            datos, [new CandidatoCarta(c, p.Representante, [], conDescuento)], 1, 1, canal, p.Config,
            [.. anexos.Select(a => new AnexoDto(ServicioDp.EtiquetaAnexo(a.Nombre), a.ArchivoId))], [], bloqueos, advertencias) with { Escrito = p }], []);
    }

    /// <summary>Por qué el comparendo de un escrito ya hecho no se puede volver a enviar igual. Vacío = sí se puede.</summary>
    internal async Task<FueraDto?> YaNoAplicaAsync(Comparendo c, Guid tipologiaId, CancellationToken ct) =>
        Fuera(c, await servicio.PrepararAsync(c, tipologiaId, masivo: false, reintento: true, ct).ConfigureAwait(false));

    /// <summary>El PDF, con el membrete publicado de la empresa.</summary>
    internal Task<DocumentoDp> DocumentoAsync(GrupoCarta g, string radicado, bool vistaPrevia, CancellationToken ct) =>
        servicio.DocumentoAsync(g.Items[0].Comparendo, g.Escrito!, radicado, vistaPrevia, ct);

    internal Task<Armado> CorreoAsync(GrupoCarta g, string radicado, CancellationToken ct) => servicio.CuerpoAlOtAsync(g.Items[0].Comparendo, g.Escrito!, radicado, ct);

    /// <summary>El correo de una carta ya creada.</summary>
    internal async Task<Armado> CorreoAsync(CartaDp carta, CancellationToken ct)
    {
        var c = await (from d in db.DerechosPeticion
                       join x in db.Comparendos on d.ComparendoId equals x.Id
                       where d.TenantId == carta.TenantId && d.CartaId == carta.Id && x.TenantId == carta.TenantId
                       select x).AsNoTracking().FirstAsync(ct).ConfigureAwait(false);
        var p = await servicio.PrepararAsync(c, carta.TipologiaId!.Value, masivo: false, reintento: true, ct).ConfigureAwait(false);
        return await servicio.CuerpoAlOtAsync(c, p, carta.Radicado, ct).ConfigureAwait(false);
    }

    private static FueraDto? Fuera(Comparendo c, PreparacionDp p) =>
        p.Bloqueos.FirstOrDefault(b => DelComparendo.Contains(b.Codigo)) is { } b ? new FueraDto(c.Id, c.Numero, c.Placa, b.Codigo, b.Mensaje) : null;
}

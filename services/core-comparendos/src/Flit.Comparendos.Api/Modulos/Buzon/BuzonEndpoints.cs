using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Buzon;

/// <summary>
/// Épica #14915 · HU #15041: rutas del buzón de respuestas (DTOs congelados en ContratoBuzon.cs). Reglas (JULES):
/// la gestora solo ve correos ASOCIADOS a un comparendo de su empresa; lo sin asociar solo lo ve y lo opera el
/// superadmin, con auditoría; la empresa de un correo sale siempre del DP.
/// </summary>
public static class BuzonEndpoints
{
    private const int MaxSinAsociar = 200;
    private const int MaxCandidatos = 20;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/comparendos/{id:guid}/correos-organismo", CorreosDelComparendo).RequireAuthorization(AutorizacionExtensions.PoliticaUsuario);
        api.MapPost("/comparendos/{id:guid}/correos-organismo/{correoId:guid}/desasociar", Desasociar)
            .RequirePermiso(Permisos.DpResponder);
        api.MapPost("/comparendos/{id:guid}/dp/respuesta-desde-correo", RespuestaDesdeCorreo).RequirePermiso(Permisos.DpResponder);
        var sa = api.MapGroup("/buzon").RequireAuthorization(AutorizacionExtensions.PoliticaSuperAdmin);
        sa.MapGet("/sin-asociar", SinAsociar);
        sa.MapGet("/candidatos", BuscarCandidatos);
        sa.MapPost("/correos/{correoId:guid}/asignar", Asignar);
        sa.MapPost("/correos/{correoId:guid}/descartar", Descartar);
    }

    /// <summary>Correos asociados al DP de un comparendo. 404 si el comparendo no es de la empresa del usuario.</summary>
    private static async Task<CorreosOrganismoDto> CorreosDelComparendo(Guid id, AccesoComparendo acceso, ComparendosDb db, IBuzonCorreo buzon, CancellationToken ct)
    {
        var c = await acceso.ParaLeerAsync(id, ct).ConfigureAwait(false);
        var correos = await db.CorreosEntrantes.AsNoTracking()
            .Where(x => x.ComparendoId == c.Id && x.TenantId == c.TenantId && x.Estado == EstadoCorreoEntrante.Asociado)
            .OrderByDescending(x => x.RecibidoEn).ToListAsync(ct).ConfigureAwait(false);
        var adjuntos = await AdjuntosAsync(db, correos.Select(x => x.Id).ToList(), ct).ConfigureAwait(false);
        var ultima = await db.BuzonEstado.AsNoTracking().Where(b => b.Id == 1).Select(b => b.UltimaLecturaEn).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return new CorreosOrganismoDto(ultima, buzon.Conectado, correos.Select(x => new CorreoOrganismoDto(
            x.Id, x.Remitente, x.Asunto, x.RecibidoEn, x.Clasificacion, x.MetodoAsociacion, x.Confianza, x.SentidoSugerido,
            adjuntos.GetValueOrDefault(x.Id, []), x.Cuerpo)).ToList());
    }

    /// <summary>La gestora quita un correo mal asociado: vuelve a la bandeja del superadmin, sin empresa.</summary>
    private static async Task<IResult> Desasociar(Guid id, Guid correoId, AccesoComparendo acceso, ComparendosDb db, AsociadorRespuesta asociador, Auditoria auditoria, CancellationToken ct)
    {
        var c = await acceso.ParaOperarAsync(id, ct).ConfigureAwait(false);
        var correo = await db.CorreosEntrantes.FirstOrDefaultAsync(x => x.Id == correoId && x.ComparendoId == c.Id && x.TenantId == c.TenantId && x.Estado == EstadoCorreoEntrante.Asociado, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El correo");
        var archivos = await db.CorreoEntranteAdjuntos.Where(a => a.CorreoId == correo.Id).Select(a => a.ArchivoId).ToListAsync(ct).ConfigureAwait(false);
        if (await db.DerechosPeticion.AnyAsync(d => d.Id == correo.DerechoPeticionId && d.RespuestaArchivoId != null && archivos.Contains(d.RespuestaArchivoId.Value), ct).ConfigureAwait(false))
            throw ReglaException.Conflicto("CORREO_CON_RESPUESTA", "La respuesta del DP se registró con el archivo de este correo; no se puede desasociar.");
        var dpId = correo.DerechoPeticionId;
        await asociador.QuitarAsociacionAsync(correo, "Desasociado por la gestora.", ct).ConfigureAwait(false);
        auditoria.Registrar(c.TenantId, "correo_entrante", correo.Id, "desasociar", new CambioCampo("derechoPeticionId", dpId, null));
        // JULES (aprobado por la coordinadora): desasociar = la asignación estuvo mal → se olvidan los dominios APRENDIDOS con este correo.
        foreach (var o in await asociador.OlvidarDominiosAprendidosAsync(correo.Id, ct).ConfigureAwait(false))
            auditoria.Registrar(null, "organismo_transito_dominio", o.OrganismoTransitoId,
                o.Origen == AsociadorRespuesta.OrigenDescarga ? "olvidar_servidor_descarga" : "olvidar_dominio",
                new CambioCampo("dominio", o.Dominio, null), new CambioCampo("correoEntranteId", correo.Id, null));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// La gestora confirma la respuesta con el PDF del correo ya guardado. El archivo tiene que ser un adjunto de un correo
    /// asociado a ESTE DP y de la empresa del comparendo; el resto de reglas (sentido, fecha, radicado, reemplazo de la
    /// automática) las aplica ServicioDp igual que en /dp/respuesta.
    /// </summary>
    private static async Task<IResult> RespuestaDesdeCorreo(Guid id, PedidoRespuestaDesdeCorreo pedido, AccesoComparendo acceso, ServicioDp servicio, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var c = await acceso.ParaOperarAsync(id, ct).ConfigureAwait(false);
        var dp = await db.DerechosPeticion.FirstOrDefaultAsync(d => d.ComparendoId == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El derecho de petición");
        var valido = await (from x in db.CorreosEntrantes
                            join a in db.CorreoEntranteAdjuntos on x.Id equals a.CorreoId
                            join f in db.Archivos on a.ArchivoId equals f.Id
                            where x.Id == pedido.CorreoId && x.Estado == EstadoCorreoEntrante.Asociado && x.TenantId == c.TenantId && x.DerechoPeticionId == dp.Id
                                  && a.ArchivoId == pedido.ArchivoId && f.TenantId == c.TenantId && f.ContentType == "application/pdf"
                            select a.Id).AnyAsync(ct).ConfigureAwait(false);
        if (!valido)
            throw ReglaException.NoEncontrado("El PDF del correo");
        await servicio.RegistrarRespuestaAsync(c, dp, pedido.RadicadoOt, pedido.Fecha, pedido.Sentido, pedido.ArchivoId, Actor.De(usuario), ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>Bandeja del superadmin: lo que no se pudo asociar solo, con el motivo y los candidatos.</summary>
    private static async Task<IReadOnlyList<CorreoSinAsociarDto>> SinAsociar(ComparendosDb db, CancellationToken ct)
    {
        var correos = await db.CorreosEntrantes.AsNoTracking().Where(x => x.Estado == EstadoCorreoEntrante.SinAsociar)
            .OrderByDescending(x => x.RecibidoEn).Take(MaxSinAsociar).ToListAsync(ct).ConfigureAwait(false);
        var adjuntos = await AdjuntosAsync(db, correos.Select(x => x.Id).ToList(), ct).ConfigureAwait(false);
        var porCorreo = correos.ToDictionary(x => x.Id, x => AsociadorRespuesta.Candidatos(x.DatosExtraidos));
        var ids = porCorreo.Values.SelectMany(v => v).Distinct().ToList();
        var candidatos = await Candidatos(db, db.DerechosPeticion.AsNoTracking().Where(d => ids.Contains(d.Id))).ToListAsync(ct).ConfigureAwait(false);
        var porId = candidatos.ToDictionary(x => x.DerechoPeticionId);
        return correos.Select(x => new CorreoSinAsociarDto(
            x.Id, x.Remitente, x.Asunto, x.RecibidoEn, x.Clasificacion, AsociadorRespuesta.MotivoGuardado(x.DatosExtraidos),
            porCorreo[x.Id].Where(porId.ContainsKey).Select(i => porId[i]).ToList(), adjuntos.GetValueOrDefault(x.Id, []), x.Cuerpo,
            AsociadorRespuesta.ResultadoDmarc(x.AutenticacionRemitente, x.Remitente) == AsociadorRespuesta.Dmarc.Pasa,
            AsociadorRespuesta.Dominio(x.Remitente),
            AsociadorRespuesta.AprendizajeDominio(x.Remitente, x.AutenticacionRemitente))).ToList();
    }

    private static IQueryable<CandidatoDpDto> Candidatos(ComparendosDb db, IQueryable<DerechoPeticion> dps) =>
        from d in dps
        join c in db.Comparendos.AsNoTracking() on d.ComparendoId equals c.Id
        join e in db.ConfiguracionesEmpresa.AsNoTracking() on d.TenantId equals e.TenantId into es
        from e in es.DefaultIfEmpty()
        select new CandidatoDpDto(d.Id, c.Id, e != null && e.EmpresaNombre != null ? e.EmpresaNombre : d.TenantId.ToString(), d.Radicado, c.Placa, c.Numero);

    /// <summary>
    /// Para asignar a mano un correo sin candidatos (ningún correo se pierde): DP ya enviados de CUALQUIER empresa por placa,
    /// número de comparendo (normalizado) o radicado (del DP o del organismo). Solo superadmin; cada búsqueda queda auditada.
    /// </summary>
    private static async Task<IReadOnlyList<CandidatoDpDto>> BuscarCandidatos(string? buscar, ComparendosDb db, Auditoria auditoria, CancellationToken ct)
    {
        var texto = (buscar ?? string.Empty).Trim().ToUpperInvariant();
        if (texto.Length < 3 || texto.Length > 60)
            throw new ReglaException("BUSQUEDA_INVALIDA", "Escribe entre 3 y 60 caracteres: placa, número de comparendo o radicado.");
        var alfanum = new string(texto.Where(char.IsAsciiLetterOrDigit).ToArray());
        var placa = Domain.Identificadores.Placa.Normalizar(texto) ?? (alfanum.Length >= 3 ? alfanum : texto);
        var numero = Domain.Identificadores.NumeroComparendo.Normalizar(texto) is { Length: >= 3 } n ? n : null;
        var dps = from d in db.DerechosPeticion.AsNoTracking()
                  join c in db.Comparendos.AsNoTracking() on d.ComparendoId equals c.Id
                  where d.FechaRadicacion != null
                        && ((c.Placa != null && c.Placa.Contains(placa))
                            || (numero != null && c.NumeroNormalizado.Contains(numero))
                            || d.Radicado.Contains(texto)
                            || (d.RadicadoOrganismo != null && d.RadicadoOrganismo.Contains(texto)))
                  orderby d.FechaRadicacion descending, d.Id
                  select d;
        var resultado = await Candidatos(db, dps.Take(MaxCandidatos)).ToListAsync(ct).ConfigureAwait(false);
        auditoria.Registrar(null, "buzon", "candidatos", "buscar", new CambioCampo("buscar", null, texto), new CambioCampo("resultados", null, resultado.Count));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return resultado;
    }

    /// <summary>El superadmin asigna a mano: la empresa sale del DP elegido; queda en la auditoría y en la línea de tiempo.</summary>
    private static async Task<IResult> Asignar(Guid correoId, PedidoAsignarCorreo pedido, ComparendosDb db, AsociadorRespuesta asociador, Auditoria auditoria, UsuarioActual usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var correo = await db.CorreosEntrantes.FirstOrDefaultAsync(x => x.Id == correoId && x.Estado == EstadoCorreoEntrante.SinAsociar, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El correo sin asociar");
        var dp = await db.DerechosPeticion.FirstOrDefaultAsync(d => d.Id == pedido.DerechoPeticionId && d.FechaRadicacion != null, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El derecho de petición enviado");
        await asociador.AplicarAsociacionAsync(correo, dp, MetodoAsociacionCorreo.Manual, 1m, Actor.De(usuario), ct).ConfigureAwait(false);
        auditoria.Registrar(dp.TenantId, "correo_entrante", correo.Id, "asignar", new CambioCampo("derechoPeticionId", null, dp.Id));
        // B1: el dominio del remitente queda aprendido para el organismo (la próxima vez se asocia solo). Catálogo global: sin empresa.
        if (await asociador.AprenderDominioAsync(correo, dp, usuario.Id, pedido.AprenderDominio, ct).ConfigureAwait(false) is { } aprendido)
            auditoria.Registrar(null, "organismo_transito_dominio", dp.OrganismoTransitoId, "aprender_dominio",
                new CambioCampo("dominio", null, aprendido), new CambioCampo("correoEntranteId", null, correo.Id));
        // HU #15049: si el enlace del PDF terminaba en un servidor no confiable, queda como servidor de DESCARGA del organismo
        // (host exacto) y el PDF se baja ya con la empresa del DP.
        if (await asociador.AprenderServidorDescargaAsync(correo, dp, usuario.Id, pedido.AprenderDominio, ct).ConfigureAwait(false) is { } servidor)
            auditoria.Registrar(null, "organismo_transito_dominio", dp.OrganismoTransitoId, "aprender_servidor_descarga",
                new CambioCampo("dominio", null, servidor), new CambioCampo("correoEntranteId", null, correo.Id));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>El superadmin descarta un correo que no responde ningún DP. Sus archivos siguen sin empresa.</summary>
    private static async Task<IResult> Descartar(Guid correoId, ComparendosDb db, Auditoria auditoria, CancellationToken ct)
    {
        var correo = await db.CorreosEntrantes.FirstOrDefaultAsync(x => x.Id == correoId && (x.Estado == EstadoCorreoEntrante.SinAsociar || x.Estado == EstadoCorreoEntrante.Pendiente), ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El correo sin asociar");
        var anterior = correo.Estado;
        correo.Estado = EstadoCorreoEntrante.Descartado;
        auditoria.Registrar(null, "correo_entrante", correo.Id, "descartar", new CambioCampo("estado", anterior.ToString(), nameof(EstadoCorreoEntrante.Descartado)));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<Dictionary<Guid, IReadOnlyList<AdjuntoCorreoDto>>> AdjuntosAsync(ComparendosDb db, List<Guid> correos, CancellationToken ct) =>
        (await db.CorreoEntranteAdjuntos.AsNoTracking().Where(a => correos.Contains(a.CorreoId)).OrderBy(a => a.Nombre)
            .Select(a => new { a.CorreoId, a.ArchivoId, a.Nombre }).ToListAsync(ct).ConfigureAwait(false))
        .GroupBy(a => a.CorreoId)
        .ToDictionary(g => g.Key, g => (IReadOnlyList<AdjuntoCorreoDto>)g.Select(a => new AdjuntoCorreoDto(a.ArchivoId, a.Nombre)).ToList());
}

using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>
/// DP 2.0 (épicas #15228 y #15230): las cartas al organismo de tránsito. Las rutas son el contrato con la pantalla. Lo que todavía no
/// está responde 501 <c>EN_CONSTRUCCION</c> con su pieza: nunca simula un envío.
/// </summary>
public static class CartasDpEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/cartas-dp").RequireCapacidad(Capacidad.DerechosPeticion);
        g.MapPost("/preparar", Preparar).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/vista-previa.pdf", VistaPreviaPdf).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/vista-previa-correo", VistaPreviaCorreo).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("", Enviar).RequirePermiso(Permisos.DpEnviar);
        g.MapGet("", Listar).RequirePermiso(Permisos.BandejaVer);
        g.MapGet("/resumen", Resumen).RequirePermiso(Permisos.BandejaVer);
        g.MapGet("/{id:guid}", Detalle).RequirePermiso(Permisos.BandejaVer);
        g.MapGet("/{id:guid}/documento.pdf", Documento).RequirePermiso(Permisos.BandejaVer);
        g.MapPost("/{id:guid}/reintentar", Reintentar).RequirePermiso(Permisos.DpEnviar);
        // Formulario: fecha, radicadoOrganismo, medio (Portal | Presencial | CorreoCertificado), soporte.
        g.MapPost("/{id:guid}/radicar", (Guid id) => Pendiente("S1.3")).RequirePermiso(Permisos.DpEnviar).DisableAntiforgery();
        // Formulario: fecha, radicadoOt, archivo, renglones (JSON de RespuestaRenglon[]).
        g.MapPost("/{id:guid}/respuestas", (Guid id) => Pendiente("S1.4")).RequirePermiso(Permisos.DpResponder).DisableAntiforgery();
        g.MapPost("/{id:guid}/descartar", (Guid id, PedidoDescartarCarta p) => Pendiente("S1.3")).RequirePermiso(Permisos.DpEnviar);
        g.MapPost("/{id:guid}/insistencias/preparar", (Guid id, PedidoPrepararInsistencia p) => Pendiente("S1.6")).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/{id:guid}/insistencias/vista-previa.pdf", (Guid id, PedidoPrepararInsistencia p) => Pendiente("S1.6")).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/{id:guid}/insistencias", (Guid id, PedidoInsistir p) => Pendiente("S1.6")).RequirePermiso(Permisos.DpEnviar);
        g.MapPost("/{id:guid}/insistencias/{insistencia:guid}/reintentar", (Guid id, Guid insistencia) => Pendiente("S1.6")).RequirePermiso(Permisos.DpEnviar);
        g.MapPost("/{id:guid}/insistencias/{insistencia:guid}/radicar", (Guid id, Guid insistencia) => Pendiente("S1.6")).RequirePermiso(Permisos.DpEnviar).DisableAntiforgery();
        g.MapGet("/{id:guid}/insistencias/{insistencia:guid}/documento.pdf", DocumentoInsistencia).RequirePermiso(Permisos.BandejaVer);

        // El buzón (S3.6): lo mismo que ya existe por comparendo (BuzonEndpoints), por carta.
        g.MapGet("/{id:guid}/correos-organismo", (Guid id) => Pendiente("S3.6")).RequirePermiso(Permisos.BandejaVer);
        g.MapPost("/{id:guid}/respuesta-desde-correo", (Guid id, PedidoRespuestaCartaDesdeCorreo p) => Pendiente("S3.6")).RequirePermiso(Permisos.DpResponder);
        g.MapPost("/{id:guid}/correos-organismo/{correo:guid}/desasociar", (Guid id, Guid correo) => Pendiente("S3.6")).RequirePermiso(Permisos.DpResponder);

        // Por dónde recibe peticiones cada organismo: dato global, solo del SuperAdmin.
        var admin = api.MapGroup("/admin/canales-dp").RequireAuthorization(AutorizacionExtensions.PoliticaSuperAdmin);
        admin.MapGet("", Canales);
        admin.MapPut("/{organismo:guid}", (Guid organismo, DatosCanalOrganismo d) => Pendiente("S1.3"));
    }

    private static async Task<IResult> Preparar(PedidoPreparar pedido, UsuarioActual usuario, PreparadorCartas preparador, CancellationToken ct) =>
        Results.Ok(await preparador.PrepararAsync(usuario.EmpresaOperacion(), pedido, ct).ConfigureAwait(false));

    private static async Task<IResult> VistaPreviaPdf(PedidoVistaPrevia pedido, UsuarioActual usuario, PreparadorCartas preparador, EscritosAMano escritos, ICompositorCarta compositor, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        var g = await preparador.GrupoAsync(tenant, pedido, ct).ConfigureAwait(false);
        var pdf = g.Escrito is { } escrito
            ? (await escritos.DocumentoAsync(g, ServicioDp.RadicadoEnmascarado(escrito.Tipologia), vistaPrevia: true, ct).ConfigureAwait(false)).Pdf
            : (await compositor.CartaAsync(await preparador.VistaPreviaAsync(tenant, g, ct).ConfigureAwait(false), ct).ConfigureAwait(false)).Pdf;
        return Results.File(pdf, "application/pdf");
    }

    private static async Task<IResult> VistaPreviaCorreo(PedidoVistaPrevia pedido, UsuarioActual usuario, PreparadorCartas preparador, EscritosAMano escritos, ICompositorCarta compositor, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        var g = await preparador.GrupoAsync(tenant, pedido, ct).ConfigureAwait(false);
        if (g.Escrito is not { } escrito)
            return Results.Ok(await compositor.CorreoCartaAsync(await preparador.VistaPreviaAsync(tenant, g, ct).ConfigureAwait(false), ct).ConfigureAwait(false));
        var correo = await escritos.CorreoAsync(g, ServicioDp.RadicadoEnmascarado(escrito.Tipologia), ct).ConfigureAwait(false);
        return Results.Ok(new CorreoCarta(correo.Asunto!, correo.Html));
    }

    private static async Task<IResult> Enviar(PedidoEnviarCartas pedido, UsuarioActual usuario, EnvioCartas envio, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        ExigirMasivo(usuario, (pedido.ComparendoIds ?? []).Distinct().Count());
        return Results.Accepted(null, await envio.EnviarAsync(tenant, pedido, Actor.De(usuario), ct).ConfigureAwait(false));
    }

    private static async Task<IResult> Reintentar(Guid id, UsuarioActual usuario, ComparendosDb db, EnvioCartas envio, LecturaCartas lectura, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        ExigirMasivo(usuario, (await ParaLeerAsync(id, usuario, db, ct).ConfigureAwait(false)).Total);
        await envio.ReintentarAsync(tenant, id, Actor.De(usuario), ct).ConfigureAwait(false);
        return Results.Ok(await lectura.DetalleAsync(await ParaLeerAsync(id, usuario, db, ct).ConfigureAwait(false), ct).ConfigureAwait(false));
    }

    private static void ExigirMasivo(UsuarioActual usuario, int comparendos)
    {
        if (comparendos > 1 && !usuario.Tiene(Permisos.DpEnviarMasivo))
            throw ReglaException.Prohibido("SIN_PERMISO_MASIVO", "Para enviar varios comparendos en una carta necesitas el permiso de envío masivo.");
    }

    private static async Task<IResult> Listar(
        Guid? empresa, string? buscar, string[]? estado, Guid? organismo, string? propietario, DateOnly? desde, DateOnly? hasta, bool? vencidas, bool? porConfirmar, int? pagina, int? tamano,
        UsuarioActual usuario, LecturaCartas lectura, CancellationToken ct) =>
        Results.Ok(await lectura.ListarAsync(new FiltrosCartas(usuario.EmpresaLectura(empresa, obligatoria: false), buscar, estado, organismo, propietario, desde, hasta, vencidas, porConfirmar), pagina, tamano, ct).ConfigureAwait(false));

    private static async Task<IResult> Resumen(Guid? empresa, UsuarioActual usuario, LecturaCartas lectura, CancellationToken ct) =>
        Results.Ok(await lectura.ResumenAsync(usuario.EmpresaLectura(empresa, obligatoria: false), ct).ConfigureAwait(false));

    private static async Task<IResult> Detalle(Guid id, UsuarioActual usuario, ComparendosDb db, LecturaCartas lectura, CancellationToken ct) =>
        Results.Ok(await lectura.DetalleAsync(await ParaLeerAsync(id, usuario, db, ct).ConfigureAwait(false), ct).ConfigureAwait(false));

    private static async Task<IResult> Documento(Guid id, UsuarioActual usuario, ComparendosDb db, RegistroArchivos archivos, CancellationToken ct)
    {
        var carta = await ParaLeerAsync(id, usuario, db, ct).ConfigureAwait(false);
        return await PdfAsync(carta, archivos, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> DocumentoInsistencia(Guid id, Guid insistencia, UsuarioActual usuario, ComparendosDb db, RegistroArchivos archivos, CancellationToken ct)
    {
        var carta = await ParaLeerAsync(id, usuario, db, ct).ConfigureAwait(false);
        var i = await db.CartaDpInsistencias.AsNoTracking().FirstOrDefaultAsync(x => x.Id == insistencia && x.CartaId == carta.Id && x.TenantId == carta.TenantId, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La insistencia");
        return await PdfAsync(i, archivos, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> PdfAsync(EnvioCartaDp envio, RegistroArchivos archivos, CancellationToken ct)
    {
        if (envio.DocumentoArchivoId is not { } archivo)
            throw ReglaException.Conflicto("DOCUMENTO_EN_PREPARACION", "El documento todavía se está generando.");
        var leido = await archivos.LeerAsync(archivo, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El documento");
        return Results.File(leido.Contenido, "application/pdf");
    }

    private static async Task<IResult> Canales(string? buscar, bool? sinComprobar, int? pagina, int? tamano, ComparendosDb db, CancellationToken ct)
    {
        var (p, t) = Paginacion.Normalizar(pagina, tamano);
        var q = from o in db.OrganismosTransito.AsNoTracking()
                join d in db.OrganismosCanalDp.AsNoTracking() on o.Id equals d.OrganismoTransitoId into ds
                from d in ds.DefaultIfEmpty()
                select new { O = o, D = d };
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var texto = $"%{buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.O.Nombre, texto) || EF.Functions.ILike(x.O.Codigo, texto) || (x.O.Municipio != null && EF.Functions.ILike(x.O.Municipio, texto)));
        }

        if (sinComprobar == true)
            q = q.Where(x => x.D == null || !x.D.Comprobado);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var filas = await q.OrderBy(x => x.O.Nombre).ThenBy(x => x.O.Id).Skip((p - 1) * t).Take(t).ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new Pagina<CanalOrganismoDto>([.. filas.Select(x => new CanalOrganismoDto(
            x.O.Id, x.O.Codigo, x.O.Nombre, x.O.Municipio, x.O.Departamento, (x.D?.Canal ?? Domain.Modelo.CanalRadicacionDp.Correo).ToString(),
            x.D is null ? [.. x.O.CorreosRadicacion.Select(c => new CorreoOrganismoDto(c, nameof(Domain.Modelo.UsoCorreoOrganismo.Peticiones)))] : CanalesDp.Correos(x.D.Correos),
            x.D?.EnlacePortal, x.D?.Instrucciones, x.D?.SitioOficial, x.D?.NombreOficial, x.D?.Direccion, x.D?.Comprobado ?? false, x.D?.ComprobadoEn, x.D is not null))], total, p, t));
    }

    /// <summary>La carta con la regla de empresa: un usuario solo la de la suya; el SuperAdmin cualquiera, y queda anotado.</summary>
    private static async Task<CartaDp> ParaLeerAsync(Guid id, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var carta = await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct).ConfigureAwait(false);
        if (carta is null || (!usuario.EsSuperAdmin && carta.TenantId != usuario.EmpresaId))
            throw ReglaException.NoEncontrado("La carta");
        usuario.AnotarLectura(carta.TenantId);
        return carta;
    }

    private static IResult Pendiente(string pieza) => throw ReglaException.EnConstruccion(pieza);
}

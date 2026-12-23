using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>
/// DP 2.0 (épicas #15228 y #15230): las cartas al organismo de tránsito y sus insistencias. Las rutas son el contrato con la pantalla.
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
        g.MapPost("/{id:guid}/radicar", Radicar).RequirePermiso(Permisos.DpEnviar).DisableAntiforgery();
        g.MapPost("/{id:guid}/radicacion/anular", AnularRadicacion).RequirePermiso(Permisos.DpEnviar);
        // Formulario: fecha, radicadoOt, archivo, renglones (JSON de RespuestaRenglon[]).
        g.MapPost("/{id:guid}/respuestas", Responder).RequirePermiso(Permisos.DpResponder).DisableAntiforgery();
        g.MapPost("/{id:guid}/descartar", Descartar).RequirePermiso(Permisos.DpEnviar);
        g.MapPost("/{id:guid}/insistencias/preparar", PrepararInsistencia).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/{id:guid}/insistencias/vista-previa.pdf", VistaPreviaInsistencia).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/{id:guid}/insistencias", Insistir).RequirePermiso(Permisos.DpEnviar);
        g.MapPost("/{id:guid}/insistencias/{insistencia:guid}/reintentar", ReintentarInsistencia).RequirePermiso(Permisos.DpEnviar);
        g.MapPost("/{id:guid}/insistencias/{insistencia:guid}/descartar", DescartarInsistencia).RequirePermiso(Permisos.DpEnviar);
        g.MapPost("/{id:guid}/insistencias/{insistencia:guid}/radicar", RadicarInsistencia).RequirePermiso(Permisos.DpEnviar).DisableAntiforgery();
        g.MapPost("/{id:guid}/insistencias/{insistencia:guid}/radicacion/anular", AnularRadicacionInsistencia).RequirePermiso(Permisos.DpEnviar);
        g.MapGet("/{id:guid}/insistencias/{insistencia:guid}/documento.pdf", DocumentoInsistencia).RequirePermiso(Permisos.BandejaVer);

        // El buzón (S3.6): lo mismo que ya existe por comparendo (BuzonEndpoints), por carta.
        g.MapGet("/{id:guid}/correos-organismo", CorreosOrganismo).RequirePermiso(Permisos.BandejaVer);
        g.MapPost("/{id:guid}/respuesta-desde-correo", RespuestaDesdeCorreo).RequirePermiso(Permisos.DpResponder);
        g.MapPost("/{id:guid}/correos-organismo/{correo:guid}/desasociar", DesasociarCorreo).RequirePermiso(Permisos.DpResponder);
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
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> Radicar(Guid id, HttpRequest request, UsuarioActual usuario, ComparendosDb db, RadicacionCartas radicacion, LecturaCartas lectura, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        await radicacion.RadicarAsync(tenant, id, await DatosRadicacion.DeAsync(request, ct).ConfigureAwait(false), Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> AnularRadicacion(Guid id, PedidoAnularRadicacion pedido, UsuarioActual usuario, ComparendosDb db, RadicacionCartas radicacion, LecturaCartas lectura, CancellationToken ct)
    {
        await radicacion.AnularRadicacionAsync(usuario.EmpresaOperacion(), id, pedido.Motivo, Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> Responder(Guid id, HttpRequest request, UsuarioActual usuario, ComparendosDb db, RespuestasCarta respuestas, LecturaCartas lectura, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        await respuestas.ResponderAsync(tenant, id, await DatosRespuesta.DeAsync(request, ct).ConfigureAwait(false), Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> CorreosOrganismo(Guid id, UsuarioActual usuario, ComparendosDb db, Buzon.BuzonCartas buzon, CancellationToken ct)
    {
        var carta = await ParaLeerAsync(id, usuario, db, ct).ConfigureAwait(false);
        return Results.Ok(await buzon.ListarAsync(carta.TenantId, carta.Id, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> RespuestaDesdeCorreo(Guid id, PedidoRespuestaCartaDesdeCorreo pedido, UsuarioActual usuario, ComparendosDb db, Buzon.BuzonCartas buzon, LecturaCartas lectura, CancellationToken ct)
    {
        await buzon.ResponderAsync(usuario.EmpresaOperacion(), id, pedido, Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> DesasociarCorreo(Guid id, Guid correo, UsuarioActual usuario, Buzon.BuzonCartas buzon, CancellationToken ct)
    {
        await buzon.DesasociarAsync(usuario.EmpresaOperacion(), id, correo, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> Descartar(Guid id, PedidoDescartarCarta pedido, UsuarioActual usuario, ComparendosDb db, RadicacionCartas radicacion, LecturaCartas lectura, CancellationToken ct)
    {
        await radicacion.DescartarAsync(usuario.EmpresaOperacion(), id, pedido.Motivo, Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> PrepararInsistencia(Guid id, PedidoPrepararInsistencia pedido, UsuarioActual usuario, PreparadorInsistencia preparador, CancellationToken ct) =>
        Results.Ok(await preparador.PrepararAsync(usuario.EmpresaOperacion(), id, pedido, ct).ConfigureAwait(false));

    private static async Task<IResult> VistaPreviaInsistencia(Guid id, PedidoPrepararInsistencia pedido, UsuarioActual usuario, PreparadorInsistencia preparador, ICompositorCarta compositor, CancellationToken ct)
    {
        var solicitud = await preparador.VistaPreviaAsync(usuario.EmpresaOperacion(), id, pedido, ct).ConfigureAwait(false);
        return Results.File((await compositor.InsistenciaAsync(solicitud, ct).ConfigureAwait(false)).Pdf, "application/pdf");
    }

    private static async Task<IResult> Insistir(Guid id, PedidoInsistir pedido, UsuarioActual usuario, ComparendosDb db, InsistenciasCarta insistencias, LecturaCartas lectura, CancellationToken ct)
    {
        await insistencias.EnviarAsync(usuario.EmpresaOperacion(), id, pedido, n => ExigirMasivo(usuario, n, "insistir por varios comparendos"), Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> ReintentarInsistencia(Guid id, Guid insistencia, UsuarioActual usuario, ComparendosDb db, InsistenciasCarta insistencias, LecturaCartas lectura, CancellationToken ct)
    {
        await insistencias.ReintentarAsync(usuario.EmpresaOperacion(), id, insistencia, n => ExigirMasivo(usuario, n, "insistir por varios comparendos"), Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> RadicarInsistencia(Guid id, Guid insistencia, HttpRequest request, UsuarioActual usuario, ComparendosDb db, InsistenciasCarta insistencias, LecturaCartas lectura, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        await insistencias.RadicarAsync(tenant, id, insistencia, await DatosRadicacion.DeAsync(request, ct).ConfigureAwait(false), Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> AnularRadicacionInsistencia(
        Guid id, Guid insistencia, PedidoAnularRadicacion pedido, UsuarioActual usuario, ComparendosDb db, InsistenciasCarta insistencias, LecturaCartas lectura, CancellationToken ct)
    {
        await insistencias.AnularRadicacionAsync(usuario.EmpresaOperacion(), id, insistencia, pedido.Motivo, Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> DescartarInsistencia(
        Guid id, Guid insistencia, PedidoDescartarCarta pedido, UsuarioActual usuario, ComparendosDb db, InsistenciasCarta insistencias, LecturaCartas lectura, CancellationToken ct)
    {
        await insistencias.DescartarAsync(usuario.EmpresaOperacion(), id, insistencia, pedido.Motivo, Actor.De(usuario), ct).ConfigureAwait(false);
        return await Detalle(id, usuario, db, lectura, ct).ConfigureAwait(false);
    }

    private static void ExigirMasivo(UsuarioActual usuario, int comparendos, string para = "enviar varios comparendos en una carta")
    {
        if (comparendos > 1 && !usuario.Tiene(Permisos.DpEnviarMasivo))
            throw ReglaException.Prohibido("SIN_PERMISO_MASIVO", $"Para {para} necesitas el permiso de envío masivo.");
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

    /// <summary>La carta con la regla de empresa: un usuario solo la de la suya; el SuperAdmin cualquiera, y queda anotado.</summary>
    private static async Task<CartaDp> ParaLeerAsync(Guid id, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var carta = await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct).ConfigureAwait(false);
        if (carta is null || (!usuario.EsSuperAdmin && carta.TenantId != usuario.EmpresaId))
            throw ReglaException.NoEncontrado("La carta");
        usuario.AnotarLectura(carta.TenantId);
        return carta;
    }
}

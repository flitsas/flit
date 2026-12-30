using System.Threading.RateLimiting;
using Flit.Comparendos.Api.Plataforma;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flit.Comparendos.Api.Modulos.Marca;

/// <summary>Cada imagen del membrete, con su nombre en la dirección: <c>encabezado</c>, <c>pie</c>, <c>fondo</c>, <c>encabezado-correo</c>, <c>pie-correo</c>.</summary>
/// <param name="Url">Dentro de la aplicación (con sesión).</param>
public sealed record ImagenMembreteDto(string Pieza, Guid ArchivoId, string Url);

/// <param name="Revision">Cambia cada vez que se guarda el borrador. Va de vuelta al publicar y al descartar.</param>
public sealed record MembreteDto(
    Guid Id, int Numero, string Estado, IReadOnlyList<ImagenMembreteDto> Imagenes, short? MargenSuperiorMm, short? MargenInferiorMm, string? TextoPieDocumento, string? ColorCorreo, string? TextoPieCorreo,
    DateTimeOffset CreadoEn, DateTimeOffset? PublicadoEn, string? PublicadoPor, DateTimeOffset? RetiradoEn, string Revision);

/// <summary>Se publica lo que se vio.</summary>
/// <param name="Revision">La del borrador que se leyó. Si otra persona lo cambió, responde 409.</param>
public sealed record PedidoPublicarMembrete(string Revision);

/// <param name="Publicado">Vacío = la empresa sale con el de FLIT.</param>
/// <param name="EsRenting">Renting conserva el suyo y no usa esta pantalla.</param>
public sealed record EstadoMembreteDto(MembreteDto? Publicado, MembreteDto? Borrador, IReadOnlyList<MembreteDto> Historial, bool EsRenting, bool PuedeEditar);

public sealed record DatosMembrete(short? MargenSuperiorMm, short? MargenInferiorMm, string? TextoPieDocumento, string? ColorCorreo, string? TextoPieCorreo);

/// <summary>DP 2.0 (épica #15232): el membrete de la empresa. Se trabaja en un borrador y se publica; lo ya enviado no cambia.</summary>
public static class MembreteEndpoints
{
    /// <summary>La imagen más el sobre del formulario. Lo que pase de ahí ni se lee.</summary>
    private const long MaximoPeticion = 2L * 1024 * 1024;

    private const string PoliticaLimite = "membrete";

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/membrete");
        g.MapGet("", async (Guid? empresa, UsuarioActual usuario, ServicioMembrete membrete, CancellationToken ct) =>
            Results.Ok(await membrete.EstadoAsync(usuario.EmpresaLectura(empresa)!.Value, ct).ConfigureAwait(false))).RequirePermiso(Permisos.ConfiguracionVer);
        // Crea el borrador (copia del publicado) o devuelve el que ya hay.
        g.MapPost("/borrador", async (UsuarioActual usuario, ServicioMembrete membrete, CancellationToken ct) =>
            Results.Ok(await membrete.CrearBorradorAsync(usuario.EmpresaOperacion(), ct).ConfigureAwait(false))).RequirePermiso(Permisos.MembreteEditar);
        g.MapPut("/borrador", async (DatosMembrete d, UsuarioActual usuario, ServicioMembrete membrete, CancellationToken ct) =>
            Results.Ok(await membrete.GuardarAsync(usuario.EmpresaOperacion(), d, ct).ConfigureAwait(false))).RequirePermiso(Permisos.MembreteEditar);
        g.MapDelete("/borrador", async (string? revision, UsuarioActual usuario, ServicioMembrete membrete, CancellationToken ct) =>
        {
            await membrete.DescartarAsync(usuario.EmpresaOperacion(), revision, ct).ConfigureAwait(false);
            return Results.NoContent();
        }).RequirePermiso(Permisos.MembreteEditar);
        // Formulario con el campo «archivo»: PNG o JPG verificado por sus primeros bytes.
        g.MapPost("/borrador/imagenes/{pieza}", async (string pieza, IFormFile archivo, UsuarioActual usuario, ServicioMembrete membrete, CancellationToken ct) =>
            Results.Ok(await membrete.SubirImagenAsync(usuario.EmpresaOperacion(), pieza, archivo, ct).ConfigureAwait(false)))
            .RequirePermiso(Permisos.MembreteEditar).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(MaximoPeticion));
        g.MapDelete("/borrador/imagenes/{pieza}", async (string pieza, UsuarioActual usuario, ServicioMembrete membrete, CancellationToken ct) =>
            Results.Ok(await membrete.QuitarImagenAsync(usuario.EmpresaOperacion(), pieza, ct).ConfigureAwait(false))).RequirePermiso(Permisos.MembreteEditar);
        g.MapPost("/borrador/publicar", async (PedidoPublicarMembrete p, UsuarioActual usuario, ServicioMembrete membrete, CancellationToken ct) =>
        {
            var empresa = usuario.EmpresaOperacion();
            await membrete.PublicarAsync(empresa, p.Revision, ct).ConfigureAwait(false);
            return Results.Ok(await membrete.EstadoAsync(empresa, ct).ConfigureAwait(false));
        }).RequirePermiso(Permisos.MembreteEditar);
        g.MapPost("/retirar", async (UsuarioActual usuario, ServicioMembrete membrete, CancellationToken ct) =>
        {
            var empresa = usuario.EmpresaOperacion();
            await membrete.RetirarAsync(empresa, ct).ConfigureAwait(false);
            return Results.Ok(await membrete.EstadoAsync(empresa, ct).ConfigureAwait(false));
        }).RequirePermiso(Permisos.MembreteEditar);
        g.MapGet("/{id:guid}/imagenes/{pieza}", async (Guid id, string pieza, HttpResponse respuesta, ServicioMembrete membrete, CancellationToken ct) =>
        {
            var (contenido, tipo) = await membrete.ImagenAsync(id, pieza, ct).ConfigureAwait(false);
            respuesta.Headers.CacheControl = "private, no-store";
            respuesta.Headers.XContentTypeOptions = "nosniff";
            return Results.File(contenido, tipo);
        }).RequirePermiso(Permisos.ConfiguracionVer);
        g.MapGet("/{id:guid}/vista-previa.pdf", async (Guid id, HttpResponse respuesta, ServicioMembrete membrete, MarcaEmpresa marca, CancellationToken ct) =>
        {
            var version = await marca.DeAsync(await membrete.VersionAsync(id, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            respuesta.Headers.CacheControl = "private, no-store";
            return Results.File(EjemploMembrete.Pdf(version.Documento), "application/pdf");
        }).RequirePermiso(Permisos.ConfiguracionVer);
        g.MapGet("/{id:guid}/vista-previa-correo", async (Guid id, ServicioMembrete membrete, MarcaEmpresa marca, Capacidades capacidades, Correo.ServicioCorreo correo, CancellationToken ct) =>
        {
            var version = await membrete.VersionAsync(id, ct).ConfigureAwait(false);
            var empresa = await capacidades.DeAsync(version.TenantId, ct).ConfigureAwait(false);
            return Results.Ok(new { asunto = EjemploMembrete.Asunto, html = EjemploMembrete.Correo(empresa, await marca.CorreoIncrustadoAsync(version, ct).ConfigureAwait(false), correo.AppUrl) });
        }).RequirePermiso(Permisos.ConfiguracionVer);
        // Pública y sin sesión: la imagen de un correo ya enviado. Solo por la clave aleatoria de su versión.
        api.MapGet("/publico/membrete/{clave:guid}/{pieza}", async (Guid clave, string pieza, HttpResponse respuesta, MarcaEmpresa marca, CancellationToken ct) =>
        {
            var imagen = await marca.PublicaAsync(clave, pieza, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La imagen");
            // Lo publicado no cambia: una versión nueva trae otra clave. Solo en el equipo de quien mira: el proxy de la aplicación puede
            // renovar ahí mismo la sesión, y esa cookie no puede quedar en una caché compartida.
            respuesta.Headers.CacheControl = "private, max-age=31536000, immutable";
            respuesta.Headers.XContentTypeOptions = "nosniff";
            respuesta.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            return Results.File(imagen, ImagenMembrete.TipoDe(imagen));
        }).AllowAnonymous().RequireRateLimiting(PoliticaLimite);
    }

    /// <summary>
    /// Límite propio y amplio: los lectores de correo piden las imágenes desde pocas direcciones que comparten miles de personas, y con el
    /// del portal (30 por minuto) los correos se verían sin membrete.
    /// </summary>
    public static IServiceCollection AddLimiteMembrete(this IServiceCollection services) =>
        services.Configure<RateLimiterOptions>(o => o.AddPolicy(PoliticaLimite, http => RateLimitPartition.GetFixedWindowLimiter(
            Portal.PortalEndpoints.IpDe(http), _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })));
}

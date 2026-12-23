using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Modulos.Marca;

/// <summary>Cada imagen del membrete, con su nombre en la dirección: <c>encabezado</c>, <c>pie</c>, <c>fondo</c>, <c>encabezado-correo</c>, <c>pie-correo</c>.</summary>
/// <param name="Url">Dentro de la aplicación (con sesión).</param>
public sealed record ImagenMembreteDto(string Pieza, Guid ArchivoId, string Url);

public sealed record MembreteDto(
    Guid Id, int Numero, string Estado, IReadOnlyList<ImagenMembreteDto> Imagenes, short? MargenSuperiorMm, short? MargenInferiorMm, string? TextoPieDocumento, string? ColorCorreo, string? TextoPieCorreo,
    DateTimeOffset CreadoEn, DateTimeOffset? PublicadoEn, string? PublicadoPor, DateTimeOffset? RetiradoEn);

/// <param name="Publicado">Vacío = la empresa sale con el de FLIT.</param>
/// <param name="EsRenting">Renting conserva el suyo y no usa esta pantalla.</param>
public sealed record EstadoMembreteDto(MembreteDto? Publicado, MembreteDto? Borrador, IReadOnlyList<MembreteDto> Historial, bool EsRenting, bool PuedeEditar);

public sealed record DatosMembrete(short? MargenSuperiorMm, short? MargenInferiorMm, string? TextoPieDocumento, string? ColorCorreo, string? TextoPieCorreo);

/// <summary>DP 2.0 (épica #15232): el membrete de la empresa. Se trabaja en un borrador y se publica; lo ya enviado no cambia.</summary>
public static class MembreteEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/membrete");
        g.MapGet("", (Guid? empresa) => Pendiente("S3.1")).RequirePermiso(Permisos.ConfiguracionVer);
        // Crea el borrador (copia del publicado) o devuelve el que ya hay.
        g.MapPost("/borrador", () => Pendiente("S3.1")).RequirePermiso(Permisos.MembreteEditar);
        g.MapPut("/borrador", (DatosMembrete d) => Pendiente("S3.1")).RequirePermiso(Permisos.MembreteEditar);
        g.MapDelete("/borrador", () => Pendiente("S3.1")).RequirePermiso(Permisos.MembreteEditar);
        // Formulario con el campo «archivo»: PNG o JPG verificado por sus primeros bytes.
        g.MapPost("/borrador/imagenes/{pieza}", (string pieza) => Pendiente("S3.1")).RequirePermiso(Permisos.MembreteEditar).DisableAntiforgery();
        g.MapDelete("/borrador/imagenes/{pieza}", (string pieza) => Pendiente("S3.1")).RequirePermiso(Permisos.MembreteEditar);
        g.MapPost("/borrador/publicar", () => Pendiente("S3.1")).RequirePermiso(Permisos.MembreteEditar);
        g.MapPost("/retirar", () => Pendiente("S3.1")).RequirePermiso(Permisos.MembreteEditar);
        g.MapGet("/{id:guid}/imagenes/{pieza}", (Guid id, string pieza) => Pendiente("S3.1")).RequirePermiso(Permisos.ConfiguracionVer);
        g.MapGet("/{id:guid}/vista-previa.pdf", (Guid id) => Pendiente("S3.2")).RequirePermiso(Permisos.ConfiguracionVer);
        g.MapGet("/{id:guid}/vista-previa-correo", (Guid id) => Pendiente("S3.3")).RequirePermiso(Permisos.ConfiguracionVer);
        // Pública y sin sesión: la imagen de un correo ya enviado. Solo por la clave aleatoria de su versión.
        api.MapGet("/publico/membrete/{clave:guid}/{pieza}", (Guid clave, string pieza) => Pendiente("S3.3")).AllowAnonymous();
    }

    private static IResult Pendiente(string pieza) => throw ReglaException.EnConstruccion(pieza);
}

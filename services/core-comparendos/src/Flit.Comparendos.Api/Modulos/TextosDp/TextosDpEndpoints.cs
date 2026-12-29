using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <param name="Variables">Lo que se puede insertar en ese bloque (<c>{{empresa.nombre}}</c>).</param>
/// <param name="TextoFlit">El texto vigente de FLIT, para comparar y para restaurarlo.</param>
/// <param name="Opcional">Puede quedar vacío: ese párrafo no sale.</param>
/// <param name="PorRenglon">Cada renglón es un punto o un párrafo aparte.</param>
public sealed record BloqueTextoDto(string Clave, string Grupo, string Nombre, string? Ayuda, string Texto, string? TextoFlit, IReadOnlyList<string> Variables, bool Opcional, bool PorRenglon);

/// <param name="Condicion">Cuándo aplica: lo decide FLIT y no se edita.</param>
public sealed record ArgumentoTextoDto(
    LetraArgumento Letra, bool Activo, string Corto, string Titulo, string Norma, string Condicion, IReadOnlyList<string> Fundamento, string Peticion, IReadOnlyList<string> Pruebas, bool IgualAFlit);

/// <param name="Revision">Cambia cada vez que se guarda el borrador. Se devuelve al guardar, al aprobar y al descartar: nadie pisa, aprueba ni borra lo que no leyó.</param>
public sealed record VersionTextoResumen(Guid Id, int Numero, string Estado, bool EsDeFlit, string? Nota, DateTimeOffset CreadaEn, DateTimeOffset? AprobadaEn, string? AprobadaPor, DateTimeOffset? RetiradaEn, string Revision);

/// <param name="VariablesArgumento">Lo que se puede insertar en el fundamento, la petición y las pruebas de un argumento.</param>
public sealed record VersionTextoDto(VersionTextoResumen Version, IReadOnlyList<ArgumentoTextoDto> Argumentos, IReadOnlyList<BloqueTextoDto> Bloques, IReadOnlyList<string> VariablesArgumento);

/// <param name="Vigente">Con lo que salen hoy las cartas. Vacío = no sale ninguna.</param>
/// <param name="Flit">La aprobada de FLIT, para comparar con ella o partir de ella.</param>
/// <param name="FlitMejoro">La empresa tiene versión propia y FLIT aprobó después una más nueva que la que le sirvió de base.</param>
public sealed record EstadoTextosDto(VersionTextoResumen? Vigente, VersionTextoResumen? Borrador, VersionTextoResumen? Flit, bool FlitMejoro, IReadOnlyList<VersionTextoResumen> Historial, bool PuedeAprobar);

/// <param name="DesdeId">De qué versión copiar. Vacío = de la vigente.</param>
public sealed record PedidoBorradorTexto(Guid? DesdeId);

/// <param name="Revision">La del borrador que se leyó.</param>
public sealed record DatosTexto(ContenidoTextoDp Contenido, string? Nota, string Revision);

/// <param name="Revision">La del borrador que se leyó.</param>
public sealed record PedidoAprobarTexto(string Nota, string Revision);

/// <summary>
/// DP 2.0 (épica #15231): la versión del texto legal de cada empresa. <c>alcance=flit</c> (solo SuperAdmin) trabaja sobre la de FLIT. El
/// texto aprobado no se edita: se hace un borrador y se aprueba, y desde ese momento todas las cartas salen con él.
/// </summary>
public static class TextosDpEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/textos-dp");
        g.MapGet("", async (Guid? empresa, string? alcance, UsuarioActual usuario, EditorTextosDp editor, CancellationToken ct) =>
            Results.Ok(await editor.EstadoAsync(EsFlit(alcance, usuario) ? null : usuario.EmpresaLectura(empresa), ct).ConfigureAwait(false))).RequirePermiso(Permisos.DpGenerar);
        g.MapGet("/versiones/{id:guid}", async (Guid id, EditorTextosDp editor, CancellationToken ct) =>
            Results.Ok(await editor.VerAsync(id, ct).ConfigureAwait(false))).RequirePermiso(Permisos.DpGenerar);
        // Copia la versión pedida o, sin decir cuál, la vigente; si ya hay un borrador, devuelve ese.
        g.MapPost("/borrador", async (PedidoBorradorTexto p, string? alcance, UsuarioActual usuario, EditorTextosDp editor, CancellationToken ct) =>
            Results.Ok(await editor.CrearBorradorAsync(Edita(alcance, usuario), p.DesdeId, ct).ConfigureAwait(false))).RequirePermiso(Permisos.DpTextos);
        g.MapPut("/borrador", async (DatosTexto p, string? alcance, UsuarioActual usuario, EditorTextosDp editor, CancellationToken ct) =>
            Results.Ok(await editor.GuardarAsync(Edita(alcance, usuario), p, ct).ConfigureAwait(false))).RequirePermiso(Permisos.DpTextos);
        g.MapDelete("/borrador", async (string? alcance, string? revision, UsuarioActual usuario, EditorTextosDp editor, CancellationToken ct) =>
        {
            await editor.DescartarAsync(Edita(alcance, usuario), revision, ct).ConfigureAwait(false);
            return Results.NoContent();
        }).RequirePermiso(Permisos.DpTextos);
        // formato=carta | insistencia. Con datos inventados.
        g.MapGet("/versiones/{id:guid}/vista-previa.pdf", async (Guid id, string? formato, EditorTextosDp editor, CancellationToken ct) =>
            Results.File(await editor.PdfAsync(id, EsInsistencia(formato), ct).ConfigureAwait(false), "application/pdf")).RequirePermiso(Permisos.DpGenerar);
        g.MapGet("/versiones/{id:guid}/vista-previa-correo", async (Guid id, string? formato, EditorTextosDp editor, CancellationToken ct) =>
            Results.Ok(await editor.CorreoAsync(id, EsInsistencia(formato), ct).ConfigureAwait(false))).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/borrador/aprobar", async (PedidoAprobarTexto p, string? alcance, UsuarioActual usuario, EditorTextosDp editor, CancellationToken ct) =>
        {
            var tenant = Edita(alcance, usuario);
            await editor.AprobarAsync(tenant, p, ct).ConfigureAwait(false);
            return Results.Ok(await editor.EstadoAsync(tenant, ct).ConfigureAwait(false));
        }).RequirePermiso(Permisos.DpTextos);
        // Deja la versión propia y vuelve a la de FLIT.
        g.MapPost("/usar-flit", async (UsuarioActual usuario, EditorTextosDp editor, CancellationToken ct) =>
        {
            var empresa = usuario.EmpresaOperacion();
            await editor.UsarFlitAsync(empresa, ct).ConfigureAwait(false);
            return Results.Ok(await editor.EstadoAsync(empresa, ct).ConfigureAwait(false));
        }).RequirePermiso(Permisos.DpTextos);
        TipoFlotaEndpoints.Map(api);
    }

    private static bool EsFlit(string? alcance, UsuarioActual usuario)
    {
        if (alcance is null or "" or "empresa")
            return false;
        if (alcance != "flit")
            throw new ReglaException("ALCANCE_INVALIDO", "El alcance es «empresa» o «flit».");
        usuario.ExigirSuperAdmin();
        return true;
    }

    /// <summary>De quién es el texto que se cambia: vacío = el de FLIT; si no, siempre el de la empresa de quien edita.</summary>
    private static Guid? Edita(string? alcance, UsuarioActual usuario) => EsFlit(alcance, usuario) ? null : usuario.EmpresaOperacion();

    private static bool EsInsistencia(string? formato) => formato switch
    {
        null or "" or "carta" => false,
        "insistencia" => true,
        _ => throw new ReglaException("FORMATO_INVALIDO", "El formato es «carta» o «insistencia»."),
    };
}

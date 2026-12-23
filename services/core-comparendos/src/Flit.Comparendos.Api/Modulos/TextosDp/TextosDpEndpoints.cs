using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <param name="Variables">Lo que se puede insertar en ese bloque (<c>{{empresa.nombre}}</c>).</param>
/// <param name="TextoFlit">El texto vigente de FLIT, para comparar y para restaurarlo.</param>
public sealed record BloqueTextoDto(string Clave, string Grupo, string Nombre, string? Ayuda, string Texto, string? TextoFlit, IReadOnlyList<string> Variables);

/// <param name="Condicion">Cuándo aplica: lo decide FLIT y no se edita.</param>
public sealed record ArgumentoTextoDto(
    LetraArgumento Letra, bool Activo, string Corto, string Titulo, string Norma, string Condicion, IReadOnlyList<string> Fundamento, string Peticion, IReadOnlyList<string> Pruebas, bool IgualAFlit);

public sealed record VersionTextoResumen(Guid Id, int Numero, string Estado, bool EsDeFlit, string? Nota, DateTimeOffset CreadaEn, DateTimeOffset? AprobadaEn, string? AprobadaPor, DateTimeOffset? RetiradaEn);

public sealed record VersionTextoDto(VersionTextoResumen Version, IReadOnlyList<ArgumentoTextoDto> Argumentos, IReadOnlyList<BloqueTextoDto> Bloques);

/// <param name="Vigente">Con lo que salen hoy las cartas. Vacío = no sale ninguna.</param>
/// <param name="FlitMejoro">La empresa tiene versión propia y FLIT aprobó después una más nueva que la que le sirvió de base.</param>
public sealed record EstadoTextosDto(VersionTextoResumen? Vigente, VersionTextoResumen? Borrador, bool FlitMejoro, IReadOnlyList<VersionTextoResumen> Historial, bool PuedeAprobar);

/// <param name="DesdeId">De qué versión copiar. Vacío = de la vigente.</param>
public sealed record PedidoBorradorTexto(Guid? DesdeId);

public sealed record DatosTexto(ContenidoTextoDp Contenido, string? Nota);

public sealed record PedidoAprobarTexto(string Nota);

/// <summary>
/// DP 2.0 (épica #15231): la versión del texto legal de cada empresa. <c>alcance=flit</c> (solo SuperAdmin) trabaja sobre la de FLIT. El
/// texto aprobado no se edita: se hace un borrador y se aprueba, y desde ese momento todas las cartas salen con él.
/// </summary>
public static class TextosDpEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/textos-dp");
        g.MapGet("", Estado).RequirePermiso(Permisos.DpGenerar);
        g.MapGet("/versiones/{id:guid}", (Guid id) => Pendiente("S2.5")).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/borrador", (PedidoBorradorTexto p, string? alcance) => Pendiente("S2.5")).RequirePermiso(Permisos.DpTextos);
        g.MapPut("/borrador", (DatosTexto p, string? alcance) => Pendiente("S2.5")).RequirePermiso(Permisos.DpTextos);
        g.MapDelete("/borrador", (string? alcance) => Pendiente("S2.5")).RequirePermiso(Permisos.DpTextos);
        // formato=carta | insistencia
        g.MapGet("/versiones/{id:guid}/vista-previa.pdf", (Guid id, string? formato) => Pendiente("S2.5")).RequirePermiso(Permisos.DpGenerar);
        g.MapGet("/versiones/{id:guid}/vista-previa-correo", (Guid id, string? formato) => Pendiente("S2.5")).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/borrador/aprobar", (PedidoAprobarTexto p, string? alcance) => Pendiente("S2.5")).RequirePermiso(Permisos.DpTextos);
        // Deja la versión propia y vuelve a la de FLIT.
        g.MapPost("/usar-flit", () => Pendiente("S2.5")).RequirePermiso(Permisos.DpTextos);
        TipoFlotaEndpoints.Map(api);
    }

    private static async Task<IResult> Estado(Guid? empresa, string? alcance, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var flit = alcance == "flit";
        if (flit)
            usuario.ExigirSuperAdmin();
        var tenant = flit ? null : usuario.EmpresaLectura(empresa);
        var todas = (await db.TextosDpVersion.AsNoTracking().Where(v => v.TenantId == tenant || v.TenantId == null)
            .Select(v => new TextoDpVersion { Id = v.Id, TenantId = v.TenantId, NumeroVersion = v.NumeroVersion, Estado = v.Estado, Nota = v.Nota, BasadaEnId = v.BasadaEnId, CreadoEn = v.CreadoEn, AprobadaEn = v.AprobadaEn, AprobadaPorNombre = v.AprobadaPorNombre, RetiradaEn = v.RetiradaEn })
            .ToListAsync(ct).ConfigureAwait(false)).OrderByDescending(v => v.NumeroVersion).ToList();
        var propias = todas.Where(v => v.TenantId == tenant).ToList();
        var deFlit = todas.FirstOrDefault(v => v.TenantId is null && v.Estado == EstadoTextoDp.Aprobada);
        var propia = propias.FirstOrDefault(v => v.Estado == EstadoTextoDp.Aprobada);
        return Results.Ok(new EstadoTextosDto(
            Resumen(propia ?? deFlit), Resumen(propias.FirstOrDefault(v => v.Estado == EstadoTextoDp.Borrador)),
            propia is { TenantId: not null } && deFlit is not null && propia.BasadaEnId != deFlit.Id,
            [.. propias.Select(v => Resumen(v)!)],
            flit || (!usuario.EsSuperAdmin && usuario.Tiene(Permisos.DpTextos))));
    }

    private static VersionTextoResumen? Resumen(TextoDpVersion? v) => v is null ? null
        : new(v.Id, v.NumeroVersion, v.Estado.ToString(), v.TenantId is null, v.Nota, v.CreadoEn, v.AprobadaEn, v.AprobadaPorNombre, v.RetiradaEn);

    private static IResult Pendiente(string pieza) => throw ReglaException.EnConstruccion(pieza);
}

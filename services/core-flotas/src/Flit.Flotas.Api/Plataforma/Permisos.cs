namespace Flit.Flotas.Api.Plataforma;

/// <summary>
/// Permisos del producto, formato <c>flotas.&lt;modulo&gt;.&lt;accion&gt;</c>. Viajan en el manifiesto que
/// <see cref="RegistroManifiesto"/> registra al arrancar. Dos roles de producto: <c>usuario_flotas</c> (consulta) y
/// <c>admin_flotas</c> (consulta y gestión), como en Kyverum (rol «usuario» y «admin»). <c>admin_flotas</c> lo siembra la plataforma
/// (DDL 222); el manifiesto le pone los permisos.
/// </summary>
public static class Permisos
{
    public const string FlotaVer = "flotas.flota.ver";
    public const string FlotaGestionar = "flotas.flota.gestionar";

    /// <summary>
    /// Módulos del manifiesto (<c>security.modules</c>) con sus permisos y el nombre que ve el administrador de roles. El código de
    /// módulo es global en la plataforma, por eso lleva el prefijo <c>flotas_</c>.
    /// </summary>
    public static IReadOnlyList<(string Codigo, string Nombre, (string Slug, string Nombre)[] Permisos)> Modulos { get; } =
    [
        ("flotas_flota", "Flotas · Flota",
        [
            (FlotaVer, "Ver los vehículos de la flota y sus vencimientos"),
            (FlotaGestionar, "Agregar y quitar vehículos y cargar o corregir vencimientos"),
        ]),
    ];

    private static readonly string[] Consulta = [FlotaVer];

    public static IReadOnlyList<(string Codigo, string Nombre, string[] Permisos)> RolesPorDefecto { get; } =
    [
        ("usuario_flotas", "Usuario de Flotas", Consulta),
        ("admin_flotas", "Administrador de Flotas", [.. Consulta, FlotaGestionar]),
    ];

    /// <summary>Todos los slugs del manifiesto.</summary>
    public static IEnumerable<string> Todos => Modulos.SelectMany(m => m.Permisos).Select(p => p.Slug);
}

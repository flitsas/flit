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
    public const string ActivosVer = "flotas.activos.ver";
    public const string ActivosGestionar = "flotas.activos.gestionar";
    public const string ContratosVer = "flotas.contratos.ver";
    public const string ContratosGestionar = "flotas.contratos.gestionar";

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
        ("flotas_activos", "Flotas · Activos y hoja de vida",
        [
            (ActivosVer, "Ver el riesgo de cada activo, su ficha, siniestros, mantenimientos y odómetro"),
            (ActivosGestionar, "Conciliar el estado del activo y registrar o cargar datos, siniestros, mantenimientos y lecturas"),
        ]),
        ("flotas_contratos", "Flotas · Contratos y recobro",
        [
            (ContratosVer, "Ver los contratos por vehículo, el cumplimiento y el recobro de comparendos"),
            (ContratosGestionar, "Cargar o quitar contratos y cambiar el estado de recobro de los comparendos"),
        ]),
    ];

    private static readonly string[] Consulta = [FlotaVer, ActivosVer, ContratosVer];

    public static IReadOnlyList<(string Codigo, string Nombre, string[] Permisos)> RolesPorDefecto { get; } =
    [
        ("usuario_flotas", "Usuario de Flotas", Consulta),
        ("admin_flotas", "Administrador de Flotas", [.. Consulta, FlotaGestionar, ActivosGestionar, ContratosGestionar]),
    ];

    /// <summary>Todos los slugs del manifiesto.</summary>
    public static IEnumerable<string> Todos => Modulos.SelectMany(m => m.Permisos).Select(p => p.Slug);
}

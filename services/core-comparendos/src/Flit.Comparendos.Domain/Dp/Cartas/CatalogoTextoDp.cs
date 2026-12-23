namespace Flit.Comparendos.Domain.Dp.Cartas;

/// <summary>Un bloque de texto que el abogado puede editar: dónde sale y qué datos puede insertar.</summary>
/// <param name="PorRenglon">Cada renglón del bloque es un punto o un párrafo aparte; el que queda vacío no sale.</param>
public sealed record BloqueCatalogo(string Clave, string Grupo, string Nombre, string? Ayuda, IReadOnlyList<string> Variables, bool PorRenglon = false);

/// <summary>
/// DP 2.0 (épica #15231): los bloques que debe traer toda versión del texto y los datos que se pueden insertar, con la misma escritura de
/// las plantillas: <c>{{variable}}</c> y <c>{{#si variable}}…{{#sino}}…{{/si}}</c>.
/// </summary>
public static class CatalogoTextoDp
{
    public const string Carta = "Carta";
    public const string Insistencia = "Insistencia";
    public const string Correo = "Correo al organismo";

    /// <summary>Los que sirven en cualquier bloque.</summary>
    private static readonly string[] Comunes =
        ["empresa.nombre", "empresa.nit", "organismo.nombre", "carta.radicado", "carta.fecha", "carta.total", "carta.varios", "carta.comparendo", "carta.valor", "carta.datos", "carta.flota"];

    private static readonly string[] Representante = ["representante.nombre", "representante.documento", "representante.cargo"];

    private static readonly string[] Respuesta = ["respuesta.direccion", "respuesta.ciudad", "respuesta.correo"];

    private static readonly string[] DeInsistencia =
        ["insistencia.radicado", "insistencia.fecha", "insistencia.presentada", "insistencia.canal", "insistencia.radicado_organismo", "insistencia.vencio", "insistencia.habiles", "insistencia.sin_fondo",
            "insistencia.total_carta", "insistencia.parcial", "insistencia.silencio", "insistencia.con_anexo"];

    /// <summary>Lo que se puede insertar en los párrafos de un argumento.</summary>
    public static readonly IReadOnlyList<string> VariablesArgumento = [.. Comunes, "argumento.sin_notificar", "argumento.acuerdo_pago", "camaras.corte"];

    public static readonly IReadOnlyList<BloqueCatalogo> Bloques =
    [
        new("carta.referencia", Carta, "Referencia", null, Comunes),
        new("carta.apertura", Carta, "Presentación", "Quién firma y en nombre de quién.", [.. Comunes, .. Representante]),
        new("carta.hechos", Carta, "Hechos", "Un hecho por renglón.", [.. Comunes, "carta.de_camara", "carta.sin_notificar"], PorRenglon: true),
        new("carta.alcance", Carta, "A cuántos aplica cada argumento", "Sale debajo del título de cada argumento.", [.. Comunes, "argumento.letra", "argumento.cuantos"]),
        new("carta.peticion_argumento", Carta, "Petición de cada argumento", "Una por cada argumento de la carta.", [.. Comunes, "argumento.letra", "argumento.peticion"]),
        new("carta.peticiones", Carta, "Peticiones finales", "Una por renglón, después de las de cada argumento.", Comunes, PorRenglon: true),
        new("carta.documentos_intro", Carta, "Documentos que se solicitan", null, Comunes),
        new("carta.documentos", Carta, "Documentos que se piden siempre", "Uno por renglón, antes de los de cada argumento.", Comunes, PorRenglon: true),
        new("carta.anexos", Carta, "Anexos", "Uno por renglón. Los archivos que acompañan la carta se agregan solos.", Comunes, PorRenglon: true),
        new("carta.notificaciones", Carta, "Dónde se recibe la respuesta", null, [.. Comunes, .. Respuesta]),
        new("carta.despedida", Carta, "Despedida", null, Comunes),

        new("insistencia.referencia", Insistencia, "Referencia", null, [.. Comunes, .. DeInsistencia]),
        new("insistencia.apertura", Insistencia, "Presentación", "Quién firma y en nombre de quién.", [.. Comunes, .. DeInsistencia, .. Representante]),
        new("insistencia.hechos", Insistencia, "Hechos", "Un hecho por renglón.", [.. Comunes, .. DeInsistencia], PorRenglon: true),
        new("insistencia.fundamentos", Insistencia, "Fundamentos de derecho", "Un párrafo por renglón.", [.. Comunes, .. DeInsistencia], PorRenglon: true),
        new("insistencia.peticiones", Insistencia, "Peticiones", "Una por renglón.", [.. Comunes, .. DeInsistencia], PorRenglon: true),
        new("insistencia.advertencia", Insistencia, "Si no responden", "Párrafo después de las peticiones.", [.. Comunes, .. DeInsistencia]),
        new("insistencia.anexos", Insistencia, "Anexos", "Uno por renglón. Los demás archivos que acompañan la insistencia se agregan solos.", [.. Comunes, .. DeInsistencia], PorRenglon: true),
        new("insistencia.notificaciones", Insistencia, "Dónde se recibe la respuesta", null, [.. Comunes, .. DeInsistencia, .. Respuesta]),
        new("insistencia.despedida", Insistencia, "Despedida", null, Comunes),

        new("correo.asunto", Correo, "Asunto con la carta", null, Comunes),
        new("correo.cuerpo", Correo, "Texto con la carta", "Un párrafo por renglón. La firma del representante se agrega sola.", [.. Comunes, .. Representante, .. Respuesta], PorRenglon: true),
        new("correo_insistencia.asunto", Correo, "Asunto con la insistencia", null, [.. Comunes, .. DeInsistencia]),
        new("correo_insistencia.cuerpo", Correo, "Texto con la insistencia", "Un párrafo por renglón. La firma del representante se agrega sola.", [.. Comunes, .. DeInsistencia, .. Representante, .. Respuesta], PorRenglon: true),
    ];
}

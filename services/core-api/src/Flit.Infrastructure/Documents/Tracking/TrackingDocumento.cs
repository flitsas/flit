using System.Text.RegularExpressions;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// Feature B (Oleada 1) — documento genérico de la familia «A» del PDF de tracking: membrete, ficha con los datos fijos UNA vez
/// y secciones que son una línea de tiempo (riel + tarjetas) o una tabla compacta. Cada pantalla (LOG QX, Confirmación RUNT,
/// historial por placa…) arma su <see cref="TrackingDocumento"/> en su mapper con el texto YA saneado y enmascarado; el
/// generador solo pinta. El PDF de Trámites/Identidad conserva su propio generador (<see cref="TrackingPdfGenerator"/>).
/// </summary>
/// <param name="Modulo">Línea pequeña sobre el título (p. ej. «LOG QX»).</param>
/// <param name="Titulo">Título del documento.</param>
/// <param name="Referencia">Lo que identifica el documento (radicado, placa…): va en la cabecera y en el pie de cada página.</param>
/// <param name="Ficha">Datos fijos; un dato vacío no se incluye (lo decide el mapper con <see cref="TrackingDocumentoTexto.Campo"/>).</param>
/// <param name="Secciones">Secciones en orden.</param>
internal sealed record TrackingDocumento(
    string Modulo,
    string Titulo,
    string Referencia,
    IReadOnlyList<CampoFicha> Ficha,
    IReadOnlyList<SeccionDocumento> Secciones);

/// <summary>Dato de la ficha; <paramref name="Columnas"/> de 1 a 3 (la ficha tiene tres columnas).</summary>
internal sealed record CampoFicha(string Etiqueta, string Valor, uint Columnas = 1);

/// <summary>Sección del documento. <paramref name="Vacio"/> se imprime si no hay tarjetas ni filas.</summary>
internal abstract record SeccionDocumento(string Titulo, string Vacio, string? Nota);

/// <summary>Línea de tiempo: una tarjeta por movimiento, del más antiguo al más reciente.</summary>
/// <param name="MarcarVigente">La última tarjeta lleva la píldora «Vigente» (como en Trámites).</param>
internal sealed record SeccionLinea(
    string Titulo, IReadOnlyList<TarjetaDocumento> Tarjetas, string Vacio, bool MarcarVigente, string? Nota = null)
    : SeccionDocumento(Titulo, Vacio, Nota);

/// <summary>Tabla compacta (listas que no son línea de tiempo).</summary>
internal sealed record SeccionTabla(
    string Titulo, IReadOnlyList<ColumnaTabla> Columnas, IReadOnlyList<IReadOnlyList<string>> Filas, string Vacio, string? Nota = null)
    : SeccionDocumento(Titulo, Vacio, Nota);

/// <summary>Columna de la tabla con su peso relativo de ancho.</summary>
internal sealed record ColumnaTabla(string Encabezado, float Peso = 1f);

/// <summary>
/// Tarjeta de la línea de tiempo: título azul, una marca opcional a la derecha (p. ej. «Error definitivo») y datos en línea
/// etiqueta/valor. <paramref name="Atenuada"/> pinta la tarjeta con fondo suave (bloques agrupados, como el sondeo de LOG QX).
/// </summary>
internal sealed record TarjetaDocumento(
    string Titulo,
    IReadOnlyList<CampoTarjeta> Campos,
    string? Marca = null,
    bool MarcaDeAlerta = false,
    bool Atenuada = false);

/// <summary>Dato en línea de una tarjeta.</summary>
internal sealed record CampoTarjeta(string Etiqueta, string Valor);

/// <summary>Ayudas comunes de los mappers.</summary>
internal static partial class TrackingDocumentoTexto
{
    public const string Vacio = "—";

    /// <summary>Lo que se imprime cuando HAY un motivo registrado pero no se puede mostrar (no es lo mismo que «sin motivo»).</summary>
    public const string MotivoNoMostrable = "El motivo registrado no se puede mostrar en este documento.";

    /// <summary>Lo que reemplaza a un token interno («FORMULARIO_SOLICITUD.pdf») dentro de un texto libre de un tercero.</summary>
    public const string DatoInterno = "[dato interno]";

    /// <summary>
    /// Texto libre listo para el PDF: primero se enmascaran los datos personales y luego se neutraliza la tecnología con el saneo
    /// de Trámites (<see cref="TrackingPdfSaneo"/>, con límite de palabra). <paramref name="servicio"/> nombra en neutro lo que en el
    /// texto crudo es «el proveedor» (ese saneo lo traduce a «servicio de identidad», que solo vale para identidad). <c>null</c> si
    /// está vacío, si no se pudo revisar a tiempo o si aún lleva un código interno (LISTA BLANCA, REX: el saneo por \b no ve
    /// «subida_s3_fallida» porque «_» es carácter de palabra). Para texto de las reglas o de los procesos propios.
    /// </summary>
    public static string? Libre(string? texto, string servicio) => Sanear(texto, servicio, sustituirCodigos: false);

    /// <summary>
    /// Como <see cref="Libre"/>, para texto libre que escribe un TERCERO (la secretaría, Quipux): un token interno no tumba el
    /// texto entero, se cambia por <see cref="DatoInterno"/> («Falta el archivo FORMULARIO_SOLICITUD.pdf» → «Falta el archivo
    /// [dato interno]»). Las palabras en MAYÚSCULAS («ILEGIBLE», «SOAT») son texto legítimo y se conservan.
    /// </summary>
    public static string? LibreDeTercero(string? texto, string servicio) => Sanear(texto, servicio, sustituirCodigos: true);

    private static string? Sanear(string? texto, string servicio, bool sustituirCodigos)
    {
        if (Presente(texto) is not { } t)
            return null;
        string sinEnlaces;
        try
        {
            // Orden (JULES): primero el enmascarado y las direcciones, DESPUÉS los tokens internos. Al revés, «ana.maria_lopez@x.com»
            // o una URL con «_» quedaban partidos por «[dato interno]» y el enmascarado o el filtro de URL ya no los reconocían.
            var sinPersonales = TrackingPdfPrivacidad.EnTexto(t);
            var sinDirecciones = Host().Replace(Url().Replace(sinPersonales, "el servicio externo"), "el servicio externo");
            sinEnlaces = sustituirCodigos ? CodigoConExtension().Replace(sinDirecciones, DatoInterno) : sinDirecciones;
        }
        catch (RegexMatchTimeoutException)
        {
            // Falla CERRADO, como el enmascarado: un texto que no se pudo revisar a tiempo no se imprime.
            return null;
        }

        var conServicio = ComoServicio(Proveedor(), ComoServicio(Verifik(), sinEnlaces, servicio), servicio);
        var limpio = Presente(TrackingPdfSaneo.Limpio(conServicio));
        return limpio is not null && TieneCodigo(limpio) ? null : limpio;
    }

    /// <summary>
    /// El valor ENTERO tiene forma de código interno de los productores: sin espacios y con «_», o todo en minúsculas
    /// ASCII/dígitos («timeout», «subida_s3_fallida»). Una palabra en MAYÚSCULAS («ILEGIBLE», «SOAT») NO es un código: es texto
    /// legítimo de la secretaría (REX). Un código nunca se imprime crudo: o tiene su texto en una lista blanca, o no se pinta.
    /// </summary>
    public static bool EsCodigo(string valor)
    {
        var v = valor.Trim();
        return v.Length > 0 && !v.Any(char.IsWhiteSpace)
            && (v.Contains('_', StringComparison.Ordinal)
                || v.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.'));
    }

    /// <summary>El texto contiene al menos una palabra con forma de código («algo_con_guion_bajo»).</summary>
    public static bool TieneCodigo(string texto) => CodigoEnTexto().IsMatch(texto);

    /// <summary>Busca el texto de un código en la lista blanca; si no está, <c>null</c> (no se imprime).</summary>
    public static string? DeListaBlanca(IReadOnlyDictionary<string, string> lista, string? codigo) =>
        Presente(codigo) is { } c && lista.TryGetValue(c, out var texto) ? texto : null;

    /// <summary>Reemplaza por el servicio neutro; mayúscula inicial solo si la palabra abría una oración.</summary>
    private static string ComoServicio(Regex regex, string texto, string servicio) =>
        regex.Replace(texto, m =>
            char.IsUpper(m.Value[0]) && EmpiezaOracion(texto, m.Index) ? char.ToUpperInvariant(servicio[0]) + servicio[1..] : servicio);

    private static bool EmpiezaOracion(string texto, int indice)
    {
        for (var i = indice - 1; i >= 0; i--)
        {
            if (char.IsWhiteSpace(texto[i]))
                continue;
            return texto[i] is '.' or '!' or '?' or ':' or ';' or '—' or '-';
        }

        return true;
    }

    // «el proveedor», «los proveedores»: el artículo se conserva y solo cambia el sustantivo (singular y plural por igual).
    [GeneratedRegex(@"\bproveedor(es)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Proveedor();

    [GeneratedRegex(@"\b[A-Za-z0-9]+(?:_[A-Za-z0-9]+)+\b")]
    private static partial Regex CodigoEnTexto();

    // El token interno con su extensión de archivo, si la trae («FORMULARIO_SOLICITUD.pdf»).
    [GeneratedRegex(@"\b[A-Za-z0-9]+(?:_[A-Za-z0-9]+)+(?:\.[A-Za-z0-9]{1,5}\b)?", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex CodigoConExtension();

    // Marca del otro servicio de consulta (el saneo de Trámites solo conoce a Kyverum; no se toca para no cambiar ese PDF).
    [GeneratedRegex(@"\bverifik\b", RegexOptions.IgnoreCase)]
    private static partial Regex Verifik();

    // «https://api.x.co/v2/...»: una dirección de un servicio no se imprime.
    [GeneratedRegex(@"\b(?:https?|wss?)://[^\s)\]»""']+", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex Url();

    // «api.verifik.co:443» o «10.0.0.12:5432»: host con puerto.
    [GeneratedRegex(@"\b[\w-]+(?:\.[\w-]+)+:\d{2,5}\b", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex Host();

    /// <summary>Un dato sin valor (vacío o «—») no se pinta: devuelve <c>null</c>.</summary>
    public static string? Presente(string? v) =>
        string.IsNullOrWhiteSpace(v) || v.Trim() == Vacio ? null : v.Trim();

    /// <summary>Agrega el dato a la ficha solo si tiene valor.</summary>
    public static void Campo(List<CampoFicha> ficha, string etiqueta, string? valor, uint columnas = 1)
    {
        if (Presente(valor) is { } v)
            ficha.Add(new CampoFicha(etiqueta, v, columnas));
    }

    /// <summary>Agrega el dato a la tarjeta solo si tiene valor.</summary>
    public static void Campo(List<CampoTarjeta> campos, string etiqueta, string? valor)
    {
        if (Presente(valor) is { } v)
            campos.Add(new CampoTarjeta(etiqueta, v));
    }

    /// <summary>Etiquetas de estado del trámite de la pantalla (<c>frontend/lib/tramites/estados.ts</c>, <c>ESTADO_LABELS</c>).</summary>
    private static readonly Dictionary<string, string> EstadosTramite = new(StringComparer.Ordinal)
    {
        ["borrador"] = "Borrador",
        ["anulado"] = "Anulado",
        ["preparado"] = "Preparado",
        ["preasignacion"] = "Preasignación",
        ["asignado"] = "Asignado",
        ["entregado"] = "Entregado",
        ["aprobado"] = "Aprobado",
        ["rechazado"] = "Rechazado",
        ["revocado"] = "Revocado",
        ["subsanacion"] = "En subsanación",
    };

    /// <summary>
    /// Etiqueta del estado (lista blanca de <c>estadoLabel</c>). Un estado desconocido es un código interno: NO se imprime
    /// (la pantalla lo humaniza, pero el PDF no imprime códigos que no estén en la lista).
    /// </summary>
    public static string? EstadoTramite(string? estado) => DeListaBlanca(EstadosTramite, estado);

    /// <summary>Entero con punto de miles («1.065»): el runtime corre en modo globalization-invariant, sin cultura es-CO.</summary>
    public static string Miles(long n)
    {
        var s = Math.Abs(n).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var partes = new List<string>();
        for (var i = s.Length; i > 0; i -= 3)
            partes.Insert(0, s[Math.Max(0, i - 3)..i]);
        return (n < 0 ? "-" : "") + string.Join('.', partes);
    }
}

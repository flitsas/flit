using System.Text.RegularExpressions;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>
/// Feature B (Oleada 3) — documento genérico de la familia «A» (membrete, ficha y secciones de línea de tiempo o tabla) para los PDF
/// de Comparendos que no son el seguimiento del comparendo: un mensaje (correo) y un documento OCR. Portado de core-api
/// (<c>Flit.Infrastructure/Documents/Tracking/TrackingDocumento.cs</c>, Feature B Oleada 1) sin referenciar ese servicio. El texto
/// llega YA saneado y enmascarado desde el mapper de cada pantalla; el generador solo pinta. El PDF de seguimiento (HU 1) conserva su
/// propio generador.
/// <para>Portado de core-comparendos (<c>Infraestructura/Pdf/Documento/DocumentoPdf.cs</c>, Feature B) a core-diagnostico (vía core-ict, Feature B Oleada 5) sin referenciar esos servicios: si se corrige aquí, revisar también allá.</para>
/// </summary>
/// <param name="Modulo">Línea pequeña sobre el título (p. ej. «Gestión de comparendos»).</param>
/// <param name="Titulo">Título del documento.</param>
/// <param name="Referencia">Lo que identifica el documento: va en la cabecera y en el pie de cada página.</param>
/// <param name="Ficha">Datos fijos; un dato vacío no se incluye.</param>
/// <param name="Secciones">Secciones en orden.</param>
internal sealed record DocumentoPdf(
    string Modulo,
    string Titulo,
    string Referencia,
    IReadOnlyList<CampoFicha> Ficha,
    IReadOnlyList<SeccionPdf> Secciones);

/// <summary>Dato de la ficha; <paramref name="Columnas"/> de 1 a 3 (la ficha tiene tres columnas).</summary>
internal sealed record CampoFicha(string Etiqueta, string Valor, uint Columnas = 1);

/// <summary>Sección del documento. <paramref name="Vacio"/> se imprime si no tiene tarjetas ni filas.</summary>
internal abstract record SeccionPdf(string Titulo, string Vacio, string? Nota);

/// <summary>Línea de tiempo: una tarjeta por movimiento, del más antiguo al más reciente.</summary>
internal sealed record SeccionLinea(string Titulo, IReadOnlyList<TarjetaPdf> Tarjetas, string Vacio, string? Nota = null)
    : SeccionPdf(Titulo, Vacio, Nota);

/// <summary>Tabla compacta.</summary>
internal sealed record SeccionTabla(
    string Titulo, IReadOnlyList<ColumnaTabla> Columnas, IReadOnlyList<IReadOnlyList<string>> Filas, string Vacio, string? Nota = null)
    : SeccionPdf(Titulo, Vacio, Nota);

/// <summary>Columna de la tabla con su peso relativo de ancho.</summary>
internal sealed record ColumnaTabla(string Encabezado, float Peso = 1f);

/// <summary>Tarjeta de la línea de tiempo: título azul, marca opcional a la derecha y datos en línea etiqueta/valor.</summary>
/// <param name="Color">Color del punto del riel (los de <c>EtiquetasSeguimiento.ColorDeActor</c>).</param>
internal sealed record TarjetaPdf(
    string Titulo,
    IReadOnlyList<CampoTarjeta> Campos,
    string? Marca = null,
    bool MarcaDeAlerta = false,
    string Color = "#557eff");

/// <summary>Dato en línea de una tarjeta.</summary>
internal sealed record CampoTarjeta(string Etiqueta, string Valor);

/// <summary>Ayudas comunes de los mappers.</summary>
internal static partial class DocumentoPdfTexto
{
    public const string Vacio = "—";

    /// <summary>Lo que se imprime cuando HAY un motivo pero no se puede mostrar (no es lo mismo que «sin motivo»).</summary>
    public const string MotivoNoMostrable = "El motivo registrado no se puede mostrar en este documento.";

    /// <summary>Un dato sin valor (vacío o «—») no se pinta.</summary>
    public static string? Presente(string? v) => string.IsNullOrWhiteSpace(v) || v.Trim() == Vacio ? null : v.Trim();

    public static void Campo(List<CampoFicha> ficha, string etiqueta, string? valor, uint columnas = 1)
    {
        if (Presente(valor) is { } v)
            ficha.Add(new CampoFicha(etiqueta, v, columnas));
    }

    public static void Campo(List<CampoTarjeta> campos, string etiqueta, string? valor)
    {
        if (Presente(valor) is { } v)
            campos.Add(new CampoTarjeta(etiqueta, v));
    }

    /// <summary>
    /// Oculta los números que parecen un documento aunque no lleven palabra clave (REX): seis o más cifras seguidas, o grupos de
    /// miles con punto o espacio («1.023.456.789», «1 023 456»), con el dígito de verificación de un NIT si lo trae
    /// («900.123.456-7»). Queda «****1234». Si la revisión tarda demasiado: <c>null</c> (falla cerrado, el texto no se imprime).
    /// </summary>
    public static string? SinCifrasLargas(string? texto)
    {
        if (Presente(texto) is not { } t)
            return null;
        try
        {
            return CifrasLargas().Replace(t, m => Privacidad.Documento(new string(m.Value.Where(char.IsDigit).ToArray())));
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"\d{1,3}(?:[.\s]\d{3}){2,}(?:-\d)?|\d{6,}(?:-\d)?", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex CifrasLargas();

    /// <summary>
    /// Texto libre que escribe una persona (motivo, nota, observación, descripción, texto de un alertamiento): correos y documentos
    /// enmascarados y sin jerga técnica (regla del contrato, REX). Nunca sobre nombres de personas ni placas.
    /// </summary>
    public static string? Libre(string? texto) =>
        Presente(texto) is { } t ? Presente(PdfSaneo.Limpio(Privacidad.EnTexto(t))) : null;

    /// <summary>Busca en una lista blanca; si no está, <c>null</c> (no se imprime un código crudo).</summary>
    public static string? DeListaBlanca(IReadOnlyDictionary<string, string> lista, string? codigo) =>
        Presente(codigo) is { } c && lista.TryGetValue(c, out var t) ? t : null;
}

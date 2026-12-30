namespace Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;

/// <summary>Un escrito formal ya redactado (carta o insistencia): el texto definitivo, en el orden en que sale. No sabe de dónde vino.</summary>
/// <param name="Antetitulo">Línea pequeña sobre el título.</param>
/// <param name="Datos">El recuadro de arriba: etiqueta y valor. Lo que viene vacío no sale.</param>
/// <param name="Cierre">La última sección: viaja entera con la despedida y la firma, para que la firma no quede sola en otra hoja.</param>
/// <param name="Pie">Qué documento es, para el pie de cada hoja.</param>
public sealed record DocumentoLegal(
    string Titulo,
    string Antetitulo,
    IReadOnlyList<(string Etiqueta, string Valor)> Datos,
    string LugarYFecha,
    string Destinatario,
    IReadOnlyList<string> DatosDestinatario,
    string Referencia,
    string Apertura,
    IReadOnlyList<SeccionLegal> Secciones,
    SeccionLegal Cierre,
    FirmaLegal Firma,
    AnexoLegal? Anexo,
    string EmpresaNombre,
    string EmpresaNit,
    string Pie,
    bool VistaPrevia);

public sealed record SeccionLegal(string Titulo, IReadOnlyList<ParteLegal> Partes);

public abstract record ParteLegal;

public sealed record ParrafoLegal(string Texto) : ParteLegal;

/// <summary>Puntos numerados desde 1.</summary>
public sealed record PuntosLegal(IReadOnlyList<string> Puntos) : ParteLegal;

/// <param name="Norma">Línea pequeña debajo del título.</param>
public sealed record ArgumentoLegal(string Titulo, string Norma, IReadOnlyList<string> Parrafos) : ParteLegal;

/// <param name="Lineas">Quién firma, su cargo, la empresa y su NIT. La primera sale destacada.</param>
/// <param name="Imagen">Vacía o ilegible: queda el espacio para firmar a mano.</param>
public sealed record FirmaLegal(string Despedida, IReadOnlyList<string> Lineas, byte[]? Imagen);

/// <summary>La tabla de comparendos, en hoja aparte.</summary>
public sealed record AnexoLegal(string Antetitulo, string Titulo, IReadOnlyList<string> Notas, IReadOnlyList<ColumnaLegal> Columnas, IReadOnlyList<IReadOnlyList<string>> Filas, string? Total);

public sealed record ColumnaLegal(string Titulo, float Peso, bool Derecha = false);

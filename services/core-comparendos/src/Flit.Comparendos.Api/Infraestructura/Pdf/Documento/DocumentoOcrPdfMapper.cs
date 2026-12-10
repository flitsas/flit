using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using Flit.Comparendos.Api.Persistence.Modelo;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Documento;

/// <summary>
/// Feature B (Oleada 3) — PDF de un documento OCR (pantalla «Documento» de OCR): ficha, campos leídos y la línea de tiempo de
/// lecturas y correcciones. TODO por LISTA BLANCA: estado, tipo de fallo, resultado de cada lectura y etiqueta de cada campo; un campo
/// que no está en la lista no se imprime. Datos personales: el número de documento del infractor enmascarado («****1234»), la
/// dirección nunca; las mismas reglas valen para el antes/después de cada corrección (por la clave del campo EDITADO). NUNCA el
/// proveedor/modelo, la versión del prompt, la respuesta del modelo ni el mensaje de error crudo (tampoco para Super Admin: el de un
/// reproceso trae el correo de quien lo pidió).
/// </summary>
public static partial class DocumentoOcrPdfMapper
{
    public const string Titulo = "Documento escaneado";
    private const string ColorSistema = "#546b7d";
    private const string ColorUsuario = "#557eff";

    internal static readonly IReadOnlyDictionary<string, string> Estado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Pendiente"] = "Pendiente",
        ["EnProcesamiento"] = "En procesamiento",
        ["Completo"] = "Completo",
        ["Incompleto"] = "Incompleto",
        ["Fallido"] = "Fallido",
        ["Duplicado"] = "Duplicado",
        ["Registrado"] = "Registrado",
        ["Asociado"] = "Asociado",
        ["PorAsociar"] = "Asociando",
        ["Descartado"] = "Descartado",
    };

    /// <summary>Como <c>TIPO_FALLO</c> de la pantalla (ya en texto neutro).</summary>
    internal static readonly IReadOnlyDictionary<string, string> TipoFallo = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Timeout"] = "La lectura tardó demasiado",
        ["Http5xx"] = "La lectura falló por un problema temporal",
        ["RateLimit"] = "La lectura está ocupada en este momento",
        ["Red"] = "La lectura falló por un problema de conexión",
        ["Ilegible"] = "Ilegible: no se pudieron leer los datos",
        ["ArchivoInvalido"] = "El archivo no se pudo leer",
    };

    /// <summary>Como <c>ETIQUETA_CAMPO</c> de la pantalla; en el orden de <c>CamposOcr.Todos</c>.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Campo = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["numero_comparendo"] = "Número de comparendo",
        ["tipo_documento_infractor"] = "Tipo de documento del infractor",
        ["numero_documento_infractor"] = "Número de documento del infractor",
        ["nombre_infractor"] = "Nombre del infractor",
        ["codigo_infraccion"] = "Código de infracción",
        ["fecha_infraccion"] = "Fecha de la infracción",
        ["placa"] = "Placa",
        ["secretaria"] = "Secretaría / organismo",
        ["valor"] = "Valor",
        ["descripcion_infraccion"] = "Descripción de la infracción",
        ["fecha_notificacion"] = "Fecha de notificación",
        ["hora_infraccion"] = "Hora de la infracción",
        ["codigo_organismo"] = "Código del organismo",
        ["es_fotomulta"] = "¿Es fotomulta?",
        ["direccion"] = "Dirección",
        ["tipo_vehiculo"] = "Tipo de vehículo",
    };

    private static readonly Dictionary<string, string> TipoDocumento = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CC"] = "CC", ["CE"] = "CE", ["NIT"] = "NIT (Persona jurídica)", ["TI"] = "TI", ["PA"] = "PA", ["CD"] = "CD", ["RC"] = "RC", ["CV"] = "CV",
    };

    public static string NombreArchivo(Guid id) => $"documento-ocr-{id.ToString("N")[..8]}";

    public static DocumentoPdf Mapear(
        DocumentoOcr d,
        string? paquete,
        string? numeroComparendo,
        IReadOnlyList<DocumentoOcrCampo> campos,
        IReadOnlyList<DocumentoOcrEdicion> ediciones,
        IReadOnlyList<DocumentoOcrIntento> intentos,
        int maximoReprocesos)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(campos);
        ArgumentNullException.ThrowIfNull(ediciones);
        ArgumentNullException.ThrowIfNull(intentos);
        var numero = DocumentoPdfTexto.Presente(d.NumeroComparendoExtraido) ?? "Documento sin número";
        var ficha = new List<CampoFicha> { new("Documento", numero) };
        DocumentoPdfTexto.Campo(ficha, "Estado", DocumentoPdfTexto.DeListaBlanca(Estado, d.Estado.ToString()));
        DocumentoPdfTexto.Campo(ficha, "Comparendo asociado", numeroComparendo);
        DocumentoPdfTexto.Campo(ficha, "Archivo", TextoLibre(d.NombreArchivo), 2);
        DocumentoPdfTexto.Campo(ficha, "Paquete", TextoLibre(paquete));
        DocumentoPdfTexto.Campo(ficha, "Procesado", d.ProcesadoEn is { } p ? FechaColombia.FechaHora(p) : "En cola");
        DocumentoPdfTexto.Campo(ficha, "Revisado", d.RevisadoEn is { } r ? FechaColombia.FechaHora(r) : null);
        if (d.Reprocesos > 0)
            ficha.Add(new CampoFicha("Reprocesos", $"{d.Reprocesos.ToString(CultureInfo.InvariantCulture)} de {maximoReprocesos.ToString(CultureInfo.InvariantCulture)}"));
        if (d.Estado == Flit.Comparendos.Domain.Modelo.EstadoDocumentoOcr.Fallido)
            DocumentoPdfTexto.Campo(ficha, "Fallo", DocumentoPdfTexto.DeListaBlanca(TipoFallo, d.TipoFallo?.ToString()) ?? "El documento falló", 3);
        if (DocumentoPdfTexto.Presente(d.MotivoDescarte) is not null)
            ficha.Add(new CampoFicha("Motivo del descarte", TextoLibre(d.MotivoDescarte) ?? DocumentoPdfTexto.MotivoNoMostrable, 3));

        var filas = campos
            .Where(c => Campo.ContainsKey(c.NombreCampo))
            .OrderBy(c => Orden(c.NombreCampo))
            .Select(c => (IReadOnlyList<string>)[Campo[c.NombreCampo], Valor(c.NombreCampo, c.ValorFinal) ?? DocumentoPdfTexto.Vacio, Nota(c)])
            .ToList();

        return new DocumentoPdf("Gestión de comparendos · OCR", Titulo, numero, ficha,
        [
            new SeccionTabla("Datos leídos", [new ColumnaTabla("Campo", 1.4f), new ColumnaTabla("Valor", 2.2f), new ColumnaTabla("Nota", 0.9f)],
                filas, "Este documento todavía no tiene datos leídos."),
            new SeccionLinea("Historial", Linea(intentos, ediciones), "Todavía no se ha procesado ni corregido."),
        ]);
    }

    private static int Orden(string campo)
    {
        var i = 0;
        foreach (var k in Campo.Keys)
        {
            if (k == campo)
                return i;
            i++;
        }

        return 99;
    }

    private static string Nota(DocumentoOcrCampo c) => c.ValorCorregido is not null ? "Corregido" : c.EsNull ? "No leído" : "";

    /// <summary>
    /// Valor imprimible de un campo leído o editado, por la clave del campo: documento del infractor «****1234», dirección nunca,
    /// fotomulta y tipo de documento con su etiqueta; el resto, saneado y con los datos personales enmascarados.
    /// </summary>
    internal static string? Valor(string campo, string? valor)
    {
        if (DocumentoPdfTexto.Presente(valor) is not { } v)
            return null;
        return campo switch
        {
            "numero_documento_infractor" => Privacidad.Documento(new string(v.Where(char.IsLetterOrDigit).ToArray())),
            "direccion" => "No se muestra",
            "es_fotomulta" => v.Trim().ToLowerInvariant() switch
            {
                "true" or "si" or "sí" or "1" => "Sí, fotomulta",
                "false" or "no" or "0" => "No, comparendo físico",
                _ => "No se sabe",
            },
            "tipo_documento_infractor" => TipoDocumento.TryGetValue(v.Trim(), out var t) ? t : "No reconocido",
            // MENOR 8o: las fechas leídas en dd/mm/aaaa (si no son una fecha ISO, como vienen y saneadas).
            "fecha_infraccion" or "fecha_notificacion" => Fecha(v),
            // MENOR 8q: nombres, placa y secretaría NO pasan por el saneo de jerga (el contrato lo prohíbe en nombres y placas); el nombre sí
            // con las cifras largas ocultas, por si el OCR pegó un documento.
            "nombre_infractor" => DocumentoPdfTexto.SinCifrasLargas(v),
            "placa" or "secretaria" => DocumentoPdfTexto.Presente(v),
            "numero_comparendo" or "codigo_infraccion" or "hora_infraccion" or "codigo_organismo" or "valor" or "tipo_vehiculo"
                => DocumentoPdfTexto.Presente(SeguimientoSaneo.Limpio(v)),
            _ => TextoLibre(v),
        };
    }

    /// <summary>«2026-10-02» (o con hora, ISO) → «02/10/2026»; otro formato, como viene y saneado.</summary>
    internal static string? Fecha(string v)
    {
        var t = v.Trim();
        if (t.Length >= 10 && DateOnly.TryParseExact(t[..10], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var dia))
            return dia.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        return DocumentoPdfTexto.Presente(SeguimientoSaneo.Limpio(t));
    }

    /// <summary>Texto libre (nombre de archivo, paquete, descripción, motivo): datos personales enmascarados, cifras largas ocultas y sin jerga.</summary>
    internal static string? TextoLibre(string? texto)
    {
        if (DocumentoPdfTexto.Presente(texto) is not { } t)
            return null;
        return DocumentoPdfTexto.SinCifrasLargas(Privacidad.EnTexto(t)) is { } sinCifras
            ? DocumentoPdfTexto.Presente(SeguimientoSaneo.Limpio(sinCifras))
            : null;
    }

    internal static IReadOnlyList<TarjetaPdf> Linea(IReadOnlyList<DocumentoOcrIntento> intentos, IReadOnlyList<DocumentoOcrEdicion> ediciones)
    {
        var lista = new List<(DateTimeOffset Cuando, int Orden, TarjetaPdf Tarjeta)>();
        foreach (var i in intentos)
        {
            var campos = new List<CampoTarjeta> { new("Fecha y hora", FechaColombia.FechaHora(i.IntentadoEn)) };
            TarjetaPdf tarjeta;
            switch (i.Resultado)
            {
                case "EXITO":
                    tarjeta = new TarjetaPdf($"Lectura {i.Numero.ToString(CultureInfo.InvariantCulture)}", campos, "Éxito", false, ColorSistema);
                    break;
                case "REPROCESO":
                    tarjeta = new TarjetaPdf("Reproceso pedido", campos, null, false, ColorUsuario);
                    break;
                default:
                    DocumentoPdfTexto.Campo(campos, "Detalle", DocumentoPdfTexto.DeListaBlanca(TipoFallo, i.TipoError?.ToString()) ?? "La lectura falló");
                    DocumentoPdfTexto.Campo(campos, "Siguiente intento", i.ProximoReintentoEn is { } s ? FechaColombia.FechaHora(s) : null);
                    tarjeta = new TarjetaPdf($"Lectura {i.Numero.ToString(CultureInfo.InvariantCulture)}", campos, "Error", true, ColorSistema);
                    break;
            }

            lista.Add((i.IntentadoEn, 0, tarjeta));
        }

        foreach (var e in ediciones)
        {
            var campos = new List<CampoTarjeta> { new("Fecha y hora", FechaColombia.FechaHora(e.EditadoEn)) };
            DocumentoPdfTexto.Campo(campos, "Quién", Persona(e.UsuarioNombre));
            campos.Add(new CampoTarjeta("Antes", Valor(e.Campo, e.ValorAnterior) ?? DocumentoPdfTexto.Vacio));
            campos.Add(new CampoTarjeta("Ahora", Valor(e.Campo, e.ValorNuevo) ?? DocumentoPdfTexto.Vacio));
            if (DocumentoPdfTexto.Presente(e.Motivo) is not null)
                campos.Add(new CampoTarjeta("Motivo", TextoLibre(e.Motivo) ?? DocumentoPdfTexto.MotivoNoMostrable));
            var titulo = DocumentoPdfTexto.DeListaBlanca(Campo, e.Campo) is { } c ? $"Corrección: {c}" : "Corrección de un campo";
            lista.Add((e.EditadoEn, 1, new TarjetaPdf(titulo, campos, Color: ColorUsuario)));
        }

        return lista.OrderBy(x => x.Cuando).ThenBy(x => x.Orden).Select(x => x.Tarjeta).ToList();
    }

    /// <summary>Quién corrigió: se guarda el correo del usuario; va enmascarado. Un nombre se imprime tal cual.</summary>
    internal static string? Persona(string? nombre) =>
        DocumentoPdfTexto.Presente(nombre) is { } n ? (n.Contains('@', StringComparison.Ordinal) ? Privacidad.Correo(n) : n) : "Usuario";
}

using System.Globalization;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Documento;

/// <summary>
/// Feature B (Oleada 3) — PDF de un mensaje (correo) de la pantalla «Mensajes»: ficha del correo y línea de tiempo del envío
/// (registro, cada intento, apertura). TODO por LISTA BLANCA: tipo, estado, cuenta de salida y el resultado de cada intento se
/// traducen con diccionario; NUNCA el cuerpo HTML, el id de entrega, el motivo de fallo crudo, el mensaje crudo de un intento, la
/// dirección del remitente, la plantilla ni identificadores. Destinatarios con el correo enmascarado («ab***@dominio»).
/// </summary>
public static class MensajePdfMapper
{
    public const string Titulo = "Mensaje";
    public const string AvisoApertura = "Dato informativo: no constituye prueba de notificación.";
    private const string ColorSistema = "#546b7d";
    private const string ColorApertura = "#00dbd5";

    /// <summary>Como <c>TIPO_COMUNICACION</c> de la pantalla, más el resumen del envío automático de DP.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Tipo = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Aviso1"] = "Aviso 1 al conductor",
        ["Aviso2"] = "Aviso 2 al conductor",
        ["Aviso3"] = "Aviso 3 al conductor",
        ["Aviso4"] = "Aviso 4 (cambio de contraventor)",
        ["Evidencia"] = "Documento del comparendo al conductor",
        ["DpOt"] = "Derecho de petición al OT",
        ["InsistenciaDpOt"] = "Insistencia al OT",
        ["CambioContraventorOt"] = "Cambio de contraventor al OT",
        ["AlertaFalloIntegracion"] = "Alerta de integración",
        ["AlertaFalloOcr"] = "Alerta de OCR",
        ["AlertaSinRepresentante"] = "Alerta sin representante legal",
        ["ReporteSemanal"] = "Reporte semanal",
        ["ReporteMensual"] = "Reporte mensual",
        ["ConsultaProgramada"] = "Consulta programada",
        ["InformeProgramado"] = "Informe gerencial programado",
        ["SeguimientoDiario"] = "Seguimiento diario",
        ["ExportacionLista"] = "Exportación lista",
        ["ResumenEnvioAutomaticoDp"] = "Resumen del envío automático de DP",
    };

    internal static readonly IReadOnlyDictionary<string, string> Estado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Pendiente"] = "Pendiente",
        ["Enviado"] = "Enviado",
        ["Entregado"] = "Entregado",
        ["Abierto"] = "Abierto",
        ["Rebotado"] = "Rebotado",
        ["Fallido"] = "Fallido",
    };

    internal static readonly IReadOnlyDictionary<string, string> Cuenta = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["FlitSmtp"] = "Cuenta de FLIT",
        ["EmpresaApi"] = "Cuenta de la empresa",
    };

    /// <summary>Resultado de un intento (códigos de <c>EnvioCorreo</c>), en texto neutro: sin nombrar la tecnología.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Resultado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ENVIADO"] = "Enviado",
        ["AUTENTICACION_FALLIDA"] = "La cuenta de salida no aceptó el envío",
        ["DESTINATARIO_RECHAZADO"] = "La dirección del destinatario no existe o no acepta correos",
        ["CONTENIDO_RECHAZADO"] = "El correo de destino rechazó el contenido",
        ["LIMITE_ALCANZADO"] = "Se alcanzó el límite de envíos de la cuenta",
        ["PROVEEDOR_NO_DISPONIBLE"] = "El servicio de envío no estaba disponible",
        ["TIEMPO_AGOTADO"] = "El envío tardó demasiado y no se completó",
        ["CONFIGURACION_INCOMPLETA"] = "La cuenta de salida no tiene la configuración completa",
        ["YA_NO_APLICA"] = "No salió: lo que decía ya no era cierto o se envió otra",
    };

    public static string NombreArchivo(Guid id) => $"mensaje-{id.ToString("N")[..8]}";

    /// <param name="intentos">Los intentos de envío, en el orden de la pantalla (por fecha).</param>
    /// <param name="numeroComparendo">Número del comparendo asociado (buscado con el filtro de empresa del mensaje), o null.</param>
    public static DocumentoPdf Mapear(ComunicacionSaliente c, IReadOnlyList<ComunicacionIntento> intentos, int adjuntos, string? numeroComparendo)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(intentos);
        var ficha = new List<CampoFicha>();
        DocumentoPdfTexto.Campo(ficha, "Tipo", DocumentoPdfTexto.DeListaBlanca(Tipo, c.Tipo.ToString()), 2);
        DocumentoPdfTexto.Campo(ficha, "Estado", DocumentoPdfTexto.DeListaBlanca(Estado, c.Estado.ToString()));
        DocumentoPdfTexto.Campo(ficha, "Asunto", Asunto(c.Asunto), 3);
        DocumentoPdfTexto.Campo(ficha, "Cuenta de salida", DocumentoPdfTexto.DeListaBlanca(Cuenta, c.CanalCorreo?.ToString()));
        DocumentoPdfTexto.Campo(ficha, "Remitente", c.RemitenteNombre, 2);
        var (para, cc, cco) = Destinatarios(c.Destinatarios);
        DocumentoPdfTexto.Campo(ficha, "Para", para, 3);
        DocumentoPdfTexto.Campo(ficha, "CC", cc, 3);
        DocumentoPdfTexto.Campo(ficha, "CCO", cco, 3);
        DocumentoPdfTexto.Campo(ficha, "Comparendo", numeroComparendo);
        DocumentoPdfTexto.Campo(ficha, "Registrado", FechaColombia.FechaHora(c.CreadoEn));
        DocumentoPdfTexto.Campo(ficha, "Enviado", c.EnviadoEn is { } e ? FechaColombia.FechaHora(e) : null);
        DocumentoPdfTexto.Campo(ficha, "Apertura", Apertura(c.AbiertoEn, c.Aperturas), 2);
        DocumentoPdfTexto.Campo(ficha, "Adjuntos", adjuntos switch { 0 => null, 1 => "1 adjunto", _ => $"{adjuntos.ToString(CultureInfo.InvariantCulture)} adjuntos" });
        DocumentoPdfTexto.Campo(ficha, "Motivo", Motivo(c, intentos), 3);
        if (c.Desviado)
            ficha.Add(new CampoFicha("Aviso", "En este ambiente los correos se desvían a una dirección de pruebas: los destinatarios reales no lo recibieron.", 3));

        var nota = c.ProximoIntentoEn is { } p ? $"Próximo intento: {FechaColombia.FechaHora(p)}." : null;
        return new DocumentoPdf("Gestión de comparendos", Titulo, Referencia(c), ficha,
            [new SeccionLinea("Historial del envío", Linea(c, intentos), "Todavía no se ha intentado enviar.", nota)]);
    }

    private static string Referencia(ComunicacionSaliente c) =>
        DocumentoPdfTexto.DeListaBlanca(Tipo, c.Tipo.ToString()) is { } t ? $"{t} · {FechaColombia.FechaHora(c.CreadoEn)}" : $"Mensaje · {FechaColombia.FechaHora(c.CreadoEn)}";

    /// <summary>El asunto lo arma una plantilla con datos del comparendo: se enmascaran datos personales y se neutraliza la jerga.</summary>
    internal static string? Asunto(string? asunto) =>
        DocumentoPdfTexto.Presente(asunto) is { } a ? DocumentoPdfTexto.Presente(SeguimientoSaneo.Limpio(Privacidad.EnTexto(a))) : null;

    /// <summary>«posiblemente abierto el …, N veces» + el aviso legal; sin apertura: «Sin registro» + el aviso.</summary>
    internal static string Apertura(DateTimeOffset? abiertoEn, int aperturas) => abiertoEn is { } a
        ? $"Posiblemente abierto el {FechaColombia.FechaHora(a)} ({aperturas.ToString(CultureInfo.InvariantCulture)} {(aperturas == 1 ? "vez" : "veces")}). {AvisoApertura}"
        : $"Sin registro. {AvisoApertura}";

    /// <summary>
    /// Por qué falló, SIN el texto crudo: rebote con el texto de la pantalla; fallido con el resultado del último intento por lista
    /// blanca; si el resultado no está en la lista, el motivo existe pero no se muestra.
    /// </summary>
    internal static string? Motivo(ComunicacionSaliente c, IReadOnlyList<ComunicacionIntento> intentos)
    {
        if (c.Estado == EstadoComunicacion.Rebotado)
            return "Rebotó: la dirección no existe. Hay que corregir el correo del destinatario en vez de reintentar.";
        if (c.Estado != EstadoComunicacion.Fallido)
            return null;
        var codigo = DocumentoPdfTexto.Presente(c.ResultadoPlataforma) ?? (intentos.Count > 0 ? intentos[^1].ResultadoPlataforma : null);
        return DocumentoPdfTexto.DeListaBlanca(Resultado, codigo) ?? DocumentoPdfTexto.MotivoNoMostrable;
    }

    internal static IReadOnlyList<TarjetaPdf> Linea(ComunicacionSaliente c, IReadOnlyList<ComunicacionIntento> intentos)
    {
        var lista = new List<(DateTimeOffset Cuando, int Orden, TarjetaPdf Tarjeta)>
        {
            (c.CreadoEn, 0, new TarjetaPdf("Correo registrado", [new CampoTarjeta("Fecha y hora", FechaColombia.FechaHora(c.CreadoEn))], Color: ColorSistema)),
        };
        // Al reenviarlo a mano la cuenta guardada vuelve a empezar en 1: aquí van numerados de corrido, como en la pantalla.
        foreach (var (n, i) in intentos.Index())
        {
            var exito = string.Equals(i.ResultadoPlataforma, "ENVIADO", StringComparison.Ordinal);
            var resultado = DocumentoPdfTexto.Presente(i.ResultadoPlataforma) is null
                ? "Sin respuesta registrada"
                : DocumentoPdfTexto.DeListaBlanca(Resultado, i.ResultadoPlataforma) ?? "Resultado no reconocido";
            lista.Add((i.IntentadoEn, 1, new TarjetaPdf(
                $"Intento de envío {(n + 1).ToString(CultureInfo.InvariantCulture)}",
                [new CampoTarjeta("Fecha y hora", FechaColombia.FechaHora(i.IntentadoEn)), new CampoTarjeta("Resultado", resultado)],
                exito ? null : "No se envió", !exito, ColorSistema)));
        }

        if (c.AbiertoEn is { } a)
            lista.Add((a, 2, new TarjetaPdf("Apertura registrada",
                [new CampoTarjeta("Fecha y hora", FechaColombia.FechaHora(a)), new CampoTarjeta("Veces", c.Aperturas.ToString(CultureInfo.InvariantCulture)),
                 new CampoTarjeta("Nota", AvisoApertura)], Color: ColorApertura)));
        return lista.OrderBy(x => x.Cuando).ThenBy(x => x.Orden).Select(x => x.Tarjeta).ToList();
    }

    /// <summary>
    /// Destinatarios del JSON guardado (<c>{"para":[{"email","nombre"}],"cc":[…],"bcc":[…]}</c>, como lo lee la pantalla): el nombre
    /// tal cual y el correo SIEMPRE enmascarado. Un texto que no es JSON se trata como una lista separada por comas en «Para».
    /// </summary>
    internal static (string? Para, string? Cc, string? Cco) Destinatarios(string? json)
    {
        if (DocumentoPdfTexto.Presente(json) is not { } t)
            return (null, null, null);
        try
        {
            using var doc = JsonDocument.Parse(t);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return (Unir(Lista(doc.RootElement)), null, null);
            string? Parte(string nombre) => doc.RootElement.TryGetProperty(nombre, out var p) ? Unir(Lista(p)) : null;
            return (Parte("para"), Parte("cc"), Parte("bcc"));
        }
        catch (JsonException)
        {
            return (Unir(t.Split(',').Select(x => Persona(null, x.Trim()))), null, null);
        }
    }

    private static IEnumerable<string?> Lista(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var x in e.EnumerateArray())
            yield return x.ValueKind switch
            {
                JsonValueKind.String => Persona(null, x.GetString()),
                JsonValueKind.Object => Persona(
                    x.TryGetProperty("nombre", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null,
                    x.TryGetProperty("email", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null),
                _ => null,
            };
    }

    private static string? Persona(string? nombre, string? correo)
    {
        var c = DocumentoPdfTexto.Presente(correo) is { } x ? Privacidad.Correo(x) : null;
        // El nombre a veces es texto libre (alertas, directorio): si trae un correo o un documento, también va enmascarado (JULES).
        return DocumentoPdfTexto.Presente(nombre) is { } n0 && DocumentoPdfTexto.SinCifrasLargas(Privacidad.EnTexto(n0)) is { } n ? (c is null ? n : $"{n} <{c}>") : c;
    }

    private static string? Unir(IEnumerable<string?> personas)
    {
        var l = personas.Where(p => p is not null).ToList();
        return l.Count == 0 ? null : string.Join(", ", l);
    }
}

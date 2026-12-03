using System.Globalization;
using Flit.Modules.Quipux.Application.UseCases.ConsultarTrazabilidad;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// Feature B (Oleada 1) — PDF del LOG QX de una radicación: la MISMA respuesta que la pestaña «Hitos» de la pantalla
/// (<see cref="ConsultarHitosQuipuxHandler"/>, con el sondeo repetido ya agrupado en servidor) pasada a la familia «A».
/// <para>
/// Las etiquetas replican <c>frontend/lib/logqx/labels.ts</c> salvo las que nombran la tecnología o el modo manual
/// («Tomado de la cola», «Enviado a dead-letter», «Reintento manual», «Cancelado manualmente», origen «Acción manual»), que se
/// dicen en neutro. La pestaña «Log completo» NO va al PDF: su contenido propio es el payload técnico (claves Rq/Rs crudas) y
/// sus demás columnas repiten los hitos.
/// </para>
/// </summary>
internal static class LogQxPdfMapper
{
    public const string Modulo = "LOG QX";
    public const string Titulo = "Trazabilidad de la radicación";
    public const string SinEventos = "Esta radicación todavía no tiene eventos registrados.";
    private const string Servicio = "servicio de consulta";

    internal static readonly IReadOnlyDictionary<string, string> Etapa = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["claimed"] = "Tomado para procesar",
        ["consolidado_generado"] = "Consolidado generado",
        ["s3_subido"] = "Documento subido a Quipux",
        ["registro_enviado"] = "Radicación enviada",
        ["registro_respuesta"] = "Radicado en Quipux",
        ["registro_error"] = "Error al radicar",
        ["consulta_enviada"] = "Consulta de estado enviada",
        ["consulta_respuesta"] = "Respuesta de consulta",
        ["consulta_error"] = "Error al consultar",
        ["aprobado"] = "Aprobado por la secretaría",
        ["rechazado"] = "Rechazado por la secretaría",
        ["dead_letter"] = "Reintentos agotados",
        ["reintento_manual"] = "Reintento solicitado por un usuario",
        ["cancelado_manual"] = "Cancelado por un usuario",
    };

    private static readonly Dictionary<string, (string Texto, bool Alerta)> Resultado = new(StringComparer.Ordinal)
        {
            ["error_transitorio"] = ("Error transitorio", true),
            ["error_definitivo"] = ("Error definitivo", true),
            ["omitido"] = ("Omitido", false),
        };

    private static readonly Dictionary<int, string> CodigoQx = new()
    {
        [81] = "Almacenado correctamente",
        [72] = "Tiempo de espera agotado",
        [76] = "Error interno de la secretaría",
    };

    private static readonly Dictionary<int, string> EstadoTramiteQx = new()
    {
        [1] = "En trámite (sin cambios)",
        [2] = "Aprobado",
        [3] = "Rechazado",
    };

    internal static readonly IReadOnlyDictionary<string, string> EstadoRadicacion = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pendiente"] = "Pendiente",
        ["registrado"] = "En trámite",
        ["aprobado"] = "Aprobado",
        ["rechazado"] = "Rechazado",
        ["fallido"] = "Fallido",
    };

    /// <summary>Nombre del archivo sin extensión ni saneo de caracteres (lo sanea el endpoint).</summary>
    public static string NombreArchivo(QuipuxRadicacionView r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return $"logqx-{(string.IsNullOrWhiteSpace(r.ReferenceNumber) ? r.Id.ToString() : r.ReferenceNumber.Trim())}";
    }

    public static TrackingDocumento Mapear(ConsultarHitosQuipuxResult hitos)
    {
        ArgumentNullException.ThrowIfNull(hitos);
        var r = hitos.Radicacion;
        var tarjetas = hitos.Hitos.Select(Tarjeta).ToList();
        var nota = r.Status == "registrado"
            ? $"Esperando la decisión de {Secretaria(r.TransitOfficeName)}. Se sigue consultando periódicamente."
            : null;

        return new TrackingDocumento(
            Modulo,
            Titulo,
            $"Radicado {Referencia(r)}",
            Ficha(r),
            [new SeccionLinea("Hitos", tarjetas, SinEventos, MarcarVigente: true, nota)]);
    }

    private static string Referencia(QuipuxRadicacionView r) =>
        TrackingDocumentoTexto.Presente(r.ReferenceNumber) ?? "sin radicado";

    internal static IReadOnlyList<CampoFicha> Ficha(QuipuxRadicacionView r)
    {
        var f = new List<CampoFicha> { new("Radicado", Referencia(r)) };
        TrackingDocumentoTexto.Campo(f, "Placa", r.Plate);
        TrackingDocumentoTexto.Campo(f, "Estado", EstadoDe(r.Status));
        TrackingDocumentoTexto.Campo(f, "Trámite", r.ProcedureTypeName, 2);
        TrackingDocumentoTexto.Campo(f, "Documento QX", r.DocumentoQx);
        TrackingDocumentoTexto.Campo(f, "Empresa", r.ClientTenantName, 2);
        TrackingDocumentoTexto.Campo(f, "Consultas", TrackingDocumentoTexto.Miles(r.PollCount));
        TrackingDocumentoTexto.Campo(f, "Organismo de tránsito", r.TransitOfficeName, 2);
        if (r.QxRegisterCode is { } registro)
            TrackingDocumentoTexto.Campo(f, "Código registro", Codigo(registro));
        if (r.QxProcedureCode is { } estadoQx)
            TrackingDocumentoTexto.Campo(f, "Estado en QX", EstadoTramite(estadoQx));
        TrackingDocumentoTexto.Campo(f, "Esperando", Espera(r.HorasEsperando));
        if (r.TotalIntentos > 1)
            TrackingDocumentoTexto.Campo(f, "Radicación", $"Intento {r.Intento} de {r.TotalIntentos}");
        TrackingDocumentoTexto.Campo(f, "Qué pasó", Resumen(r), 3);
        return f;
    }

    internal static TarjetaDocumento Tarjeta(QuipuxHitoView h)
    {
        var campos = new List<CampoTarjeta>();
        if (h.Tipo == QuipuxHitoTipo.Sondeo)
        {
            TrackingDocumentoTexto.Campo(campos, "Desde", FlitDocumentDate.Format(h.OccurredAt));
            if (h.Hasta is { } hasta)
                TrackingDocumentoTexto.Campo(campos, "Última", FlitDocumentDate.Format(hasta));
            var n = h.Consultas ?? 0;
            TrackingDocumentoTexto.Campo(campos, "Consultas",
                $"{TrackingDocumentoTexto.Miles(n)} {(n == 1 ? "consulta" : "consultas")} · {(n == 1 ? "sin novedad" : "todas sin novedad")}");
            TrackingDocumentoTexto.Campo(campos, "Duración media", Duracion(h.DuracionMediaMs));
            if (h.Codigo is { } c)
                TrackingDocumentoTexto.Campo(campos, "Código", Codigo(c));
            return new TarjetaDocumento("Consultando estado del trámite", campos, Atenuada: true);
        }

        TrackingDocumentoTexto.Campo(campos, "Fecha y hora", FlitDocumentDate.Format(h.OccurredAt));
        if (h.Codigo is { } codigo)
            TrackingDocumentoTexto.Campo(campos, "Código", Codigo(codigo));
        if (h.EstadoTramite is { } estado)
            TrackingDocumentoTexto.Campo(campos, "Estado en QX", EstadoTramite(estado));
        TrackingDocumentoTexto.Campo(campos, "Duración", Duracion(h.DurationMs));
        TrackingDocumentoTexto.Campo(campos, "Detalle", TrackingDocumentoTexto.Libre(h.Mensaje, Servicio));

        var (marca, alerta) = h.Outcome == "ok"
            ? ((string?)null, false)
            : Resultado.TryGetValue(h.Outcome, out var res) ? (res.Texto, res.Alerta) : (Humanizar(h.Outcome), true);
        return new TarjetaDocumento(EtapaDe(h.Stage), campos, marca, alerta);
    }

    internal static string EtapaDe(string stage) =>
        Etapa.TryGetValue(stage, out var e) ? e : Humanizar(stage) ?? "Movimiento";

    private static string? EstadoDe(string status) =>
        EstadoRadicacion.TryGetValue(status, out var e) ? e : Humanizar(status);

    /// <summary>Un código desconocido de la base se lee en español neutro: sin guiones bajos, primera letra en mayúscula y saneado.</summary>
    private static string? Humanizar(string? codigo)
    {
        if (TrackingDocumentoTexto.Presente(codigo) is not { } c)
            return null;
        var t = c.Replace('_', ' ').Replace('-', ' ');
        return TrackingDocumentoTexto.Libre(char.ToUpperInvariant(t[0]) + t[1..], Servicio);
    }

    internal static string Codigo(int c) => CodigoQx.TryGetValue(c, out var t) ? $"{c} · {t}" : c.ToString(CultureInfo.InvariantCulture);

    private static string EstadoTramite(int c) => EstadoTramiteQx.TryGetValue(c, out var t) ? t : c.ToString(CultureInfo.InvariantCulture);

    /// <summary>«850 ms» o «1,25 s».</summary>
    internal static string? Duracion(long? ms) => ms switch
    {
        null => null,
        >= 1000 => $"{(ms.Value / 1000d).ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',')} s",
        _ => $"{ms.Value.ToString(CultureInfo.InvariantCulture)} ms",
    };

    /// <summary>Como la pantalla: «menos de 1 h», «5 h», «3 d», «3 d 4 h».</summary>
    internal static string? Espera(double? horas)
    {
        if (horas is not { } h)
            return null;
        if (h < 1)
            return "menos de 1 h";
        if (h < 24)
            return $"{(int)Math.Floor(h)} h";
        var d = (int)Math.Floor(h / 24);
        var resto = (int)Math.Floor(h - (d * 24));
        return resto == 0 ? $"{d} d" : $"{d} d {resto} h";
    }

    internal static string Secretaria(string? nombre)
    {
        var n = TrackingDocumentoTexto.Presente(nombre) ?? "la secretaría de tránsito";
        if (n.StartsWith("la ", StringComparison.Ordinal))
            return n;
        return n.StartsWith("secretaría", StringComparison.OrdinalIgnoreCase) || n.StartsWith("secretaria", StringComparison.OrdinalIgnoreCase)
            ? $"la {n}"
            : $"la Secretaría de {n}";
    }

    private static string Mayuscula(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string Cuando(DateTimeOffset? fecha) => fecha is { } f ? $" el {FlitDocumentDate.Format(f)}" : "";

    /// <summary>El «Qué pasó» de la pantalla (<c>TrazabilidadScreen.tsx</c>), con el motivo libre saneado y enmascarado.</summary>
    internal static string Resumen(QuipuxRadicacionView r)
    {
        var secretaria = Secretaria(r.TransitOfficeName);
        var radicado = $"Radicado en Quipux{Cuando(r.RegisteredAt ?? r.CreatedAt)} como {r.DocumentoQx}";
        var motivo = TrackingDocumentoTexto.Libre(r.RejectionReason, Servicio);
        var espera = Espera(r.HorasEsperando);
        return r.Status switch
        {
            "pendiente" => $"Está en cola para radicarse en Quipux{(espera is null ? "" : $", esperando desde hace {espera}")}. Todavía no se ha enviado a {secretaria}.",
            "registrado" => $"{radicado}. {Mayuscula(secretaria)} todavía no lo resuelve{(espera is null ? "" : $": llevamos {espera} esperando")}, con {TrackingDocumentoTexto.Miles(r.PollCount)} consultas de estado realizadas{(r.LastPolledAt is null ? "" : $", la última{Cuando(r.LastPolledAt)}")}.",
            "aprobado" => $"{radicado}, y {secretaria} lo aprobó{Cuando(r.CompletedAt)}.",
            "rechazado" => $"{radicado}. {Mayuscula(secretaria)} lo rechazó{Cuando(r.CompletedAt)}{(motivo is null ? " sin dejar un motivo registrado" : $". Motivo: {motivo.TrimEnd('.')}")}.",
            "fallido" => $"La radicación falló tras {r.Attempts} {(r.Attempts == 1 ? "intento" : "intentos")}{(motivo is null ? "" : $". {motivo.TrimEnd('.')}")}. Este documento nunca llegó a {secretaria}.",
            _ => $"Estado {EstadoDe(r.Status) ?? "desconocido"} en {secretaria}.",
        };
    }
}

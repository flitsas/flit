using System.Text.RegularExpressions;
using Flit.Tramites.Application.UseCases.RuntConfirmation;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// Feature B (Oleada 1) — PDF del detalle de un intento de Confirmación RUNT: la MISMA lectura que la pestaña «Veredicto» de
/// <c>IntentoDetalle.tsx</c> (<see cref="GetRuntConfirmationAttemptHandler.HandleAsync"/>). La respuesta cruda (pestañas
/// «Respuesta del RUNT» y «JSON», endpoint <c>/raw</c>) NO va al PDF.
/// <para>
/// Diferencias deliberadas con la pantalla, por la regla «el usuario nunca ve la tecnología»: no se imprime el proveedor
/// (Kyverum/Verifik); «Error de proveedor» se dice «Error de consulta»; el origen «Manual (Consultar ahora)» se dice «Solicitado por
/// un usuario (Consultar ahora)»; «Re-evaluación desde el crudo» se dice «Re-evaluación de la respuesta guardada»; el estado del
/// trámite, que la pantalla muestra crudo, sale con su etiqueta legible. El motivo (texto de las reglas) va saneado y enmascarado.
/// </para>
/// </summary>
internal static partial class RuntConfirmationPdfMapper
{
    public const string Modulo = "Confirmación RUNT";
    public const string Titulo = "Intento de confirmación RUNT";
    private const string Servicio = "servicio de consulta del RUNT";

    /// <summary>
    /// Con veredicto «error» el motivo guardado lleva el mensaje crudo del servicio externo (host, «Error de red: …», código y texto
    /// en inglés, nombre del proveedor; ver <c>RuntConfirmationRunner</c> / <c>RuntVehicleRawClient</c>): no se imprime (JULES).
    /// </summary>
    internal const string MotivoDeError = "La consulta al RUNT no respondió.";

    private static readonly Dictionary<string, string> Veredicto = new(StringComparer.Ordinal)
    {
        ["confirmed"] = "Confirmado",
        ["pending"] = "Pendiente",
        ["discrepancy"] = "Discrepancia",
        ["unverifiable"] = "No verificable",
        ["error"] = "Error de consulta",
    };

    private static readonly Dictionary<string, string> ComoSeConsulto = new(StringComparer.Ordinal)
    {
        ["vin"] = "Por VIN",
        ["plate"] = "Por placa + propietario",
        ["plate_pair"] = "Por placa: vendedor y comprador",
        ["vin_plate"] = "Por VIN + desempate por placa y propietario",
        ["reevaluation"] = "Re-evaluación de la respuesta guardada",
    };

    private static readonly Dictionary<string, string> MarcaDejada = new(StringComparer.Ordinal)
    {
        ["discrepancia"] = "Discrepancia",
        ["no_verificable"] = "No verificable",
        ["tope"] = "Tope de intentos alcanzado",
    };

    public static string NombreArchivo(RuntConfirmationAttemptDetail d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var radicado = TrackingDocumentoTexto.Presente(d.Row.ReferenceNumber) ?? d.Row.ProcedureInstanceId.ToString();
        return $"confirmacion-runt-{radicado}-intento-{d.Row.AttemptNo}";
    }

    public static TrackingDocumento Mapear(RuntConfirmationAttemptDetail d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var r = d.Row;
        var radicado = TrackingDocumentoTexto.Presente(r.ReferenceNumber) ?? "sin radicado";

        var ficha = new List<CampoFicha> { new("Trámite", radicado) };
        TrackingDocumentoTexto.Campo(ficha, "Placa", r.Plate);
        TrackingDocumentoTexto.Campo(ficha, "Estado del trámite", TrackingDocumentoTexto.EstadoTramite(d.ProcedureStatus));
        TrackingDocumentoTexto.Campo(ficha, "Tipo de trámite", r.ProcedureTypeName, 2);
        TrackingDocumentoTexto.Campo(ficha, "VIN", r.Vin);
        TrackingDocumentoTexto.Campo(ficha, "Empresa", r.TenantName, 2);
        TrackingDocumentoTexto.Campo(ficha, "Confirmado en RUNT", d.RuntConfirmedAt is { } c ? FlitDocumentDate.Format(c) : "No");
        TrackingDocumentoTexto.Campo(ficha, "Intentos con veredicto", d.RuntAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var campos = new List<CampoTarjeta>();
        TrackingDocumentoTexto.Campo(campos, "Motivo", r.Verdict == "error" ? MotivoDeError : Motivo(r.ReasonText, r.ProcedureTypeCode, r.ProcedureTypeName));
        TrackingDocumentoTexto.Campo(campos, "Siguiente", Siguiente(r.Verdict, d.RuntConfirmedAt, d.RuntFlag));
        TrackingDocumentoTexto.Campo(campos, "Consultado", FlitDocumentDate.Format(r.QueriedAt));
        TrackingDocumentoTexto.Campo(campos, "Cómo", TrackingDocumentoTexto.DeListaBlanca(ComoSeConsulto, r.QueryKind));
        TrackingDocumentoTexto.Campo(campos, "Origen", Origen(r.RunId, r.RequestedBy));
        if (r.FlagApplied is { } flag)
            TrackingDocumentoTexto.Campo(campos, "Marca dejada", TrackingDocumentoTexto.DeListaBlanca(MarcaDejada, flag));

        var titulo = TrackingDocumentoTexto.DeListaBlanca(Veredicto, r.Verdict) ?? "Intento";
        var alerta = r.Verdict is "discrepancy" or "error";
        var tarjeta = new TarjetaDocumento(titulo, campos, $"Intento {r.AttemptNo}", alerta);

        return new TrackingDocumento(
            Modulo,
            Titulo,
            $"Trámite {radicado} · Intento {r.AttemptNo}",
            ficha,
            [new SeccionLinea("Veredicto", [tarjeta], "Sin veredicto registrado.", MarcarVigente: false)]);
    }

    /// <summary>
    /// El motivo de las reglas, sin la marca técnica «(mostrarSolicitudes=…)», enmascarado y saneado. Las reglas citan el CÓDIGO del
    /// tipo de trámite («El tipo de trámite DUPLICADO_TARJETA no tiene…»): se cambia por su nombre. Si queda cualquier otro código,
    /// el motivo no se imprime (lista blanca, <see cref="TrackingDocumentoTexto.Libre"/>).
    /// </summary>
    internal static string? Motivo(string? razon, string? codigoTipo = null, string? nombreTipo = null)
    {
        if (razon is null)
            return null;
        var t = MarcaMostrarSolicitudes().Replace(razon, "");
        if (TrackingDocumentoTexto.Presente(codigoTipo) is { } codigo)
        {
            // Palabra completa (un código corto no altera otras palabras); sin nombre, en neutro.
            var nombre = TrackingDocumentoTexto.Presente(nombreTipo) is { } n ? $"«{n}»" : "(este tipo de trámite)";
            t = Regex.Replace(t, $@"\b{Regex.Escape(codigo)}\b", nombre.Replace("$", "$$", StringComparison.Ordinal), RegexOptions.None, TimeSpan.FromMilliseconds(250));
        }
        return TrackingDocumentoTexto.Libre(t, Servicio);
    }

    /// <summary>«Siguiente:» de la pantalla (<c>IntentoDetalle.tsx</c> → <c>siguiente()</c>), sin nombrar al proveedor.</summary>
    internal static string Siguiente(string veredicto, DateTimeOffset? confirmadoEn, string? marca)
    {
        const string Tope = "Llegó al tope de intentos: ya no se consulta en las corridas; queda «Consultar ahora».";
        if (confirmadoEn is not null || veredicto == "confirmed")
            return "Confirmado en el RUNT: sale de las corridas.";
        return veredicto switch
        {
            "error" => "El error de la consulta no cuenta como intento; el trámite entra en la siguiente corrida.",
            "unverifiable" => "No se reintenta automáticamente. Se puede lanzar «Consultar ahora».",
            "discrepancy" when marca == "tope" => Tope,
            "discrepancy" => "Marcado en discrepancia. Sigue consultándose en las corridas hasta el tope, por si el organismo lo radica de nuevo.",
            _ => marca == "tope" ? Tope : "Se reintenta en la siguiente corrida.",
        };
    }

    internal static string Origen(Guid? corrida, Guid? solicitadoPor) =>
        corrida is null ? "Re-evaluación" : solicitadoPor is not null ? "Solicitado por un usuario (Consultar ahora)" : "Corrida programada";


    [GeneratedRegex(@"\s*\(\s*mostrarSolicitudes\s*=[^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex MarcaMostrarSolicitudes();
}

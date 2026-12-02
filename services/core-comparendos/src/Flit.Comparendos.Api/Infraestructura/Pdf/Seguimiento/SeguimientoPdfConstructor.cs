using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;

/// <summary>
/// Arma el contenido del PDF de seguimiento a partir de los datos de la pantalla: títulos y actores como la pantalla, texto libre
/// saneado, documentos y correos de terceros enmascarados, fechas en hora de Colombia, eventos del más antiguo al más reciente.
/// Es una función pura: las pruebas verifican aquí el texto sin abrir el PDF.
/// </summary>
public static partial class SeguimientoPdfConstructor
{
    /// <summary>Eventos cuyo texto trae el mensaje técnico de la plataforma de correo.</summary>
    private static readonly HashSet<string> EventosDeCorreo = new(StringComparer.Ordinal)
    {
        "ComunicacionEstado", "DpEnvioFallido", "DpEnviandoSinReaccion", "EvidenciaOmitida", "CambioContraventorSolicitado",
    };

    public static SeguimientoContenido Construir(SeguimientoDatos d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new SeguimientoContenido(
            d.Numero,
            Ficha(d),
            [.. d.Eventos.OrderBy(e => e.OcurridoEn).ThenBy(e => e.Id).Select(e => Evento(e, d.FechaInfraccion))],
            [.. d.Cambios.OrderBy(c => c.RegistradoEn).Select(Cambio)],
            [.. d.Conductores.OrderBy(h => h.RegistradoEn).Select(Conductor)],
            [.. d.Intentos.OrderBy(i => i.NumeroIntento).Select(Intento)]);
    }

    /// <summary>Datos fijos del comparendo, sin datos personales; el que no tiene valor no aparece.</summary>
    public static IReadOnlyList<(string Etiqueta, string Valor)> Ficha(SeguimientoDatos d)
    {
        var campos = new List<(string, string)> { ("Comparendo", d.Numero) };
        void Agregar(string etiqueta, string? valor)
        {
            if (!string.IsNullOrWhiteSpace(valor) && valor != "—")
                campos.Add((etiqueta, valor));
        }

        Agregar("Placa", d.Placa);
        Agregar("Fecha de infracción", d.FechaInfraccion is { } f ? FechaColombia.Fecha(f) : null);
        Agregar("Estado", EtiquetasSeguimiento.EstadoProceso.TryGetValue(d.EstadoProceso, out var e) ? e : null);
        Agregar("Organismo de tránsito", d.Organismo);
        Agregar("Empresa", d.Empresa);
        return campos;
    }

    private static TarjetaEvento Evento(EventoLinea e, DateOnly? fechaInfraccion)
    {
        var detalle = EtiquetasSeguimiento.TextoParaGestora(e.Descripcion);
        if (EventosDeCorreo.Contains(e.Tipo))
            detalle = MensajeDeCorreoNeutro(detalle);
        detalle = SeguimientoSaneo.Limpio(Privacidad.EnTexto(detalle)) ?? "";
        var quien = EtiquetasSeguimiento.NombreActor(e.ActorNombre);
        return new TarjetaEvento(
            EtiquetasSeguimiento.TituloDeEvento(e.Tipo),
            e.ActorTipo,
            FechaColombia.FechaHora(e.OcurridoEn),
            FechaColombia.NarracionDesdeInfraccion(fechaInfraccion, e.OcurridoEn),
            string.IsNullOrWhiteSpace(quien) ? "Sistema" : quien,
            string.IsNullOrWhiteSpace(detalle) ? null : detalle);
    }

    private static FilaCambio Cambio(CambioDeDato c) => new(
        FechaColombia.FechaHora(c.RegistradoEn),
        EtiquetasSeguimiento.Canal.TryGetValue(c.Canal, out var canal) ? canal : "Otra fuente",
        c.Campo.Replace('_', ' '),
        ValorDeCambio(c.Campo, c.ValorAnterior),
        ValorDeCambio(c.Campo, c.ValorNuevo),
        !c.AplicadoAMaestro);

    /// <summary>
    /// El valor de un campo cambiado: el documento y el correo van enmascarados y el teléfono o la dirección del conductor no se
    /// imprimen. Los nombres de personas y compañías no se tocan.
    /// </summary>
    internal static string ValorDeCambio(string campo, string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return "—";
        var c = campo.ToLowerInvariant();
        if (c.Contains("telefono", StringComparison.Ordinal) || c.Contains("celular", StringComparison.Ordinal)
            || (c.Contains("direccion", StringComparison.Ordinal) && !c.Contains("infraccion", StringComparison.Ordinal)))
            return "No se muestra";
        if (c.Contains("documento", StringComparison.Ordinal) || c.Contains("identificacion", StringComparison.Ordinal) || c.Contains("nit", StringComparison.Ordinal))
            return Privacidad.Documento(new string(valor.Where(char.IsLetterOrDigit).ToArray()));
        if (c.Contains("correo", StringComparison.Ordinal) || c.Contains("email", StringComparison.Ordinal))
            return Privacidad.Correo(valor);
        return Privacidad.EnTexto(valor);
    }

    private static TarjetaConductor Conductor(CambioDeConductor h)
    {
        var anterior = ConductorDeFoto(h.DatosAnteriores);
        var nuevo = ConductorDeFoto(h.DatosNuevos);
        var cambio = anterior is null ? $"Asignado: {nuevo ?? "—"}" : $"{anterior} → {nuevo ?? "—"}";
        var motivo = string.IsNullOrWhiteSpace(h.Motivo) ? null : SeguimientoSaneo.Limpio(Privacidad.EnTexto(EtiquetasSeguimiento.TextoParaGestora(h.Motivo)));
        var quien = EtiquetasSeguimiento.NombreActor(h.ActorNombre);
        return new TarjetaConductor(
            FechaColombia.FechaHora(h.RegistradoEn),
            EtiquetasSeguimiento.OrigenConductor.TryGetValue(h.Origen, out var o) ? o : "Otro",
            string.IsNullOrWhiteSpace(quien) ? null : quien,
            cambio,
            motivo);
    }

    /// <summary>«Nombre (CC ****5678)» desde la foto JSON del conductor; correo, teléfono y dirección nunca salen.</summary>
    internal static string? ConductorDeFoto(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            string? Leer(string nombre)
            {
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (string.Equals(p.Name, nombre, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                        return p.Value.GetString();
                return null;
            }

            var nombres = Leer("nombres");
            var numero = Leer("numeroDocumento");
            var tipo = Leer("tipoDocumento");
            var documento = string.IsNullOrWhiteSpace(numero) ? null : $"({(string.IsNullOrWhiteSpace(tipo) ? "" : tipo + " ")}{Privacidad.Documento(numero)})";
            var texto = string.Join(" ", new[] { nombres, documento }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return texto.Length == 0 ? null : texto;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TarjetaIntento Intento(IntentoCambio i) => new(
        $"Intento {i.NumeroIntento}",
        EtiquetasSeguimiento.EstadoSolicitud.TryGetValue(i.Estado, out var e) ? e : "En proceso",
        FechaColombia.FechaHora(i.SolicitadoEn),
        i.FechaRespuestaOt is { } f ? FechaColombia.Fecha(f) : null,
        string.IsNullOrWhiteSpace(i.CausalRechazo) ? null : SeguimientoSaneo.Limpio(Privacidad.EnTexto(i.CausalRechazo)));

    // ── Mensajes técnicos de la plataforma de correo ───────────────────────────────────────────────────────────────────

    private const string CorreoNoEntregado = "El correo no pudo entregarse";

    /// <summary>
    /// Los eventos de correo y de envío traen detrás de «: » el mensaje crudo de la plataforma de correo (SMTP, códigos de
    /// entrega, identificadores, remitente técnico). Se conserva la primera frase y se cambia el resto por texto neutro; la
    /// frase final «Se puede reintentar…» se conserva.
    /// </summary>
    internal static string MensajeDeCorreoNeutro(string texto)
    {
        if (string.IsNullOrWhiteSpace(texto) || !MarcaTecnica().IsMatch(texto))
            return texto;
        var reintento = ReintentoFinal().Match(texto);
        var corte = texto.IndexOf(": ", StringComparison.Ordinal);
        var cabeza = corte > 0 ? texto[..corte].Trim() : "";
        var cola = reintento.Success ? $" {reintento.Value.Trim()}" : "";
        return cabeza.Length > 0 && !MarcaTecnica().IsMatch(cabeza)
            ? $"{cabeza}. {CorreoNoEntregado}.{cola}"
            : $"{CorreoNoEntregado}.{cola}";
    }

    [GeneratedRegex(@"\bSe puede reintentar[^.]*\.?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ReintentoFinal();

    // SMTP, códigos de respuesta (550, 5.1.1), identificadores de mensaje, direcciones técnicas y verbos del protocolo.
    [GeneratedRegex(@"\bsmtp\b|\b[2-5]\d\d[ -][2-5]\.\d{1,3}\.\d{1,3}\b|\b[2-5]\.\d{1,3}\.\d{1,3}\b|\b[45]\d\d\b|message-?id|<[^>\s]+@[^>\s]+>|mail from|rcpt to|\bbounce|relay|\bdsn\b|mailer-daemon|remitente t[eé]cnico|\bssl\b|\btls\b|\bauth(entication)?\b|\bhost\b|socket|conexi[oó]n rechazada|quota", RegexOptions.IgnoreCase)]
    private static partial Regex MarcaTecnica();
}
